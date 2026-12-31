using System;
using System.Threading.Tasks;
using CMS.Websites.Routing;
using ETG.Core.Operations.UrlRedirects;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ETG.Web.Infrastructure;

public sealed class CustomUrlRedirectMiddleware(
    RequestDelegate next,
    ILogger<CustomUrlRedirectMiddleware> logger)
{
    private static readonly string[] ExcludedPrefixes =
    [
        "/admin",
        "/kentico",
        "/cmsctx",
        "/getcontentasset",
        "/api",
        "/_content",
        "/_framework"
    ];

    public async Task InvokeAsync(
        HttpContext context,
        IMediator mediator,
        IWebsiteChannelContext websiteChannelContext)
    {
        if (!HttpMethods.IsGet(context.Request.Method) &&
            !HttpMethods.IsHead(context.Request.Method))
        {
            await next(context);
            return;
        }

        if (TryIsPreview(websiteChannelContext))
        {
            await next(context);
            return;
        }

        var rawPath = context.Request.Path.Value;
        if (string.IsNullOrEmpty(rawPath) || IsExcludedPrefix(rawPath))
        {
            await next(context);
            return;
        }

        var normalizedPath = UrlRedirectNormalizer.NormalizeSystemPath(rawPath);
        var rules = await mediator.Send(new GetActiveUrlRedirectsQuery(), context.RequestAborted);

        if (rules.TryGetValue(normalizedPath, out var rule))
        {
            var destination = BuildDestinationUrl(context.Request, rule.NewUrl);

            logger.LogInformation(
                "Custom URL redirect matched: {SystemUrl} -> {Destination} (301)",
                normalizedPath,
                destination);

            context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
            context.Response.Headers.Location = destination;
            return;
        }

        await next(context);
    }

    private static bool TryIsPreview(IWebsiteChannelContext websiteChannelContext)
    {
        try
        {
            return websiteChannelContext.IsPreview;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsExcludedPrefix(string path)
    {
        foreach (var prefix in ExcludedPrefixes)
        {
            if (path.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string BuildDestinationUrl(HttpRequest request, string targetUrl)
    {
        if (UrlRedirectNormalizer.IsExternalHttpUrl(targetUrl))
        {
            return targetUrl;
        }

        var destination = request.PathBase + targetUrl;

        if (request.QueryString.HasValue && !targetUrl.Contains('?', StringComparison.Ordinal))
        {
            destination += request.QueryString.Value;
        }

        return destination;
    }
}

public sealed class CustomUrlRedirectStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            app.UseMiddleware<CustomUrlRedirectMiddleware>();
            next(app);
        };
}
