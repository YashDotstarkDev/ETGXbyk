using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Websites;
using ETG.Core.Content;
using ETG.Core.Operations;
using Kentico.Content.Web.Mvc;
using MediatR;

namespace ETG.Web.Features.Article;

public record ArticlePostPagesLatestQuery(
    ETG.Core.Content.Article CurrentArticle,
    string ChannelName) : IQuery<ArticlePostPagesLatestResult>, ICacheByValueQuery
{
    public string CacheValueKey => $"articles_latest_{CurrentArticle?.SystemFields?.WebPageItemGUID}_{ChannelName}";
}

public record ArticlePostPagesLatestResult(
    IReadOnlyList<ETG.Core.Content.Article> Items);

public class ArticlePostPagesLatestQueryHandler(
    WebPageQueryTools tools,
    IInfoProvider<TagInfo> tagProvider)
    : IRequestHandler<ArticlePostPagesLatestQuery, ArticlePostPagesLatestResult>
{
    public async Task<ArticlePostPagesLatestResult> Handle(
        ArticlePostPagesLatestQuery request,
        CancellationToken cancellationToken = default)
    {
        var currentCategories = request.CurrentArticle.ArticleCategories?
            .Select(x => x.ToString().ToLower())
            .ToList() ?? new List<string>();

        var currentDestinations = request.CurrentArticle.ArticleDestinations?
            .Select(x => x.WebPageGuid.ToString().ToLower())
            .ToList() ?? new List<string>();

        var selectedArticles = new List<ETG.Core.Content.Article>();
        var selectedItemIds = new HashSet<int> { request.CurrentArticle.SystemFields.WebPageItemID };

        // TIER 1: Matches ALL Categories AND ALL Destinations
        if (selectedArticles.Count < 3 && (currentCategories.Any() || currentDestinations.Any()))
        {
            var tier1Articles = await QueryArticlesByFilters(
                request.ChannelName,
                currentCategories,
                currentDestinations,
                matchAll: true,
                topN: 3,
                cancellationToken);

            AddArticles(tier1Articles, selectedArticles, selectedItemIds);
        }

        // TIER 2: Matches ANY Category AND ANY Destination
        if (selectedArticles.Count < 3 && currentCategories.Any() && currentDestinations.Any())
        {
            var tier2Articles = await QueryArticlesByFilters(
                request.ChannelName,
                currentCategories,
                currentDestinations,
                matchAll: false,
                topN: 3 - selectedArticles.Count,
                cancellationToken);

            AddArticles(tier2Articles, selectedArticles, selectedItemIds);
        }

        // TIER 3: Matches ANY Destination
        if (selectedArticles.Count < 3 && currentDestinations.Any())
        {
            var tier3Articles = await QueryArticlesByFilters(
                request.ChannelName,
                categories: null,
                currentDestinations,
                matchAll: false,
                topN: 3 - selectedArticles.Count,
                cancellationToken);

            AddArticles(tier3Articles, selectedArticles, selectedItemIds);
        }

        // TIER 4: Matches ANY Category
        if (selectedArticles.Count < 3 && currentCategories.Any())
        {
            var tier4Articles = await QueryArticlesByFilters(
                request.ChannelName,
                currentCategories,
                destinations: null,
                matchAll: false,
                topN: 3 - selectedArticles.Count,
                cancellationToken);

            AddArticles(tier4Articles, selectedArticles, selectedItemIds);
        }

        return new ArticlePostPagesLatestResult(selectedArticles);
    }

    private async Task<List<ETG.Core.Content.Article>> QueryArticlesByFilters(
        string channelName,
        List<string>? categories,
        List<string>? destinations,
        bool matchAll,
        int topN,
        CancellationToken cancellationToken)
    {
        if (topN <= 0)
        {
            return [];
        }

        var builder = new ContentItemQueryBuilder()
            .ForContentType(
                ETG.Core.Content.Article.CONTENT_TYPE_NAME,
                q => q
                    .ForWebsite(channelName)
                    .WithLinkedItems(1)
                    .TopN(topN + 10) // Get extra to account for current article filtering
                    .OrderBy(
                        new OrderByColumn(
                            nameof(ETG.Core.Content.Article.ArticleDate),
                            OrderDirection.Descending))
                    .Where(where =>
                    {
                        if (matchAll)
                        {
                            // Tier 1: Match ALL categories (AND) AND ALL destinations (AND)
                            if (categories?.Any() == true)
                            {
                                foreach (var catGuid in categories)
                                {
                                    where.WhereLike(
                                        nameof(ETG.Core.Content.Article.ArticleCategories),
                                        $"%{catGuid}%");
                                }
                            }

                            if (destinations?.Any() == true)
                            {
                                foreach (var destGuid in destinations)
                                {
                                    where.WhereLike(
                                        nameof(ETG.Core.Content.Article.ArticleDestinations),
                                        $"%{destGuid}%");
                                }
                            }
                        }
                        else if (categories?.Any() == true && destinations?.Any() == true)
                        {
                            // Tier 2: Match ANY category (OR) AND ANY destination (OR)
                            where.WhereIn(nameof(ETG.Core.Content.Article.ArticleCategories), categories.ToArray());

                            where.Where(destWhere =>
                            {
                                destWhere.WhereLike(
                                    nameof(ETG.Core.Content.Article.ArticleDestinations),
                                    $"%{destinations[0]}%");

                                for (int i = 1; i < destinations.Count; i++)
                                {
                                    destWhere.Or().WhereLike(
                                        nameof(ETG.Core.Content.Article.ArticleDestinations),
                                        $"%{destinations[i]}%");
                                }
                            });
                        }
                        else if (destinations?.Any() == true)
                        {
                            // Tier 3: Match ANY destination (OR)
                            where.WhereLike(
                                nameof(ETG.Core.Content.Article.ArticleDestinations),
                                $"%{destinations[0]}%");

                            for (int i = 1; i < destinations.Count; i++)
                            {
                                where.Or().WhereLike(
                                    nameof(ETG.Core.Content.Article.ArticleDestinations),
                                    $"%{destinations[i]}%");
                            }
                        }
                        else if (categories?.Any() == true)
                        {
                            // Tier 4: Match ANY category (OR)
                            where.WhereIn(nameof(ETG.Core.Content.Article.ArticleCategories), categories.ToArray());
                        }
                    })
            );

        var results = await tools.Executor.GetMappedWebPageResult<ETG.Core.Content.Article>(
            builder,
            cancellationToken: cancellationToken);

        return results.ToList();
    }

    private static void AddArticles(
        List<ETG.Core.Content.Article> candidates,
        List<ETG.Core.Content.Article> selected,
        HashSet<int> selectedItemIds)
    {
        foreach (var article in candidates)
        {
            if (selected.Count >= 3)
            {
                break;
            }

            if (selectedItemIds.Add(article.SystemFields.WebPageItemID))
            {
                selected.Add(article);
            }
        }
    }
}
