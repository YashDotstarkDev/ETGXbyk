using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Websites;
using CMS.Websites.Routing;
using ETG.Core.Content;
using ETG.Core.Operations;
using MediatR;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ETG.Web.Features.Article;

// 1. Article Query (Defaults to 3 for featured cards)
public record ArticleLandingPageQuery(string WebsiteChannelName, int TopN = 3)
    : IQuery<ArticleLandingPageResult>, ICacheByValueQuery
{
    public string CacheValueKey => $"articles_landing_{WebsiteChannelName}_{TopN}";
}

public record ArticleLandingPageResult(IReadOnlyList<ETG.Core.Content.Article> Items);

public class ArticleLandingPageQueryHandler(WebPageQueryTools tools)
    : IRequestHandler<ArticleLandingPageQuery, ArticleLandingPageResult>
{
    public async Task<ArticleLandingPageResult> Handle(
        ArticleLandingPageQuery request,
        CancellationToken cancellationToken = default)
    {
        var builder = new ContentItemQueryBuilder()
            .ForContentType(ETG.Core.Content.Article.CONTENT_TYPE_NAME, q => q
                .ForWebsite(request.WebsiteChannelName)
                .WithLinkedItems(1)
                .TopN(request.TopN) // <-- PUSH LIMIT TO SQL: Prevents full table scan
                .OrderBy(new OrderByColumn(nameof(ETG.Core.Content.Article.ArticleDate), OrderDirection.Descending))
            );

        var results = await tools.Executor.GetMappedWebPageResult<ETG.Core.Content.Article>(
            builder,
            cancellationToken: cancellationToken);

        return new ArticleLandingPageResult(results.ToList());
    }
}

// 2. Popular Destinations Query
public record PopularDestinationsQuery(string WebsiteChannelName, int TopN = 7)
    : IQuery<PopularDestinationsResult>, ICacheByValueQuery
{
    public string CacheValueKey => $"destinations_popular_{WebsiteChannelName}_{TopN}";
}

public record PopularDestinationsResult(IReadOnlyList<ETG.Core.Content.Destination> Items);

public class PopularDestinationsQueryHandler(WebPageQueryTools tools)
    : IRequestHandler<PopularDestinationsQuery, PopularDestinationsResult>
{
    public async Task<PopularDestinationsResult> Handle(
        PopularDestinationsQuery request,
        CancellationToken cancellationToken = default)
    {
        var builder = new ContentItemQueryBuilder()
            .ForContentType(ETG.Core.Content.Destination.CONTENT_TYPE_NAME, q => q
                .ForWebsite(request.WebsiteChannelName)
                .TopN(request.TopN)
            );

        var results = await tools.Executor.GetMappedWebPageResult<ETG.Core.Content.Destination>(
            builder,
            cancellationToken: cancellationToken);

        return new PopularDestinationsResult(results.ToList());
    }
}
