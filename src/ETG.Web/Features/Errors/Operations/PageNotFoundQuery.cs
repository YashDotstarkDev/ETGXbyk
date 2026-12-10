using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Websites;
using CMS.Websites.Routing;
using ETG.Core.Models.Tour;
using ETG.Core.Operations;
using ETG.Web.Features;
using ETG.Web.Services.Tour;
using Kentico.Content.Web.Mvc;
using MediatR;
using Microsoft.Extensions.Configuration;
using ArticleContent = ETG.Core.Content.Article;
using DestinationContent = ETG.Core.Content.Destination;
using TourContent = ETG.Core.Content.Tour;

namespace ETG.Web.Features.Errors;

public record PageNotFoundQuery(
    int TourCount = 8,
    int ArticleCount = 3,
    string ChannelName = "ETG",
    string Currency = "AUD"
) : IQuery<PageNotFoundViewModel>, IChannelContentQuery, ICacheByValueQuery
{
    string IChannelContentQuery.ChannelName => ChannelName;

    // Cache key incorporates website channel, requested counts, and active currency
    // This prevents cross-channel and cross-currency cache collisions
    public string CacheValueKey => $"{ChannelName}|{TourCount}|{ArticleCount}|{Currency}";
}

public class PageNotFoundViewModel
{
    public int StatusCode { get; set; } = 404;
    public TourListingViewModel Tours { get; set; } = new();
    public IEnumerable<ArticleViewModel> Articles { get; set; } = [];
    public string SearchAppId { get; set; } = string.Empty;
    public string SearchApiKey { get; set; } = string.Empty;
    public string SearchIndexName { get; set; } = string.Empty;
}

public class PageNotFoundQueryHandler(
    ContentItemQueryTools tools,
    IWebPageUrlRetriever urlRetriever,
    ITaxonomyRetriever taxonomyRetriever,
    IContentRetriever contentRetriever,
    ITourSummaryService tourSummaryService,
    ITourPricingService tourPricingService,
    IConfiguration configuration)
    : ContentItemQueryHandler<PageNotFoundQuery, PageNotFoundViewModel>(tools)
{
    public override async Task<PageNotFoundViewModel> Handle(
        PageNotFoundQuery request,
        CancellationToken cancellationToken = default)
    {
        var channelName = !string.IsNullOrWhiteSpace(request.ChannelName)
            ? request.ChannelName
            : (!string.IsNullOrWhiteSpace(tools.WebsiteChannelContext.WebsiteChannelName)
                ? tools.WebsiteChannelContext.WebsiteChannelName
                : "ETG");

        var toursTask = GetToursAsync(channelName, request.TourCount, cancellationToken);
        var articlesTask = GetArticlesAsync(channelName, request.ArticleCount, cancellationToken);

        await Task.WhenAll(toursTask, articlesTask);

        var algoliaSection = configuration.GetSection("CMSAlgoliaSearch");
        var searchAppId = algoliaSection["ApplicationId"] ?? string.Empty;
        var searchApiKey = algoliaSection["SearchKey"] ?? string.Empty;
        var searchIndexName = algoliaSection["SearchIndexTour"] ?? string.Empty;

        return new PageNotFoundViewModel
        {
            StatusCode = 404,
            Tours = await toursTask,
            Articles = await articlesTask,
            SearchAppId = searchAppId,
            SearchApiKey = searchApiKey,
            SearchIndexName = searchIndexName
        };
    }

    protected override ICacheDependencyKeysBuilder AddDependencyKeys(
        PageNotFoundQuery query,
        PageNotFoundViewModel result,
        ICacheDependencyKeysBuilder builder)
    {
        // Invalidate cache if any tour package, article, or destination is published or modified
        builder = builder.AllContentItems(TourContent.CONTENT_TYPE_NAME);
        builder = builder.AllContentItems(ArticleContent.CONTENT_TYPE_NAME);
        builder = builder.AllContentItems(DestinationContent.CONTENT_TYPE_NAME);

        return builder;
    }

    private async Task<TourListingViewModel> GetToursAsync(string channelName, int count, CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(channelName)) { channelName = "ETG"; }
            var query = new ContentItemQueryBuilder()
                .ForContentType(
                    TourContent.CONTENT_TYPE_NAME,
                    config => config
                        .ForWebsite(channelName)
                        .WithLinkedItems(3)
                        .TopN(count)
                        .OrderBy(
                            new OrderByColumn("ContentItemCommonDataLastPublishedWhen", OrderDirection.Descending),
                            new OrderByColumn("ContentItemID", OrderDirection.Descending)
                        )
                        .Where(where => where
                            .WhereNotEmpty(nameof(TourContent.TourCode))
                            .Where(w => w
                                .WhereNull(nameof(TourContent.TourIsUpgrade))
                                .Or()
                                .Where(n => n
                                    .WhereNotEquals(nameof(TourContent.TourIsUpgrade), "2")
                                    .WhereNotEquals(nameof(TourContent.TourIsUpgrade), "HiddenUpgradeTour")))
                        )
                );

            var allTours = await Executor.GetMappedWebPageResult<TourContent>(query, DefaultQueryOptions, cancellationToken: cancellationToken);

            // Fetch the 8 most recently published tours (same logic as articles / publish date)
            var recentTours = allTours
                .Where(t => t != null && !string.IsNullOrWhiteSpace(t.TourCode))
                .OrderByDescending(t => t.SystemFields.ContentItemCommonDataLastPublishedWhen ?? DateTime.MinValue)
                .ThenByDescending(t => t.SystemFields.ContentItemID)
                .Take(count)
                .ToList();

            // Bulk prices evaluated via ITourPricingService
            // Automatically converts AUD to active currency (AUD, NZD, USD, GBP, EUR) with appropriate symbol and code
            var bulkPricesTask = tourPricingService.GetPricesBulkAsync(recentTours);
            var destinationLookupTask = GetFallbackDestinationsAsync(channelName, recentTours, cancellationToken);

            await Task.WhenAll(bulkPricesTask, destinationLookupTask);

            var bulkPrices = await bulkPricesTask;
            var destinationLookup = await destinationLookupTask;

            var tourViewModels = new List<(TourSummaryViewModel ViewModel, int Price)>();

            foreach (var tour in recentTours)
            {
                var url = await urlRetriever.Retrieve(tour);
                var priceInfo = bulkPrices.TryGetValue(tour.TourCode, out var p)
                    ? p
                    : await tourPricingService.GetPriceAsync(tour);

                var badgeLabel = ResolveBadgeLabel(tour, destinationLookup);
                var vm = await tourSummaryService.MapToViewModelAsync(tour, url?.RelativePath ?? "#", priceInfo, badgeLabel);

                tourViewModels.Add((vm, priceInfo.CurrentPrice));
            }

            // Show them according to price ascending order
            var sortedTours = tourViewModels
                .OrderBy(t => t.Price)
                .Select(t => t.ViewModel)
                .ToList();

            return new TourListingViewModel
            {
                Heading = "Packages",
                SectionId = "not-found-packages",
                Tours = sortedTours,
                HideViewAllButton = false,
                ViewAllUrl = "/search?from=404page",
                ViewAllButtonLabel = "View all"
            };
        }
        catch
        {
            return new TourListingViewModel();
        }
    }

    private async Task<Dictionary<Guid, string>> GetFallbackDestinationsAsync(
        string channelName,
        List<TourContent> tours,
        CancellationToken cancellationToken)
    {
        var missingCityCountryGuids = tours
            .Where(t => string.IsNullOrWhiteSpace(GetCityBadgeValue(t)))
            .Select(t => t.TourPrimaryCountry?.FirstOrDefault(c => c != null && c.WebPageGuid != Guid.Empty)?.WebPageGuid ?? Guid.Empty)
            .Where(g => g != Guid.Empty)
            .Distinct()
            .ToArray();

        if (missingCityCountryGuids.Length == 0)
        {
            return [];
        }

        var destinations = (await contentRetriever
            .RetrievePagesByGuids<DestinationContent>(missingCityCountryGuids))
            .ToList();

        if (destinations.Count == 0)
        {
            var destQuery = new ContentItemQueryBuilder()
                .ForContentType(
                    DestinationContent.CONTENT_TYPE_NAME,
                    config => config
                        .ForWebsite(channelName)
                        .Where(w => w.WhereIn("WebPageItemGUID", missingCityCountryGuids))
                );

            destinations = (await Executor.GetMappedWebPageResult<DestinationContent>(destQuery, DefaultQueryOptions, cancellationToken: cancellationToken))
                .ToList();
        }

        return destinations
            .Where(d => d?.SystemFields != null)
            .Select(d => new
            {
                Guid = d.SystemFields.WebPageItemGUID,
                Name = !string.IsNullOrWhiteSpace(d.DestinationName)
                    ? d.DestinationName.Trim()
                    : d.DestinationHeading?.Trim()
            })
            .Where(d => d.Guid != Guid.Empty && !string.IsNullOrWhiteSpace(d.Name))
            .GroupBy(d => d.Guid)
            .ToDictionary(g => g.Key, g => g.First().Name!);
    }

    private static string? GetCityBadgeValue(TourContent tour)
    {
        if (!string.IsNullOrWhiteSpace(tour.TourDestinationCity))
        {
            return tour.TourDestinationCity.Trim();
        }

        if (!string.IsNullOrWhiteSpace(tour.TourDepartureCity))
        {
            return tour.TourDepartureCity.Trim();
        }

        if (!string.IsNullOrWhiteSpace(tour.TourTravelEnds))
        {
            return tour.TourTravelEnds.Trim();
        }

        if (!string.IsNullOrWhiteSpace(tour.TourDepartsFromInAustralia))
        {
            return tour.TourDepartsFromInAustralia.Trim();
        }

        return null;
    }

    private static string? ResolveBadgeLabel(TourContent tour, Dictionary<Guid, string> destinationLookup)
    {
        var cityBadge = GetCityBadgeValue(tour);
        if (!string.IsNullOrWhiteSpace(cityBadge))
        {
            return cityBadge;
        }

        var countryGuid = tour.TourPrimaryCountry?.FirstOrDefault(c => c != null && c.WebPageGuid != Guid.Empty)?.WebPageGuid ?? Guid.Empty;
        if (countryGuid != Guid.Empty && destinationLookup.TryGetValue(countryGuid, out var countryName))
        {
            return countryName;
        }

        if (!string.IsNullOrWhiteSpace(tour.TourPrimaryCountryOverride))
        {
            return tour.TourPrimaryCountryOverride.Trim();
        }

        return null;
    }

    private async Task<IEnumerable<ArticleViewModel>> GetArticlesAsync(string channelName, int count, CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(channelName)) { channelName = "ETG"; }
            var query = new ContentItemQueryBuilder()
                .ForContentType(
                    ArticleContent.CONTENT_TYPE_NAME,
                    config => config
                        .ForWebsite(channelName)
                        .WithLinkedItems(1)
                        .OrderBy(new OrderByColumn(nameof(ArticleContent.ArticleDate), OrderDirection.Descending))
                        .TopN(count)
                );

            var articles = await Executor.GetMappedWebPageResult<ArticleContent>(query, cancellationToken: cancellationToken);

            var articleList = new List<ArticleViewModel>();
            foreach (var article in articles)
            {
                var vm = await ArticleViewModel.CreateAsync(article, urlRetriever, taxonomyRetriever);
                articleList.Add(vm);
            }

            return articleList;
        }
        catch
        {
            return [];
        }
    }
}
