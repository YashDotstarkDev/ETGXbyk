using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Websites;
using CMS.Websites.Routing;
using ETG.Core;
using ETG.Core.Content;
using ContentPage = ETG.Core.Content.Page;
using ETG.Core.Models;
using ETG.Core.Models.Tour;
using ETG.Web.Features.Article;
using ETG.Web.Features.Shared;
using ETG.Web.Infrastructure;
using ETG.Web.Rendering;
using ETG.Web.Services.Tour;
using Kentico.Content.Web.Mvc;
using Kentico.Content.Web.Mvc.Routing;
using Kentico.PageBuilder.Web.Mvc.PageTemplates;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using MediaFile = ETG.Core.Content.MediaFile;

[assembly: RegisterPageTemplate(
    identifier: "ETG.ArticlePostPage_Default",
    name: "Article Page - Default",
    propertiesType: typeof(ArticlePostPageTemplateProperties),
    customViewName: "~/Features/Article/ArticlePostPage_Default.cshtml",
    ContentTypeNames = [Article.CONTENT_TYPE_NAME],
    Description = "",
    IconClass = ""
)]

[assembly: RegisterWebPageRoute(
    contentTypeName: Article.CONTENT_TYPE_NAME,
    controllerType: typeof(ArticlePostPageTemplateController)
)]

namespace ETG.Web.Features.Article;

public class ArticlePostPageTemplateProperties : IPageTemplateProperties { }

public class ArticlePostPageTemplateController(
    IMediator mediator,
    IWebPageDataContextRetriever contextRetriever,
    IWebPageUrlRetriever urlRetriever,
    ITaxonomyRetriever taxonomyRetriever,
    IContentQueryExecutor queryExecutor,
    IContentQueryExecutionOptionsCreator queryOptionsCreator,
    IContentRetriever contentRetriever,
    IWebsiteChannelContext channelContext,
    ITourPricingService pricingService,
    WebPageMetaService metaService) : Controller
{
    public async Task<ActionResult> Index()
    {
        if (!contextRetriever.TryRetrieve(out var data))
            return NotFound();

        var articlePage = await mediator.Send(
            new ArticlePostPageQuery((RoutedWebPage)data.WebPage));

        if (articlePage == null)
            return NotFound();

        
        // OPTIMIZATION 1: Read Author directly from typed articlePage (No redundant DB query!)
        var rawAuthorGuids = articlePage.ArticleAuthor?.ToList() ?? new List<Guid>();
        string resolvedAuthorName = ResolveAuthorNames(rawAuthorGuids);

     
        DateTime modifiedDate = await GetLastModifiedDateAsync(articlePage);
        string finalModifiedDateIso = modifiedDate != DateTime.MinValue
            ? modifiedDate.ToString("yyyy-MM-dd")
            : (articlePage.ArticleDate != default ? articlePage.ArticleDate.ToString("yyyy-MM-dd") : string.Empty);

        string displayModifiedDate = modifiedDate != DateTime.MinValue
            ? modifiedDate.ToString("dd MMM yyyy")
            : string.Empty;

        var heroImage = articlePage.ArticleHeroImage?.OfType<MediaFile>().FirstOrDefault()
            ?? articlePage.ArticleHeroImage?.FirstOrDefault() as MediaFile;
        string finalHeroImageUrl = heroImage?.LegacyMediaFileAsset?.Url ?? string.Empty;

        
        var articleDestinations = articlePage.ArticleDestinations?
            .Select(d => d.WebPageGuid.ToString())
            .ToList() ?? new List<string>();

        // OPTIMIZATION 2: Parallelize independent downstream queries
        // Launch Related Articles Query
        var relatedTask = mediator.Send(
            new ArticlePostPagesLatestQuery(articlePage, channelContext.WebsiteChannelName));

        // Launch Related Tours Query (if destinations exist)
        var toursTask = articleDestinations.Any()
            ? mediator.Send(new ArticlePostPageToursQuery(articleDestinations, channelContext.WebsiteChannelName))
            : Task.FromResult(new ArticlePostPageToursResult([]));

        // Launch Breadcrumb Landing Page Query
        var breadcrumbBuilder = new ContentItemQueryBuilder()
            .ForContentType(ContentPage.CONTENT_TYPE_NAME, config => config
                .ForWebsite(channelContext.WebsiteChannelName)
                .Where(w => w.WhereEquals("WebPageUrlPath", "blog"))
                .TopN(1));
        var breadcrumbTask = queryExecutor.GetMappedWebPageResult<ContentPage>(breadcrumbBuilder);

        // Execute all 3 in parallel!
        await Task.WhenAll(relatedTask, toursTask, breadcrumbTask);

        // Process Related Articles concurrently
        var relatedResult = await relatedTask;
        var relatedArticles = (await Task.WhenAll(
            relatedResult.Items.Select(related => ArticleViewModel.CreateAsync(related, urlRetriever, taxonomyRetriever))
        )).ToList();

        TourListingViewModel? tourListing = null;

        if (articleDestinations.Any())
        {
            var toursResult = await toursTask;
            var toursList = toursResult.Items.ToList();

            if (toursList.Any())
            {
                var countryGuids = toursList
                    .SelectMany(t =>
                        (t.TourPrimaryCountry ?? Enumerable.Empty<WebPageRelatedItem>())
                        .Concat(t.TourSubCountries ?? Enumerable.Empty<WebPageRelatedItem>()))
                    .Where(c => c != null && c.WebPageGuid != Guid.Empty)
                    .Select(c => c.WebPageGuid)
                    .Distinct()
                    .ToArray();

                var bulkPricesTask = pricingService.GetPricesBulkAsync(toursList);
                var destinationsTask = countryGuids.Length > 0
                    ? contentRetriever.RetrievePagesByGuids<Destination>(countryGuids)
                    : Task.FromResult<IEnumerable<Destination>>([]);

                await Task.WhenAll(bulkPricesTask, destinationsTask);

                var bulkPrices = await bulkPricesTask;
                var destinationLookup = (await destinationsTask)
                    .GroupBy(d => d.SystemFields.WebPageItemGUID)
                    .ToDictionary(
                        g => g.Key,
                        g =>
                        {
                            var dest = g.First();
                            return !string.IsNullOrWhiteSpace(dest.DestinationName)
                                ? dest.DestinationName.Trim()
                                : (dest.DestinationHeading?.Trim() ?? string.Empty);
                        });

                var tempCards = new List<(TourSummaryViewModel ViewModel, decimal SortPrice)>();

                foreach (var tour in toursList)
                {
                    MediaFile? mediaFile = null;

                    // 1. Primary: TourHeroImage (hero asset)
                    if (tour.TourHeroImage != null)
                    {
                        var heroItem = tour.TourHeroImage.FirstOrDefault();
                        mediaFile = heroItem switch
                        {
                            MediaFile mf => mf,
                            ETG.Image img => img.ImageFilePath?.OfType<MediaFile>().FirstOrDefault()
                                          ?? img.ImageFilePath?.FirstOrDefault() as MediaFile,
                            _ => null
                        };
                    }

                    // 2. Fallback: SelectedImageFolders (Tour -> ImageFolder -> Image -> MediaFile)
                    if (mediaFile == null)
                    {
                        var firstImage = tour.SelectedImageFolders?
                            .Where(f => f?.SelectedImages != null)
                            .SelectMany(f => f.SelectedImages)
                            .OfType<ETG.Image>()
                            .FirstOrDefault(img => img != null);

                        if (firstImage != null)
                        {
                            mediaFile = firstImage.ImageFilePath?
                                .OfType<MediaFile>()
                                .FirstOrDefault()
                                ?? firstImage.ImageFilePath?.FirstOrDefault() as MediaFile;
                        }
                    }

                    string resolvedImageUrl = string.Empty;
                    var asset = mediaFile?.LegacyMediaFileAsset;
                    if (asset != null)
                    {
                        if (!string.IsNullOrWhiteSpace(asset.Url))
                        {
                            resolvedImageUrl = asset.Url.TrimStart('~');
                        }
                        else if (asset.Metadata != null)
                        {
                            resolvedImageUrl = $"/getContentAsset/{asset.Metadata.Identifier}/{asset.Metadata.Name}";
                        }
                    }

                    string finalInclusions = tour.TourPriceInclusions ?? string.Empty;

                    var priceInfo = (!string.IsNullOrWhiteSpace(tour.TourCode) && bulkPrices.TryGetValue(tour.TourCode, out var p))
                        ? p
                        : new TourPricingResult(0, 0);

                    var originalPriceText = priceInfo.OriginalPrice > 0
                        ? priceInfo.OriginalPrice.ToString("N0", CultureInfo.InvariantCulture)
                        : string.Empty;

                    var currentPriceText = priceInfo.CurrentPrice > 0
                        ? priceInfo.CurrentPrice.ToString("N0", CultureInfo.InvariantCulture)
                        : string.Empty;

                    var displayOriginalPrice = string.Empty;
                    if (priceInfo.CurrentPrice > 0 && priceInfo.OriginalPrice > 0 && priceInfo.CurrentPrice < priceInfo.OriginalPrice)
                    {
                        displayOriginalPrice = originalPriceText;
                    }

                    string imageAlt = !string.IsNullOrWhiteSpace(tour.TourHeroImageAltTag)
                        ? tour.TourHeroImageAltTag.Trim()
                        : (!string.IsNullOrWhiteSpace(tour.TourHeroImageCaption)
                            ? tour.TourHeroImageCaption.Trim()
                            : (!string.IsNullOrWhiteSpace(mediaFile?.LegacyMediaFileTitle)
                                ? mediaFile.LegacyMediaFileTitle.Trim()
                                : (tour.TourName ?? string.Empty)));

                    string badge = ResolveTourBadge(tour, destinationLookup);

                    string tourPath = string.Empty;
                    try
                    {
                        var tourUrl = await urlRetriever.Retrieve(tour);
                        tourPath = tourUrl?.RelativePath ?? string.Empty;
                    }
                    catch { }

                    if (string.IsNullOrWhiteSpace(tourPath))
                    {
                        tourPath = !string.IsNullOrWhiteSpace(tour.SystemFields?.WebPageUrlPath)
                            ? "/" + tour.SystemFields.WebPageUrlPath.TrimStart('/')
                            : "#";
                    }

                    var cardVm = new TourSummaryViewModel
                    {
                        Name = tour.TourName ?? string.Empty,
                        TourCode = tour.TourCode ?? string.Empty,
                        Path = tourPath,
                        Description = tour.TourSummary ?? string.Empty,
                        HeroImageUrl = resolvedImageUrl,
                        HeroImageAlt = imageAlt,
                        Badge = badge,
                        DaysFromLabel = tour.TourNights > 0 ? $"{tour.TourNights + 1} DAYS" : string.Empty,
                        CurrentPrice = currentPriceText ?? "",
                        CurrencySymbol = priceInfo.CurrencySymbol,
                        OriginalPrice = displayOriginalPrice,
                        Currency = priceInfo.CurrencyCode,
                        PriceTypeLabel = !string.IsNullOrWhiteSpace(tour.TourPriceTypeLabel)
                            ? tour.TourPriceTypeLabel
                            : "Per person | twin share",
                        InclusionIcons = TourSummaryViewModel.ParseInclusions(finalInclusions)
                    };

                    // For sorting: cheapest first, unpriced (0) first (matching Kentico 13)
                    decimal sortPrice = priceInfo.CurrentPrice > 0 ? priceInfo.CurrentPrice : 0;
                    tempCards.Add((cardVm, sortPrice));
                }

                // Exactly like Kentico 13: Sort by lowest price ascending, take top 8
                var finalTourViewModels = tempCards
                    .OrderBy(x => x.SortPrice)
                    .Take(8)
                    .Select(x => x.ViewModel)
                    .ToList();

                if (finalTourViewModels.Any())
                {
                    tourListing = new TourListingViewModel
                    {
                        Heading = !string.IsNullOrWhiteSpace(articlePage.RelatedPackagesHeading)
                            ? articlePage.RelatedPackagesHeading
                            : "Related Packages",
                        SectionId = "article-tours",
                        Tours = finalTourViewModels,
                        HideViewAllButton = false,
                        ViewAllUrl = "/search",
                        ViewAllButtonLabel = "VIEW ALL"
                    };
                }
            }
        }

        
        var vm = new ArticlePostPageViewModel
        {
            Title = articlePage.ArticleTitle ?? string.Empty,
            Summary = articlePage.ArticleSummary ?? string.Empty,
            JsonSchema = articlePage.ArticleJsonSchema ?? string.Empty,
            HeroImageUrl = finalHeroImageUrl,
            HeroImageAltTag = articlePage.ArticleHeroImageAltTag ?? string.Empty,
            Hero = new HeroViewModel
            {
                HeroImageUrl = finalHeroImageUrl,
                HeroImageAltText = articlePage.ArticleHeroImageAltTag ?? string.Empty,
                Heading = articlePage.ArticleTitle ?? string.Empty,
                DisableOverlay = false,
                HeroOverlayBrightness = string.IsNullOrWhiteSpace(articlePage.HeroOverlayBrightness) ? "50" : articlePage.HeroOverlayBrightness
            },
            AuthorName = resolvedAuthorName,
            AuthorPhotoUrl = null,
            AuthorBiographyHtml = string.Empty,
            DisplayPublishDate = articlePage.ArticleDate != default
                ? articlePage.ArticleDate.ToString("dd MMM yyyy")
                : string.Empty,
            DisplayModifiedDate = displayModifiedDate,
            PublishDateIso = articlePage.ArticleDate != default
                ? articlePage.ArticleDate.ToString("yyyy-MM-dd")
                : string.Empty,
            ModifiedDateIso = finalModifiedDateIso,

            Categories = GetCategoryNames(articlePage.ArticleCategories),
            Destinations = articleDestinations,
            RelatedBlogHeading = !string.IsNullOrWhiteSpace(articlePage.RelatedBlogHeading)
                ? articlePage.RelatedBlogHeading
                : "Related Blogs",
            RelatedBlogDescription = articlePage.RelatedBlogDescription ?? string.Empty,
            RelatedArticles = relatedArticles,
            TourListing = tourListing
        };

        if (articlePage is IMetaDataSchema metaFields)
        {
            string pageName = !string.IsNullOrWhiteSpace(articlePage.ArticleTitle)
                ? articlePage.ArticleTitle
                : (!string.IsNullOrWhiteSpace(articlePage.SystemFields?.WebPageItemName)
                    ? articlePage.SystemFields.WebPageItemName
                    : articlePage.DocumentName);

            metaService.SetMeta(metaFields, finalHeroImageUrl, ogType: "article", ogTitle: pageName);
        }

        // Breadcrumb title from already-awaited parallel task
        try
        {
            var landingPages = await breadcrumbTask;
            var landingPage = landingPages.FirstOrDefault();
            if (landingPage != null && !string.IsNullOrEmpty(landingPage.PageHeading))
            {
                ViewData["ArticleLandingTitle"] = landingPage.PageHeading;
            }
        }
        catch { }

        return View("~/Features/Article/ArticlePostPage_Default.cshtml", vm);
    }

    private List<Guid> ExtractGuids(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return new List<Guid>();
        return System.Text.RegularExpressions.Regex.Matches(
                value,
                @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")
            .Select(match => Guid.Parse(match.Value))
            .Distinct()
            .ToList();
    }

    private string ResolveAuthorNames(IEnumerable<Guid>? guids)
    {
        if (guids == null || !guids.Any()) return string.Empty;
        var names = new List<string>();

        try
        {
            // 1. Primary: Custom module ETG Article Author (etg.articleauthor)
            var authors = ETG.Core.Modules.ArticleAuthorInfo.Provider.Get()
                .WhereIn(nameof(ETG.Core.Modules.ArticleAuthorInfo.ArticleAuthorGuid), guids.ToArray())
                .ToList();

            foreach (var author in authors)
            {
                if (!string.IsNullOrWhiteSpace(author.ArticleAuthorFullName))
                {
                    names.Add(author.ArticleAuthorFullName.Trim());
                }
            }

            // 2. Fallback: cms.contentitem
            if (!names.Any())
            {
                var items = new CMS.DataEngine.ObjectQuery("cms.contentitem").WhereIn("ContentItemGUID", guids.ToArray()).ToList();
                foreach (var item in items)
                {
                    string name = item.GetStringValue("ContentItemName", "");
                    if (!string.IsNullOrWhiteSpace(name)) names.Add(name.Trim());
                }
            }

            // 3. Fallback: cms.user
            if (!names.Any())
            {
                var users = new CMS.DataEngine.ObjectQuery("cms.user").WhereIn("UserGUID", guids.ToArray()).ToList();
                foreach (var user in users)
                {
                    string name = user.GetStringValue("FullName", "");
                    if (!string.IsNullOrWhiteSpace(name)) names.Add(name.Trim());
                }
            }
        }
        catch { }

        return string.Join(" and ", names.Distinct());
    }

    private List<string> GetCategoryNames(IEnumerable<Guid>? categoryIds)
    {
        if (categoryIds == null || !categoryIds.Any()) return new List<string>();

        try
        {
            return ETG.Core.Modules.ArticleCategoryInfo.Provider.Get()
                .WhereIn(nameof(ETG.Core.Modules.ArticleCategoryInfo.ArticleCategoryGuid), categoryIds.ToArray())
                .ToList()
                .Where(c => !string.IsNullOrWhiteSpace(c.ArticleCategoryName))
                .Select(c => c.ArticleCategoryName)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static async Task<DateTime> GetLastModifiedDateAsync(ETG.Core.Content.Article articlePage)
    {
        try
        {
            if (articlePage.SystemFields?.ContentItemCommonDataLastPublishedWhen.HasValue == true &&
                articlePage.SystemFields.ContentItemCommonDataLastPublishedWhen.Value != default)
            {
                return articlePage.SystemFields.ContentItemCommonDataLastPublishedWhen.Value;
            }

            int contentItemId = articlePage.SystemFields?.ContentItemID ?? 0;
            if (contentItemId > 0)
            {
                var metadataList = await new CMS.DataEngine.ObjectQuery("cms.contentitemlanguagemetadata")
                    .WhereEquals("ContentItemLanguageMetadataContentItemID", contentItemId)
                    .OrderByDescending("ContentItemLanguageMetadataModifiedWhen")
                    .TopN(1)
                    .GetEnumerableTypedResultAsync();

                var metadata = metadataList.FirstOrDefault();
                if (metadata != null)
                {
                    var modifiedWhen = metadata.GetDateTimeValue("ContentItemLanguageMetadataModifiedWhen", DateTime.MinValue);
                    if (modifiedWhen != DateTime.MinValue)
                    {
                        return modifiedWhen;
                    }
                }
            }
        }
        catch { }

        return DateTime.MinValue;
    }

    
    private static string ResolveTourBadge(
        ETG.Core.Content.Tour tour,
        IReadOnlyDictionary<Guid, string> destinationLookup)
    {
        var primaryCountryGuid = tour.TourPrimaryCountry?
            .FirstOrDefault(c => c != null && c.WebPageGuid != Guid.Empty)?
            .WebPageGuid ?? Guid.Empty;

        if (primaryCountryGuid != Guid.Empty &&
            destinationLookup.TryGetValue(primaryCountryGuid, out var primaryCountryName) &&
            !string.IsNullOrWhiteSpace(primaryCountryName))
        {
            return primaryCountryName.Trim().ToUpperInvariant();
        }

        var subCountryName = (tour.TourSubCountries ?? [])
            .Where(c => c != null && c.WebPageGuid != Guid.Empty)
            .Select(c => destinationLookup.TryGetValue(c.WebPageGuid, out var name) ? name?.Trim() : null)
            .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name));

        if (!string.IsNullOrWhiteSpace(subCountryName))
        {
            return subCountryName.ToUpperInvariant();
        }

        if (!string.IsNullOrWhiteSpace(tour.TourDepartureCity))
        {
            return tour.TourDepartureCity.Trim().ToUpperInvariant();
        }

        return string.Empty;
    }
}

// ─── ViewModels ───────────────────────────────────────────────────────────────

public class ArticlePostPageViewModel
{
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string HeroImageUrl { get; set; } = string.Empty;
    public string HeroImageAltTag { get; set; } = string.Empty;
    public string DisplayPublishDate { get; set; } = string.Empty;
    public string DisplayModifiedDate { get; set; } = string.Empty;
    public string PublishDateIso { get; set; } = string.Empty;
    public string AuthorName { get; set; } = string.Empty;
    public string? AuthorPhotoUrl { get; set; }
    public string AuthorBiographyHtml { get; set; } = string.Empty;
    public System.Collections.Generic.List<string> Categories { get; set; } = new();
    public System.Collections.Generic.List<string> Destinations { get; set; } = new();
    public string DestinationsText => string.Join(", ", Destinations);
    public string CategoriesText => string.Join(", ", Categories);
    public string JsonSchema { get; set; } = string.Empty;
    public string ModifiedDateIso { get; set; } = string.Empty;
    public string RelatedBlogHeading { get; set; } = string.Empty;
    public string RelatedBlogDescription { get; set; } = string.Empty;
    public System.Collections.Generic.List<ArticleViewModel> RelatedArticles { get; set; } = new();
    public TourListingViewModel? TourListing { get; set; }
    public HeroViewModel? Hero { get; set; }
}
