using System.Text.RegularExpressions;

namespace ETG.Web.Services.Tour;

public class LegacyTourRedirectMiddleware
{
    private static readonly Regex Legacy =
        new(@"^/(?<prefix>[^/]+)/(?<slug>[^/]+)/?$", RegexOptions.Compiled);

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "packages", "admin", "getmedia", "getcontentasset", "kentico.pagebuilder",
        "api", "kentico", "_content", "assets", "css", "js", "images"
    };

    private readonly RequestDelegate next;
    private readonly ILogger<LegacyTourRedirectMiddleware> logger;

    public LegacyTourRedirectMiddleware(RequestDelegate next, ILogger<LegacyTourRedirectMiddleware> logger)
    {
        this.next = next;
        this.logger = logger;
    }

    public async Task InvokeAsync(HttpContext ctx, ITourSlugLookup lookup)
    {
        if (HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method))
        {
            var m = Legacy.Match(ctx.Request.Path.Value ?? "");
            if (m.Success && !Reserved.Contains(m.Groups["prefix"].Value)
                && !m.Groups["slug"].Value.Contains('.')) // skip files like app.js
            {
                var slug = m.Groups["slug"].Value;
                var found = await lookup.ExistsAsync(slug);
                logger.LogInformation("Legacy tour check: {Path} slug={Slug} found={Found}",
                    ctx.Request.Path, slug, found);

                if (found)
                {
                    ctx.Response.StatusCode = StatusCodes.Status301MovedPermanently;
                    ctx.Response.Headers.Location =
                        $"/packages/{slug.ToLowerInvariant()}{ctx.Request.QueryString}";
                    return;
                }
            }
        }

        await next(ctx);
    }
}