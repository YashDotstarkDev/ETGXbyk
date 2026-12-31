using CMS.ContentEngine;
using CMS.Websites;
using ETG.Core.Content;
using Kentico.Content.Web.Mvc;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Linq;
using System.Threading.Tasks;
using ExperienceContent = ETG.Core.Content.Experience;
using TourContent = ETG.Core.Content.Tour;

namespace ETG.Web.Components.ViewComponents.BreadCrumb;

public class BreadCrumbViewComponent(
    IContentRetriever contentRetriever,
    IWebPageUrlRetriever urlRetriever,
     IWebPageDataContextRetriever pageDataContextRetriever,
    IContentQueryExecutor contentQueryExecutor) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var currentPath = HttpContext.Request.Path.Value ?? "/";

        var currentPageTitle =
            ViewContext.ViewData["Title"]?.ToString();

        BreadCrumbViewModel viewModel;

        // Applies only to the actual Tour supplied by the tour controller.
        if (ViewContext.ViewData["BreadCrumbTour"] is TourContent tour)
        {
            var parent = await GetTourParentAsync(tour);

            var title = !string.IsNullOrWhiteSpace(tour.TourName)
                ? tour.TourName
                : !string.IsNullOrWhiteSpace(currentPageTitle)
                    ? currentPageTitle
                    : !string.IsNullOrWhiteSpace(tour.TourCode)
                        ? tour.TourCode
                        : "Tour";

            viewModel = GetBreadCrumbQuery.Get(
                currentPath: currentPath,
                tourTitle: title,
                tourParent: parent);
        }
        else
        {
            var isArticlePost = ViewContext.ViewData.Model is ETG.Web.Features.Article.ArticlePostPageViewModel;

            var destinationPage =
                ViewContext.ViewData.Model as ETG.Web.Features.DestinationPostPage.DestinationPostPageViewModel;

            // Destination pages use DestinationName; article behavior stays unchanged.
            viewModel = GetBreadCrumbQuery.Get(
                currentPath: currentPath,
                currentPageTitle: destinationPage is not null
                    ? destinationPage.DestinationName
                    : isArticlePost ? currentPageTitle : null);
        }

        await RemoveUnpublishedParentsAsync(viewModel);

        return View(
            "~/Components/ViewComponents/BreadCrumb/BreadCrumb.cshtml",
            viewModel);
    }

    private async Task RemoveUnpublishedParentsAsync(
    BreadCrumbViewModel viewModel)
    {
        var parentItems = viewModel.Items
            .Where(item =>
                !item.IsCurrentPage
                && !string.IsNullOrWhiteSpace(item.Url)
                && item.Url.StartsWith("/", StringComparison.Ordinal)
                && !item.Url.StartsWith("//", StringComparison.Ordinal))
            .ToArray();

        if (parentItems.Length == 0
            || !pageDataContextRetriever.TryRetrieve(out var pageContext))
        {
            return;
        }

        var page = pageContext.WebPage;

        var parentPaths = parentItems
            .Select(item => NormalizeBreadcrumbPath(item.Url))
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (parentPaths.Length == 0)
        {
            return;
        }

        // Include both forms when matching the stored URL path.
        var lookupPaths = parentPaths
            .SelectMany(path => new[] { path, "/" + path })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        // Find matching CMS pages regardless of their publication status.
        // Preview data is used only to identify the page, never to render
        // its unpublished content.
        var existingPagesQuery = new ContentItemQueryBuilder()
            .ForContentTypes(parameters => parameters
                .ForWebsite(page.WebsiteChannelName))
            .InLanguage(page.LanguageName, useLanguageFallbacks: false)
            .Parameters(parameters => parameters
                .Where(where => where.WhereIn(
                    nameof(WebPageFields.WebPageUrlPath),
                    lookupPaths)));

        var existingPages = (await contentQueryExecutor
            .GetResult(
                existingPagesQuery,
                row => new BreadcrumbPageReference
                {
                    PageId = row.GetValue<int>(
                        nameof(WebPageFields.WebPageItemID)),
                    Path = NormalizeBreadcrumbPath(
                        row.GetValue<string>(
                            nameof(WebPageFields.WebPageUrlPath)))
                },
                new ContentQueryExecutionOptions
                {
                    ForPreview = true,
                    IncludeSecuredItems = true
                }))
            .ToArray();

        if (existingPages.Length == 0)
        {
            return;
        }

        var pageIds = existingPages
            .Select(item => item.PageId)
            .Distinct()
            .ToArray();

        // Check the same pages using published-only retrieval.
        // Match by ID so an unpublished URL edit does not make a
        // still-published page appear unpublished.
        var publishedPagesQuery = new ContentItemQueryBuilder()
            .ForContentTypes(parameters => parameters
                .ForWebsite(pageIds))
            .InLanguage(page.LanguageName, useLanguageFallbacks: false);

        var publishedPageIds = new HashSet<int>(
            await contentQueryExecutor.GetResult(
                publishedPagesQuery,
                row => row.GetValue<int>(
                    nameof(WebPageFields.WebPageItemID)),
                new ContentQueryExecutionOptions
                {
                    ForPreview = false,
                    IncludeSecuredItems = true
                }));

        var existingPaths = new HashSet<string>(
            existingPages.Select(item => item.Path),
            StringComparer.OrdinalIgnoreCase);

        var publishedPaths = new HashSet<string>(
            existingPages
                .Where(item => publishedPageIds.Contains(item.PageId))
                .Select(item => item.Path),
            StringComparer.OrdinalIgnoreCase);

        // Remove only links positively identified as unpublished CMS pages.
        // Always preserve the current-page breadcrumb.
        viewModel.Items.RemoveAll(item =>
        {
            if (item.IsCurrentPage
                || string.IsNullOrWhiteSpace(item.Url)
                || !item.Url.StartsWith("/", StringComparison.Ordinal)
                || item.Url.StartsWith("//", StringComparison.Ordinal))
            {
                return false;
            }

            var path = NormalizeBreadcrumbPath(item.Url);

            return existingPaths.Contains(path)
                && !publishedPaths.Contains(path);
        });
    }

    private string NormalizeBreadcrumbPath(string url)
    {
        var path = url;

        var suffixIndex = path.IndexOfAny(new[] { '?', '#' });

        if (suffixIndex >= 0)
        {
            path = path[..suffixIndex];
        }

        if (path.StartsWith("~/", StringComparison.Ordinal))
        {
            path = path[1..];
        }

        var pathBase = HttpContext.Request.PathBase.Value;

        if (!string.IsNullOrWhiteSpace(pathBase)
            && path.StartsWith(
                pathBase + "/",
                StringComparison.OrdinalIgnoreCase))
        {
            path = path[pathBase.Length..];
        }

        return path.Trim('/');
    }

    private sealed class BreadcrumbPageReference
    {
        public int PageId { get; init; }

        public string Path { get; init; } = "";
    }

    private async Task<BreadCrumbViewModel.BreadCrumbItem?>
        GetTourParentAsync(TourContent tour)
    {
        // Priority 1: primary country.
        var countryLink = tour.TourPrimaryCountry?
            .FirstOrDefault(item =>
                item is not null
                && item.WebPageGuid != Guid.Empty);

        if (countryLink is not null)
        {
            var countries = await contentRetriever
                .RetrievePagesByGuids<Destination>(
                    [countryLink.WebPageGuid]);

            var country = countries.FirstOrDefault();

            if (country is not null)
            {
                var label =
                    !string.IsNullOrWhiteSpace(country.DestinationName)
                        ? country.DestinationName
                        : country.DestinationHeading;

                if (!string.IsNullOrWhiteSpace(label))
                {
                    var url = await urlRetriever.Retrieve(country);

                    if (!string.IsNullOrWhiteSpace(url?.RelativePath))
                    {
                        return CreateParent(label, url.RelativePath);
                    }
                }
            }
        }

        // Priority 2: primary experience.
        var experienceLink = tour.TourPrimaryExperience?
            .FirstOrDefault(item =>
                item is not null
                && item.WebPageGuid != Guid.Empty);

        if (experienceLink is not null)
        {
            var experiences = await contentRetriever
                .RetrievePagesByGuids<ExperienceContent>(
                    [experienceLink.WebPageGuid]);

            var experience = experiences.FirstOrDefault();

            if (experience is not null)
            {
                var label =
                    !string.IsNullOrWhiteSpace(experience.ExperienceName)
                        ? experience.ExperienceName
                        : experience.ExperienceHeading;

                if (!string.IsNullOrWhiteSpace(label))
                {
                    var url = await urlRetriever.Retrieve(experience);

                    if (!string.IsNullOrWhiteSpace(url?.RelativePath))
                    {
                        return CreateParent(label, url.RelativePath);
                    }
                }
            }
        }

        // Priority 3: cruise ONLY when explicitly enabled.
        if (tour.TourIsCruise
            && !string.IsNullOrWhiteSpace(tour.TourCruiseType))
        {

            var cruiseBreadcrumb = tour.TourCruiseType.Trim() switch
            {
                "1" => ("Self Drive Cruising", "/cruise-journeys/self-drive-cruising"),
                "2" => ("Barge Cruising", "/cruise-journeys/barge-cruising"),
                "3" => ("River Cruising", "/cruise-journeys/river-cruising"),
                "4" => ("Ocean Cruising", "/cruise-journeys/ocean-cruising"),
                _ => ((string Label, string Url)?)null
            };

            if (cruiseBreadcrumb.HasValue)
            {
                return CreateParent(
                    cruiseBreadcrumb.Value.Label,
                    cruiseBreadcrumb.Value.Url);
            }
        }

        return null;
    }

    private static BreadCrumbViewModel.BreadCrumbItem CreateParent(
        string label,
        string url)
    {
        return new BreadCrumbViewModel.BreadCrumbItem
        {
            Label = label,
            Url = url,
            IsCurrentPage = false
        };
    }
}