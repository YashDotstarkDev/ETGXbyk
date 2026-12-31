using System.ComponentModel;
using CMS.ContentEngine;
using CSharpFunctionalExtensions;
using ETG.Core.Components;
using ETG.Core.Content;
using ETG.Web.Components.PageBuilder.Widgets.FullWidthImage;
using ETG.Web.Rendering;
using Kentico.Content.Web.Mvc;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Websites.FormAnnotations;
using Microsoft.AspNetCore.Mvc;
using XperienceCommunity.KenticoComponentIcons;

[assembly: RegisterWidget(
    identifier: FullWidthImageWidget.IDENTIFIER,
    viewComponentType: typeof(FullWidthImageWidget),
    name: FullWidthImageWidget.NAME,
    propertiesType: typeof(FullWidthImageProperties),
    Description = "Displays a full width image with an optional caption.",
    IconClass = KenticoIcons.PICTURE,
    AllowCache = true)]

namespace ETG.Web.Components.PageBuilder.Widgets.FullWidthImage;

public class FullWidthImageWidget(IContentRetriever contentRetriever) : ViewComponent
{
    public const string IDENTIFIER = "ETG.Web.Widget.FullWidthImage";
    public const string NAME = "Full width Image";

    private readonly IContentRetriever contentRetriever = contentRetriever;

    public async Task<IViewComponentResult> InvokeAsync(ComponentViewModel<FullWidthImageProperties> cvm)
    {
        var props = cvm.Properties;

        var imageRefs = props.Image?.ToList() ?? [];

        var image = imageRefs.Count > 0
            ? await contentRetriever
                .RetrieveContentByGuids<MediaFile>(imageRefs.Select(i => i.Identifier))
                .TryFirst()
            : Maybe<MediaFile>.None;

        return Validate(props, imageRefs, image)
            .Match(
                vm => View("~/Components/PageBuilder/Widgets/FullWidthImage/FullWidthImage.cshtml", vm),
                vm => View("~/Components/ComponentError.cshtml", vm));
    }

    private static Result<FullWidthImageWidgetViewModel, ComponentErrorViewModel> Validate(
        FullWidthImageProperties props,
        IReadOnlyList<ContentItemReference> imageRefs,
        Maybe<MediaFile> image)
    {
        if (imageRefs.Count == 0)
        {
            return Result.Failure<FullWidthImageWidgetViewModel, ComponentErrorViewModel>(
                new ComponentErrorViewModel(NAME, ComponentType.Widget, "No image has been selected."));
        }

        if (!image.TryGetValue(out var img) || img.LegacyMediaFileAsset is null)
        {
            return Result.Failure<FullWidthImageWidgetViewModel, ComponentErrorViewModel>(
                new ComponentErrorViewModel(NAME, ComponentType.Widget, "The selected content item or image file no longer exists."));
        }

        return new FullWidthImageWidgetViewModel(ImageAssetViewModel.Create(img), props);
    }
}

[FormCategory(Label = "Content", Order = 1)]
public class FullWidthImageProperties : BaseWidgetProperties
{
    [ContentItemSelectorComponent(
        MediaFile.CONTENT_TYPE_NAME,
        Label = "Image",
        MinimumItems = 1,
        MaximumItems = 1,
        DefaultViewMode = Kentico.Xperience.Admin.Base.Forms.ContentItemSelectorViewMode.Grid,
        AllowContentItemCreation = true,
        Order = 1)]
    public IEnumerable<ContentItemReference> Image { get; set; } = [];

    [TextInputComponent(
        Label = "Caption",
        Order = 2)]
    public string Caption { get; set; } = "";

    [TextInputComponent(
        Label = "Image Alt Text",
        Order = 3)]
    public string ImageAltText { get; set; } = "";

    [TextInputComponent(
        Label = "Image Brightness",
        ExplanationText = "For adjustment of Images Brightness Enter A value between 0-100",
        Order = 4)]
    public string Brightness { get; set; } = "100";
}

public class FullWidthImageWidgetViewModel : BaseWidgetViewModel
{
    protected override string WidgetName { get; } = FullWidthImageWidget.NAME;

    public ImageAssetViewModel Image { get; }
    public string Caption { get; }
    public string ImageAltText { get; }
    public string Brightness { get; }

    public FullWidthImageWidgetViewModel(ImageAssetViewModel image, FullWidthImageProperties props)
    {
        Image = image;
        Caption = props.Caption ?? "";
        ImageAltText = props.ImageAltText ?? "";
        Brightness = string.IsNullOrWhiteSpace(props.Brightness) ? "100" : props.Brightness;
    }
}