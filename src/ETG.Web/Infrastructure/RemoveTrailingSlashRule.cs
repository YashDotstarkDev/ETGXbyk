using Microsoft.AspNetCore.Rewrite;

namespace ETG.Web.Infrastructure;

/// <summary>
/// 301 Permanent Redirect removing trailing slashes from non-root GET/HEAD URLs, preserving query strings.
/// Excludes Kentico Admin, Page Builder (/cmsctx), media/asset endpoints, APIs, and static files.
/// </summary>
public sealed class RemoveTrailingSlashRule : IRule
{
    public void ApplyRule(RewriteContext context)
    {
        var request = context.HttpContext.Request;
        if (!UrlRewriteRuleHelper.TryGetEligiblePath(request, out var path))
        {
            return;
        }

        // Preserve root "/" and skip paths that do not end with '/'
        if (path.Length <= 1 || !path.EndsWith('/'))
        {
            return;
        }

        var targetPath = UrlRewriteRuleHelper.NormalizePathWithoutTrailingSlash(path);
        UrlRewriteRuleHelper.IssuePermanentRedirect(context, request, targetPath);
    }
}
