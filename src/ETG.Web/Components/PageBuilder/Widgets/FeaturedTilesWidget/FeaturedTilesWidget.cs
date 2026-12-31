using CMS.ContentEngine;
using CMS.Websites;
using CSharpFunctionalExtensions;
using ETG.Core.Components;
using ETG.Core.Content;
using ETG.Web.Components.PageBuilder.Widgets.FeaturedTiles;
using ETG.Web.Rendering;
using Kentico.Content.Web.Mvc;
using Kentico.Content.Web.Mvc.Routing;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Websites.FormAnnotations;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Concurrent;
using System.Reflection;
using XperienceCommunity.KenticoComponentIcons;

[assembly: RegisterWidget(
    identifier: FeaturedTilesWidget.IDENTIFIER,
    viewComponentType: typeof(FeaturedTilesWidget),
    name: FeaturedTilesWidget.NAME,
    propertiesType: typeof(FeaturedTilesWidgetProperties),
    Description = "Displays featured image tiles with multiple theme layouts.",
    IconClass = KenticoIcons.BOXES,
    AllowCache = true)]

namespace ETG.Web.Components.PageBuilder.Widgets.FeaturedTiles;

public class FeaturedTilesWidget(
    IContentRetriever contentRetriever,
    IWebPageUrlRetriever webPageUrlRetriever,
    IPreferredLanguageRetriever preferredLanguageRetriever) : ViewComponent
{
    public const string IDENTIFIER = "ETG.Web.Widget.FeaturedTiles";
    public const string NAME = "Featured Tiles";

    public async Task<IViewComponentResult> InvokeAsync(
        ComponentViewModel<FeaturedTilesWidgetProperties> cvm)
    {
        var props = cvm.Properties;

        var folderGuids = props.Path?
            .Where(item => item.Identifier != Guid.Empty)
            .Select(item => item.Identifier)
            .ToArray() ?? [];

        if (folderGuids.Length == 0)
        {
            return View(
                "~/Components/ComponentError.cshtml",
                new ComponentErrorViewModel(
                    NAME,
                    ComponentType.Widget,
                    "No tiles have been selected."));
        }

        var folders = await contentRetriever
            .RetrieveContentByGuids<ImageTileCtaFolder>(
                folderGuids,
                new RetrieveContentParameters
                {
                    LinkedItemsMaxLevel = 2
                });

        var retrievedTiles = folders
            .SelectMany(folder => folder.SelectedImageTileCtas ?? [])
            .OfType<ImageTileCta>()
            .ToList();

        var result = await BuildViewModel(props, retrievedTiles);

        return result.Match(
            vm => View(
                "~/Components/PageBuilder/Widgets/FeaturedTilesWidget/FeaturedTiles.cshtml",
                vm),
            error => View(
                "~/Components/ComponentError.cshtml",
                error));
    }

    private static readonly MethodInfo RetrieveBatchMethod = typeof(FeaturedTilesWidget)
        .GetMethod(nameof(RetrieveBatchByTypeAsync), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> AssetPropsCache = new();
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> LinkedPropsCache = new();

    private async Task<Result<FeaturedTilesWidgetViewModel, ComponentErrorViewModel>> BuildViewModel(
        FeaturedTilesWidgetProperties props,
        IEnumerable<ImageTileCta> retrievedTiles)
    {
        var tilesList = retrievedTiles.ToList();
        var languageName = preferredLanguageRetriever.Get();
        var hydratedItems = await HydrateCompositeReusableItemsAsync(tilesList);

        var tileTasks = tilesList.Select(async tile =>
        {
            var imageUrl = GetImageUrl(tile);
            if (string.IsNullOrEmpty(imageUrl))
            {
                return null;
            }

            var ctaUrl = await GetCtaUrl(tile, languageName, hydratedItems);

            return new ImageTileViewModel(
             tile.Caption ?? string.Empty,
             tile.SubCaption ?? string.Empty,
             imageUrl,
             !string.IsNullOrWhiteSpace(tile.ImageAltText)
                 ? tile.ImageAltText.Trim()
                 : tile.Caption ?? string.Empty,
             ctaUrl,
             tile.TextUrl ?? string.Empty,
             tile.CtaLabel ?? string.Empty,
             tile.CardTag ?? string.Empty,
             tile.Dimensions ?? string.Empty);
        });

        var resolvedTiles = await Task.WhenAll(tileTasks);
        var tiles = resolvedTiles.Where(t => t != null).Cast<ImageTileViewModel>().ToList();

        if (tiles.Count == 0)
        {
            return Result.Failure<FeaturedTilesWidgetViewModel, ComponentErrorViewModel>(
                new ComponentErrorViewModel(
                    NAME,
                    ComponentType.Widget,
                    "Selected tiles no longer exist or do not contain an image."));
        }

        return new FeaturedTilesWidgetViewModel(props, tiles);
    }

    private static string GetImageUrl(ImageTileCta tile) =>
        tile.Image?
            .OfType<MediaFile>()
            .FirstOrDefault()?
            .LegacyMediaFileAsset?.Url ?? string.Empty;

    private async Task<Dictionary<Guid, IContentItemFieldsSource>> HydrateCompositeReusableItemsAsync(
        IEnumerable<ImageTileCta> tiles)
    {
        var groups = tiles
            .Select(tile => tile.CtaUrl?.Cast<object>().FirstOrDefault())
            .OfType<IContentItemFieldsSource>()
            .Where(item => item is not IWebPageFieldsSource
                        && item is not ETG.Brochure { IsComingSoon: true }
                        && string.IsNullOrEmpty(GetDirectAssetUrl(item))
                        && item.SystemFields?.ContentItemGUID is Guid g && g != Guid.Empty)
            .GroupBy(item => item.GetType());

        var batches = await Task.WhenAll(groups.Select(async g =>
        {
            try
            {
                var guids = g.Select(i => i.SystemFields.ContentItemGUID).Distinct().ToArray();
                if (RetrieveBatchMethod.MakeGenericMethod(g.Key).Invoke(this, [guids]) is Task<IReadOnlyList<IContentItemFieldsSource>> task)
                {
                    return await task;
                }
            }
            catch { }

            return (IReadOnlyList<IContentItemFieldsSource>)[];
        }));

        return batches
            .SelectMany(b => b)
            .Where(i => i.SystemFields?.ContentItemGUID is Guid g && g != Guid.Empty)
            .GroupBy(i => i.SystemFields.ContentItemGUID)
            .ToDictionary(g => g.Key, g => g.First());
    }

    private async Task<IReadOnlyList<IContentItemFieldsSource>> RetrieveBatchByTypeAsync<TContent>(Guid[] guids)
        where TContent : class, IContentItemFieldsSource =>
        (await contentRetriever.RetrieveContentByGuids<TContent>(
            guids,
            new RetrieveContentParameters { LinkedItemsMaxLevel = 1 }))?.Cast<IContentItemFieldsSource>().ToList() ?? [];

    private async Task<string> GetCtaUrl(
        ImageTileCta tile,
        string languageName,
        IReadOnlyDictionary<Guid, IContentItemFieldsSource> hydratedItems)
    {
        var target = tile.CtaUrl?.Cast<object>().FirstOrDefault();
        if (target is null)
        {
            return string.Empty;
        }

        try
        {
            if (GetPageGuid(target) is Guid pageGuid)
            {
                var pageUrl = await webPageUrlRetriever.Retrieve(pageGuid, languageName);
                return string.IsNullOrWhiteSpace(pageUrl?.RelativePath)
                    ? string.Empty
                    : Url?.Content(pageUrl.RelativePath) ?? pageUrl.RelativePath;
            }

            if (target is IContentItemFieldsSource item)
            {
                var url = ResolveReusableContentUrl(item, hydratedItems);
                return string.IsNullOrWhiteSpace(url) ? string.Empty : Url?.Content(url) ?? url;
            }
        }
        catch
        {
            return string.Empty;
        }

        return string.Empty;
    }

    private static string ResolveReusableContentUrl(
        IContentItemFieldsSource item,
        IReadOnlyDictionary<Guid, IContentItemFieldsSource> hydratedItems)
    {
        var direct = GetDirectAssetUrl(item);
        if (!string.IsNullOrWhiteSpace(direct))
        {
            return direct;
        }

        var hydrated = item.SystemFields?.ContentItemGUID is Guid guid && hydratedItems.TryGetValue(guid, out var loaded)
            ? loaded
            : item;

        if (hydrated is ETG.Brochure brochure)
        {
            if (brochure.IsComingSoon)
            {
                return string.Empty;
            }

            var fileUrl = brochure.BrochureFile?.Select(GetDirectAssetUrl).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u));
            return !string.IsNullOrWhiteSpace(fileUrl) ? fileUrl : brochure.BrochureIssuuLink ?? string.Empty;
        }

        var linkedProps = LinkedPropsCache.GetOrAdd(hydrated.GetType(), static t => t
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => typeof(IEnumerable<IContentItemFieldsSource>).IsAssignableFrom(p.PropertyType))
            .OrderBy(p => p.Name.Contains("Image", StringComparison.OrdinalIgnoreCase)
                       || p.Name.Contains("Cover", StringComparison.OrdinalIgnoreCase)
                       || p.Name.Contains("Thumbnail", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ToArray());

        return linkedProps
            .SelectMany(p => (p.GetValue(hydrated) as IEnumerable<IContentItemFieldsSource>) ?? [])
            .Select(GetDirectAssetUrl)
            .FirstOrDefault(u => !string.IsNullOrWhiteSpace(u)) ?? string.Empty;
    }

    private static string GetDirectAssetUrl(object item) =>
        AssetPropsCache.GetOrAdd(item.GetType(), static t => t
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.PropertyType == typeof(ContentItemAsset))
                .OrderBy(p => p.Name.Contains("Thumbnail", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ToArray())
            .Select(p => (p.GetValue(item) as ContentItemAsset)?.Url)
            .FirstOrDefault(u => !string.IsNullOrWhiteSpace(u)) ?? string.Empty;

    private static Guid? GetPageGuid(object? item) => item switch
    {
        IWebPageFieldsSource page => page.SystemFields.WebPageItemGUID,
        WebPageRelatedItem related => related.WebPageGuid,
        _ => null
    };
}

[FormCategory(Label = "Content", Order = 1)]
public class FeaturedTilesWidgetProperties : BaseWidgetProperties
{
    [TextInputComponent(Label = "Heading", Order = 1)]
    public string Heading { get; set; } = string.Empty;

    [TextInputComponent(
        Label = "Description",
        ExplanationText = "Shown only when Card with Tag layout is selected.",
        Order = 2)]
    public string Description { get; set; } = string.Empty;

    [ContentItemSelectorComponent(
        ImageTileCtaFolder.CONTENT_TYPE_NAME,
        Label = "Path",
        ExplanationText = "Select Image Tiles",
        MinimumItems = 1,
        MaximumItems = 50,
        AllowContentItemCreation = true,
        Order = 3)]
    public IEnumerable<ContentItemReference> Path { get; set; } = [];

    [DropDownComponent(
        Label = "Display Layout",
        ExplanationText = "Select layout style (Large Text Card is default).",
        DataProviderType =
            typeof(EnumDropDownOptionsProvider<DisplayLayoutOptions>),
        Order = 4)]
    public string DisplayLayout { get; set; } =
        nameof(DisplayLayoutOptions.LargeTextCard);


    [CheckBoxComponent(
    Label = "diff background?",
    ExplanationText = "Displays the widget in different background",
    Order = 4)]
    public bool DiffBackground { get; set; } = false;

    public DisplayLayoutOptions DisplayLayoutParsed =>
        EnumDropDownOptionsProvider<DisplayLayoutOptions>
            .Parse(DisplayLayout, DisplayLayoutOptions.LargeTextCard);

    [DropDownComponent(
        Label = "Tile Type",
        ExplanationText = "Select whether tiles act as links or static cards.",
        DataProviderType =
            typeof(EnumDropDownOptionsProvider<TileTypeOptions>),
        Order = 5)]
    public string TileType { get; set; } =
        nameof(TileTypeOptions.TilesAreLinks);

    public TileTypeOptions TileTypeParsed =>
        EnumDropDownOptionsProvider<TileTypeOptions>
            .Parse(TileType, TileTypeOptions.TilesAreLinks);

    [TextInputComponent(
        Label = "Section ID",
        ExplanationText = "Optional HTML anchor ID.",
        Order = 6)]
    public string SectionId { get; set; } = string.Empty;

    [TextInputComponent(
        Label = "Image Brightness",
        ExplanationText = "For adjustment of Images Brightness Enter A value between 0-100",
        Order = 7)]
    public string Brightness { get; set; } = "50";
}

public class ImageTileViewModel
{
    public string Caption { get; }
    public string SubCaption { get; }
    public string ImageUrl { get; }
    public string ImageAltText { get; }
    public string CtaUrl { get; }
    public string TextUrl { get; }

    public string CtaLabel { get; }

    public string CardTag { get; }

    public string Dimensions { get; }
    public bool HasLink => !string.IsNullOrWhiteSpace(CtaUrl);

    public ImageTileViewModel(
        string caption,
        string subCaption,
        string imageUrl,
        string imageAltText,
        string ctaUrl,
        string textUrl,
        string ctaLabel,
        string cardTag,
        string dimensions)
    {
        Caption = caption;
        SubCaption = subCaption;
        ImageUrl = imageUrl;
        ImageAltText = imageAltText;
        CtaUrl = ctaUrl;
        TextUrl = textUrl;
        CtaLabel = ctaLabel;
        CardTag = cardTag;
        Dimensions = dimensions;
    }
}

public class FeaturedTilesWidgetViewModel : BaseWidgetViewModel
{
    protected override string WidgetName => FeaturedTilesWidget.NAME;

    public string Heading { get; }
    public string Description { get; }
    public IEnumerable<ContentItemReference> Path { get; }
    public string SectionId { get; }
    public DisplayLayoutOptions DisplayLayout { get; }

    public bool DiffBackground { get; set; }

    public string Brightness { get; set; }
    public TileTypeOptions TileType { get; }
    public IReadOnlyList<ImageTileViewModel> Tiles { get; }

    // Tiles become links only when the editor chose "Tiles are links"
    public bool TilesAreLinks => TileType == TileTypeOptions.TilesAreLinks;

    public FeaturedTilesWidgetViewModel(
        FeaturedTilesWidgetProperties props,
        IReadOnlyList<ImageTileViewModel> tiles)
    {
        Heading = props.Heading;
        Description = props.Description;
        Path = props.Path ?? [];
        SectionId = props.SectionId;
        DisplayLayout = props.DisplayLayoutParsed;
        DiffBackground = props.DiffBackground;
        Brightness  = props.Brightness;
        TileType = props.TileTypeParsed;
        Tiles = tiles;
    }
}

public enum DisplayLayoutOptions
{
    LargeTextCard,
    CardWithTag,
    UnderTextCard
}

public enum TileTypeOptions
{
    TilesAreLinks,
    TilesAreNotLinks
}