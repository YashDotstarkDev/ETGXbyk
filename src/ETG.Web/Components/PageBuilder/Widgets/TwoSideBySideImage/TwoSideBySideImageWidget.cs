using CMS.ContentEngine;
using CSharpFunctionalExtensions;
using ETG.Core.Components;
using ETG.Core.Content;
using ETG.Web.Components.PageBuilder.Widgets.Image;
using ETG.Web.Components.PageBuilder.Widgets.TwoSideBySideImage;
using ETG.Web.Rendering;
using Kentico.Content.Web.Mvc;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Microsoft.AspNetCore.Mvc;
using XperienceCommunity.KenticoComponentIcons;

[assembly: RegisterWidget(
    identifier: TwoSideBySideImageWidget.IDENTIFIER,
    viewComponentType: typeof(TwoSideBySideImageWidget),
    name: TwoSideBySideImageWidget.NAME,
    propertiesType: typeof(TwoSideBySideImageWidgetProperties),
    Description = "Adds two side by side images to the page",
    IconClass = KenticoIcons.PICTURE)]

namespace ETG.Web.Components.PageBuilder.Widgets.TwoSideBySideImage;

public class TwoSideBySideImageWidget(IContentRetriever contentRetriever) : ViewComponent
{
    public const string IDENTIFIER = "ETG.Web.Widget.TwoSideBySideImage";
    public const string NAME = "Two Side By Side Image";

    private readonly IContentRetriever contentRetriever = contentRetriever;

    public async Task<IViewComponentResult> InvokeAsync(
        ComponentViewModel<TwoSideBySideImageWidgetProperties> cvm)
    {
        var props = cvm.Properties;

        var image1Task = RetrieveImage(props.Image1);
        var image2Task = RetrieveImage(props.Image2);
        var image3Task = RetrieveImage(props.Image3);

        await Task.WhenAll(image1Task, image2Task, image3Task);

        var image1 = await image1Task;
        var image2 = await image2Task;
        var image3 = await image3Task;

        return Validate(props, image1, image2, image3)
            .Match(
                vm => View(
                    "~/Components/PageBuilder/Widgets/TwoSideBySideImage/TwoSideBySideImage.cshtml",
                    vm),
                vm => View("~/Components/ComponentError.cshtml", vm));
    }

    private async Task<Maybe<MediaFile>> RetrieveImage(
        IEnumerable<ContentItemReference>? imageReferences)
    {
        var identifiers = imageReferences?
            .Where(image => image.Identifier != Guid.Empty)
            .Select(image => image.Identifier)
            .ToList() ?? [];

        if (identifiers.Count == 0)
        {
            return Maybe<MediaFile>.None;
        }

        return await contentRetriever
            .RetrieveContentByGuids<MediaFile>(identifiers)
            .TryFirst();
    }

    private static Result<TwoSideBySideImageWidgetViewModel, ComponentErrorViewModel> Validate(
        TwoSideBySideImageWidgetProperties props,
        Maybe<MediaFile> image1,
        Maybe<MediaFile> image2,
        Maybe<MediaFile> image3)
    {
        if (string.IsNullOrWhiteSpace(props.Caption1))
        {
            return Result.Failure<TwoSideBySideImageWidgetViewModel, ComponentErrorViewModel>(
                new ComponentErrorViewModel(
                    NAME,
                    ComponentType.Widget,
                    "Caption 1 is required."));
        }

        var image1ViewModel = CreateImageViewModel(image1);

        if (image1ViewModel is null)
        {
            return Result.Failure<TwoSideBySideImageWidgetViewModel, ComponentErrorViewModel>(
                new ComponentErrorViewModel(
                    NAME,
                    ComponentType.Widget,
                    "Image 1 is required and must contain a valid image asset."));
        }

        return new TwoSideBySideImageWidgetViewModel(
            image1ViewModel,
            CreateImageViewModel(image2),
            CreateImageViewModel(image3),
            props);
    }

    private static ImageAssetViewModel? CreateImageViewModel(
        Maybe<MediaFile> image)
    {
        return image.TryGetValue(out var content) &&
               content.LegacyMediaFileAsset is not null
            ? ImageAssetViewModel.Create(content)
            : null;
    }
}

[FormCategory(Label = "Content", Order = 1)]
public class TwoSideBySideImageWidgetProperties : BaseWidgetProperties
{
    [TextInputComponent(Label = "Heading", Order = 0)]
    public string? Heading { get; set; }

    [ContentItemSelectorComponent(
        MediaFile.CONTENT_TYPE_NAME,
        Label = "Image 1",
        MinimumItems = 1,
        MaximumItems = 1,
        AllowContentItemCreation = true,
        Order = 1)]
    public IEnumerable<ContentItemReference> Image1 { get; set; } = [];
    [TextInputComponent(
    Label = "Image 1 Alt Text",
    Order = 2)]
    public string Image1AltText { get; set; } = string.Empty;

    [TextInputComponent(Label = "Caption 1", Order = 3)]
    public string Caption1 { get; set; } = string.Empty;

    [TextInputComponent(Label = "CTA Label 1", Order = 4)]
    public string? CTALabel1 { get; set; }

    [TextInputComponent(Label = "CTA URL 1", Order = 5)]
    public string? CTAURL1 { get; set; }

    [ContentItemSelectorComponent(
        MediaFile.CONTENT_TYPE_NAME,
        Label = "Image 2",
        MaximumItems = 1,
        AllowContentItemCreation = true,
        Order = 6)]
    public IEnumerable<ContentItemReference> Image2 { get; set; } = [];
    [TextInputComponent(
    Label = "Image 2 Alt Text",
    Order = 7)]
    public string Image2AltText { get; set; } = string.Empty;

    [TextInputComponent(Label = "Caption 2", Order = 8)]
    public string Caption2 { get; set; } = string.Empty;

    [TextInputComponent(Label = "CTA Label 2", Order = 9)]
    public string? CTALabel2 { get; set; }

    [TextInputComponent(Label = "CTA URL 2", Order = 10)]
    public string? CTAURL2 { get; set; }

    [ContentItemSelectorComponent(
        MediaFile.CONTENT_TYPE_NAME,
        Label = "Image 3",
        MaximumItems = 1,
        AllowContentItemCreation = true,
        Order = 11)]
    public IEnumerable<ContentItemReference> Image3 { get; set; } = [];
    [TextInputComponent(
    Label = "Image 3 Alt Text",
    ExplanationText = "Enter alternative text for Image 3.",
    Order = 12)]
    public string Image3AltText { get; set; } = string.Empty;

    [TextInputComponent(Label = "Caption 3", Order = 13)]
    public string Caption3 { get; set; } = string.Empty;

    [TextInputComponent(Label = "CTA Label 3", Order = 14)]
    public string? CTALabel3 { get; set; }

    [TextInputComponent(Label = "CTA URL 3", Order = 15)]
    public string? CTAURL3 { get; set; }

    [CheckBoxComponent(Label = "Add Side Padding", Order = 16)]
    public bool HasSidePadding { get; set; }

    [TextInputComponent(
        Label = "Image Brightness",
        ExplanationText = "For adjustment of Images Brightness Enter A value between 0-100",
        Order = 17)]
    public string Brightness { get; set; } = "100";
}

public class TwoSideBySideImageWidgetViewModel : BaseWidgetViewModel
{
    protected override string WidgetName { get; } = TwoSideBySideImageWidget.NAME;

    public string? Heading { get; } = "";
    public ImageAssetViewModel Image1 { get; }
    public string Caption1 { get; }
    public ImageAssetViewModel? Image2 { get; }
    public string Caption2 { get; }
    public ImageAssetViewModel? Image3 { get; }
    public string Caption3 { get; }
    public bool HasSidePadding { get; }
    public string? CTALabel1 { get; }
    public string? CTAURL1 { get; }
    public string? CTALabel2 { get; }
    public string? CTAURL2 { get; }
    public string? CTALabel3 { get; }
    public string? CTAURL3 { get; }
    public string Image1AltText { get; }
    public string Image2AltText { get; }
    public string Image3AltText { get; }
    public string Brightness { get; }
    public TwoSideBySideImageWidgetViewModel(
        ImageAssetViewModel image1,
        ImageAssetViewModel? image2,
        ImageAssetViewModel? image3,
        TwoSideBySideImageWidgetProperties props)
    {
        Heading = props.Heading;
        Image1 = image1;
        Caption1 = props.Caption1;
        CTALabel1 = props.CTALabel1;
        CTAURL1 = props.CTAURL1;
        Image2 = image2;
        Caption2 = props.Caption2;
        CTALabel2 = props.CTALabel2;
        CTAURL2 = props.CTAURL2;
        Image3 = image3;
        Caption3 = props.Caption3;
        CTALabel3 = props.CTALabel3;
        CTAURL3 = props.CTAURL3;
        HasSidePadding = props.HasSidePadding;
        Image1AltText = props.Image1AltText ?? string.Empty;
        Image2AltText = props.Image2AltText ?? string.Empty;
        Image3AltText = props.Image3AltText ?? string.Empty;
        Brightness = string.IsNullOrWhiteSpace(props.Brightness) ? "100" : props.Brightness;
    }
}