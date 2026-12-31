using CMS.ContentEngine;
using CSharpFunctionalExtensions;
using ETG.Core.Components;
using ETG.Core.Content;
using ETG.Web.Components.PageBuilder.Widgets.Image;
using ETG.Web.Components.PageBuilder.Widgets.InPartnership;
using ETG.Web.Rendering;
using Kentico.Content.Web.Mvc;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Microsoft.AspNetCore.Mvc;
using XperienceCommunity.KenticoComponentIcons;

[assembly: RegisterWidget(
    identifier: InPartnershipWidget.IDENTIFIER,
    viewComponentType: typeof(InPartnershipWidget),
    name: InPartnershipWidget.NAME,
    propertiesType: typeof(InPartnershipWidgetProperties),
    Description = "Adds an In Partnership widget to the page",
    IconClass = KenticoIcons.HEARTSHAKE)]

namespace ETG.Web.Components.PageBuilder.Widgets.InPartnership;

public class InPartnershipWidget(IContentRetriever contentRetriever) : ViewComponent
{
    public const string IDENTIFIER = "ETG.Web.Widget.InPartnership";
    public const string NAME = "In Partnership";

    private readonly IContentRetriever contentRetriever = contentRetriever;

    public async Task<IViewComponentResult> InvokeAsync(
        ComponentViewModel<InPartnershipWidgetProperties> cvm)
    {
        var props = cvm.Properties;

        var logo1Task = RetrieveLogo(props.Logo1Images);
        var logo2Task = RetrieveLogo(props.Logo2Images);
        var logo3Task = RetrieveLogo(props.Logo3Images);

        await Task.WhenAll(logo1Task, logo2Task, logo3Task);

        var logo1 = await logo1Task;
        var logo2 = await logo2Task;
        var logo3 = await logo3Task;

        return Validate(props, logo1, logo2, logo3)
            .Match(
                vm => View(
                    "~/Components/PageBuilder/Widgets/InPartnership/InPartnership.cshtml",
                    vm),
                vm => View("~/Components/ComponentError.cshtml", vm));
    }

    private async Task<Maybe<MediaFile>> RetrieveLogo(
        IEnumerable<ContentItemReference>? logoReferences)
    {
        var identifiers = logoReferences?
            .Where(logo => logo.Identifier != Guid.Empty)
            .Select(logo => logo.Identifier)
            .ToList() ?? [];

        if (identifiers.Count == 0)
        {
            return Maybe<MediaFile>.None;
        }

        return await contentRetriever
            .RetrieveContentByGuids<MediaFile>(identifiers)
            .TryFirst();
    }

    private static Result<InPartnershipWidgetViewModel, ComponentErrorViewModel> Validate(
        InPartnershipWidgetProperties props,
        Maybe<MediaFile> logo1,
        Maybe<MediaFile> logo2,
        Maybe<MediaFile> logo3)
    {
      
        var logo1Image = CreateImageViewModel(logo1);

        if (logo1Image is null)
        {
            return Result.Failure<InPartnershipWidgetViewModel, ComponentErrorViewModel>(
                new ComponentErrorViewModel(
                    NAME,
                    ComponentType.Widget,
                    "Logo 1 is required and must contain a valid image asset."));
        }

        return new InPartnershipWidgetViewModel(
            logo1Image,
            CreateImageViewModel(logo2),
            CreateImageViewModel(logo3),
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
public class InPartnershipWidgetProperties : BaseWidgetProperties
{
    [TextInputComponent(Label = "Heading", Order = 1)]
    public string Heading { get; set; } = string.Empty;

    // Logo 1
    [ContentItemSelectorComponent(
        MediaFile.CONTENT_TYPE_NAME,
        Label = "Logo 1",
        MinimumItems = 1,
        MaximumItems = 1,
        AllowContentItemCreation = true,
        Order = 2)]
    public IEnumerable<ContentItemReference> Logo1Images { get; set; } = [];

    [TextInputComponent(
        Label = "Logo 1 Alt Text",
        Order = 3)]
    public string Logo1AltText { get; set; } = string.Empty;

    // Logo 2
    [ContentItemSelectorComponent(
        MediaFile.CONTENT_TYPE_NAME,
        Label = "Logo 2",
        MaximumItems = 1,
        AllowContentItemCreation = true,
        Order = 4)]
    public IEnumerable<ContentItemReference> Logo2Images { get; set; } = [];

    [TextInputComponent(
        Label = "Logo 2 Alt Text",
        Order = 5)]
    public string Logo2AltText { get; set; } = string.Empty;

    // Logo 3
    [ContentItemSelectorComponent(
        MediaFile.CONTENT_TYPE_NAME,
        Label = "Logo 3",
        MaximumItems = 1,
        AllowContentItemCreation = true,
        Order = 6)]
    public IEnumerable<ContentItemReference> Logo3Images { get; set; } = [];

    [TextInputComponent(
        Label = "Logo 3 Alt Text",
        Order = 7)]
    public string Logo3AltText { get; set; } = string.Empty;

    [CheckBoxComponent(Label = "Large Logos", Order = 8)]
    public bool LargeLogos { get; set; }

    [TextInputComponent(
        Label = "Image Brightness",
        ExplanationText = "For adjustment of Images Brightness Enter A value between 0-100",
        Order = 9)]
    public string Brightness { get; set; } = "100";
}

public class InPartnershipWidgetViewModel : BaseWidgetViewModel
{
    protected override string WidgetName { get; } = InPartnershipWidget.NAME;

    public string Heading { get; }
    public ImageAssetViewModel Logo1Image { get; }
    public ImageAssetViewModel? Logo2Image { get; }
    public ImageAssetViewModel? Logo3Image { get; }
    public bool LargeLogos { get; }

    public string Logo1AltText { get; }
    public string Logo2AltText { get; }
    public string Logo3AltText { get; }
    public string Brightness { get; }

    public InPartnershipWidgetViewModel(
        ImageAssetViewModel logo1Image,
        ImageAssetViewModel? logo2Image,
        ImageAssetViewModel? logo3Image,
        InPartnershipWidgetProperties props)
    {
        Heading = props.Heading;
        Logo1Image = logo1Image;
        Logo2Image = logo2Image;
        Logo3Image = logo3Image;
        LargeLogos = props.LargeLogos;
        Logo1AltText = props.Logo1AltText ?? string.Empty;
        Logo2AltText = props.Logo2AltText ?? string.Empty;
        Logo3AltText = props.Logo3AltText ?? string.Empty;
        Brightness = string.IsNullOrWhiteSpace(props.Brightness) ? "100" : props.Brightness;
    }
}