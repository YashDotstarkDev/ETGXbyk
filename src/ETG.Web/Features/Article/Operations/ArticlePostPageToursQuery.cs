using CMS.ContentEngine;
using CMS.Websites;
using CMS.Websites.Routing;
using ETG.Core.Content;
using ETG.Core.Operations;
using MediatR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ETG.Web.Features.Article;

public record ArticlePostPageToursQuery(List<string> Destinations, string ChannelName = "")
    : IQuery<ArticlePostPageToursResult>, ICacheByValueQuery
{
    public string CacheValueKey => $"article_tours_{string.Join(",", (Destinations ?? []).OrderBy(x => x))}_{ChannelName}";
}

public record ArticlePostPageToursResult(IReadOnlyList<ETG.Core.Content.Tour> Items);

public class ArticlePostPageToursQueryHandler(WebPageQueryTools tools)
    : IRequestHandler<ArticlePostPageToursQuery, ArticlePostPageToursResult>
{
    public async Task<ArticlePostPageToursResult> Handle(
        ArticlePostPageToursQuery request,
        CancellationToken cancellationToken = default)
    {
        if (request.Destinations == null || !request.Destinations.Any())
        {
            return new ArticlePostPageToursResult([]);
        }

        // 1. Get only the first valid destination GUID from the article (matching Kentico 13 behavior)
        var firstDestinationGuid = request.Destinations
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => Guid.TryParse(d, out var g) ? g : Guid.Empty)
            .FirstOrDefault(g => g != Guid.Empty);

        if (firstDestinationGuid == Guid.Empty)
        {
            return new ArticlePostPageToursResult([]);
        }

        // 2. Fetch tours with linked items matching the first article destination
        // OPTIMIZATION: Reduce linked items depth from 4 to 3 (card only renders hero/folder images, title, price, inclusions)
        var tourBuilder = new ContentItemQueryBuilder()
            .ForContentType(ETG.Core.Content.Tour.CONTENT_TYPE_NAME, q =>
            {
                q.ForWebsite(request.ChannelName);
                q.WithLinkedItems(3, options => options.IncludeWebPageData());
                q.Where(w => w.WhereLike(nameof(ETG.Core.Content.Tour.TourPrimaryCountry), $"%{firstDestinationGuid}%"));
            });

        var allTours = await tools.Executor.GetMappedWebPageResult<ETG.Core.Content.Tour>(
            tourBuilder,
            cancellationToken: cancellationToken);

        // 3. Filter out hidden upgrade tours (TourIsUpgrade == "2") and take up to 8
        var matchedTours = allTours
            .Where(tour =>
                (string.IsNullOrEmpty(tour.TourIsUpgrade) || tour.TourIsUpgrade != "2") &&
                tour.TourPrimaryCountry != null &&
                tour.TourPrimaryCountry.Any(c => c.WebPageGuid == firstDestinationGuid)
            )
            .Take(8)
            .ToList();

        return new ArticlePostPageToursResult(matchedTours);
    }
}
