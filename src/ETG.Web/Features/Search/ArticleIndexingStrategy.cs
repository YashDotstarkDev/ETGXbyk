using Algolia.Search.Models.Settings;
using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Websites;
using ETG.Core.Content;
using ETG.Core.Modules;
using Kentico.Xperience.Algolia.Indexing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ETG.Web;

namespace ETG.Web.Features.Search;

public class ArticleIndexingStrategy(
    IContentQueryExecutor queryExecutor,
    ILogger<ArticleIndexingStrategy> logger,
    IServiceProvider serviceProvider)
    : DefaultAlgoliaIndexingStrategy
{
    public const string FIELD_TITLE = "title";
    public const string FIELD_SUMMARY = "summary";
    public const string FIELD_URL = "url";
    public const string FIELD_IMAGE = "image";
    public const string FIELD_IMAGE_ALT = "imageAlt";
    public const string FIELD_DATE = "date";
    public const string FIELD_DATE_TIMESTAMP = "dateTimestamp";
    public const string FIELD_AUTHOR = "author";
    public const string FIELD_DESTINATION = "destination";
    public const string FIELD_CATEGORY = "category";
    public const string FIELD_EXPERIENCE = "experience";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, string> GuidNameCache = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> ChannelNameCache = new();

    private static readonly ContentQueryExecutionOptions BackgroundQueryOptions =
        new() { ForPreview = false, IncludeSecuredItems = true };

    public override IndexSettings GetAlgoliaIndexSettings() => new()
    {
        AttributesToRetrieve = [FIELD_TITLE, FIELD_SUMMARY, FIELD_URL, FIELD_IMAGE, FIELD_IMAGE_ALT, FIELD_DATE, FIELD_DATE_TIMESTAMP, FIELD_AUTHOR, FIELD_DESTINATION, FIELD_CATEGORY, FIELD_EXPERIENCE],
        SearchableAttributes = [FIELD_TITLE, FIELD_SUMMARY, FIELD_DESTINATION, FIELD_CATEGORY, FIELD_EXPERIENCE],
        AttributesForFaceting = [$"searchable({FIELD_DESTINATION})", $"searchable({FIELD_CATEGORY})", $"searchable({FIELD_EXPERIENCE})"],
        Ranking = [$"desc({FIELD_DATE_TIMESTAMP})", "typo", "geo", "words", "filters", "proximity", "attribute", "exact", "custom"]
    };

    public override async Task<IEnumerable<JObject>?> MapToAlgoliaJObjectsOrNull(IIndexEventItemModel item)
    {
        try
        {
            return await MapArticleAsync(item.ItemGuid);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "ArticleIndex: failed to map Article item {Guid}", item.ItemGuid);
            return null;
        }
    }

    private async Task<IEnumerable<JObject>?> MapArticleAsync(Guid itemGuid)
    {
        int contentItemId = 0;
        int webPageItemId = 0;
        string treePath = "";
        string? channelName = null;

        try
        {
            var page = new ObjectQuery("cms.webpageitem")
                .WhereEquals("WebPageItemGUID", itemGuid)
                .FirstOrDefault();

            if (page != null)
            {
                webPageItemId = page.GetIntegerValue("WebPageItemID", 0);
                contentItemId = page.GetIntegerValue("WebPageItemContentItemID", 0);
                treePath = page.GetStringValue("WebPageItemTreePath", "");

                int channelId = page.GetIntegerValue("WebPageItemWebsiteChannelID", 0);
                if (channelId > 0)
                {
                    if (ChannelNameCache.TryGetValue(channelId, out var cachedCh))
                    {
                        channelName = cachedCh;
                    }
                    else
                    {
                        var websiteChannel = new ObjectQuery("cms.websitechannel").WhereEquals("WebsiteChannelID", channelId).FirstOrDefault();
                        if (websiteChannel != null)
                        {
                            int cId = websiteChannel.GetIntegerValue("WebsiteChannelChannelID", 0);
                            var channel = new ObjectQuery("cms.channel").WhereEquals("ChannelID", cId).FirstOrDefault();
                            if (channel != null)
                            {
                                channelName = channel.GetStringValue("ChannelName", null);
                                if (!string.IsNullOrEmpty(channelName))
                                {
                                    ChannelNameCache[channelId] = channelName;
                                }
                            }
                        }
                    }
                }
            }

            if (contentItemId == 0)
            {
                var cItem = new ObjectQuery("cms.contentitem")
                    .WhereEquals("ContentItemGUID", itemGuid)
                    .FirstOrDefault();
                if (cItem != null)
                    contentItemId = cItem.GetIntegerValue("ContentItemID", 0);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "ArticleIndex: failed initial metadata lookup for {Guid}", itemGuid);
        }

        if (contentItemId == 0) return null;

        var query = new ContentItemQueryBuilder()
           .ForContentType("ETG.Article", cfg =>
           {
               if (!string.IsNullOrEmpty(channelName))
               {
                   cfg.ForWebsite(channelName);
               }
               cfg.Where(w => w.WhereEquals("ContentItemID", contentItemId))
                  .WithLinkedItems(2)
                  .TopN(1);
           });

        var results = await queryExecutor.GetMappedWebPageResult<ETG.Core.Content.Article>(query, BackgroundQueryOptions);
        var article = results.FirstOrDefault();
        if (article is null) return null;

        using var scope = serviceProvider.CreateScope();
        string articleUrl = await ResolveArticleUrlAsync(article, webPageItemId, treePath, scope.ServiceProvider);

        string imageUrl = await ResolveHeroImageUrlAsync(article);

        var destinationIds = article.ArticleDestinations?.Select(d => d.WebPageGuid).ToList() ?? new List<Guid>();
        var destinationNames = OmniResolveGuids(destinationIds);

        var categoryIds = article.ArticleCategories?.ToList() ?? new List<Guid>();
        var categoryNames = OmniResolveGuids(categoryIds);

        var experienceIds = article.ArticleExperiences?.Select(e => e.WebPageGuid).ToList() ?? new List<Guid>();
        var experienceNames = OmniResolveGuids(experienceIds);

        var authorName = ResolveAuthorNames(article.ArticleAuthor);
        long dateTimestamp = article.ArticleDate != default
            ? new DateTimeOffset(DateTime.SpecifyKind(article.ArticleDate, DateTimeKind.Utc)).ToUnixTimeSeconds()
            : 0;

        return [new JObject
        {
            [FIELD_TITLE]          = article.ArticleTitle ?? article.DocumentName ?? "",
            [FIELD_SUMMARY]        = article.ArticleSummary ?? "",
            [FIELD_URL]            = articleUrl,
            [FIELD_IMAGE]          = imageUrl.Imgixify(),
            [FIELD_IMAGE_ALT]      = !string.IsNullOrWhiteSpace(article.ArticleHeroImageAltTag)
                                        ? article.ArticleHeroImageAltTag.Trim()
                                        : (article.ArticleTitle ?? article.DocumentName ?? ""),
            [FIELD_DATE]           = article.ArticleDate.ToString("o"),
            [FIELD_DATE_TIMESTAMP] = dateTimestamp,
            [FIELD_AUTHOR]         = authorName,
            [FIELD_DESTINATION]    = new JArray(destinationNames),
            [FIELD_CATEGORY]       = new JArray(categoryNames),
            [FIELD_EXPERIENCE]     = new JArray(experienceNames)
        }];
    }

    private async Task<string> ResolveHeroImageUrlAsync(ETG.Core.Content.Article article)
    {
        var heroItem = article.ArticleHeroImage?.FirstOrDefault();
        if (heroItem == null) return string.Empty;

        MediaFile? heroMediaFile = heroItem switch
        {
            MediaFile mf => mf,
            ETG.Image img => img.ImageFilePath?.OfType<MediaFile>().FirstOrDefault()
                          ?? img.ImageFilePath?.FirstOrDefault() as MediaFile,
            _ => null
        };

        var asset = heroMediaFile?.LegacyMediaFileAsset;
        if (asset != null)
        {
            if (!string.IsNullOrWhiteSpace(asset.Url))
                return asset.Url.TrimStart('~');
            if (asset.Metadata != null)
                return $"/getContentAsset/{asset.Metadata.Identifier}/{asset.Metadata.Name}";
        }
        else if (heroItem is not MediaFile)
        {
            var heroGuid = (heroItem as IContentItemFieldsSource)?.SystemFields?.ContentItemGUID ?? Guid.Empty;
            if (heroGuid != Guid.Empty)
            {
                try
                {
                    var imgQuery = new ContentItemQueryBuilder()
                        .ForContentType("ETG.Image", cfg => cfg.Where(w => w.WhereEquals("ContentItemGUID", heroGuid)).WithLinkedItems(1).TopN(1));
                    var imgResults = await queryExecutor.GetMappedWebPageResult<ETG.Image>(imgQuery, BackgroundQueryOptions);
                    var img = imgResults.FirstOrDefault();
                    var mf = img?.ImageFilePath?.OfType<MediaFile>().FirstOrDefault() ?? img?.ImageFilePath?.FirstOrDefault() as MediaFile;
                    var a = mf?.LegacyMediaFileAsset;
                    if (a != null)
                    {
                        return !string.IsNullOrWhiteSpace(a.Url)
                            ? a.Url.TrimStart('~')
                            : (a.Metadata != null ? $"/getContentAsset/{a.Metadata.Identifier}/{a.Metadata.Name}" : string.Empty);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "ArticleIndex: failed resolving ETG.Image hero asset {Guid}", heroGuid);
                }
            }
        }

        return string.Empty;
    }

    private async Task<string> ResolveArticleUrlAsync(
        ETG.Core.Content.Article article,
        int webPageItemId,
        string treePath,
        IServiceProvider scopedServices)
    {
        string articleUrl = string.Empty;

        try
        {
            var urlRetriever = scopedServices.GetService<IWebPageUrlRetriever>();
            if (urlRetriever != null)
            {
                var webPageUrl = await urlRetriever.Retrieve(article);
                if (webPageUrl != null && !string.IsNullOrWhiteSpace(webPageUrl.RelativePath))
                {
                    articleUrl = webPageUrl.RelativePath;
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "ArticleIndex: failed to resolve URL via IWebPageUrlRetriever for Article {Title}", article.ArticleTitle);
        }

        if (string.IsNullOrWhiteSpace(articleUrl) && webPageItemId > 0)
        {
            articleUrl = GetUrlFromUrlPathTable(webPageItemId);
        }

        articleUrl = articleUrl.TrimStart('~');

        if (string.IsNullOrWhiteSpace(articleUrl))
        {
            var treeSegments = treePath.Trim('/').Split('/')
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToArray();

            if (treeSegments.Length >= 2)
            {
                var rootSegment = treeSegments[0].ToLowerInvariant();
                var treeSlug = CleanSlug(treeSegments[^1]);
                if (!string.IsNullOrWhiteSpace(rootSegment) && !string.IsNullOrWhiteSpace(treeSlug))
                {
                    articleUrl = $"/{rootSegment}/{treeSlug}";
                }
            }
            else if (treeSegments.Length == 1)
            {
                articleUrl = $"/{CleanSlug(treeSegments[0])}";
            }
        }
        else if (!articleUrl.StartsWith("/"))
        {
            articleUrl = "/" + articleUrl;
        }

        return articleUrl.ToLowerInvariant();
    }

    private string GetUrlFromUrlPathTable(int webPageItemId)
    {
        try
        {
            var urlPathRecord = new ObjectQuery("cms.webpageurlpath")
                .WhereEquals("WebPageUrlPathWebPageItemID", webPageItemId)
                .WhereTrue("WebPageUrlPathIsLatest")
                .OrderByDescending("WebPageUrlPathIsDraft")
                .FirstOrDefault();

            if (urlPathRecord == null) return string.Empty;

            string path = urlPathRecord.GetStringValue("WebPageUrlPath", "");
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;

            if (path.StartsWith("en/", StringComparison.OrdinalIgnoreCase))
                path = path.Substring(3);

            return path.TrimStart('~').Trim('/');
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "GetUrlFromUrlPathTable failed for WebPageItemID: {WebPageItemID}", webPageItemId);
            return string.Empty;
        }
    }

    private string ResolveAuthorNames(IEnumerable<Guid>? guids)
    {
        var guidArray = guids?.Where(g => g != Guid.Empty).Distinct().ToArray();
        if (guidArray == null || guidArray.Length == 0) return string.Empty;

        try
        {
            var authors = ArticleAuthorInfo.Provider.Get()
                .WhereIn(nameof(ArticleAuthorInfo.ArticleAuthorGuid), guidArray)
                .ToList()
                .Select(a => a.ArticleAuthorFullName?.Trim())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct()
                .ToList();

            return string.Join(" and ", authors);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "ArticleIndex: failed to resolve ArticleAuthor names");
            return string.Empty;
        }
    }

    private string CleanSlug(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug)) return "";
        return Regex.Replace(slug, @"-[a-z0-9]{8}$", "", RegexOptions.IgnoreCase).ToLowerInvariant().Trim();
    }

    private List<string> OmniResolveGuids(List<Guid> guids)
    {
        if (guids == null || !guids.Any()) return new List<string>();

        var names = new List<string>();
        var uncachedGuids = new List<Guid>();

        foreach (var guid in guids)
        {
            if (GuidNameCache.TryGetValue(guid, out var cachedName))
            {
                if (!string.IsNullOrWhiteSpace(cachedName))
                    names.Add(cachedName);
            }
            else
            {
                uncachedGuids.Add(guid);
            }
        }

        if (!uncachedGuids.Any())
            return names.Distinct().ToList();

        try
        {
            var pages = new ObjectQuery("cms.webpageitem")
                .WhereIn("WebPageItemGUID", uncachedGuids.ToArray()).ToList();

            foreach (var page in pages)
            {
                var guid = page.GetGuidValue("WebPageItemGUID", Guid.Empty);
                var clean = CleanName(page.GetStringValue("WebPageItemName", ""));
                if (guid != Guid.Empty && !string.IsNullOrWhiteSpace(clean))
                {
                    GuidNameCache[guid] = clean;
                    names.Add(clean);
                    uncachedGuids.Remove(guid);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "ArticleIndex: failed resolving cms.webpageitem GUIDs");
        }

        if (uncachedGuids.Any())
        {
            try
            {
                var items = new ObjectQuery("cms.contentitem")
                    .WhereIn("ContentItemGUID", uncachedGuids.ToArray()).ToList();

                foreach (var item in items)
                {
                    var guid = item.GetGuidValue("ContentItemGUID", Guid.Empty);
                    var clean = CleanName(item.GetStringValue("ContentItemName", ""));
                    if (guid != Guid.Empty && !string.IsNullOrWhiteSpace(clean))
                    {
                        GuidNameCache[guid] = clean;
                        names.Add(clean);
                        uncachedGuids.Remove(guid);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "ArticleIndex: failed resolving cms.contentitem GUIDs");
            }
        }

        if (uncachedGuids.Any())
        {
            try
            {
                var tags = new ObjectQuery("cms.taxonomytag")
                    .WhereIn("TagGUID", uncachedGuids.ToArray()).ToList();

                foreach (var tag in tags)
                {
                    var guid = tag.GetGuidValue("TagGUID", Guid.Empty);
                    var clean = CleanName(tag.GetStringValue("TagTitle", ""));
                    if (guid != Guid.Empty && !string.IsNullOrWhiteSpace(clean))
                    {
                        GuidNameCache[guid] = clean;
                        names.Add(clean);
                        uncachedGuids.Remove(guid);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "ArticleIndex: failed resolving cms.taxonomytag GUIDs");
            }
        }

        if (uncachedGuids.Any())
        {
            try
            {
                var categories = ArticleCategoryInfo.Provider.Get()
                    .WhereIn(nameof(ArticleCategoryInfo.ArticleCategoryGuid), uncachedGuids.ToArray())
                    .ToList();

                foreach (var category in categories)
                {
                    var g = category.ArticleCategoryGuid;
                    var clean = CleanName(category.ArticleCategoryName ?? "");
                    if (g != Guid.Empty && !string.IsNullOrWhiteSpace(clean))
                    {
                        GuidNameCache[g] = clean;
                        names.Add(clean);
                        uncachedGuids.Remove(g);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "ArticleIndex: failed to resolve ArticleCategory via provider");
            }
        }

        return names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
    }

    private string CleanName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        if (Guid.TryParse(name, out _)) return "";

        var match = Regex.Match(name, @"^(.+?)-[a-z0-9]{8}$");
        if (match.Success) return match.Groups[1].Value.Replace("_", " ").Trim();

        return name.Trim();
    }

    public override Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventReusableItemModel changedItem) =>
        Task.FromResult<IEnumerable<IIndexEventItemModel>>([]);
}