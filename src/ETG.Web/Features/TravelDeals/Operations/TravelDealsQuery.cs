using CMS.ContentEngine;
using CMS.Websites;
using ETG.Core.Content;
using ETG.Core.Operations;
using Kentico.Content.Web.Mvc;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ETG.Web.Features.TravelDeals.Operations;

public record TravelDealsQuery(RoutedWebPage Page)
    : WebPageRoutedQuery<Page>(Page);

public class TravelDealsQueryHandler(WebPageQueryTools tools)
    : WebPageQueryHandler<TravelDealsQuery, Page>(tools)
{
    public override async Task<Page> Handle(
        TravelDealsQuery request,
        CancellationToken cancellationToken = default)
    {
        var query = new ContentItemQueryBuilder()
            .ForWebPage(
                request.Page,
                queryParams => queryParams
                    .WithLinkedItems(2)
            );

        var result = await Executor.GetMappedWebPageResult<Page>(
            query,
            DefaultQueryOptions,
            cancellationToken);

        return result.FirstOrDefault();
    }
}
