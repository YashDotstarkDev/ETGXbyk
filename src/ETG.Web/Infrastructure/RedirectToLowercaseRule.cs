using System;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Rewrite;

namespace ETG.Web.Infrastructure;

/// <summary>
/// 301 Permanent Redirect for incoming uppercase/CamelCase URLs to lowercase.
/// Excludes Kentico Admin, Page Builder (/cmsctx), media/asset endpoints, APIs, and static files.
/// </summary>
public sealed class RedirectToLowercaseRule : IRule
{
    public void ApplyRule(RewriteContext context)
    {
        var request = context.HttpContext.Request;

        // Only redirect GET and HEAD requests
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            return;
        }

        var path = request.Path.Value;

        // Skip empty or already lowercase paths (zero-overhead fast exit)
        if (string.IsNullOrEmpty(path) || !path.Any(char.IsUpper))
        {
            return;
        }

        // Safety exclusions: Kentico Admin, Page Builder (/cmsctx), media/assets, APIs, and static files
        if (path.StartsWith("/admin", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/kentico", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/cmsctx", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/getmedia", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/getcontentasset", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/getattachment", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/getfile", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/pdf", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/.", StringComparison.OrdinalIgnoreCase) ||
            path.Contains('.'))
        {
            return;
        }

        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status301MovedPermanently;
        response.Headers.Location = path.ToLowerInvariant() + request.QueryString;
        context.Result = RuleResult.EndResponse;
    }
}
