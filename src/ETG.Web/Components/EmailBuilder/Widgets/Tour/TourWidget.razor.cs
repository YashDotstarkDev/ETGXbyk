using CMS.Base;
using CMS.ContentEngine;
using CMS.Websites;
using ETG.Core.Content;
using ETG.Web.Components.EmailBuilder.Widgets.FeaturedTour;
using ETG.Web.Components.EmailBuilder.Widgets.Tour;
using Kentico.Content.Web.Mvc;
using Kentico.EmailBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Websites.FormAnnotations;
using Microsoft.AspNetCore.Components;
using System.Reflection;
using System.Text.RegularExpressions;

[assembly: RegisterEmailWidget(
    identifier: TourWidget.IDENTIFIER,
    name: TourWidget.NAME,
    componentType: typeof(TourWidget),
    PropertiesType = typeof(TourWidgetProperties),
    IconClass = "icon-cogwheel-square",
    Description = "Tour widget with image, details, and enquire CTA.")]

namespace ETG.Web.Components.EmailBuilder.Widgets.Tour;

public partial class TourWidget : ComponentBase
{
    public const string IDENTIFIER = "ETG.Web.EmailWidget.Tour";
    public const string NAME = "Tour";

    [Inject]
    private IContentRetriever ContentRetriever { get; set; } = default!;

    [Inject]
    private IContentQueryExecutor Executor { get; set; } = default!;

    [Inject]
    private IWebPageUrlRetriever UrlRetriever { get; set; } = default!;

    [Parameter]
    public TourWidgetProperties Properties { get; set; } = new();

    protected TourWidgetModel Model { get; set; } = new();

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

        Model = new TourWidgetModel
        {
            image = imageUrl ?? string.Empty,
            tourname = Properties.tourname ?? string.Empty,
            nights = Properties.nights ?? string.Empty,
            inclusions = selectedInclusions.Count > 0
                ? string.Join(",", selectedInclusions)
                : Properties.inclusions ?? string.Empty,
            price = Properties.price ?? string.Empty,
            departure = Properties.departure,
            copy = Properties.copy ?? string.Empty,
            hasPeaceOfMind = Properties.hasPeaceOfMind,
            experiences = experienceItems,
            tourstyles = travelStyleItems,
            enquireUrl = Properties.enquireUrl ?? string.Empty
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
                ? CleanHeading(page.ExperienceHeading)
                : CleanHeading(page.ExperienceName);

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
                : CleanHeading(page.SystemFields.WebPageItemName);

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
            ?? CleanHeading(page.SystemFields.WebPageItemName);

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
public class TourWidgetProperties : IEmailWidgetProperties
{
    [ContentItemSelectorComponent(
        MediaFile.CONTENT_TYPE_NAME,
        Label = "Image",
        MaximumItems = 1,
        DefaultViewMode = ContentItemSelectorViewMode.Grid,
        AllowContentItemCreation = true,
        Order = 2)]
    public IEnumerable<ContentItemReference> image { get; set; } = [];

    [TextInputComponent(Label = "Tour Name", Order = 3)]
    public string tourname { get; set; } = string.Empty;

    [TextInputComponent(Label = "Number of nights", Order = 4)]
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


    [DateTimeInputComponent(Label = "Departure Date", Order = 22)]
    public DateTime? departure { get; set; }

    [TextAreaComponent(Label = "Copy", Order = 23)]
    public string copy { get; set; } = string.Empty;

    [CheckBoxComponent(Label = "Has Peace Of Mind", Order = 24)]
    public bool hasPeaceOfMind { get; set; }

    [WebPageSelectorComponent(
        Label = "Experiences",
        MaximumPages = 0,
        TreePath = "/Experiences",
        Sortable = true,
        Order = 25)]
    public IEnumerable<WebPageRelatedItem> experiences { get; set; } = [];

    [WebPageSelectorComponent(
        Label = "Travel Styles",
        MaximumPages = 0,
        TreePath = "/Travel-Styles",
        Sortable = true,
        Order = 25)]
    public IEnumerable<WebPageRelatedItem> tourstyles { get; set; } = [];

    [TextInputComponent(Label = "URL", Order = 27)]
    public string enquireUrl { get; set; } = string.Empty;
}

public class TourWidgetModel
{
    public string image { get; set; } = string.Empty;
    public string tourname { get; set; } = string.Empty;
    public string nights { get; set; } = string.Empty;
    public string inclusions { get; set; } = string.Empty;
    public string price { get; set; } = string.Empty;

    public DateTime? departure { get; set; }
    public string copy { get; set; } = string.Empty;
    public bool hasPeaceOfMind { get; set; }
    public List<FeaturedTourExperienceItem> experiences { get; set; } = [];
    public List<FeaturedTourTravelStyleItem> tourstyles { get; set; } = [];
    public string enquireUrl { get; set; } = string.Empty;
}
