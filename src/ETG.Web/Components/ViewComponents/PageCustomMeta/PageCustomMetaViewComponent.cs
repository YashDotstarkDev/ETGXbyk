using CMS.Websites.Routing;
using ETG.Core.Content;
using ETG.Web.Infrastructure;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace ETG.Web.Components.ViewComponents.PageCustomMeta;

public class PageCustomMetaViewComponent(
    WebPageMetaService metaService,
    IMediator mediator,
    IWebsiteChannelContext channelContext) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var meta = await metaService.GetMeta();
        var settings = await mediator.Send(new WebsiteSettingsQuery());

        var request = HttpContext.Request;

        var path = request.Path.Value ?? string.Empty;
        var canonicalPath = path.StartsWith("/enquire", StringComparison.OrdinalIgnoreCase)
            ? "/enquire"
            : path;

        var canonicalUrl =
            $"{request.Scheme}://{request.Host}" +
            $"{request.PathBase}{canonicalPath}";

        var vm = new PageCustomMetaViewModel(meta)
        {
            GoogleVerificationCode = settings.GlobalContent.GoogleVerificationCode ?? "",
            site_name = channelContext.WebsiteChannelName ?? "",
            CanonicalUrl = canonicalUrl
        };

        return View(
            "~/Components/ViewComponents/PageCustomMeta/PageCustomMeta.cshtml", vm);
    }
}

public class PageCustomMetaViewModel
{
    public PageCustomMetaViewModel(WebPageMeta meta)
    {
        Title = meta.Title;
        OgTitle = meta.OgTitle ?? "";
        Description = meta.Description;
        Keywords = meta.Keywords;
        ShareImage = meta.ShareImage;
        OgType = string.IsNullOrWhiteSpace(meta.OgType) ? "website" : meta.OgType;
    }

    public string Title { get; init; } = "";
    public string OgTitle { get; init; } = "";
    public string Description { get; init; } = "";
    public string Keywords { get; init; } = "";
    public string ShareImage { get; init; } = "";
    public string OgType { get; init; } = "website";
    public string GoogleVerificationCode { get; init; } = "";
    public string site_name { get; init; } = "";
    public string CanonicalUrl { get; init; } = "";
}