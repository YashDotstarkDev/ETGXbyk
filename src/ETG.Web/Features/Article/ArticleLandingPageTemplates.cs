using CMS.ContentEngine;
using CMS.Websites;
using CMS.Websites.Routing;
using ETG.Core.Content;
using ETG.Core.Models; 
using ETG.Web.Features;
using ETG.Web.Features.Article;
using ETG.Web.Infrastructure;
using Kentico.Content.Web.Mvc;
using Kentico.Content.Web.Mvc.Routing;
using Kentico.PageBuilder.Web.Mvc.PageTemplates;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;


[assembly: RegisterWebPageRoute(
    contentTypeName: ETG.Core.Content.Page.CONTENT_TYPE_NAME,
    controllerType: typeof(ArticleLandingPageTemplateController),
     Path = "/blog",
    WebsiteChannelNames = new[] { "ETG" }
)]

namespace ETG.Web.Features.Article;

public class ArticleLandingPageTemplateProperties : IPageTemplateProperties { }

public class ArticleLandingPageTemplateController(
    IMediator mediator,
    IWebPageDataContextRetriever contextRetriever,
    IWebPageUrlRetriever urlRetriever,
    IWebsiteChannelContext channelContext,
    ITaxonomyRetriever taxonomyRetriever,
    IContentQueryExecutor queryExecutor,
    IConfiguration configuration,
    WebPageMetaService metaService) : Controller
{
    public async Task<IActionResult> Index()
    {
        if (!contextRetriever.TryRetrieve(out var data))
            return NotFound();

        // 1. Prepare Hero Query Task
        var heroBuilder = new ContentItemQueryBuilder()
            .ForContentType(ETG.Core.Content.Page.CONTENT_TYPE_NAME, config => config
                .ForWebsite(channelContext.WebsiteChannelName)
                .WithLinkedItems(1)
                .Where(w => w.WhereEquals("WebPageItemID", data.WebPage.WebPageItemID)));
        var heroTask = queryExecutor.GetMappedWebPageResult<ETG.Core.Content.Page>(heroBuilder);

        // 2. Prepare Articles Task (Top 3 only - pushed to SQL)
        var articlesTask = mediator.Send(new ArticleLandingPageQuery(channelContext.WebsiteChannelName, TopN: 3));

        // 3. Prepare Popular Destinations Task
        var destinationsTask = mediator.Send(new PopularDestinationsQuery(channelContext.WebsiteChannelName, 7));

        // 4. Execute all 3 database queries in parallel!
        await Task.WhenAll(heroTask, articlesTask, destinationsTask);

        ETG.Core.Content.Page? currentPage = null;
        try
        {
            currentPage = (await heroTask).FirstOrDefault();
        }
        catch
        {
            // Fallback gracefully
        }

        // Extract dynamic hero fields
        var pageTitle = currentPage?.PageHeading ?? "The Explorer's Log";
        var pageHeroCaption = currentPage?.PageHeroCaption ?? string.Empty;
        var heroAlt = currentPage?.PageHeroImageAltTag ?? string.Empty;
        var heroImageUrl = string.Empty;

        if (currentPage != null && currentPage.PageHeroImage != null)
        {
            var heroImage = currentPage.PageHeroImage.FirstOrDefault();
            if (heroImage is ETG.Core.Content.MediaFile mediaFile)
            {
                heroImageUrl = mediaFile.LegacyMediaFileAsset?.Url ?? string.Empty;
            }
        }

        // Only fetch top 3 featured articles (grid is fully Algolia-powered)
        var articlesResult = await articlesTask;
        var featuredArticles = articlesResult.Items;
        var excludedObjectIds = featuredArticles
            .Select(a => a.SystemFields?.WebPageItemGUID.ToString() ?? string.Empty)
            .Where(id => !string.IsNullOrEmpty(id))
            .ToList();

        // 5. Parallelize ViewModel mapping
        var articleViewModels = (await Task.WhenAll(
            featuredArticles.Select(article => ArticleViewModel.CreateAsync(article, urlRetriever, taxonomyRetriever))
        )).ToList();

        // 6. Map popular destinations
        var destinationsResult = await destinationsTask;
        var popularDestinations = destinationsResult.Items
            .Select(dest => new NavigationLinkViewModel
            {
                Title = dest.DestinationName ?? "Destination",
                Url = dest.SystemFields?.WebPageUrlPath ?? "#"
            })
            .ToList();

        var vm = new ArticleLandingPageViewModel
        {
            Title = pageTitle,
            HeroImageUrl = heroImageUrl,
            HeroImageAltTag = heroAlt,
            Content = currentPage?.PageContent ?? string.Empty,
            PageHeroCaption = pageHeroCaption,
            JsonSchema = currentPage?.PageJsonSchema ?? string.Empty,

            // --- POPULATE THE NEW HERO MODEL FOR THE PARTIAL ---
            Hero = new HeroViewModel
            {
                Heading = pageTitle,
                HeadingText = pageHeroCaption,
                HeroImageUrl = heroImageUrl,
                HeroImageAltText = heroAlt,
                DisableOverlay = false,
                HeroOverlayBrightness = string.IsNullOrWhiteSpace(currentPage?.HeroOverlayBrightness) ? "50" : currentPage.HeroOverlayBrightness
            },

            Articles = articleViewModels,
            PopularDestinations = popularDestinations,
            ExcludedObjectIds = excludedObjectIds,

            // --- Algolia config (read from appsettings, passed safely to view) ---
            AlgoliaAppId = configuration["CMSAlgoliaSearch:ApplicationId"] ?? string.Empty,
            AlgoliaSearchKey = configuration["CMSAlgoliaSearch:SearchKey"] ?? string.Empty,
            AlgoliaIndexName = configuration["CMSAlgoliaSearch:IndexArticle"] ?? "Article"
        };


        if (currentPage is IMetaDataSchema metaFields)
        {
            metaService.SetMeta(
                metaFields,
                heroImageUrl);
        }

        return View(
            "~/Features/Article/ArticleLandingPage_Default.cshtml",
            vm);
    }
}

// ─── ViewModels ────────────────────────────────────────────────────────────────

public class NavigationLinkViewModel
{
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
}

public class ArticleLandingPageViewModel
{
    public string Title { get; set; } = string.Empty;
    public string HeroImageUrl { get; set; } = string.Empty;
    public string HeroImageAltTag { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string PageHeroCaption { get; set; } = string.Empty;
    public string JsonSchema { get; set; } = string.Empty;

    // ADDED: Model specifically for the Hero partial!
    public HeroViewModel? Hero { get; set; }

    public List<ArticleViewModel> Articles { get; set; } = new();
    public List<NavigationLinkViewModel> PopularDestinations { get; set; } = new();
    public List<string> ExcludedObjectIds { get; set; } = new();

    public string AlgoliaAppId { get; set; } = string.Empty;
    public string AlgoliaSearchKey { get; set; } = string.Empty;
    public string AlgoliaIndexName { get; set; } = string.Empty;
}
