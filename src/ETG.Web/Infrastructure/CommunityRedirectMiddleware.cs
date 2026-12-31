using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CMS.Websites;
using CMS.Websites.Routing;
using Kentico.Content.Web.Mvc.Routing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using XperienceCommunity.Redirects.Services;

namespace ETG.Web.Infrastructure;

/// <summary>
/// Evaluates XperienceCommunity.Redirects path-based entries before URL normalization
/// so uppercase or trailing-slash variants redirect in a single 301 hop for all GET/HEAD requests
/// (including search engines and non-HTML clients, not just browser page loads).
/// </summary>
public sealed class CommunityRedirectMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(
        HttpContext context,
        IRedirectService redirectService,
        IWebPageUrlRetriever urlRetriever,
        IPreferredLanguageRetriever preferredLanguageRetriever,
        IWebsiteChannelContext websiteChannelContext,
        ILogger<CommunityRedirectMiddleware> logger) =>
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
        if (websiteChannelContext.IsPreview ||
            !UrlRewriteRuleHelper.TryGetEligiblePath(request, out var rawPath))
        {
            await next(context);
            return;
        }

        var rules = await getRulesAsync();
        var match = FindMatchingRule(rules, rawPath);
        if (match is null)
        {
            await next(context);
            return;
        }

        var targetPath = await QueryStringRedirectMiddleware.ResolveTargetPathAsync(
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

        var query = request.QueryString.HasValue && !targetPath.Contains('?', StringComparison.Ordinal)
            ? request.QueryString.Value
            : string.Empty;

        var location = request.PathBase + targetPath + query;
        var currentRelativeUrl = request.PathBase + NormalizePath(rawPath) + request.QueryString.Value;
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
        string rawPath)
    {
        if (rules is null || string.IsNullOrWhiteSpace(rawPath))
        {
            return null;
        }

        var normalizedRequestPath = NormalizePath(rawPath);

        foreach (var rule in rules)
        {
            var sourceUrl = rule.SourceUrl?.Trim();
            if (string.IsNullOrWhiteSpace(sourceUrl) || sourceUrl.Contains('?', StringComparison.Ordinal))
            {
                continue;
            }

            var normalizedSourcePath = NormalizePath(sourceUrl);
            if (string.Equals(normalizedRequestPath, normalizedSourcePath, StringComparison.OrdinalIgnoreCase))
            {
                return rule;
            }
        }

        return null;
    }

    private static string NormalizePath(string path)
    {
        var trimmed = "/" + path.TrimStart('~', '/');
        return UrlRewriteRuleHelper.NormalizePathWithoutTrailingSlash(trimmed);
    }
}
