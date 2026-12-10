using System.Linq;
using Microsoft.AspNetCore.Rewrite;

namespace ETG.Web.Infrastructure;

/// <summary>
/// 301 Permanent Redirect for incoming uppercase/CamelCase URLs to lowercase (also stripping trailing slashes in one hop).
/// Excludes Kentico Admin, Page Builder (/cmsctx), media/asset endpoints, APIs, and static files.
/// </summary>
public sealed class RedirectToLowercaseRule : IRule
{
    public void ApplyRule(RewriteContext context)
    {
        var request = context.HttpContext.Request;
        if (!UrlRewriteRuleHelper.TryGetEligiblePath(request, out var path))
        {
            return;
        }

        // Skip already lowercase paths (zero-overhead fast exit)
        if (!path.Any(char.IsUpper))
        {
            return;
        }

        var targetPath = UrlRewriteRuleHelper.NormalizePathWithoutTrailingSlash(path).ToLowerInvariant();
        UrlRewriteRuleHelper.IssuePermanentRedirect(context, request, targetPath);
    }
}
