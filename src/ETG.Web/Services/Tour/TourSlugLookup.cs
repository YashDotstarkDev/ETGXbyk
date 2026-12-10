using CMS.ContentEngine;
using CMS.Helpers;
using CMS.Websites;
using CMS.Websites.Routing;

namespace ETG.Web.Services.Tour;

public interface ITourSlugLookup
{
    Task<bool> ExistsAsync(string slug);
}

public class TourSlugLookup : ITourSlugLookup
{
    private readonly IProgressiveCache cache;
    private readonly IContentQueryExecutor executor;
    private readonly IWebPageUrlRetriever urlRetriever;

    public TourSlugLookup(IProgressiveCache cache, IContentQueryExecutor executor,
        IWebPageUrlRetriever urlRetriever)
    {
        this.cache = cache;
        this.executor = executor;
        this.urlRetriever = urlRetriever;
    }

    public async Task<bool> ExistsAsync(string slug)
    {
        var slugs = await cache.LoadAsync(async cs =>
        {
            var builder = new ContentItemQueryBuilder()
                .ForContentType("ETG.Tour", q => q.ForWebsite("ETG"));

            var pages = await executor.GetWebPageResult(builder, p => p.WebPageItemID);

            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in pages)
            {
                var url = await urlRetriever.Retrieve(id, "en-AU");
                var last = url.RelativePath.TrimEnd('/').Split('/').Last();
                result.Add(last);
            }

            cs.CacheDependency = CacheHelper.GetCacheDependency(
                "webpageitem|bychannel|ETG|bycontenttype|ETG.Tour");
            return result;
        }, new CacheSettings(60, "ETG_TourSlugs"));

        return slugs.Contains(slug);
    }
}