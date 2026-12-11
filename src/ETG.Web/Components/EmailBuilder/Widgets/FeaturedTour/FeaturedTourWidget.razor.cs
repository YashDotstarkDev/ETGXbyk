using CMS.Base;
using CMS.ContentEngine;
using CMS.Websites;
using ETG.Core.Content;
using ETG.Web.Components.EmailBuilder.Widgets.FeaturedTour;
using Kentico.Components.Web.Mvc.FormComponents;
using Kentico.Content.Web.Mvc;
using Kentico.EmailBuilder.Web.Mvc;
using Kentico.Forms.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Websites.FormAnnotations;
using Microsoft.AspNetCore.Components;
using System.Reflection;
using System.Text.RegularExpressions;

[assembly: RegisterEmailWidget(
    identifier: FeaturedTourWidget.IDENTIFIER,
    name: FeaturedTourWidget.NAME,
    componentType: typeof(FeaturedTourWidget),
    PropertiesType = typeof(FeaturedTourWidgetProperties),
    IconClass = "icon-cogwheel-square",
    Description = "Featured tour with image, details, inclusions, and pricing.")]

namespace ETG.Web.Components.EmailBuilder.Widgets.FeaturedTour;

public partial class FeaturedTourWidget : ComponentBase
{
    public const string IDENTIFIER = "ETG.Web.EmailWidget.FeaturedTour";
    public const string NAME = "Featured Tour";

    [Inject]
    private IContentRetriever ContentRetriever { get; set; } = default!;

    [Inject]
    private IContentQueryExecutor Executor { get; set; } = default!;

    [Inject]
    private IWebPageUrlRetriever UrlRetriever { get; set; } = default!;

    [Parameter]
    public FeaturedTourWidgetProperties Properties { get; set; } = new();

    protected FeaturedTourWidgetModel Model { get; set; } = new();

    public override Task SetParametersAsync(ParameterView parameters) =>
        ContextUtils.PropagateCurrent(async () => await base.SetParametersAsync(parameters))();

    protected override async Task OnInitializedAsync()
    {
        var imageGuid = Properties.image?.FirstOrDefault()?.Identifier ?? Guid.Empty;

        string imageUrl = string.Empty;
        if (imageGuid != Guid.Empty)
        {
            var files = await ContentRetriever.RetrieveContentByGuids<MediaFile>(new[] { imageGuid }, EmailContentRetrieval.Content);
            var mediaFile = files.FirstOrDefault();
            imageUrl = EmailContentRetrieval.MediaUrl(mediaFile?.LegacyMediaFileAsset?.Url);
        }

        var selectedInclusions = new List<string>();
        if (Properties.includeMeals) selectedInclusions.Add("Meals");
        if (Properties.includeFlights) selectedInclusions.Add("Flights");
        if (Properties.includeAccommodation) selectedInclusions.Add("Accommodation");
        if (Properties.includeTransfer) selectedInclusions.Add("Transfer");

        var experienceItems = await LoadExperiencesAsync();
        var travelStyleItems = await LoadTravelStylesAsync();

        Model = new FeaturedTourWidgetModel
        {
            heading = Properties.heading,
            image = imageUrl,
            title = Properties.title,
            copy = Properties.copy,
            nights = Properties.nights,
            inclusions = selectedInclusions.Count > 0
                ? string.Join(",", selectedInclusions)
                : Properties.inclusions,
            price = Properties.price,
            departure = Properties.departure,
            hasPeaceOfMind = Properties.hasPeaceOfMind,
            experiences = experienceItems,
            tourstyles = travelStyleItems,
            cruiseType = Properties.cruiseType,
            ctaUrl = Properties.ctaUrl,
            ctaCopy = Properties.ctaCopy
        };
    }

    private async Task<List<FeaturedTourExperienceItem>> LoadExperiencesAsync()
    {
        var guids = Properties.experiences?
            .Where(x => x is not null && x.WebPageGuid != Guid.Empty)
            .Select(x => x.WebPageGuid)
            .Distinct()
            .ToArray() ?? [];

        if (guids.Length == 0)
        {
            return [];
        }

        var pageParams = new RetrievePagesParameters
        {
            LanguageName = EmailContentRetrieval.LanguageName,
            IsForPreview = false,
            ChannelName = EmailContentRetrieval.WebsiteChannelName,
            LinkedItemsMaxLevel = 2
        };

        var pages = (await ContentRetriever.RetrievePagesByGuids<Experience>(guids, pageParams))?.ToList() ?? [];
        var byGuid = pages.ToDictionary(p => p.SystemFields.WebPageItemGUID);

        var items = new List<FeaturedTourExperienceItem>();
        foreach (var guid in guids)
        {
            if (!byGuid.TryGetValue(guid, out var page))
            {
                continue;
            }

            var mediaFile = page.ExperienceHeroImage?.OfType<MediaFile>().FirstOrDefault();
            var heroUrl = EmailContentRetrieval.MediaUrl(mediaFile?.LegacyMediaFileAsset?.Url, 292, 165);
            var pageUrl = await UrlRetriever.Retrieve(page);
            var heading = !string.IsNullOrWhiteSpace(page.ExperienceHeading)
                ? Regex.Replace(page.ExperienceHeading, "<.*?>", string.Empty).Trim()
                : page.ExperienceName ?? string.Empty;

            items.Add(new FeaturedTourExperienceItem
            {
                WebPageGuid = guid,
                Heading = heading,
                HeroImageUrl = heroUrl,
                Description = page.ExperienceSummary ?? string.Empty,
                Url = ResolveAbsoluteUrl(pageUrl?.RelativePath)
            });
        }

        return items;
    }

    private async Task<List<FeaturedTourTravelStyleItem>> LoadTravelStylesAsync()
    {
        var guids = Properties.tourstyles?
            .Where(x => x is not null && x.WebPageGuid != Guid.Empty)
            .Select(x => x.WebPageGuid)
            .Distinct()
            .ToArray() ?? [];

        if (guids.Length == 0)
        {
            return [];
        }

        var query = new ContentItemQueryBuilder()
            .ForContentTypes(c => c
                .OfReusableSchema(IMetaDataSchema.REUSABLE_FIELD_SCHEMA_NAME)
                .ForWebsite(EmailContentRetrieval.WebsiteChannelName, includeUrlPath: true)
                .WithLinkedItems(2))
            .Parameters(p => p
                .Where(w => w.WhereIn(nameof(WebPageFields.WebPageItemGUID), guids)))
            .InLanguage(EmailContentRetrieval.LanguageName);

        var pages = (await Executor.GetMappedWebPageResult<IWebPageFieldsSource>(query))?.ToList() ?? [];
        var byGuid = pages.ToDictionary(p => p.SystemFields.WebPageItemGUID);

        var items = new List<FeaturedTourTravelStyleItem>();
        foreach (var guid in guids)
        {
            if (!byGuid.TryGetValue(guid, out var page))
            {
                continue;
            }

            var (rawHeading, rawImageUrl) = ExtractPageCardData(page);
            var heroUrl = EmailContentRetrieval.MediaUrl(rawImageUrl, 190, 240);
            var pageUrl = await UrlRetriever.Retrieve(page);
            var heading = !string.IsNullOrWhiteSpace(rawHeading)
                ? CleanHeading(rawHeading)
                : CleanWebPageItemName(page.SystemFields.WebPageItemName);

            items.Add(new FeaturedTourTravelStyleItem
            {
                WebPageGuid = guid,
                Heading = heading,
                HeroImageUrl = heroUrl,
                Url = ResolveAbsoluteUrl(pageUrl?.RelativePath)
            });
        }

        return items;
    }

    private static string CleanHeading(string? rawHeading)
    {
        if (string.IsNullOrWhiteSpace(rawHeading))
        {
            return string.Empty;
        }

        var stripped = Regex.Replace(rawHeading, "<.*?>", " ");
        stripped = Regex.Replace(stripped, @"\s+", " ").Trim();
        stripped = Regex.Replace(stripped, @"-[a-z0-9]{8}$", string.Empty, RegexOptions.IgnoreCase).Trim();

        if (!stripped.Contains(' ') && Regex.IsMatch(stripped, @"[a-z][A-Z]"))
        {
            stripped = Regex.Replace(stripped, @"(?<=[a-z0-9])([A-Z])", " $1");
        }

        return stripped;
    }

    private static string CleanWebPageItemName(string? itemName)
    {
        return CleanHeading(itemName);
    }

    private static (string Heading, string ImageUrl) ExtractPageCardData(IWebPageFieldsSource page)
    {
        switch (page)
        {
            case TravelTypeDetail ttd:
                return (
                    !string.IsNullOrWhiteSpace(ttd.TravelTypeDetailHeading) ? ttd.TravelTypeDetailHeading : ttd.TravelTypeDetailName ?? string.Empty,
                    ttd.TravelTypeDetailHeroImage?.OfType<MediaFile>().FirstOrDefault()?.LegacyMediaFileAsset?.Url ?? string.Empty);

            case TravelTypeLanding ttl:
                return (
                    !string.IsNullOrWhiteSpace(ttl.TravelTypeHeading) ? ttl.TravelTypeHeading : ttl.TravelTypeName ?? string.Empty,
                    ttl.TravelTypeHeroImage?.OfType<MediaFile>().FirstOrDefault()?.LegacyMediaFileAsset?.Url ?? string.Empty);

            case Experience exp:
                return (
                    !string.IsNullOrWhiteSpace(exp.ExperienceHeading) ? exp.ExperienceHeading : exp.ExperienceName ?? string.Empty,
                    exp.ExperienceHeroImage?.OfType<MediaFile>().FirstOrDefault()?.LegacyMediaFileAsset?.Url ?? string.Empty);

            case Destination dest:
                return (
                    !string.IsNullOrWhiteSpace(dest.DestinationHeading) ? dest.DestinationHeading : dest.DestinationName ?? string.Empty,
                    dest.DestinationHeroImage?.OfType<MediaFile>().FirstOrDefault()?.LegacyMediaFileAsset?.Url ?? string.Empty);

            case Container cont:
                var contHeading = !string.IsNullOrWhiteSpace(cont.ContainerHeading)
                    ? cont.ContainerHeading
                    : (!string.IsNullOrWhiteSpace(cont.DocumentName)
                        ? cont.DocumentName
                        : (!string.IsNullOrWhiteSpace(cont.ContainerName)
                            ? cont.ContainerName
                            : cont.MetaDataSchema__PageTitle ?? string.Empty));
                var contImage = cont.ContainerHeroImage?.OfType<MediaFile>().FirstOrDefault()?.LegacyMediaFileAsset?.Url
                    ?? cont.SelectedImageFolders?.FirstOrDefault()?.SelectedImages?.OfType<MediaFile>().FirstOrDefault()?.LegacyMediaFileAsset?.Url
                    ?? string.Empty;
                return (contHeading, contImage);

            case Page p:
                return (
                    !string.IsNullOrWhiteSpace(p.PageHeading) ? p.PageHeading : p.MetaDataSchema__PageTitle ?? string.Empty,
                    p.PageHeroImage?.OfType<MediaFile>().FirstOrDefault()?.LegacyMediaFileAsset?.Url ?? string.Empty);

            case Default d:
                return (
                    !string.IsNullOrWhiteSpace(d.DefaultHeading) ? d.DefaultHeading : d.DefaultName ?? string.Empty,
                    d.DefaultHeroImage?.OfType<MediaFile>().FirstOrDefault()?.LegacyMediaFileAsset?.Url ?? string.Empty);
        }

        var props = page.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance);

        var headingProp = props.FirstOrDefault(p =>
            p.PropertyType == typeof(string) &&
            p.Name.EndsWith("Heading", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(p.GetValue(page) as string))
            ?? props.FirstOrDefault(p =>
                p.PropertyType == typeof(string) &&
                p.Name.EndsWith("Name", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(p.GetValue(page) as string))
            ?? props.FirstOrDefault(p =>
                p.PropertyType == typeof(string) &&
                p.Name.Equals(nameof(IMetaDataSchema.MetaDataSchema__PageTitle), StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(p.GetValue(page) as string));

        var heading = headingProp?.GetValue(page) as string
            ?? CleanWebPageItemName(page.SystemFields.WebPageItemName);

        var imageProp = props.FirstOrDefault(p =>
            typeof(IEnumerable<IContentItemFieldsSource>).IsAssignableFrom(p.PropertyType) &&
            p.Name.EndsWith("HeroImage", StringComparison.OrdinalIgnoreCase))
            ?? props.FirstOrDefault(p =>
                typeof(IEnumerable<IContentItemFieldsSource>).IsAssignableFrom(p.PropertyType) &&
                p.Name.EndsWith("Image", StringComparison.OrdinalIgnoreCase));

        var imageUrl = (imageProp?.GetValue(page) as IEnumerable<IContentItemFieldsSource>)?
            .OfType<MediaFile>()
            .FirstOrDefault()?
            .LegacyMediaFileAsset?
            .Url ?? string.Empty;

        return (heading, imageUrl);
    }

    private static string ResolveAbsoluteUrl(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return "#";
        }

        var trimmed = relativePath.Trim();
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        trimmed = trimmed.TrimStart('~');
        if (!trimmed.StartsWith('/'))
        {
            trimmed = "/" + trimmed;
        }

        var baseUri = EmailContentRetrieval.SiteBaseUri ?? new Uri("https://entiretravel.com.au/");
        return Uri.TryCreate(baseUri, trimmed, out var uri)
            ? uri.AbsoluteUri
            : trimmed;
    }
}

[FormCategory(Label = "Content", Order = 1)]
[FormCategory(Label = "Inclusions", Order = 10)]
[FormCategory(Label = "Details & Links", Order = 20)]
public class FeaturedTourWidgetProperties : IEmailWidgetProperties
{
    [TextInputComponent(Label = "Heading", Order = 2)]
    public string heading { get; set; } = string.Empty;

    [ContentItemSelectorComponent(
        MediaFile.CONTENT_TYPE_NAME,
        Label = "Image",
        MaximumItems = 1,
        DefaultViewMode = ContentItemSelectorViewMode.Grid,
        AllowContentItemCreation = true,
        Order = 3)]
    public IEnumerable<ContentItemReference> image { get; set; } = [];

    [TextInputComponent(Label = "Title", Order = 4)]
    public string title { get; set; } = string.Empty;

    [TextAreaComponent(Label = "Copy", Order = 5)]
    public string copy { get; set; } = string.Empty;

    [TextInputComponent(Label = "Number of nights", Order = 6)]
    public string nights { get; set; } = string.Empty;

    public string inclusions { get; set; } = string.Empty;

    [CheckBoxComponent(Label = "Meals", Order = 11)]
    public bool includeMeals { get; set; } = true;

    [CheckBoxComponent(Label = "Flights", Order = 12)]
    public bool includeFlights { get; set; } = true;

    [CheckBoxComponent(Label = "Accommodation", Order = 13)]
    public bool includeAccommodation { get; set; } = true;

    [CheckBoxComponent(Label = "Transfer", Order = 14)]
    public bool includeTransfer { get; set; } = true;

    [TextInputComponent(Label = "Price", Order = 21)]
    public string price { get; set; } = string.Empty;

    [DateTimeInputComponent(Label = "Departure dates", Order = 22)]
    public DateTime? departure { get; set; }

    [CheckBoxComponent(Label = "Has Peace Of Mind", Order = 23)]
    public bool hasPeaceOfMind { get; set; }

    [WebPageSelectorComponent(
        Label = "Experiences",
        TreePath = "/Experiences",
        MaximumPages = 0,
        Sortable = true,
        Order = 24)]
    public IEnumerable<WebPageRelatedItem> experiences { get; set; } = [];

    [WebPageSelectorComponent(
        Label = "Travel Styles",
        MaximumPages = 0,
        TreePath = "/Travel-Styles",
        Sortable = true,
        Order = 25)]
    public IEnumerable<WebPageRelatedItem> tourstyles { get; set; } = [];

    [DropDownComponent(
        Label = "Cruise type",
        DataProviderType = typeof(CruiseTypeDropDownOptionsProvider),
        Order = 26)]
    public string cruiseType { get; set; } = string.Empty;

    [TextInputComponent(Label = "CTA URL", Order = 27)]
    public string ctaUrl { get; set; } = string.Empty;

    [TextInputComponent(Label = "CTA Copy", Order = 28)]
    public string ctaCopy { get; set; } = string.Empty;
}

public sealed class CruiseTypeDropDownOptionsProvider : IDropDownOptionsProvider
{
    public Task<IEnumerable<DropDownOptionItem>> GetOptionItems()
    {
        IEnumerable<DropDownOptionItem> options =
        [
            new() { Value = "", Text = "Select Cruise Type" },
            new() { Value = "2", Text = "Barge Cruising" },
            new() { Value = "4", Text = "Ocean Cruising" },
            new() { Value = "3", Text = "River Cruising" },
            new() { Value = "1", Text = "Self-Drive Cruising" }
        ];

        return Task.FromResult(options);
    }
}

public class FeaturedTourExperienceItem
{
    public Guid WebPageGuid { get; set; }
    public string Heading { get; set; } = string.Empty;
    public string HeroImageUrl { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
}

public class FeaturedTourTravelStyleItem
{
    public Guid WebPageGuid { get; set; }
    public string Heading { get; set; } = string.Empty;
    public string HeroImageUrl { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
}

public class FeaturedTourWidgetModel
{
    public string heading { get; set; } = string.Empty;
    public string image { get; set; } = string.Empty;
    public string title { get; set; } = string.Empty;
    public string copy { get; set; } = string.Empty;
    public string nights { get; set; } = string.Empty;
    public string inclusions { get; set; } = string.Empty;
    public string price { get; set; } = string.Empty;
    public DateTime? departure { get; set; }
    public bool hasPeaceOfMind { get; set; }
    public List<FeaturedTourExperienceItem> experiences { get; set; } = [];
    public List<FeaturedTourTravelStyleItem> tourstyles { get; set; } = [];
    public string cruiseType { get; set; } = string.Empty;
    public string ctaUrl { get; set; } = string.Empty;
    public string ctaCopy { get; set; } = string.Empty;
}
