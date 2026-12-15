using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using CMS.DataEngine;
using CMS.EmailEngine;
using CMS.OnlineForms;

namespace ETG.Web.Services.Email;

public sealed partial class DestinationNotificationEmailStartupFilter(
    ILogger<DestinationNotificationEmailStartupFilter> logger) : IStartupFilter
{
    private static int _initialized;
    private static ILogger? _logger;

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        _logger ??= logger;

        if (Interlocked.Exchange(ref _initialized, 1) == 0)
        {
            BizFormItemEvents.Insert.After += OnBizFormItemInsertAfter;
            EmailInfo.TYPEINFO.Events.Insert.Before += OnEmailInsertBefore;
        }

        return next;
    }

    private static void OnBizFormItemInsertAfter(object? sender, BizFormItemEventArgs e)
    {
        var state = DestinationNotificationEmailOverride.Current;
        if (state != null && e.Item != null && e.Item.ItemID > 0)
        {
            DestinationNotificationEmailOverride.RegisterSubmission(e.Item.ItemID, state);
        }
    }

    private static void OnEmailInsertBefore(object? sender, ObjectEventArgs e)
    {
        if (e.Object is not EmailInfo emailInfo)
        {
            return;
        }

        var state = DestinationNotificationEmailOverride.Current
            ?? DestinationNotificationEmailOverride.TryGetByEmailBody(emailInfo.EmailBody);

        if (state == null)
        {
            return;
        }

        if (string.Equals(emailInfo.EmailTo?.Trim(), state.OverrideRecipients, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!state.TryMarkHandled())
        {
            e.Cancel();
            return;
        }

        _logger?.LogInformation(
            "Overriding Enquire Notification EmailInfo.EmailTo from '{OriginalEmailTo}' to '{OverrideRecipients}'.",
            emailInfo.EmailTo,
            state.OverrideRecipients);

        emailInfo.EmailTo = state.OverrideRecipients;
    }
}

/// <summary>
/// Ambient scope used during BizFormItemProvider.SetItem(enquireItem) to override
/// the recipient of Xperience's built-in Form submission notification email
/// when a destination-specific DestinationEnquiryNotificationEmail is configured.
/// </summary>
public static partial class DestinationNotificationEmailOverride
{
    private static readonly AsyncLocal<OverrideState?> CurrentState = new();
    private static readonly ConcurrentDictionary<int, (OverrideState State, DateTime ExpiresAtUtc)> SubmissionOverrides = new();

    internal static OverrideState? Current => CurrentState.Value;

    [GeneratedRegex(@"submissionid=(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex SubmissionIdRegex();

    internal static void RegisterSubmission(int itemId, OverrideState state)
    {
        var now = DateTime.UtcNow;
        SubmissionOverrides[itemId] = (state, now.AddMinutes(2));

        foreach (var kvp in SubmissionOverrides)
        {
            if (kvp.Value.ExpiresAtUtc < now)
            {
                SubmissionOverrides.TryRemove(kvp.Key, out _);
            }
        }
    }

    internal static OverrideState? TryGetByEmailBody(string? emailBody)
    {
        if (string.IsNullOrWhiteSpace(emailBody))
        {
            return null;
        }

        var match = SubmissionIdRegex().Match(emailBody);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var itemId))
        {
            return null;
        }

        if (SubmissionOverrides.TryGetValue(itemId, out var entry) && entry.ExpiresAtUtc >= DateTime.UtcNow)
        {
            return entry.State;
        }

        return null;
    }

    public static IDisposable BeginScope(string? overrideRecipients)
    {
        if (string.IsNullOrWhiteSpace(overrideRecipients))
        {
            return NoOpDisposable.Instance;
        }

        var normalized = NormalizeRecipients(overrideRecipients);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return NoOpDisposable.Instance;
        }

        var previous = CurrentState.Value;
        CurrentState.Value = new OverrideState(normalized);
        return new ScopeHandle(previous);
    }

    private static string NormalizeRecipients(string recipients)
    {
        var parts = recipients
            .Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        return string.Join(";", parts);
    }

    internal sealed class OverrideState(string overrideRecipients)
    {
        private int _handled;

        public string OverrideRecipients { get; } = overrideRecipients;

        public bool TryMarkHandled() => Interlocked.Exchange(ref _handled, 1) == 0;
    }

    private sealed class ScopeHandle(OverrideState? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CurrentState.Value = previous;
        }
    }

    private sealed class NoOpDisposable : IDisposable
    {
        public static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }
}

public sealed class DestinationNotificationEmailServiceDecorator(
    IEmailService inner,
    ILogger<DestinationNotificationEmailServiceDecorator> logger) : IEmailService
{
    public bool ProcessingConfigured => inner.ProcessingConfigured;

    public async Task SendEmail(EmailMessage emailMessage)
    {
        var state = DestinationNotificationEmailOverride.Current
            ?? DestinationNotificationEmailOverride.TryGetByEmailBody(emailMessage?.Body);

        if (state != null && emailMessage != null)
        {
            if (!state.TryMarkHandled())
            {
                // Suppress duplicate notification sends if multiple default recipients were configured on the notification.
                return;
            }

            logger.LogInformation(
                "Overriding Enquire Notification recipient(s) from '{OriginalRecipients}' to '{OverrideRecipients}'.",
                emailMessage.Recipients,
                state.OverrideRecipients);

            emailMessage.Recipients = state.OverrideRecipients;
        }

        await inner.SendEmail(emailMessage);
    }
}
