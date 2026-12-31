using System.ComponentModel;
using CMS.ContentEngine;
using CSharpFunctionalExtensions;
using ETG.Core.Components;
using ETG.Core.Content;
using ETG.Web.Components.PageBuilder.Widgets.Image;
using ETG.Web.Rendering;
using Kentico.Content.Web.Mvc;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Microsoft.AspNetCore.Mvc;
using XperienceCommunity.KenticoComponentIcons;

[assembly: RegisterWidget(
    identifier: ImageWidget.IDENTIFIER,
    viewComponentType: typeof(ImageWidget),
    name: ImageWidget.NAME,
    propertiesType: typeof(ImageWidgetProperties),
    Description = "A simple image Widget",
    IconClass = KenticoIcons.CAMERA,
    AllowCache = true)]

namespace ETG.Web.Components.PageBuilder.Widgets.Image;

public class ImageWidget(IContentRetriever contentRetriever) : ViewComponent
{
    public const string IDENTIFIER = "Website.ImageWidget";
    public const string NAME = "Image";

    private readonly IContentRetriever contentRetriever = contentRetriever;


    public async Task<IViewComponentResult> InvokeAsync(ComponentViewModel<ImageWidgetProperties> cvm)
    {
        var props = cvm.Properties;
        var imageGuids = (props.SelectedImages ?? []).Select(i => i.Identifier).ToList();

        var image = imageGuids.Count > 0
            ? await contentRetriever
                .RetrieveContentByGuids<MediaFile>(imageGuids)
                .TryFirst()
            : Maybe<MediaFile>.None;

        return Validate(props, image)
            .Match(
                vm => View("~/Components/PageBuilder/Widgets/Image/Image.cshtml", vm),
                vm => View("~/Components/ComponentError.cshtml", vm));
    }

    private static Result<ImageWidgetViewModel, ComponentErrorViewModel> Validate(ImageWidgetProperties props, Maybe<MediaFile> image)
    {
        if (props.SelectedImages?.FirstOrDefault() is null)
        {
            return Result.Failure<ImageWidgetViewModel, ComponentErrorViewModel>(new ComponentErrorViewModel(NAME, ComponentType.Widget, "No image has been selected."));
        }

        if (!image.TryGetValue(out var img) || img.LegacyMediaFileAsset is null)
        {
            return Result.Failure<ImageWidgetViewModel, ComponentErrorViewModel>(new ComponentErrorViewModel(NAME, ComponentType.Widget, "The selected content item or image file no longer exists."));
        }

        return new ImageWidgetViewModel(ImageAssetViewModel.Create(img), props);
    }
}

[FormCategory(Label = "Content", Order = 1)]
[FormCategory(Label = "Display", Order = 3)]
public class ImageWidgetProperties : BaseWidgetProperties
{
    [ContentItemSelectorComponent(
        MediaFile.CONTENT_TYPE_NAME,
        Label = "Selected image",
        MinimumItems = 1,
        MaximumItems = 1,
        DefaultViewMode = Kentico.Xperience.Admin.Base.Forms.ContentItemSelectorViewMode.Grid,
        AllowContentItemCreation = true,
        Order = 2)]
    public IEnumerable<ContentItemReference> SelectedImages { get; set; } = [];

    [DropDownComponent(
        Label = "Image Alignment",
        ExplanationText = "The alignment of the image",
        Tooltip = "Select an alignment",
        DataProviderType = typeof(EnumDropDownOptionsProvider<ImageAlignments>),
        Order = 4
    )]
    public string Alignment { get; set; } = nameof(ImageAlignments.Center);
    public ImageAlignments AlignmentParsed => EnumDropDownOptionsProvider<ImageAlignments>.Parse(Alignment, ImageAlignments.Center);

    [DropDownComponent(
        Label = "Image Size",
        ExplanationText = "The size of the image",
        Tooltip = "Select a size",
        DataProviderType = typeof(EnumDropDownOptionsProvider<ImageSizes>),
        Order = 5
    )]
    public string Size { get; set; } = nameof(ImageSizes.Full_Width);
    public ImageSizes SizeParsed => EnumDropDownOptionsProvider<ImageSizes>.Parse(Size, ImageSizes.Full_Width);

    [DropDownComponent(
        Label = "Image Theme",
        ExplanationText = "Visual styling applied to the image. Shadow is recommended for most screenshots.",
        Tooltip = "Select a theme",
        DataProviderType = typeof(EnumDropDownOptionsProvider<ImageThemes>),
        Order = 6
    )]
    public string Theme { get; set; } = nameof(ImageThemes.Shadow);
    public ImageThemes ThemeParsed => EnumDropDownOptionsProvider<ImageThemes>.Parse(Theme, ImageThemes.None);

    [CheckBoxComponent(
        Label = "Show description as caption?",
        ExplanationText = "If true, a caption will appear below the image, populated by the image's description field.",
        Order = 7
    )]
    public bool ShowDescriptionAsCaption { get; set; } = false;

    [CheckBoxComponent(
        Label = "Link image to full size file?",
        ExplanationText = "If true, the image will be linked to a full resolution version of the image.",
        Order = 8)]
    public bool LinkToFullsizeImage { get; set; } = true;

    [TextInputComponent(
        Label = "Image Brightness",
        ExplanationText = "For adjustment of Images Brightness Enter A value between 0-100",
        Order = 9)]
    public string Brightness { get; set; } = "100";
}

public class ImageWidgetViewModel : BaseWidgetViewModel
{
    protected override string WidgetName { get; } = ImageWidget.NAME;

    public ImageAssetViewModel Image { get; }
    public bool ShowDescriptionAsCaption { get; }
    public bool LinkToFullsizeImage { get; }
    public ImageThemes Theme { get; }
    public ImageAlignments Alignment { get; }
    public ImageSizes Size { get; }
    public string Brightness { get; }

    public ImageWidgetViewModel(ImageAssetViewModel image, ImageWidgetProperties props)
    {
        Image = image;
        ShowDescriptionAsCaption = props.ShowDescriptionAsCaption;
        LinkToFullsizeImage = props.LinkToFullsizeImage;
        Theme = props.ThemeParsed;
        Alignment = props.AlignmentParsed;
        Size = props.SizeParsed;
        Brightness = string.IsNullOrWhiteSpace(props.Brightness) ? "100" : props.Brightness;
    }
}

public enum ImageAlignments
{
    [Description("Left")]
    Left,
    [Description("Center")]
    Center,
    [Description("Right")]
    Right
}

public enum ImageSizes
{
    [Description("Small")]
    Small,
    [Description("Medium")]
    Medium,
    [Description("Large")]
    Large,
    [Description("Full width")]
    Full_Width,
}

public enum ImageThemes
{
    [Description("None")]
    None,
    [Description("Shadow")]
    Shadow,
    [Description("Border")]
    Border,
}
