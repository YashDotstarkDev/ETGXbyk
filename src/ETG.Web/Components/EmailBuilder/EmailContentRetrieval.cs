using CMS.ContentEngine;
using CMS.Core;
using CMS.DataEngine;
using CMS.Websites;

using Kentico.Content.Web.Mvc;

namespace ETG.Web.Components.EmailBuilder;

public static class EmailContentRetrieval
{
    public const string LanguageName = "en-AU";

    public const string WebsiteChannelName = "ETG";

    public static RetrieveContentParameters Content => new()
    {
        LanguageName = LanguageName,
        IsForPreview = false
    };

    public static RetrievePagesParameters Pages => new()
    {
        LanguageName = LanguageName,
        IsForPreview = false,
        ChannelName = WebsiteChannelName
    };

    private static readonly Lazy<Uri?> siteBaseUri = new(LoadSiteBaseUri, LazyThreadSafetyMode.PublicationOnly);

    public static Uri? SiteBaseUri => siteBaseUri.Value;

    public static string MediaUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        url = url.Trim();

        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return url;
        }

        string imgix = url.Imgixify();
        if (imgix.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            return imgix;
        }

        string path = url.TrimStart('~');
        if (!path.StartsWith('/'))
        {
            path = "/" + path;
        }

        return SiteBaseUri is null ? path : new Uri(SiteBaseUri, path).AbsoluteUri;
    }

    public static string MediaUrl(string? url, int width, int height)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        string cropped = url.Trim().Imgixify(width * 2, height * 2);
        return cropped.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? cropped
            : MediaUrl(url);
    }

    private static Uri? LoadSiteBaseUri()
    {
        var channel = Service.Resolve<IInfoProvider<ChannelInfo>>()
            .Get()
            .WhereEquals(nameof(ChannelInfo.ChannelName), WebsiteChannelName)
            .TopN(1)
            .FirstOrDefault();

        if (channel is null)
        {
            return null;
        }

        var website = Service.Resolve<IInfoProvider<WebsiteChannelInfo>>()
            .Get()
            .WhereEquals(nameof(WebsiteChannelInfo.WebsiteChannelChannelID), channel.ChannelID)
            .TopN(1)
            .FirstOrDefault();

        string domain = website?.WebsiteChannelDomain?.Trim().TrimEnd('/') ?? string.Empty;
        if (string.IsNullOrEmpty(domain))
        {
            return null;
        }

        if (!domain.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            domain = "https://" + domain;
        }

        return Uri.TryCreate(domain + "/", UriKind.Absolute, out var uri) ? uri : null;
    }
}
