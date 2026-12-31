using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CMS.Websites;
using CMS.Websites.Routing;
using Kentico.Content.Web.Mvc.Routing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using XperienceCommunity.Redirects.Services;

namespace ETG.Web.Infrastructure;

public readonly record struct QueryRedirectRule(string? SourceUrl, Guid TargetWebPageItemGuid);

/// <summary>
/// Evaluates XperienceCommunity.Redirects entries whose Source URL includes a query string,
/// since the built-in RedirectMiddleware only matches Request.Path.
/// </summary>
public sealed class QueryStringRedirectMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(
        HttpContext context,
        IRedirectService redirectService,
        IWebPageUrlRetriever urlRetriever,
        IPreferredLanguageRetriever preferredLanguageRetriever,
        IWebsiteChannelContext websiteChannelContext,
        ILogger<QueryStringRedirectMiddleware> logger) =>
        ProcessRequestAsync(
            context,
            async () =>
            {
                var redirects = await redirectService.GetRedirects();
                return redirects
                    .Select(r => new QueryRedirectRule(r.RedirectSourceUrl, r.RedirectTargetWebPageItemGUID))
                    .ToList();
            },
            urlRetriever,
            preferredLanguageRetriever,
            websiteChannelContext,
            logger);

    public async Task ProcessRequestAsync(
        HttpContext context,
        Func<Task<IReadOnlyList<QueryRedirectRule>>> getRulesAsync,
        IWebPageUrlRetriever urlRetriever,
        IPreferredLanguageRetriever preferredLanguageRetriever,
        IWebsiteChannelContext websiteChannelContext,
        ILogger logger)
    {
        var request = context.Request;
        if (!request.QueryString.HasValue ||
            websiteChannelContext.IsPreview ||
            !UrlRewriteRuleHelper.TryGetEligiblePath(request, out var rawPath))
        {
            await next(context);
            return;
        }

        var rules = await getRulesAsync();
        var match = FindMatchingRule(rules, rawPath, request.QueryString.Value ?? string.Empty);
        if (match is null)
        {
            await next(context);
            return;
        }

        var targetPath = await ResolveTargetPathAsync(
            match.Value.TargetWebPageItemGuid,
            urlRetriever,
            preferredLanguageRetriever,
            logger,
            context.RequestAborted);

        if (string.IsNullOrWhiteSpace(targetPath))
        {
            await next(context);
            return;
        }

        var location = request.PathBase + targetPath;
        var currentRelativeUrl = request.PathBase + NormalizeIncomingPath(rawPath) + request.QueryString.Value;
        if (string.Equals(currentRelativeUrl, location, StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
        context.Response.Headers.Location = location;
    }

    internal static QueryRedirectRule? FindMatchingRule(
        IEnumerable<QueryRedirectRule>? rules,
        string rawPath,
        string rawQueryString)
    {
        if (rules is null || string.IsNullOrWhiteSpace(rawQueryString))
        {
            return null;
        }

        var normalizedRequestPath = NormalizeIncomingPath(rawPath);
        var normalizedRequestQuery = NormalizeQuery(rawQueryString);

        foreach (var rule in rules)
        {
            var sourceUrl = rule.SourceUrl?.Trim();
            if (string.IsNullOrWhiteSpace(sourceUrl))
            {
                continue;
            }

            var queryIndex = sourceUrl.IndexOf('?');
            if (queryIndex < 0)
            {
                continue;
            }

            var sourcePathPart = sourceUrl[..queryIndex];
            var sourceQueryPart = sourceUrl[queryIndex..];

            var normalizedSourcePath = NormalizeSourcePath(sourcePathPart);
            if (!string.Equals(normalizedRequestPath, normalizedSourcePath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var normalizedSourceQuery = NormalizeQuery(sourceQueryPart);
            if (string.Equals(normalizedRequestQuery, normalizedSourceQuery, StringComparison.OrdinalIgnoreCase))
            {
                return rule;
            }
        }

        return null;
    }

    private static string NormalizeIncomingPath(string rawPath) =>
        // Collapse multiple leading slashes (e.g. "//" -> "/") while preserving any trailing slash on non-root paths.
        "/" + rawPath.TrimStart('/');

    private static string NormalizeSourcePath(string sourcePath) =>
        string.IsNullOrWhiteSpace(sourcePath)
            ? "/"
            : "/" + sourcePath.TrimStart('~', '/');

    private static string NormalizeQuery(string query) =>
        query.Replace("%20", "+", StringComparison.OrdinalIgnoreCase);

    internal static async Task<string?> ResolveTargetPathAsync(
        Guid targetWebPageItemGuid,
        IWebPageUrlRetriever urlRetriever,
        IPreferredLanguageRetriever preferredLanguageRetriever,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        if (targetWebPageItemGuid == Guid.Empty)
        {
            return null;
        }

        try
        {
            var language = preferredLanguageRetriever.Get();
            if (string.IsNullOrWhiteSpace(language))
            {
                language = "en";
            }

            var webPageUrl = await urlRetriever.Retrieve(
                targetWebPageItemGuid,
                language,
                forPreview: false,
                cancellationToken);

            var relativePath = webPageUrl?.RelativePath;
            if (string.IsNullOrWhiteSpace(relativePath))
            {
                return null;
            }

            var trimmed = "/" + relativePath.TrimStart('~', '/');
            return UrlRewriteRuleHelper.NormalizePathWithoutTrailingSlash(trimmed);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to resolve redirect target URL for WebPageItemGUID {WebPageItemGUID}",
                targetWebPageItemGuid);
            return null;
        }
    }
}
