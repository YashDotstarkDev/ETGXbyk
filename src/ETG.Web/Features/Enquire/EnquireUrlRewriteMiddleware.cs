using CMS.ContentEngine;
using CMS.Websites;
using CMS.Websites.Routing;
using ETG.Core.Content;
using Kentico.Content.Web.Mvc;
using Microsoft.AspNetCore.Http;

namespace ETG.Web.Features.Enquire;

public class EnquireUrlRewriteMiddleware
{
    private readonly RequestDelegate next;

    public EnquireUrlRewriteMiddleware(RequestDelegate next)
    {
        this.next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        IContentQueryExecutor contentQueryExecutor)
    {
        var path = context.Request.Path.Value;

        if (string.IsNullOrWhiteSpace(path))
        {
            await next(context);
            return;
        }

        // 1. Destinations 301 Redirect: /destinations/enquire/{alias} -> /enquire?destination={alias}
        if (path.StartsWith("/destinations/enquire/", StringComparison.OrdinalIgnoreCase))
        {
            var alias = path["/destinations/enquire/".Length..].Trim('/');
            var targetUrl = string.IsNullOrWhiteSpace(alias)
                ? $"{context.Request.PathBase}/enquire"
                : $"{context.Request.PathBase}/enquire?destination={Uri.EscapeDataString(alias)}";

            context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
            context.Response.Headers.Location = targetUrl;
            return;
        }

        if (string.Equals(path, "/destinations/enquire", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
            context.Response.Headers.Location = $"{context.Request.PathBase}/enquire";
            return;
        }

        // 2. Experiences 301 Redirect: /experiences/enquire/{alias} -> /enquire?experience={alias}
        if (path.StartsWith("/experiences/enquire/", StringComparison.OrdinalIgnoreCase))
        {
            var alias = path["/experiences/enquire/".Length..].Trim('/');
            var targetUrl = string.IsNullOrWhiteSpace(alias)
                ? $"{context.Request.PathBase}/enquire"
                : $"{context.Request.PathBase}/enquire?experience={Uri.EscapeDataString(alias)}";

            context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
            context.Response.Headers.Location = targetUrl;
            return;
        }

        if (string.Equals(path, "/experiences/enquire", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
            context.Response.Headers.Location = $"{context.Request.PathBase}/enquire";
            return;
        }

        // 3. Tour Types 301 Redirect: /tour-types/enquire/{alias} -> /enquire?tourType={alias}
        if (path.StartsWith("/tour-types/enquire/", StringComparison.OrdinalIgnoreCase))
        {
            var alias = path["/tour-types/enquire/".Length..].Trim('/');
            var targetUrl = string.IsNullOrWhiteSpace(alias)
                ? $"{context.Request.PathBase}/enquire"
                : $"{context.Request.PathBase}/enquire?tourType={Uri.EscapeDataString(alias)}";

            context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
            context.Response.Headers.Location = targetUrl;
            return;
        }

        if (string.Equals(path, "/tour-types/enquire", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
            context.Response.Headers.Location = $"{context.Request.PathBase}/enquire";
            return;
        }

        // 4. Legacy Tour 301 Redirect: /enquire/{tourCode} -> /enquire?tour={tourCode}
        if (path.StartsWith("/enquire/", StringComparison.OrdinalIgnoreCase))
        {
            var segment = path["/enquire/".Length..].Trim('/');

            if (string.IsNullOrWhiteSpace(segment))
            {
                context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
                context.Response.Headers.Location = $"{context.Request.PathBase}/enquire";
                return;
            }

            // Exclude non-tour subroutes like /enquire/submit and /enquire/thank-you
            if (!string.Equals(segment, "submit", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(segment, "thank-you", StringComparison.OrdinalIgnoreCase))
            {
                var qs = context.Request.QueryString.HasValue ? context.Request.QueryString.Value : string.Empty;
                var targetUrl = $"{context.Request.PathBase}/enquire?tour={Uri.EscapeDataString(segment)}" +
                    (string.IsNullOrEmpty(qs) ? "" : $"&{qs.TrimStart('?')}");

                context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
                context.Response.Headers.Location = targetUrl;
                return;
            }
        }

        // 5. Internal route mapping: /enquire?tour={tourCode} -> /enquire/{tourCode}
        // This ensures TourPostPageTemplatesController.Enquire renders TourEnquire.cshtml with hero banner
        // while the browser address bar keeps the parameter URL /enquire?tour={tourCode}
        if (string.Equals(path, "/enquire", StringComparison.OrdinalIgnoreCase))
        {
            var tourCode = context.Request.Query.TryGetValue("tour", out var tVal) ? tVal.ToString().Trim() :
                           context.Request.Query.TryGetValue("tourCode", out var tcVal) ? tcVal.ToString().Trim() : null;

            if (!string.IsNullOrWhiteSpace(tourCode))
            {
                context.Request.Path = $"/enquire/{tourCode}";
            }
        }

        await next(context);
    }
}
