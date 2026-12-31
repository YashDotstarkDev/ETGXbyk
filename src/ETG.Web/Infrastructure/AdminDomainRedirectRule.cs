using System;
using ETG.Web.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Rewrite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ETG.Web.Infrastructure;

/// <summary>
/// Enforces dedicated administration domain access:
/// - Rewrites /admin GET/HEAD requests on public domains to a non-existent route so the website's 404 page renders.
/// - Redirects root "/" requests on the dedicated admin domain to "/admin".
/// </summary>
public sealed class AdminDomainRedirectRule : IRule
{
    private const string AdminSegment = "/admin";
    private const string BlockedAdminPath = "/__admin-not-found";

    public void ApplyRule(RewriteContext context)
    {
        var httpContext = context.HttpContext;
        var request = httpContext.Request;

        var adminDomain = httpContext.RequestServices
            .GetService<IOptions<AdminRedirectOptions>>()?.Value.RedirectDomain?.Trim();

        if (string.IsNullOrWhiteSpace(adminDomain))
        {
            return;
        }

        var isAdminHost = string.Equals(request.Host.Value, adminDomain, StringComparison.OrdinalIgnoreCase);

        if (isAdminHost)
        {
            if (string.IsNullOrEmpty(request.Path.Value) || request.Path.Value == "/")
            {
                httpContext.Response.Redirect($"{request.PathBase}{AdminSegment}{request.QueryString}", permanent: false);
                context.Result = RuleResult.EndResponse;
            }

            return;
        }

        if (request.Path.StartsWithSegments(AdminSegment, StringComparison.OrdinalIgnoreCase))
        {
            if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            {
                request.Path = BlockedAdminPath;
                request.QueryString = QueryString.Empty;
                context.Result = RuleResult.SkipRemainingRules;
                return;
            }

            httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Result = RuleResult.EndResponse;
        }
    }
}
