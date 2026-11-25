using System.Text.Json;

using CMS.Automation;
using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.OnlineForms;
using CMS.OnlineForms.Types;

using ETG.Admin.FormComponents.FormConditions;
using ETG.Web.Automation;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.FormAnnotations;

[assembly: RegisterAutomationTrigger<EnquirySubmittedTrigger>(
    identifier: EnquirySubmittedTrigger.IDENTIFIER,
    displayName: "Form submitted",
    Description = "Starts when a visitor submits the selected website form. Optionally, start it only when the submitted values match the conditions you add.",
    IconName = Icons.Form)]

namespace ETG.Web.Automation;

public static class EnquirySources
{
    public const string Any = "Any";
    public const string EnquirePage = "EnquirePage";
    public const string TourEnquiry = "TourEnquiry";
    public const string ContactUs = "ContactUs";
}

public class EnquirySubmittedTriggerData : IAutomationTriggerData
{
    public string Identifier => "ETG.EnquirySubmittedTriggerData";

    public string FormClassName { get; init; } = string.Empty;

    public int BizFormItemId { get; init; }

    public string Source { get; init; } = string.Empty;

    public string EffectiveFormClassName =>
        string.IsNullOrWhiteSpace(FormClassName) ? EnquireItem.CLASS_NAME : FormClassName;
}

public class EnquirySubmittedTriggerProperties : IAutomationTriggerProperties
{
    [DropDownComponent(
        Label = "Form",
        Order = 10,
        Placeholder = "Select a form",
        ExplanationText = "The form that starts this process when a visitor submits it.",
        DataProviderType = typeof(FormOptionsProvider))]
    [RequiredValidationRule]
    public string Form { get; set; } = string.Empty;

    [DropDownComponent(
        Label = "Submitted from",
        Order = 20,
        Placeholder = "Select a page",
        ExplanationText = "The page the form was submitted on. Choose \"Any page\" (or leave empty) to start the process wherever the form is used.",
        Options = EnquirySources.Any + ";Any page\n" +
                  EnquirySources.EnquirePage + ";Enquire page\n" +
                  EnquirySources.TourEnquiry + ";Tour enquiry\n" +
                  EnquirySources.ContactUs + ";Contact us page")]
    [VisibleIfEqualTo(nameof(Form), EnquireItem.CLASS_NAME)]
    public string Source { get; set; } = string.Empty;

    [FormConditionsComponent(
        Label = "Conditions",
        Order = 30,
        ExplanationText = "Optional. Start the process only when the submitted values match these conditions. Leave empty to start it for every submission.")]
    [FormComponentConfiguration(typeof(FormConditionsConfigurator), nameof(Form))]
    public string Conditions { get; set; } = string.Empty;

    public string EnquireField { get; set; } = string.Empty;
    public string CompetitionField { get; set; } = string.Empty;
    public string CompetitionAgentsField { get; set; } = string.Empty;
    public string CareerRoleApplicationField { get; set; } = string.Empty;
    public string OtherField { get; set; } = string.Empty;
    public string Operator { get; set; } = string.Empty;
    public string ExpectedValue { get; set; } = string.Empty;

    public FormConditionSet GetConditionSet()
    {
        var set = FormConditionSet.Parse(Conditions);
        if (set.Conditions.Count > 0)
        {
            return set;
        }

        string legacyField = new[] { EnquireField, CompetitionField, CompetitionAgentsField, CareerRoleApplicationField, OtherField }
            .FirstOrDefault(f => !string.IsNullOrWhiteSpace(f))?.Trim() ?? string.Empty;

        return legacyField.Length == 0
            ? set
            : new FormConditionSet(FormConditionSet.ANY, [new FormCondition(legacyField, Operator, ExpectedValue)]);
    }
}

public sealed record FormCondition(string Field, string Operator, string Value);

public sealed record FormConditionSet(string Match, IReadOnlyList<FormCondition> Conditions)
{
    public const string ANY = "Any";
    public const string ALL = "All";

    private static readonly JsonSerializerOptions jsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static FormConditionSet Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new FormConditionSet(ANY, []);
        }

        try
        {
            var dto = JsonSerializer.Deserialize<Dto>(json, jsonOptions);
            var conditions = (dto?.Conditions ?? [])
                .Where(c => !string.IsNullOrWhiteSpace(c.Field))
                .Select(c => new FormCondition(c.Field!.Trim(), c.Operator ?? string.Empty, c.Value ?? string.Empty))
                .ToList();

            return new FormConditionSet(string.Equals(dto?.Match, ALL, StringComparison.OrdinalIgnoreCase) ? ALL : ANY, conditions);
        }
        catch (JsonException)
        {
            return new FormConditionSet(ANY, []);
        }
    }

    private sealed class Dto
    {
        public string? Match { get; set; }
        public List<DtoCondition>? Conditions { get; set; }
    }

    private sealed class DtoCondition
    {
        public string? Field { get; set; }
        public string? Operator { get; set; }
        public string? Value { get; set; }
    }
}

public class FormOptionsProvider(IInfoProvider<BizFormInfo> formProvider) : IDropDownOptionsProvider
{
    public async Task<IEnumerable<DropDownOptionItem>> GetOptionItems()
    {
        var forms = await formProvider.Get()
            .OrderBy(nameof(BizFormInfo.FormDisplayName))
            .GetEnumerableTypedResultAsync();

        return forms
            .Select(f => new
            {
                f.FormDisplayName,
                ClassName = DataClassInfoProvider.GetDataClassInfo(f.FormClassID)?.ClassName
            })
            .Where(f => !string.IsNullOrEmpty(f.ClassName))
            .Select(f => new DropDownOptionItem { Value = f.ClassName!, Text = f.FormDisplayName })
            .ToList();
    }
}

public class EnquirySubmittedTrigger : AutomationTrigger<EnquirySubmittedTriggerData, EnquirySubmittedTriggerProperties>
{
    public const string IDENTIFIER = "ETG.EnquirySubmittedTrigger";

    public override Task<bool> Evaluate(
        AutomationTriggerContext context,
        EnquirySubmittedTriggerProperties properties,
        EnquirySubmittedTriggerData triggerData,
        CancellationToken cancellationToken)
    {
        string form = string.IsNullOrWhiteSpace(properties.Form) ? EnquireItem.CLASS_NAME : properties.Form;

        if (!string.Equals(form, triggerData.EffectiveFormClassName, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(false);
        }

        bool isEnquire = string.Equals(form, EnquireItem.CLASS_NAME, StringComparison.OrdinalIgnoreCase);
        if (isEnquire &&
            !string.IsNullOrEmpty(properties.Source) &&
            properties.Source != EnquirySources.Any &&
            !string.Equals(properties.Source, triggerData.Source, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(false);
        }

        var conditionSet = properties.GetConditionSet();
        if (conditionSet.Conditions.Count == 0)
        {
            return Task.FromResult(true);
        }

        BizFormItem item = BizFormItemProvider.GetItem(triggerData.BizFormItemId, triggerData.EffectiveFormClassName);
        if (item is null)
        {
            return Task.FromResult(false);
        }

        bool Matches(FormCondition condition) =>
            item.ContainsColumn(condition.Field) &&
            ValueComparer.Compare(item.GetStringValue(condition.Field, string.Empty), condition.Value, condition.Operator);

        bool result = conditionSet.Match == FormConditionSet.ALL
            ? conditionSet.Conditions.All(Matches)
            : conditionSet.Conditions.Any(Matches);

        return Task.FromResult(result);
    }
}

public enum ComparisonOperator
{
    Equals = 0,
    Contains = 1,
    NotEquals = 2,
    DoesNotContain = 3,
    StartsWith = 4,
    IsEmpty = 5,
    IsNotEmpty = 6
}

public static class ValueComparer
{
    public static bool Compare(string? actualValue, string? expectedValue, string? operatorName)
    {
        actualValue = actualValue?.Trim() ?? string.Empty;
        expectedValue = expectedValue?.Trim() ?? string.Empty;

        if (!Enum.TryParse(operatorName, ignoreCase: true, out ComparisonOperator op))
        {
            op = ComparisonOperator.Equals;
        }

        return op switch
        {
            ComparisonOperator.Equals => string.Equals(actualValue, expectedValue, StringComparison.OrdinalIgnoreCase),
            ComparisonOperator.Contains => actualValue.Contains(expectedValue, StringComparison.OrdinalIgnoreCase),
            ComparisonOperator.NotEquals => !string.Equals(actualValue, expectedValue, StringComparison.OrdinalIgnoreCase),
            ComparisonOperator.DoesNotContain => !actualValue.Contains(expectedValue, StringComparison.OrdinalIgnoreCase),
            ComparisonOperator.StartsWith => actualValue.StartsWith(expectedValue, StringComparison.OrdinalIgnoreCase),
            ComparisonOperator.IsEmpty => actualValue.Length == 0,
            ComparisonOperator.IsNotEmpty => actualValue.Length > 0,
            _ => false
        };
    }
}

public sealed class FormAutomationService(
    IAutomationTriggerDispatcher triggerDispatcher,
    IInfoProvider<ContactInfo> contactProvider,
    IHttpContextAccessor httpContextAccessor,
    ILogger<FormAutomationService> logger)
{
    public async Task FireFormSubmittedAsync(
        BizFormItem item,
        string formClassName,
        ContactInfo? contact = null,
        string? email = null,
        string? source = null,
        CancellationToken cancellationToken = default)
    {
        if (item is null || item.ItemID <= 0 || string.IsNullOrWhiteSpace(formClassName))
        {
            return;
        }

        try
        {
            contact ??= await ResolveContactAsync(email, cancellationToken);

            if (contact is null || string.IsNullOrWhiteSpace(contact.ContactEmail))
            {
                logger.LogInformation(
                    "Form automation not started for {Form} record {ItemID}: no contact with an email address.",
                    formClassName, item.ItemID);
                return;
            }

            await triggerDispatcher.FireTrigger<EnquirySubmittedTrigger>(
                new AutomationTriggerDispatch(contact, new EnquirySubmittedTriggerData
                {
                    FormClassName = formClassName,
                    BizFormItemId = item.ItemID,
                    Source = source ?? string.Empty
                }),
                cancellationToken);

            string pagePath = GetSubmittedPagePath();
            await triggerDispatcher.FireTrigger<FormSubmittedOnPageTrigger>(
                new AutomationTriggerDispatch(contact, new FormSubmittedOnPageTriggerData
                {
                    FormClassName = formClassName,
                    BizFormItemId = item.ItemID,
                    PagePath = pagePath
                }),
                cancellationToken);

            logger.LogInformation(
                "Form automation triggers fired. Form: {Form}, ItemID: {ItemID}, ContactID: {ContactID}, Source: {Source}, Page: {Page}",
                formClassName, item.ItemID, contact.ContactID, source, pagePath);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Firing the form automation trigger failed. Form: {Form}, ItemID: {ItemID}", formClassName, item.ItemID);
        }
    }

    private string GetSubmittedPagePath()
    {
        string referer = httpContextAccessor.HttpContext?.Request.Headers.Referer.ToString() ?? string.Empty;
        return PageUrlHelper.ToPath(referer);
    }

    private async Task<ContactInfo?> ResolveContactAsync(string? email, CancellationToken cancellationToken)
    {
        email = email?.Trim() ?? string.Empty;

        var current = ContactManagementContext.GetCurrentContact(false);
        if (current is not null &&
            (email.Length == 0 || string.Equals(current.ContactEmail?.Trim(), email, StringComparison.OrdinalIgnoreCase)))
        {
            return current;
        }

        if (email.Length == 0)
        {
            return null;
        }

        var contacts = await contactProvider.Get()
            .WhereEquals(nameof(ContactInfo.ContactEmail), email)
            .OrderByDescending(nameof(ContactInfo.ContactLastModified))
            .TopN(1)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

        return contacts.FirstOrDefault();
    }
}

public sealed class EnquiryAutomationService(FormAutomationService formAutomationService)
{
    public Task FireEnquirySubmittedAsync(
        ContactInfo? contact,
        EnquireItem item,
        string source,
        CancellationToken cancellationToken = default) =>
        formAutomationService.FireFormSubmittedAsync(
            item,
            EnquireItem.CLASS_NAME,
            contact,
            source: source,
            cancellationToken: cancellationToken);
}
