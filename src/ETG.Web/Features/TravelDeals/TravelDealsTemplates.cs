using CMS.ContentEngine;
using CMS.Websites;
using CMS.Websites.Routing;
using ETG.Core.Content;
using ETG.Core.Models;
using ETG.Web.Features.TravelDeals.Operations;
using ETG.Web.Infrastructure;
using Kentico.Content.Web.Mvc;
using Kentico.Content.Web.Mvc.Routing;
using Kentico.PageBuilder.Web.Mvc.PageTemplates;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using System.Linq;
using System.Threading.Tasks;

[assembly: RegisterPageTemplate(
    identifier: "ETG.TravelDealsPage_Default",
    name: "Travel Deals Page",
    propertiesType: typeof(ETG.Web.Features.TravelDeals.TravelDealsPageTemplateProperties),
    customViewName: "~/Features/TravelDeals/TravelDeals_Default.cshtml",
    ContentTypeNames = new[] { ETG.Core.Content.Page.CONTENT_TYPE_NAME },
    Description = "Travel Deals Page with Algolia Filters"
)]

[assembly: RegisterWebPageRoute(
    contentTypeName: ETG.Core.Content.Page.CONTENT_TYPE_NAME,
    controllerType: typeof(ETG.Web.Features.TravelDeals.TravelDealsPageTemplateController),
    Path = "/travel-deals",
    WebsiteChannelNames = new[] { "ETG" }
)]

namespace ETG.Web.Features.TravelDeals;

public class TravelDealsPageTemplateProperties : IPageTemplateProperties { }

public class TravelDealsPageTemplateController(
    IMediator mediator,
    IWebPageDataContextRetriever contextRetriever,
    IConfiguration config,
    WebPageMetaService metaService
) : Controller
{
    public async Task<ActionResult> Index()
    {
        if (!contextRetriever.TryRetrieve(out var data))
        {
            return NotFound();
        }

        var pageItem = await mediator.Send(new TravelDealsQuery(data.WebPage));
        if (pageItem is null)
        {
            return NotFound();
        }

        var heroImage = pageItem.PageHeroImage?
            .OfType<ETG.Core.Content.MediaFile>()
            .FirstOrDefault();

        var heroImageUrl = heroImage?.LegacyMediaFileAsset?.Url ?? "";

        if (pageItem is IMetaDataSchema metaFields)
        {
            metaService.SetMeta(
                metaFields,
                heroImageUrl);
        }

        var viewModel = TravelDealsViewModel.Create(pageItem, config);
        viewModel.Hero = new HeroViewModel
        {
            Heading = string.IsNullOrWhiteSpace(pageItem.PageHeading) ? "Our Best Holiday & Travel Deals" : pageItem.PageHeading,
            HeadingText = pageItem.PageHeroCaption,
            HeroImageUrl = heroImageUrl,
            HeroImageAltText = pageItem.PageHeroImageAltTag ?? string.Empty,
            HeroCaption = pageItem.PageHeroCaption,
            HeroOverlayBrightness = string.IsNullOrWhiteSpace(pageItem.HeroOverlayBrightness) ? "50" : pageItem.HeroOverlayBrightness
        };

        return View("~/Features/TravelDeals/TravelDeals_Default.cshtml", viewModel);
    }
}

// ==========================================
// VIEW MODEL
// ==========================================
public class TravelDealsViewModel
{
    public string ApplicationId { get; init; } = "";
    public string SearchKey { get; init; } = "";
    public string TourIndexName { get; init; } = "";
    public string Heading { get; init; } = "";
    public HeroViewModel? Hero { get; set; }

    public static TravelDealsViewModel Create(Page page, IConfiguration config)
    {
        return new TravelDealsViewModel
        {
            ApplicationId = config["CMSAlgoliaSearch:ApplicationId"] ?? "",
            SearchKey = config["CMSAlgoliaSearch:SearchKey"] ?? "",
            TourIndexName = config["CMSAlgoliaSearch:SearchIndexTour"] ?? "TourPricing-Live",
            Heading = string.IsNullOrWhiteSpace(page?.PageHeading) ? "Our Best Holiday & Travel Deals" : page.PageHeading
        };
    }
}
