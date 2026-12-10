using System;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Rewrite;

namespace ETG.Web.Infrastructure;

/// <summary>
/// Shared eligibility, path exclusion, and redirect helpers for URL normalization rewrite rules.
/// </summary>
internal static class UrlRewriteRuleHelper
{
    private static readonly string[] ExcludedPrefixes =
    [
        "/admin",
        "/kentico",
        "/cmsctx",
        "/getmedia",
        "/getcontentasset",
        "/getattachment",
        "/getfile",
        "/api",
        "/pdf",
        "/."
    ];

    /// <summary>
    /// Validates whether the request should be evaluated by URL normalization rules and outputs the request path.
    /// </summary>
    public static bool TryGetEligiblePath(HttpRequest request, out string path)
    {
        path = string.Empty;

        // Only redirect GET and HEAD requests
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            return false;
        }

        var rawPath = request.Path.Value;
        if (string.IsNullOrEmpty(rawPath) || IsExcludedPath(rawPath))
        {
            return false;
        }

        path = rawPath;
        return true;
    }

    /// <summary>
    /// Strips trailing slashes (while preserving "/") and collapses leading multiple slashes
    /// so browsers never interpret the redirect Location as a protocol-relative external URL.
    /// </summary>
    public static string NormalizePathWithoutTrailingSlash(string path)
    {
        var normalized = "/" + path.Trim('/');
        return normalized;
    }

    /// <summary>
    /// Writes a 301 Permanent Redirect preserving PathBase and QueryString, and terminates rewrite processing.
    /// </summary>
    public static void IssuePermanentRedirect(RewriteContext context, HttpRequest request, string targetPath)
    {
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status301MovedPermanently;
        response.Headers.Location = request.PathBase + targetPath + request.QueryString;
        context.Result = RuleResult.EndResponse;
    }

    private static bool IsExcludedPath(string path)
    {
        if (path.Contains('.'))
        {
            return true;
        }

        foreach (var prefix in ExcludedPrefixes)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
