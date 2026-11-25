using CMS.Automation;

using ETG.Admin.FormComponents.FormConditions;
using ETG.Web.Automation;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.FormAnnotations;

[assembly: RegisterAutomationTrigger<FormSubmittedOnPageTrigger>(
    identifier: FormSubmittedOnPageTrigger.IDENTIFIER,
    displayName: "Form submitted on page",
    Description = "Starts when a visitor submits a form on the pages you list here. Visiting a page without submitting a form does not start the process.",
    IconName = Icons.Form)]

namespace ETG.Web.Automation;

public class FormSubmittedOnPageTriggerData : IAutomationTriggerData
{
    public string Identifier => "ETG.FormSubmittedOnPageTriggerData";

    public string FormClassName { get; init; } = string.Empty;

    public int BizFormItemId { get; init; }

    public string PagePath { get; init; } = string.Empty;
}

public class FormSubmittedOnPageTriggerProperties : IAutomationTriggerProperties
{
    [DropDownComponent(
        Label = "Form",
        Order = 10,
        Placeholder = "Any form",
        ExplanationText = "Leave empty to start the process for any form submitted on the pages below, or select one form.",
        DataProviderType = typeof(FormOptionsProvider))]
    public string Form { get; set; } = string.Empty;

    [PageConditionsComponent(
        Label = "Pages",
        Order = 20,
        ExplanationText = "The pages where the form must be submitted. Enter a full URL or just the path (e.g. /contact-us); only the path is compared, so the same rules work on every environment. Query strings are ignored.")]
    [RequiredValidationRule]
    public string Pages { get; set; } = string.Empty;
}

public class FormSubmittedOnPageTrigger : AutomationTrigger<FormSubmittedOnPageTriggerData, FormSubmittedOnPageTriggerProperties>
{
    public const string IDENTIFIER = "ETG.FormSubmittedOnPageTrigger";

    public override Task<bool> Evaluate(
        AutomationTriggerContext context,
        FormSubmittedOnPageTriggerProperties properties,
        FormSubmittedOnPageTriggerData triggerData,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(properties.Form) &&
            !string.Equals(properties.Form, triggerData.FormClassName, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(false);
        }

        var rules = FormConditionSet.Parse(properties.Pages).Conditions
            .Where(r => !string.IsNullOrWhiteSpace(r.Value))
            .ToList();

        if (rules.Count == 0)
        {
            return Task.FromResult(false);
        }

        if (string.IsNullOrEmpty(triggerData.PagePath))
        {
            return Task.FromResult(false);
        }

        bool Matches(FormCondition rule) =>
            ValueComparer.Compare(triggerData.PagePath, PageUrlHelper.ToPath(rule.Value), rule.Operator);

        bool result = FormConditionSet.Parse(properties.Pages).Match == FormConditionSet.ALL
            ? rules.All(Matches)
            : rules.Any(Matches);

        return Task.FromResult(result);
    }
}

public static class PageUrlHelper
{
    public static string ToPath(string? urlOrPath)
    {
        if (string.IsNullOrWhiteSpace(urlOrPath))
        {
            return string.Empty;
        }

        string value = urlOrPath.Trim();

        string path = Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
                      (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri.AbsolutePath
            : value.Split('?', '#')[0];

        if (!path.StartsWith('/'))
        {
            path = "/" + path;
        }

        path = path.TrimEnd('/');
        return path.Length == 0 ? "/" : path.ToLowerInvariant();
    }
}
