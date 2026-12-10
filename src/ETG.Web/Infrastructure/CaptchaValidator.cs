using System.Globalization;
using CMS.DataEngine;
using CMS.Websites;
using CMS.Websites.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;

namespace ETG.Web.Infrastructure;

public class CaptchaValidator : IRecaptchaSettingsProvider
{
    private readonly IWebsiteChannelContext? _websiteChannelContext;
    private readonly IInfoProvider<WebsiteCaptchaSettingsInfo>? _captchaSettingsProvider;
    private readonly IOptions<ReCaptchaSettings>? _options;
    private readonly IConfiguration? _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<CaptchaValidator>? _logger;

    public CaptchaValidator(
        IHttpClientFactory httpClientFactory,
        IServiceProvider serviceProvider,
        IOptions<ReCaptchaSettings>? options = null,
        IConfiguration? configuration = null,
        ILogger<CaptchaValidator>? logger = null)
    {
        _httpClientFactory = httpClientFactory;
        _options = options;
        _configuration = configuration;
        _logger = logger;

        _websiteChannelContext = serviceProvider.GetService<IWebsiteChannelContext>();
        _captchaSettingsProvider = serviceProvider.GetService<IInfoProvider<WebsiteCaptchaSettingsInfo>>();

        SyncOptionsWithChannelSettings();
    }

    /// <summary>
    /// Synchronizes channel-configured keys back into the IOptions instance for compatibility.
    /// </summary>
    private void SyncOptionsWithChannelSettings()
    {
        try
        {
            if (_options?.Value == null) return;

            var channelSettings = GetCurrentChannelCaptchaSettings();
            if (channelSettings != null)
            {
                _options.Value.SiteKey = channelSettings.WebsiteCaptchaSettingsReCaptchaSiteKey?.Trim() ?? string.Empty;
                _options.Value.SecretKey = channelSettings.WebsiteCaptchaSettingsReCaptchaSecretKey?.Trim() ?? string.Empty;
                _options.Value.ScoreThreshold = channelSettings.WebsiteCaptchaSettingsReCaptchaThreshold > 0
                    ? channelSettings.WebsiteCaptchaSettingsReCaptchaThreshold
                    : 0.5;
                _options.Value.Version = channelSettings.WebsiteCaptchaSettingsReCaptchaVersion;
                _options.Value.IsValidationDisabled = !AreKeysConfigured();
            }
            else
            {
                _options.Value.IsValidationDisabled = true;
            }
        }
        catch
        {
            // Ignore during startup or background contexts
        }
    }

    /// <summary>
    /// Resolves the CAPTCHA settings configured for the current Website Channel in Kentico.
    /// </summary>
    public WebsiteCaptchaSettingsInfo? GetCurrentChannelCaptchaSettings()
    {
        try
        {
            if (_websiteChannelContext != null && _captchaSettingsProvider != null)
            {
                var channelId = _websiteChannelContext.WebsiteChannelID;
                if (channelId > 0)
                {
                    return _captchaSettingsProvider.Get()
                        .WhereEquals(nameof(WebsiteCaptchaSettingsInfo.WebsiteCaptchaSettingsWebsiteChannelID), channelId)
                        .FirstOrDefault();
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "Could not retrieve channel CAPTCHA settings from website channel context.");
        }

        return null;
    }

    /// <summary>
    /// Resolves reCAPTCHA version (v2 vs v3) exclusively from Kentico Channel Settings (Admin UI).
    /// </summary>
    public ReCaptchaVersion GetReCaptchaVersion()
    {
        var channelSettings = GetCurrentChannelCaptchaSettings();
        if (channelSettings != null)
        {
            return channelSettings.WebsiteCaptchaSettingsReCaptchaVersion;
        }

        return _options?.Value.Version ?? ReCaptchaVersion.ReCaptchaV3;
    }

    /// <summary>
    /// Resolves Site Key directly and exclusively from Kentico Channel Settings (Admin UI).
    /// </summary>
    public string GetSiteKey()
    {
        var channelSettings = GetCurrentChannelCaptchaSettings();
        return channelSettings?.WebsiteCaptchaSettingsReCaptchaSiteKey?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// Resolves Secret Key directly and exclusively from Kentico Channel Settings (Admin UI).
    /// </summary>
    public string GetSecretKey()
    {
        var channelSettings = GetCurrentChannelCaptchaSettings();
        return channelSettings?.WebsiteCaptchaSettingsReCaptchaSecretKey?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// Resolves Score Threshold from Kentico Channel Settings (Admin UI), defaulting to 0.5.
    /// </summary>
    public double GetScoreThreshold()
    {
        var channelSettings = GetCurrentChannelCaptchaSettings();
        if (channelSettings != null && channelSettings.WebsiteCaptchaSettingsReCaptchaThreshold > 0)
        {
            return channelSettings.WebsiteCaptchaSettingsReCaptchaThreshold;
        }

        return 0.5;
    }

    /// <summary>
    /// Determines whether captcha validation is disabled.
    /// Fully dynamic: Validation is enabled (returns false) if keys are fetched from Kentico Admin,
    /// and disabled (returns true) if keys are not configured.
    /// </summary>
    public bool IsValidationDisabled()
    {
        return !AreKeysConfigured();
    }

    /// <summary>
    /// Indicates whether both Site Key and Secret Key are configured in Kentico Channel Settings.
    /// </summary>
    public bool AreKeysConfigured()
    {
        return !string.IsNullOrWhiteSpace(GetSiteKey()) && !string.IsNullOrWhiteSpace(GetSecretKey());
    }

    public const string HTTP_CLIENT_NAME = "ReCaptchaClient";
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    public string SiteKey => GetSiteKey();
    public string SecretKey => GetSecretKey();
    public double ScoreThreshold => GetScoreThreshold();
    public ReCaptchaVersion Version => GetReCaptchaVersion();

    public async Task<CaptchaValidationResult> ValidateCaptcha(ICaptchaClientResponse clientResponse, CancellationToken cancellationToken = default)
    {
        return await ValidateCaptcha(clientResponse?.CaptchaToken, cancellationToken: cancellationToken);
    }

    public async Task<CaptchaValidationResult> ValidateCaptcha(
        string? token,
        string? expectedAction = null,
        CancellationToken cancellationToken = default)
    {
        if (IsValidationDisabled())
        {
            return new() { IsSuccess = true };
        }

        var secret = GetSecretKey();
        if (string.IsNullOrWhiteSpace(secret))
        {
            _logger?.LogError("reCAPTCHA validation attempted but Secret Key is missing or empty in Kentico Channel settings. WebsiteChannelID: {ChannelID}", _websiteChannelContext?.WebsiteChannelID);
            return new()
            {
                IsSuccess = false,
                ErrorCode = "missing_secret_key",
                ErrorMessage = "reCAPTCHA is not configured."
            };
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            _logger?.LogWarning("reCAPTCHA validation received an empty token for action '{Action}'.", expectedAction);
            return new()
            {
                IsSuccess = false,
                ErrorCode = "empty_token",
                ErrorMessage = "Please complete the reCAPTCHA verification."
            };
        }

        var version = GetReCaptchaVersion();
        bool isV2 = version == ReCaptchaVersion.ReCaptchaV2;

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(DefaultTimeout);

            var client = _httpClientFactory.CreateClient(HTTP_CLIENT_NAME);
            var postData = new Dictionary<string, string>
            {
                ["secret"] = secret,
                ["response"] = token
            };

            var responseMessage = await client.PostAsync(
                "https://www.google.com/recaptcha/api/siteverify",
                new FormUrlEncodedContent(postData),
                cts.Token);

            _ = responseMessage.EnsureSuccessStatusCode();

            string data = await responseMessage.Content.ReadAsStringAsync(cts.Token);
            var response = JsonConvert.DeserializeObject<CaptchaResponse>(data);

            if (response is null)
            {
                _logger?.LogError("reCAPTCHA response from Google was null or could not be deserialized. Raw data: {RawData}", data);
                return new()
                {
                    IsSuccess = false,
                    ErrorCode = "null_response",
                    ErrorMessage = "Could not validate captcha."
                };
            }

            if (!response.IsSuccess)
            {
                var rawErrorCode = response.ErrorMessages.FirstOrDefault() ?? "verification_failed";
                var friendlyMessage = MapGoogleErrorMessage(rawErrorCode);

                _logger?.LogWarning(
                    "Google reCAPTCHA siteverify rejected token. ErrorCode: '{ErrorCode}', AllErrorCodes: [{ErrorCodes}], Hostname: '{Hostname}', ChannelId: {ChannelId}, SiteKeyPrefix: '{SiteKeyPrefix}...', Action: '{Action}', RawResponse: {RawResponse}",
                    rawErrorCode,
                    string.Join(", ", response.ErrorMessages),
                    response.Hostname,
                    _websiteChannelContext?.WebsiteChannelID,
                    SiteKey.Length > 8 ? SiteKey[..8] : SiteKey,
                    expectedAction,
                    data);

                return new()
                {
                    IsSuccess = false,
                    ErrorCode = rawErrorCode,
                    ErrorMessage = friendlyMessage,
                    Hostname = response.Hostname,
                    Score = response.Score,
                    Action = response.Action
                };
            }

            // For reCAPTCHA v2 (Checkbox / Invisible v2):
            // Google does not return a score or action. Once isSuccess is true, verification is complete.
            if (isV2)
            {
                _logger?.LogInformation(
                    "reCAPTCHA v2 verified successfully. Hostname: '{Hostname}'",
                    response.Hostname);

                return new()
                {
                    IsSuccess = true,
                    Score = 1.0,
                    Action = expectedAction,
                    Hostname = response.Hostname
                };
            }

            // For reCAPTCHA v3:
            // Verify action name if provided
            if (!string.IsNullOrWhiteSpace(expectedAction) &&
                !string.Equals(response.Action, expectedAction, StringComparison.OrdinalIgnoreCase))
            {
                _logger?.LogWarning(
                    "reCAPTCHA action mismatch: expected '{ExpectedAction}', but Google returned '{ActualAction}'. Hostname: '{Hostname}'",
                    expectedAction,
                    response.Action,
                    response.Hostname);

                return new()
                {
                    IsSuccess = false,
                    ErrorCode = "action_mismatch",
                    ErrorMessage = "Invalid reCAPTCHA action.",
                    Hostname = response.Hostname,
                    Score = response.Score,
                    Action = response.Action
                };
            }

            // Verify score against configured threshold
            var threshold = GetScoreThreshold();
            if (response.Score < threshold)
            {
                _logger?.LogWarning(
                    "reCAPTCHA score {Score} is below configured threshold {Threshold} for action '{Action}'. Hostname: '{Hostname}'",
                    response.Score,
                    threshold,
                    expectedAction,
                    response.Hostname);

                return new()
                {
                    IsSuccess = false,
                    ErrorCode = "score_below_threshold",
                    ErrorMessage = "reCAPTCHA score verification failed.",
                    Hostname = response.Hostname,
                    Score = response.Score,
                    Action = response.Action
                };
            }

            _logger?.LogInformation(
                "reCAPTCHA v3 verified successfully for action '{Action}'. Score: {Score}, Hostname: '{Hostname}'",
                expectedAction,
                response.Score,
                response.Hostname);

            return new()
            {
                IsSuccess = true,
                Score = response.Score,
                Action = response.Action,
                Hostname = response.Hostname
            };
        }
        catch (OperationCanceledException oce) when (!cancellationToken.IsCancellationRequested)
        {
            _logger?.LogWarning(oce, "reCAPTCHA verification request to Google timed out after {Timeout}s.", DefaultTimeout.TotalSeconds);
            return new()
            {
                IsSuccess = false,
                ErrorCode = "timeout",
                ErrorMessage = "reCAPTCHA verification timed out. Please try again."
            };
        }
        catch (OperationCanceledException oce)
        {
            _logger?.LogWarning(oce, "reCAPTCHA verification was cancelled by the caller.");
            return new()
            {
                IsSuccess = false,
                ErrorCode = "cancelled",
                ErrorMessage = "reCAPTCHA verification was cancelled."
            };
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Unable to verify reCAPTCHA with Google.");
            return new()
            {
                IsSuccess = false,
                ErrorCode = "server_exception",
                ErrorMessage = "Unable to verify reCAPTCHA with Google."
            };
        }
    }

    /// <summary>
    /// Maps raw Google reCAPTCHA error codes to helpful, user-friendly messages.
    /// </summary>
    public static string MapGoogleErrorMessage(string? errorCode)
    {
        return errorCode switch
        {
            "browser-error" => "Security verification could not be completed by your browser. Please ensure your domain is whitelisted in Google reCAPTCHA, disable any blocking extensions, or refresh and try again.",
            "timeout-or-duplicate" => "Security verification token expired. Please submit the form again.",
            "invalid-input-secret" => "reCAPTCHA Secret Key is invalid. Please verify the credentials in Kentico Channel settings.",
            "missing-input-secret" => "reCAPTCHA Secret Key is missing in Kentico Channel settings.",
            "invalid-input-response" => "Invalid security token. Please refresh the page and try again.",
            "missing-input-response" => "Please complete the security verification.",
            "bad-request" => "Security verification request was invalid. Please try again.",
            _ => "Security verification failed. Please try again."
        };
    }

    /// <summary>
    /// Validates reCAPTCHA token synchronously with a bounded timeout, safely bridging sync-to-async
    /// for components where only synchronous validation is supported by the framework (e.g. FormComponent).
    /// Prevents worker thread deadlocks and enforces fail-closed behavior on timeout or failure.
    /// </summary>
    public CaptchaValidationResult ValidateCaptchaSync(
        string? token,
        string? expectedAction = null,
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        var boundedTimeout = timeout ?? TimeSpan.FromSeconds(5);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(boundedTimeout);

        try
        {
            return Task.Run(() => ValidateCaptcha(token, expectedAction, cts.Token), cts.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException oce)
        {
            _logger?.LogWarning(oce, "Synchronous reCAPTCHA validation timed out or was cancelled.");
            return new() { IsSuccess = false, ErrorCode = "timeout", ErrorMessage = "reCAPTCHA verification timed out. Please try again." };
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Synchronous reCAPTCHA validation failed with unexpected exception.");
            return new() { IsSuccess = false, ErrorCode = "server_exception", ErrorMessage = "Unable to verify reCAPTCHA with Google." };
        }
    }

    public class CaptchaResponse
    {
        [JsonProperty("success")]
        public bool IsSuccess { get; set; }

        [JsonProperty("challenge_ts")]
        public string? ChallengeTs { get; set; }

        [JsonProperty("hostname")]
        public string? Hostname { get; set; }

        [JsonProperty("error-codes")]
        public List<string> ErrorMessages { get; set; } = [];

        [JsonProperty("score")]
        public double Score { get; set; }

        [JsonProperty("action")]
        public string? Action { get; set; }
    }
}

public interface ICaptchaClientResponse
{
    public string CaptchaToken { get; set; }
}

public class CaptchaValidationResult
{
    public bool IsSuccess { get; set; }
    public string? ErrorMessage { get; set; }
    public string? ErrorCode { get; set; }
    public string? Hostname { get; set; }
    public double Score { get; set; }
    public string? Action { get; set; }
}