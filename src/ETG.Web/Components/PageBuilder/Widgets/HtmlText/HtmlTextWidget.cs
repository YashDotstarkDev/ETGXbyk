using ETG.Core.Components;
using ETG.Web.Components.PageBuilder.Widgets.HtmlText;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Microsoft.AspNetCore.Mvc;
using CSharpFunctionalExtensions;
using XperienceCommunity.KenticoComponentIcons;

[assembly: RegisterWidget(
    identifier: HtmlTextWidget.IDENTIFIER,
    name: "Html Text",
    viewComponentType: typeof(HtmlTextWidget),
    propertiesType: typeof(HtmlTextWidgetProperties),
    Description = "Displays custom HTML content with optional side padding.",
    IconClass = KenticoIcons.XML_TAG,
    AllowCache = true)]

namespace ETG.Web.Components.PageBuilder.Widgets.HtmlText;

public class HtmlTextWidget : ViewComponent
{
    public const string IDENTIFIER = "ETG.Web.Widget.HtmlTextWidget";
    public const string NAME = "Html Text";

    public IViewComponentResult Invoke(ComponentViewModel<HtmlTextWidgetProperties> cvm)
    {
        var props = cvm?.Properties;

        return Validate(props)
            .Match(
                vm => View("~/Components/PageBuilder/Widgets/HtmlText/HtmlText.cshtml", vm),
                vm => View("~/Components/ComponentError.cshtml", vm));
    }

    private static Result<HtmlTextWidgetViewModel, ComponentErrorViewModel> Validate(HtmlTextWidgetProperties props)
    {
        if (props == null || string.IsNullOrWhiteSpace(props.Text))
        {
            return Result.Failure<HtmlTextWidgetViewModel, ComponentErrorViewModel>(
                new ComponentErrorViewModel(NAME, ComponentType.Widget, "No text has been set for this widget."));
        }

        return new HtmlTextWidgetViewModel(props);
    }
}

public class HtmlTextWidgetProperties : BaseWidgetProperties
{
    [TextAreaComponent(
        Label = "Text",
        Order = 1)]
    public string Text { get; set; } = "";

    [CheckBoxComponent(
       Order = 0,
       Label = "Featured",
       Tooltip = "Toggle Background of the widget Contents",
       ExplanationText = "When checked, the title will render different background"
   )]
    public bool featuredBackground { get; set; } = false;

    [TextInputComponent(
       Label = "SectionPadding",
       Tooltip = "Adjust the padding of the added widget",
       ExplanationText = "Used to adjust the padding of the Section",
       Order = 3)]
    public string SectionPadding { get; set; } = "65";
}

public class HtmlTextWidgetViewModel(HtmlTextWidgetProperties props)
{
    public string Text { get; set; } = props.Text;

    public bool featuredBackground { get; set; } = props.featuredBackground;

    public string SectionPadding { get; set; } = props.SectionPadding;

}