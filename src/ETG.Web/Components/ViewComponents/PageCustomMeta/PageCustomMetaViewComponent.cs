using CMS.ContentEngine;
using CMS.Websites;
using CMS.Websites.Routing;
using ETG.Core.Content;
using ETG.Web.Infrastructure;
using Kentico.Content.Web.Mvc;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using System.Drawing.Imaging;
using System.Text.RegularExpressions;

namespace ETG.Web.Components.ViewComponents.PageCustomMeta;

public class PageCustomMetaViewComponent(
    WebPageMetaService metaService,
    IMediator mediator,
    IWebsiteChannelContext channelContext,
    IWebPageDataContextRetriever webPageDataContextRetriever,
    IContentRetriever contentRetriever,
    IContentQueryExecutor? contentQueryExecutor = null) : ViewComponent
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

        // Apply the linked Tour's metadata only on Tour Enquire pages (/enquire/{tourCode} or /enquire?tour={tourCode}).
        if (path.StartsWith("/enquire", StringComparison.OrdinalIgnoreCase))
        {
            var enquireTour = ViewData["BreadCrumbTour"] as Tour;

            if (enquireTour == null)
            {
                var tourCode = request.Query.TryGetValue("tour", out var tVal) ? tVal.ToString().Trim() :
                               request.Query.TryGetValue("tourCode", out var tcVal) ? tcVal.ToString().Trim() : null;

                var queryExecutor = contentQueryExecutor
                    ?? HttpContext.RequestServices?.GetService(typeof(IContentQueryExecutor)) as IContentQueryExecutor;

                if (!string.IsNullOrWhiteSpace(tourCode) && queryExecutor != null)
                {
                    var tourQuery = new ContentItemQueryBuilder()
                        .ForContentType(
                            Tour.CONTENT_TYPE_NAME,
                            config => config
                                .ForWebsite("ETG")
                                .WithLinkedItems(2)
                                .Where(where => where.WhereEquals(nameof(Tour.TourCode), tourCode)));

                    var tours = await queryExecutor.GetMappedWebPageResult<Tour>(
                        tourQuery,
                        cancellationToken: HttpContext.RequestAborted);
                    enquireTour = tours.FirstOrDefault();
                }
            }

            if (enquireTour != null)
            {
                metaService.SetMeta(enquireTour);
                meta = await metaService.GetMeta();

                var fallbackTitle = !string.IsNullOrWhiteSpace(enquireTour.TourName)
                    ? Regex.Replace(Regex.Replace(enquireTour.TourName, "<.*?>", " "), @"\s+", " ").Trim()
                    : meta.Title;
                var fallbackDesc = !string.IsNullOrWhiteSpace(enquireTour.TourSummary)
                    ? enquireTour.TourSummary
                    : meta.Description;
                var fallbackImage = !string.IsNullOrWhiteSpace(meta.ShareImage)
                    ? meta.ShareImage
                    : enquireTour.TourHeroImage?.OfType<MediaFile>().FirstOrDefault()?.Imgixify(1200, 630);

                meta = meta with
                {
                    Title = !string.IsNullOrWhiteSpace(meta.Title) ? meta.Title : fallbackTitle,
                    Description = !string.IsNullOrWhiteSpace(meta.Description) ? meta.Description : fallbackDesc,
                    ShareImage = fallbackImage ?? string.Empty
                };
            }
        }

        // Check the current page content type
        if (webPageDataContextRetriever.TryRetrieve(out var webPageData) &&

            webPageData.WebPage.ContentTypeName == Tour.CONTENT_TYPE_NAME) { 
            // Default metadata from existing reusable meta fields
            var metaTitle = meta.Title;
            var metaDescription = meta.Description;

            if (string.IsNullOrWhiteSpace(metaTitle) || string.IsNullOrWhiteSpace(metaDescription))
            {
                var tour = await contentRetriever.RetrieveCurrentPage<Tour>();

                if (tour != null)
                {
                    metaTitle = !string.IsNullOrWhiteSpace(tour.TourName)
                        ? tour.TourName
                        : meta.Title;

                    metaDescription = !string.IsNullOrWhiteSpace(tour.TourSummary)
                        ? tour.TourSummary
                        : meta.Description;
                }
            }
        }
        var vm = new PageCustomMetaViewModel(meta)
        {
            GoogleVerificationCode = settings.GlobalContent.GoogleVerificationCode ?? "",
            EnableIndexing = settings.GlobalContent.WebsiteGlobalContentEnableIndexing,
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
    public bool EnableIndexing { get; init; }
    public string site_name { get; init; } = "";
    public string CanonicalUrl { get; init; } = "";
}