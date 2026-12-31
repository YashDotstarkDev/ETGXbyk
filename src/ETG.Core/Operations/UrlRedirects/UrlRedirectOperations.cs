using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CMS.DataEngine;
using ETG.Core.Modules;
using MediatR;

namespace ETG.Core.Operations.UrlRedirects;

#region Models

public sealed record UrlRedirectRule(
    int Id,
    string SystemUrl,
    string NewUrl);

public sealed record UrlRedirectValidationResult(
    bool IsValid,
    string? ErrorMessage,
    string NormalizedSystemUrl,
    string NormalizedNewUrl)
{
    public static UrlRedirectValidationResult Success(string normalizedSystemUrl, string normalizedNewUrl) =>
        new(true, null, normalizedSystemUrl, normalizedNewUrl);

    public static UrlRedirectValidationResult Failure(string errorMessage) =>
        new(false, errorMessage, string.Empty, string.Empty);
}

public sealed record SaveUrlRedirectResult(
    bool Succeeded,
    int RedirectId,
    string? ErrorMessage);

#endregion

#region Normalization & Safety Helpers

public static class UrlRedirectNormalizer
{
    public static string NormalizeSystemPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();

        // Automatically extract just the path if an editor pastes a full http(s):// URL
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var absoluteUri) &&
            (absoluteUri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
             absoluteUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            trimmed = absoluteUri.AbsolutePath;
        }

        var queryIndex = trimmed.IndexOfAny(['?', '#']);
        if (queryIndex >= 0)
        {
            trimmed = trimmed[..queryIndex];
        }

        trimmed = "/" + trimmed.Trim('/');
        return trimmed.ToLowerInvariant();
    }

    public static string NormalizeNewUrl(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? string.Empty : raw.Trim();

    public static bool IsExternalHttpUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
         uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));

    public static bool IsSafeInternalPath(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        url.StartsWith('/') &&
        !url.StartsWith("//", StringComparison.Ordinal);
}

#endregion

#region Query: Get Active Redirects (Cached via QueryCachingPipelineBehavior)

public sealed record GetActiveUrlRedirectsQuery()
    : IQuery<IReadOnlyDictionary<string, UrlRedirectRule>>, ICacheByValueQuery
{
    public string CacheValueKey => "all-active";
}

public sealed class GetActiveUrlRedirectsQueryHandler(
    DataItemQueryTools tools,
    IInfoProvider<UrlRedirectInfo> redirectProvider)
    : DataItemQueryHandler<GetActiveUrlRedirectsQuery, IReadOnlyDictionary<string, UrlRedirectRule>>(tools)
{
    public override async Task<IReadOnlyDictionary<string, UrlRedirectRule>> Handle(
        GetActiveUrlRedirectsQuery request,
        CancellationToken cancellationToken)
    {
        if (DataClassInfoProvider.GetDataClassInfo("ETG.UrlRedirect") is null)
        {
            return new Dictionary<string, UrlRedirectRule>(StringComparer.OrdinalIgnoreCase);
        }

        var items = await redirectProvider.Get()
            .WhereTrue(nameof(UrlRedirectInfo.IsEnabled))
            .Columns(
                nameof(UrlRedirectInfo.UrlRedirectID),
                nameof(UrlRedirectInfo.SystemUrl),
                nameof(UrlRedirectInfo.NewUrl))
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

        var lookup = new Dictionary<string, UrlRedirectRule>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            var key = UrlRedirectNormalizer.NormalizeSystemPath(item.SystemUrl);
            var target = UrlRedirectNormalizer.NormalizeNewUrl(item.NewUrl);

            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(target))
            {
                continue;
            }

            lookup[key] = new UrlRedirectRule(item.UrlRedirectID, key, target);
        }

        return lookup;
    }

    protected override ICacheDependencyKeysBuilder AddDependencyKeys(
        GetActiveUrlRedirectsQuery query,
        IReadOnlyDictionary<string, UrlRedirectRule> result,
        ICacheDependencyKeysBuilder builder) =>
        builder.AllObjects(UrlRedirectInfo.OBJECT_TYPE);
}

#endregion

#region Query: Validate Redirect Rule (Uncached, Live DB Loop & Duplicate Check)

public sealed record ValidateUrlRedirectQuery(
    string? SystemUrl,
    string? NewUrl,
    int? EditingRedirectId = null) : IQuery<UrlRedirectValidationResult>;

public sealed class ValidateUrlRedirectQueryHandler(
    IInfoProvider<UrlRedirectInfo> redirectProvider)
    : IQueryHandler<ValidateUrlRedirectQuery, UrlRedirectValidationResult>
{
    private const int MaxChainDepth = 5;

    private static readonly string[] ProtectedSystemPrefixes =
    [
        "/admin",
        "/kentico",
        "/cmsctx",
        "/error",
        "/api",
        "/_content",
        "/_framework"
    ];

    public async Task<UrlRedirectValidationResult> Handle(
        ValidateUrlRedirectQuery request,
        CancellationToken cancellationToken)
    {
        var normalizedSystem = UrlRedirectNormalizer.NormalizeSystemPath(request.SystemUrl);
        var normalizedNew = UrlRedirectNormalizer.NormalizeNewUrl(request.NewUrl);

        if (string.IsNullOrWhiteSpace(request.SystemUrl) ||
            string.IsNullOrEmpty(normalizedSystem) ||
            normalizedSystem == "/")
        {
            return UrlRedirectValidationResult.Failure(
                "System URL must be a valid internal path (e.g., /old-page) and cannot be the site root '/'.");
        }

        if (ProtectedSystemPrefixes.Any(prefix =>
                normalizedSystem.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                normalizedSystem.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase)))
        {
            return UrlRedirectValidationResult.Failure(
                $"System URL cannot target a protected system path ({string.Join(", ", ProtectedSystemPrefixes)}).");
        }

        var isInternalTarget = UrlRedirectNormalizer.IsSafeInternalPath(normalizedNew);
        var isExternalTarget = UrlRedirectNormalizer.IsExternalHttpUrl(normalizedNew);

        if (!isInternalTarget && !isExternalTarget)
        {
            return UrlRedirectValidationResult.Failure(
                "New URL must be either a relative internal path starting with '/' (e.g., /new-page) or a full http(s):// URL.");
        }

        var normalizedInternalTarget = isInternalTarget
            ? UrlRedirectNormalizer.NormalizeSystemPath(normalizedNew)
            : null;

        if (normalizedInternalTarget is not null &&
            string.Equals(normalizedSystem, normalizedInternalTarget, StringComparison.OrdinalIgnoreCase))
        {
            return UrlRedirectValidationResult.Failure(
                "System URL and New URL cannot point to the same path.");
        }

        var existingRules = (await redirectProvider.Get()
                .Columns(
                    nameof(UrlRedirectInfo.UrlRedirectID),
                    nameof(UrlRedirectInfo.SystemUrl),
                    nameof(UrlRedirectInfo.NewUrl))
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .Where(r => request.EditingRedirectId is null || r.UrlRedirectID != request.EditingRedirectId.Value)
            .ToList();

        if (existingRules.Any(r =>
                string.Equals(
                    UrlRedirectNormalizer.NormalizeSystemPath(r.SystemUrl),
                    normalizedSystem,
                    StringComparison.OrdinalIgnoreCase)))
        {
            return UrlRedirectValidationResult.Failure(
                $"A redirect rule for '{normalizedSystem}' already exists.");
        }

        if (normalizedInternalTarget is not null)
        {
            var graph = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in existingRules)
            {
                var src = UrlRedirectNormalizer.NormalizeSystemPath(rule.SystemUrl);
                var dst = UrlRedirectNormalizer.NormalizeNewUrl(rule.NewUrl);
                if (!string.IsNullOrEmpty(src) && !string.IsNullOrEmpty(dst))
                {
                    graph[src] = dst;
                }
            }

            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { normalizedSystem };
            var cursor = normalizedInternalTarget;
            var hops = 0;

            while (UrlRedirectNormalizer.IsSafeInternalPath(cursor) &&
                   graph.TryGetValue(cursor, out var nextTarget))
            {
                if (!UrlRedirectNormalizer.IsSafeInternalPath(nextTarget))
                {
                    break;
                }

                var nextPath = UrlRedirectNormalizer.NormalizeSystemPath(nextTarget);
                if (!visited.Add(nextPath))
                {
                    return UrlRedirectValidationResult.Failure(
                        $"Redirect loop detected: '{normalizedSystem}' eventually cycles back to '{nextPath}'.");
                }

                if (++hops > MaxChainDepth)
                {
                    return UrlRedirectValidationResult.Failure(
                        $"Redirect chain exceeds the maximum allowed depth of {MaxChainDepth} hops.");
                }

                cursor = nextPath;
            }
        }

        return UrlRedirectValidationResult.Success(normalizedSystem, normalizedNew);
    }
}

#endregion

#region Command: Save Redirect Rule

public sealed record SaveUrlRedirectCommand(
    int? RedirectId,
    string SystemUrl,
    string NewUrl,
    bool IsEnabled = true) : ICommand<SaveUrlRedirectResult>;

public sealed class SaveUrlRedirectCommandHandler(
    DataItemCommandTools tools,
    IMediator mediator,
    IInfoProvider<UrlRedirectInfo> redirectProvider)
    : DataItemCommandHandler<SaveUrlRedirectCommand, SaveUrlRedirectResult>(tools)
{
    public override async Task<SaveUrlRedirectResult> Handle(
        SaveUrlRedirectCommand request,
        CancellationToken cancellationToken)
    {
        var validation = await mediator.Send(
            new ValidateUrlRedirectQuery(request.SystemUrl, request.NewUrl, request.RedirectId),
            cancellationToken);

        if (!validation.IsValid)
        {
            return new SaveUrlRedirectResult(false, 0, validation.ErrorMessage);
        }

        var entity = request.RedirectId is > 0
            ? await redirectProvider.GetAsync(request.RedirectId.Value, cancellationToken)
              ?? throw new InvalidOperationException($"UrlRedirectInfo {request.RedirectId.Value} not found.")
            : new UrlRedirectInfo { UrlRedirectGUID = Guid.NewGuid() };

        entity.SystemUrl = validation.NormalizedSystemUrl;
        entity.NewUrl = validation.NormalizedNewUrl;
        entity.IsEnabled = request.IsEnabled;
        entity.UrlRedirectLastModified = DateTime.UtcNow;

        redirectProvider.Set(entity);

        return new SaveUrlRedirectResult(true, entity.UrlRedirectID, null);
    }
}

#endregion
