using System.Net;
using System.Text.RegularExpressions;

using CMS.DataEngine;
using CMS.FormEngine;

using ETG.Admin.FormComponents.FormConditions;

using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;

[assembly: RegisterFormComponent(
    FormConditionsFormComponent.IDENTIFIER,
    typeof(FormConditionsFormComponent),
    "Form conditions")]

[assembly: RegisterFormComponent(
    PageConditionsFormComponent.IDENTIFIER,
    typeof(PageConditionsFormComponent),
    "Page conditions")]

namespace ETG.Admin.FormComponents.FormConditions;

[ComponentAttribute(typeof(FormConditionsComponentAttribute))]
public sealed class FormConditionsFormComponent
    : FormComponent<FormConditionsProperties, FormConditionsClientProperties, string>
{
    public const string IDENTIFIER = "ETG.Admin.FormConditions";

    private static readonly Regex htmlTag = new("<[^>]*>", RegexOptions.Compiled);

    private static readonly HashSet<string> systemFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "FormInserted", "FormUpdated"
    };

    public override string ClientComponentName => "@website/web-admin/FormConditions";

    protected override Task ConfigureClientProperties(FormConditionsClientProperties clientProperties)
    {
        string formClassName = Properties.FormClassName ?? string.Empty;

        clientProperties.FormSelected = !string.IsNullOrWhiteSpace(formClassName);
        clientProperties.Fields = GetFields(formClassName);
        clientProperties.PageMode = false;

        return base.ConfigureClientProperties(clientProperties);
    }

    private static FormConditionField[] GetFields(string formClassName)
    {
        if (string.IsNullOrWhiteSpace(formClassName))
        {
            return [];
        }

        var dataClass = DataClassInfoProvider.GetDataClassInfo(formClassName);
        if (dataClass is null || string.IsNullOrEmpty(dataClass.ClassFormDefinition))
        {
            return [];
        }

        return new FormInfo(dataClass.ClassFormDefinition)
            .GetFields<FormFieldInfo>()
            .Where(f => !f.PrimaryKey && !systemFields.Contains(f.Name))
            .Select(f => new FormConditionField { Value = f.Name, Label = Caption(f) })
            .OrderBy(f => f.Label)
            .ToArray();
    }

    private static string Caption(FormFieldInfo field)
    {
        string caption = WebUtility.HtmlDecode(htmlTag.Replace(field.Caption ?? string.Empty, string.Empty))
            .Trim()
            .TrimEnd('*', ':')
            .Trim();

        return string.IsNullOrWhiteSpace(caption) ? field.Name : caption;
    }
}

public sealed class FormConditionsComponentAttribute : FormComponentAttribute
{
}

public sealed class FormConditionsProperties : FormComponentProperties
{
    public string FormClassName { get; set; } = string.Empty;
}

public sealed class FormConditionsClientProperties : FormComponentClientProperties<string>
{
    public FormConditionField[] Fields { get; set; } = [];

    public bool FormSelected { get; set; }

    public bool PageMode { get; set; }
}

public sealed class FormConditionField
{
    public string Value { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;
}

public sealed class FormConditionsConfigurator : FormComponentConfigurator<FormConditionsFormComponent>
{
    public const string FORM_FIELD_NAME = "Form";

    public override Task Configure(
        FormConditionsFormComponent formComponent,
        IFormFieldValueProvider formFieldValueProvider,
        CancellationToken cancellationToken)
    {
        formComponent.Properties.FormClassName =
            formFieldValueProvider.TryGet<string>(FORM_FIELD_NAME, out var formClassName)
                ? formClassName ?? string.Empty
                : string.Empty;

        return Task.CompletedTask;
    }
}

[ComponentAttribute(typeof(PageConditionsComponentAttribute))]
public sealed class PageConditionsFormComponent
    : FormComponent<FormConditionsProperties, FormConditionsClientProperties, string>
{
    public const string IDENTIFIER = "ETG.Admin.PageConditions";

    public override string ClientComponentName => "@website/web-admin/FormConditions";

    protected override Task ConfigureClientProperties(FormConditionsClientProperties clientProperties)
    {
        clientProperties.PageMode = true;
        clientProperties.FormSelected = true;
        clientProperties.Fields = [];

        return base.ConfigureClientProperties(clientProperties);
    }
}

public sealed class PageConditionsComponentAttribute : FormComponentAttribute
{
}
