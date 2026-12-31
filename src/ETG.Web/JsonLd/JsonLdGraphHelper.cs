using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ETG.Web.Infrastructure;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ETG.Web.JsonLd;

public static class JsonLdGraphHelper
{
    private const string GraphKey = "ETG.JsonLd.GraphNodes";
    private const string FaqKey = "ETG.JsonLd.FaqItems";
    private const string OverrideFaqKey = "ETG.JsonLd.OverrideFaqItems";
    private const string MetaKey = "ETG.JsonLd.PageMeta";
    private const string PackageKey = "ETG.JsonLd.PackageItems";
    private static readonly HttpClient YouTubeHttpClient = new() { Timeout = TimeSpan.FromSeconds(3) };

    public record YouTubeVideoMeta(string? Title, string? Description, string? UploadDate, string? Duration, string? ThumbnailUrl);

    public static async Task<YouTubeVideoMeta> GetYouTubeMetadataAsync(HttpContext? context, string? youtubeId)
    {
        if (string.IsNullOrWhiteSpace(youtubeId))
            return new YouTubeVideoMeta(null, null, null, null, null);

        var id = youtubeId.Trim();
        string? apiKey = null;
        var mediator = context?.RequestServices.GetService<IMediator>();
        if (mediator != null)
        {
            try
            {
                var settings = await mediator.Send(new WebsiteSettingsQuery());
                apiKey = settings?.GlobalContent?.YouTubeApiKey;
            }
            catch { }
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            var config = context?.RequestServices.GetService<IConfiguration>();
            apiKey = config?["YouTube:ApiKey"];
        }

        var keyHash = string.IsNullOrWhiteSpace(apiKey) ? "nokey" : apiKey.Trim().GetHashCode().ToString();
        var cache = context?.RequestServices.GetService<IMemoryCache>();
        var cacheKey = $"youtube_meta_{id}_{keyHash}";

        if (cache != null && cache.TryGetValue(cacheKey, out YouTubeVideoMeta? cached) && cached != null)
            return cached;

        var baseUrl = context != null ? $"{context.Request.Scheme}://{context.Request.Host}/" : null;

        YouTubeVideoMeta result = !string.IsNullOrWhiteSpace(apiKey)
            ? await FetchFromYouTubeApiAsync(id, apiKey.Trim(), baseUrl)
            : new YouTubeVideoMeta(null, null, null, null, null);

        if (string.IsNullOrWhiteSpace(result.Title) || string.IsNullOrWhiteSpace(result.Duration))
        {
            var fallback = await FetchFromYouTubePublicAsync(id);
            result = new YouTubeVideoMeta(
                !string.IsNullOrWhiteSpace(result.Title) ? result.Title : fallback.Title,
                !string.IsNullOrWhiteSpace(result.Description) ? result.Description : fallback.Description,
                !string.IsNullOrWhiteSpace(result.UploadDate) ? result.UploadDate : fallback.UploadDate,
                !string.IsNullOrWhiteSpace(result.Duration) ? result.Duration : fallback.Duration,
                !string.IsNullOrWhiteSpace(result.ThumbnailUrl) ? result.ThumbnailUrl : fallback.ThumbnailUrl);
        }

        if (cache != null && (!string.IsNullOrWhiteSpace(result.Title) || !string.IsNullOrWhiteSpace(result.UploadDate)))
        {
            var ttl = !string.IsNullOrWhiteSpace(result.Duration) ? TimeSpan.FromHours(24) : TimeSpan.FromMinutes(5);
            cache.Set(cacheKey, result, ttl);
        }

        return result;
    }

    private static async Task<YouTubeVideoMeta> FetchFromYouTubeApiAsync(string id, string apiKey, string? refererUrl)
    {
        try
        {
            var url = $"https://www.googleapis.com/youtube/v3/videos?part=snippet,contentDetails&id={Uri.EscapeDataString(id)}&key={Uri.EscapeDataString(apiKey)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(refererUrl) && Uri.TryCreate(refererUrl, UriKind.Absolute, out var refUri))
            {
                req.Headers.Referrer = refUri;
            }
            using var resp = await YouTubeHttpClient.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("items", out var items) || items.GetArrayLength() == 0)
                return new YouTubeVideoMeta(null, null, null, null, null);

            var item = items[0];
            string? title = null, desc = null, uploadDate = null, duration = null, thumbUrl = null;
            if (item.TryGetProperty("snippet", out var snippet))
            {
                title = snippet.TryGetProperty("title", out var t) ? t.GetString() : null;
                desc = snippet.TryGetProperty("description", out var d) ? d.GetString() : null;
                uploadDate = snippet.TryGetProperty("publishedAt", out var p) ? p.GetString() : null;
                if (snippet.TryGetProperty("thumbnails", out var thumbs))
                {
                    foreach (var key in new[] { "high", "medium", "default" })
                    {
                        if (thumbs.TryGetProperty(key, out var th) && th.TryGetProperty("url", out var u) && !string.IsNullOrWhiteSpace(u.GetString()))
                        {
                            thumbUrl = u.GetString();
                            break;
                        }
                    }
                }
            }
            if (item.TryGetProperty("contentDetails", out var details))
            {
                duration = details.TryGetProperty("duration", out var dur) ? dur.GetString() : null;
            }
            return new YouTubeVideoMeta(title, desc, uploadDate, duration, thumbUrl);
        }
        catch
        {
            return new YouTubeVideoMeta(null, null, null, null, null);
        }
    }

    private static async Task<YouTubeVideoMeta> FetchFromYouTubePublicAsync(string id)
    {
        string? title = null, desc = null, uploadDate = null, duration = null, thumbUrl = null;

        try
        {
            var oembedUrl = $"https://www.youtube.com/oembed?url=https://www.youtube.com/watch?v={Uri.EscapeDataString(id)}&format=json";
            var oembedJson = await YouTubeHttpClient.GetStringAsync(oembedUrl);
            using var doc = JsonDocument.Parse(oembedJson);
            if (doc.RootElement.TryGetProperty("title", out var t))
                title = t.GetString();
            if (doc.RootElement.TryGetProperty("thumbnail_url", out var th))
                thumbUrl = th.GetString();
        }
        catch { }

        try
        {
            var watchUrl = $"https://www.youtube.com/watch?v={Uri.EscapeDataString(id)}";
            var html = await YouTubeHttpClient.GetStringAsync(watchUrl);
            uploadDate = ExtractMetaContent(html, "itemprop", "uploadDate");
            duration = ExtractMetaContent(html, "itemprop", "duration");
            desc = ExtractMetaContent(html, "name", "description") ?? ExtractMetaContent(html, "property", "og:description");
            if (string.IsNullOrWhiteSpace(title))
                title = ExtractMetaContent(html, "property", "og:title");
            if (string.IsNullOrWhiteSpace(thumbUrl))
                thumbUrl = ExtractMetaContent(html, "property", "og:image");
        }
        catch { }

        return new YouTubeVideoMeta(title, desc, uploadDate, duration, thumbUrl);
    }

    private static string? ExtractMetaContent(string html, string attrName, string attrVal)
    {
        var pattern = $@"<meta\s+[^>]*{attrName}=[""']{Regex.Escape(attrVal)}[""'][^>]*content=[""']([^""']*)[""']|<meta\s+[^>]*content=[""']([^""']*)[""'][^>]*{attrName}=[""']{Regex.Escape(attrVal)}[""']";
        var m = Regex.Match(html, pattern, RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var val = !string.IsNullOrEmpty(m.Groups[1].Value) ? m.Groups[1].Value : m.Groups[2].Value;
        return string.IsNullOrWhiteSpace(val) ? null : WebUtility.HtmlDecode(val).Trim();
    }

    public static void AddPackageItem(HttpContext? context, string? name, string? url)
    {
        if (context == null || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
            return;

        if (context.Items[PackageKey] is not List<(string Name, string Url)> packages)
        {
            packages = new List<(string, string)>();
            context.Items[PackageKey] = packages;
        }

        var cleanName = name.Trim();
        var cleanUrl = url.Trim();
        if (!packages.Any(p => string.Equals(p.Url, cleanUrl, StringComparison.OrdinalIgnoreCase)))
        {
            packages.Add((cleanName, cleanUrl));
        }
    }

    public static void AddFaqsFromJsonSchema(HttpContext? context, string? rawSchema)
    {
        if (context == null || string.IsNullOrWhiteSpace(rawSchema)) return;

        var pattern = @"<script\b[^>]*>([\s\S]*?)</script\s*>";
        var options = RegexOptions.IgnoreCase;
        var blocks = Regex.Matches(rawSchema, pattern, options)
            .Select(m => m.Groups[1].Value)
            .Append(Regex.Replace(rawSchema, pattern, "", options))
            .Where(b => !string.IsNullOrWhiteSpace(b));

        var extracted = new List<(string Question, string Answer)>();

        foreach (var block in blocks)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(block);
                ExtractFaqsFromElement(doc.RootElement, extracted);
            }
            catch (System.Text.Json.JsonException)
            {
                // Ignore invalid JSON blocks
            }
        }

        if (extracted.Any())
        {
            context.Items[OverrideFaqKey] = extracted;
        }
    }

    private static void ExtractFaqsFromElement(System.Text.Json.JsonElement el, List<(string Question, string Answer)> target)
    {
        if (el.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
                ExtractFaqsFromElement(item, target);
            return;
        }

        if (el.ValueKind != System.Text.Json.JsonValueKind.Object) return;

        if (el.TryGetProperty("@graph", out var graphEl))
        {
            ExtractFaqsFromElement(graphEl, target);
        }

        if (el.TryGetProperty("mainEntity", out var mainEl) && mainEl.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var qEl in mainEl.EnumerateArray())
            {
                var q = qEl.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
                string? a = null;
                if (qEl.TryGetProperty("acceptedAnswer", out var ansEl) && ansEl.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    ansEl.TryGetProperty("text", out var textEl))
                {
                    a = textEl.GetString();
                }

                var cleanQ = CleanFaqText(q);
                var cleanA = CleanFaqText(a);
                if (!string.IsNullOrWhiteSpace(cleanQ) && !string.IsNullOrWhiteSpace(cleanA) &&
                    !target.Any(f => string.Equals(f.Question, cleanQ, StringComparison.OrdinalIgnoreCase)))
                {
                    target.Add((cleanQ, cleanA));
                }
            }
        }
    }

    private static string CleanFaqText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(value, "<.*?>", " ")), @"\s+", " ").Trim();
    }

    private static string? StripImageQueryParams(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var trimmed = url.Trim();
        var queryIndex = trimmed.IndexOf('?');
        return queryIndex >= 0 ? trimmed[..queryIndex] : trimmed;
    }

    public static void SetPageMeta(HttpContext? context, string? name = null, string? description = null, string? primaryImageUrl = null, string? mainEntityId = null, string? pageType = null, string? aboutName = null)
    {
        if (context == null) return;

        var cleanImageUrl = StripImageQueryParams(primaryImageUrl);
        var existing = context.Items[MetaKey] as (string? Name, string? Description, string? Image, string? MainEntityId, string? PageType, string? AboutName)?;
        context.Items[MetaKey] = (
            !string.IsNullOrWhiteSpace(name) ? name.Trim() : existing?.Name,
            !string.IsNullOrWhiteSpace(description) ? description.Trim() : existing?.Description,
            !string.IsNullOrWhiteSpace(cleanImageUrl) ? cleanImageUrl : existing?.Image,
            !string.IsNullOrWhiteSpace(mainEntityId) ? mainEntityId.Trim() : existing?.MainEntityId,
            !string.IsNullOrWhiteSpace(pageType) ? pageType.Trim() : existing?.PageType,
            !string.IsNullOrWhiteSpace(aboutName) ? aboutName.Trim() : existing?.AboutName
        );
    }

    public static void AddNode(HttpContext? context, Dictionary<string, object?> node)
    {
        if (context == null || node == null) return;

        if (node.TryGetValue("image", out var imageObj) && imageObj is string imageUrl && !string.IsNullOrWhiteSpace(imageUrl))
        {
            node["image"] = StripImageQueryParams(imageUrl);
        }

        if (context.Items[GraphKey] is not List<Dictionary<string, object?>> nodes)
        {
            nodes = new List<Dictionary<string, object?>>();
            context.Items[GraphKey] = nodes;
        }

        nodes.Add(node);
    }

    public static void TrySetNewsArticleDateFromHtml(HttpContext? context, string? html)
    {
        if (context == null || string.IsNullOrWhiteSpace(html)) return;

        if (context.Items[GraphKey] is not List<Dictionary<string, object?>> nodes) return;

        var newsArticle = nodes.FirstOrDefault(n => Equals(n.GetValueOrDefault("@type"), "NewsArticle"));
        if (newsArticle == null) return;

        if (newsArticle.TryGetValue("datePublished", out var existing) && existing is string existingStr && !string.IsNullOrWhiteSpace(existingStr))
        {
            return;
        }

        var culture = CultureInfo.GetCultureInfo("en-AU");
        var paragraphs = Regex.Matches(html, @"<p\b[^>]*>([\s\S]*?)</p\s*>", RegexOptions.IgnoreCase);
        IEnumerable<string> candidates = paragraphs.Count > 0
            ? paragraphs.Cast<Match>().Select(m => m.Groups[1].Value)
            : new[] { html };

        foreach (var rawCandidate in candidates)
        {
            var plain = Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(rawCandidate, "<.*?>", " ")), @"\s+", " ").Trim();
            if (string.IsNullOrWhiteSpace(plain)) continue;

            var normalized = Regex.Replace(plain, @"\b(\d{1,2})(?:st|nd|rd|th)\b", "$1", RegexOptions.IgnoreCase);

            if (DateTime.TryParse(normalized, culture, DateTimeStyles.AllowWhiteSpaces, out var directDate))
            {
                newsArticle["datePublished"] = directDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return;
            }

            var dateMatch = Regex.Match(
                normalized,
                @"\b(?:\d{1,2}\s+(?:January|February|March|April|May|June|July|August|September|October|November|December|Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)\s+\d{4}|(?:January|February|March|April|May|June|July|August|September|October|November|December|Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)\s+\d{1,2},?\s+\d{4}|\d{4}-\d{2}-\d{2}|\d{1,2}/\d{1,2}/\d{4})\b",
                RegexOptions.IgnoreCase);

            if (dateMatch.Success && DateTime.TryParse(dateMatch.Value, culture, DateTimeStyles.AllowWhiteSpaces, out var matchedDate))
            {
                newsArticle["datePublished"] = matchedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return;
            }
        }
    }

    public static void AddFaq(HttpContext? context, string? question, string? answer)
    {
        if (context == null || string.IsNullOrWhiteSpace(question) || string.IsNullOrWhiteSpace(answer))
            return;

        if (context.Items[FaqKey] is not List<(string Question, string Answer)> faqs)
        {
            faqs = new List<(string, string)>();
            context.Items[FaqKey] = faqs;
        }

        var q = Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(question, "<.*?>", " ")), @"\s+", " ").Trim();
        var a = Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(answer, "<.*?>", " ")), @"\s+", " ").Trim();
        if (string.IsNullOrWhiteSpace(q) || string.IsNullOrWhiteSpace(a)) return;

        if (!faqs.Any(f => string.Equals(f.Question, q, StringComparison.OrdinalIgnoreCase)))
        {
            faqs.Add((q, a));
        }
    }

    public static Dictionary<string, object?> BuildGraph(HttpContext context)
    {
        var baseUrl = $"{context.Request.Scheme}://{context.Request.Host}";
        var pageUrl = $"{baseUrl}{context.Request.Path.Value}";
        var hasFaqs = context.Items[FaqKey] is List<(string Question, string Answer)> faqList && faqList.Any();

        var graph = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["@type"] = "WebSite",
                ["@id"] = $"{baseUrl}/#website",
                ["url"] = $"{baseUrl}/",
                ["name"] = "Entire Travel Group",
                ["inLanguage"] = "en-AU",
                ["publisher"] = new Dictionary<string, string> { ["@id"] = $"{baseUrl}/#organization" }
            },
            new()
            {
                ["@type"] = "TravelAgency",
                ["@id"] = $"{baseUrl}/#organization",
                ["name"] = "Entire Travel Group",
                ["legalName"] = "Entire Travel Group Pty Ltd",
                ["url"] = $"{baseUrl}/",
                ["logo"] = new Dictionary<string, string>
                {
                    ["@type"] = "ImageObject",
                    ["url"] = $"{baseUrl}/icons/apple-touch-icon.png"
                },
                ["image"] = $"{baseUrl}/icons/apple-touch-icon.png",
                ["telephone"] = "+61 2 9094 3322",
                ["address"] = new Dictionary<string, string>
                {
                    ["@type"] = "PostalAddress",
                    ["postOfficeBoxNumber"] = "PO Box 465",
                    ["addressLocality"] = "North Sydney",
                    ["addressRegion"] = "NSW",
                    ["postalCode"] = "2060",
                    ["addressCountry"] = "AU"
                },
                ["sameAs"] = new[]
                {
                    "https://www.facebook.com/entiretravelgroup/",
                    "https://www.instagram.com/entiretravelgroup/",
                    "https://www.youtube.com/channel/UCN9WAuajgbA1GNtLfoZ7Xzg"
                },
                ["openingHoursSpecification"] = new[]
                {
                    new Dictionary<string, object>
                    {
                        ["@type"] = "OpeningHoursSpecification",
                        ["dayOfWeek"] = new[]
                        {
                            "https://schema.org/Monday",
                            "https://schema.org/Tuesday",
                            "https://schema.org/Wednesday",
                            "https://schema.org/Thursday",
                            "https://schema.org/Friday"
                        },
                        ["opens"] = "08:00",
                        ["closes"] = "18:00"
                    }
                }
            }
        };

        var pageMeta = context.Items[MetaKey] as (string? Name, string? Description, string? Image, string? MainEntityId, string? PageType, string? AboutName)?;

        var webPage = new Dictionary<string, object?>
        {
            ["@type"] = !string.IsNullOrWhiteSpace(pageMeta?.PageType) ? pageMeta.Value.PageType : "WebPage",
            ["@id"] = $"{pageUrl}#webpage",
            ["url"] = pageUrl
        };

        if (!string.IsNullOrWhiteSpace(pageMeta?.Name))
        {
            webPage["name"] = pageMeta.Value.Name;
        }

        if (!string.IsNullOrWhiteSpace(pageMeta?.Description))
        {
            webPage["description"] = pageMeta.Value.Description;
        }

        webPage["inLanguage"] = "en-AU";
        webPage["isPartOf"] = new Dictionary<string, string> { ["@id"] = $"{baseUrl}/#website" };
        webPage["publisher"] = new Dictionary<string, string> { ["@id"] = $"{baseUrl}/#organization" };
        webPage["breadcrumb"] = new Dictionary<string, string> { ["@id"] = $"{pageUrl}#breadcrumb" };

        if (!string.IsNullOrWhiteSpace(pageMeta?.Image))
        {
            webPage["primaryImageOfPage"] = new Dictionary<string, string>
            {
                ["@type"] = "ImageObject",
                ["url"] = pageMeta.Value.Image
            };
        }

        if (!string.IsNullOrWhiteSpace(pageMeta?.AboutName))
        {
            webPage["about"] = new Dictionary<string, string>
            {
                ["@type"] = "TouristDestination",
                ["name"] = pageMeta.Value.AboutName
            };
        }

        if (!string.IsNullOrWhiteSpace(pageMeta?.MainEntityId))
        {
            webPage["mainEntity"] = new Dictionary<string, string> { ["@id"] = pageMeta.Value.MainEntityId };
        }
        else if (context.Items[PackageKey] is List<(string Name, string Url)> pkgList && pkgList.Any())
        {
            webPage["mainEntity"] = new Dictionary<string, string> { ["@id"] = $"{pageUrl}#packages" };
        }
        else if ((context.Items[OverrideFaqKey] as List<(string Question, string Answer)>)?.Any() == true ||
                 (context.Items[FaqKey] as List<(string Question, string Answer)>)?.Any() == true)
        {
            webPage["mainEntity"] = new Dictionary<string, string> { ["@id"] = $"{pageUrl}#faq" };
        }

        graph.Add(webPage);

        var nodes = context.Items[GraphKey] as List<Dictionary<string, object?>> ?? new List<Dictionary<string, object?>>();
        foreach (var node in nodes.Where(n => Equals(n.GetValueOrDefault("@type"), "NewsArticle")))
        {
            if (node.TryGetValue("datePublished", out var dp) && (dp is null || (dp is string dps && string.IsNullOrWhiteSpace(dps))))
            {
                node.Remove("datePublished");
            }
        }

        if (!string.IsNullOrWhiteSpace(pageMeta?.Description))
        {
            foreach (var n in nodes)
            {
                var nodeType = n.GetValueOrDefault("@type")?.ToString();
                if (nodeType == "BlogPosting" || nodeType == "NewsArticle")
                {
                    n["description"] = pageMeta.Value.Description;
                }
            }
        }
        var breadcrumbNodes = nodes.Where(n => Equals(n.GetValueOrDefault("@type"), "BreadcrumbList")).ToList();
        var videoNodes = nodes.Where(n => Equals(n.GetValueOrDefault("@type"), "VideoObject")).ToList();
        var otherNodes = nodes.Where(n => !Equals(n.GetValueOrDefault("@type"), "BreadcrumbList") && !Equals(n.GetValueOrDefault("@type"), "VideoObject")).ToList();

        graph.AddRange(otherNodes);

        if (context.Items[PackageKey] is List<(string Name, string Url)> packages && packages.Any())
        {
            graph.Add(new Dictionary<string, object?>
            {
                ["@type"] = "ItemList",
                ["@id"] = $"{pageUrl}#packages",
                ["numberOfItems"] = packages.Count,
                ["itemListElement"] = packages.Select((p, idx) => new Dictionary<string, object?>
                {
                    ["@type"] = "ListItem",
                    ["position"] = idx + 1,
                    ["name"] = p.Name,
                    ["url"] = p.Url
                }).ToList()
            });
        }

        if (breadcrumbNodes.Any())
        {
            graph.AddRange(breadcrumbNodes);
        }
        else
        {
            graph.Add(new Dictionary<string, object?>
            {
                ["@type"] = "BreadcrumbList",
                ["@id"] = $"{pageUrl}#breadcrumb",
                ["itemListElement"] = new[]
                {
                    new Dictionary<string, object?>
                    {
                        ["@type"] = "ListItem",
                        ["position"] = 1,
                        ["name"] = "Home",
                        ["item"] = $"{baseUrl}/"
                    }
                }
            });
        }

        if (videoNodes.Any())
        {
            var seenEmbedUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var videoIndex = 0;
            foreach (var v in videoNodes)
            {
                var embed = v.GetValueOrDefault("embedUrl")?.ToString();
                if (!string.IsNullOrWhiteSpace(embed) && !seenEmbedUrls.Add(embed))
                    continue;

                videoIndex++;
                v["@id"] = videoIndex == 1 ? $"{pageUrl}#video" : $"{pageUrl}#video-{videoIndex}";
                graph.Add(v);
            }
        }

        var activeFaqs = context.Items[FaqKey] as List<(string Question, string Answer)>;
        if (activeFaqs == null || !activeFaqs.Any())
        {
            activeFaqs = context.Items[OverrideFaqKey] as List<(string Question, string Answer)>;
        }

        if (activeFaqs != null && activeFaqs.Any())
        {
            graph.Add(new Dictionary<string, object?>
            {
                ["@type"] = "FAQPage",
                ["@id"] = $"{pageUrl}#faq",
                ["isPartOf"] = new Dictionary<string, string> { ["@id"] = $"{pageUrl}#webpage" },
                ["mainEntity"] = activeFaqs.Select(f => new Dictionary<string, object?>
                {
                    ["@type"] = "Question",
                    ["name"] = f.Question,
                    ["acceptedAnswer"] = new Dictionary<string, object?>
                    {
                        ["@type"] = "Answer",
                        ["text"] = f.Answer
                    }
                }).ToList()
            });
        }

        return new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@graph"] = graph
        };
    }
}
