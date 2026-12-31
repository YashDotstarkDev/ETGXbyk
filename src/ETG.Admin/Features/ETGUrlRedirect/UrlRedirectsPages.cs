using System;
using System.Threading;
using System.Threading.Tasks;
using CMS;
using CMS.Membership;
using ETG.Admin;
using ETG.Admin.Features.ETGUrlRedirect;
using ETG.Core.Modules;
using ETG.Core.Operations.UrlRedirects;
using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using MediatR;

[assembly: UIApplication(
    identifier: UrlRedirectsApplicationPage.IDENTIFIER,
    type: typeof(UrlRedirectsApplicationPage),
    slug: "url-redirects",
    name: "URL Redirects",
    category: WebAdminModule.WEBSITE_CATEGORY,
    icon: Icons.ArrowRightTopSquare,
    templateName: TemplateNames.SECTION_LAYOUT)]

[assembly: RegisterObjectType(
    typeof(UrlRedirectInfo),
    UrlRedirectInfo.OBJECT_TYPE)]

[assembly: UIPage(
    parentType: typeof(UrlRedirectsApplicationPage),
    slug: "list",
    uiPageType: typeof(UrlRedirectsListPage),
    name: "URL Redirects",
    templateName: TemplateNames.LISTING,
    order: UIPageOrder.First)]

[assembly: UIPage(
    parentType: typeof(UrlRedirectsListPage),
    slug: "create",
    uiPageType: typeof(UrlRedirectCreatePage),
    name: "Create Redirect",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

[assembly: UIPage(
    parentType: typeof(UrlRedirectsListPage),
    slug: PageParameterConstants.PARAMETERIZED_SLUG,
    uiPageType: typeof(UrlRedirectEditSection),
    name: "Edit Redirect",
    templateName: TemplateNames.SECTION_LAYOUT,
    order: UIPageOrder.NoOrder)]

[assembly: UIPage(
    parentType: typeof(UrlRedirectEditSection),
    slug: "edit",
    uiPageType: typeof(UrlRedirectEditPage),
    name: "Edit",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.First)]

namespace ETG.Admin.Features.ETGUrlRedirect;

[UIPermission(SystemPermissions.VIEW)]
[UIPermission(SystemPermissions.CREATE)]
[UIPermission(SystemPermissions.UPDATE)]
[UIPermission(SystemPermissions.DELETE)]
public class UrlRedirectsApplicationPage : ApplicationPage
{
    public const string IDENTIFIER = "ETG.UrlRedirectsApplication";
}

[UIEvaluatePermission(SystemPermissions.VIEW)]
public class UrlRedirectsListPage : ListingPage
{
    protected override string ObjectType => UrlRedirectInfo.OBJECT_TYPE;

    public override Task ConfigurePage()
    {
        PageConfiguration.HeaderActions.AddLink<UrlRedirectCreatePage>("New Redirect");

        PageConfiguration.ColumnConfigurations
            .AddColumn(nameof(UrlRedirectInfo.UrlRedirectID), "ID", visible: false, searchable: false, sortable: true)
            .AddColumn(nameof(UrlRedirectInfo.SystemUrl), "System URL", visible: true, searchable: true, sortable: true)
            .AddColumn(nameof(UrlRedirectInfo.NewUrl), "New URL", visible: true, searchable: true, sortable: true)
            .AddColumn(nameof(UrlRedirectInfo.IsEnabled), "Active", visible: true, searchable: false, sortable: true);

        PageConfiguration.AddEditRowAction<UrlRedirectEditSection>();
        PageConfiguration.TableActions.AddDeleteAction(nameof(Delete));

        return base.ConfigurePage();
    }

    [PageCommand(Permission = SystemPermissions.DELETE)]
    public override Task<ICommandResponse<RowActionResult>> Delete(int id) => base.Delete(id);
}

[UIEvaluatePermission(SystemPermissions.CREATE)]
public class UrlRedirectCreatePage(
    IFormComponentMapper formComponentMapper,
    IFormDataBinder formDataBinder,
    IPageLinkGenerator pageLinkGenerator,
    IMediator mediator)
    : CreatePage<UrlRedirectInfo, UrlRedirectEditSection>(formComponentMapper, formDataBinder, pageLinkGenerator)
{
    public override Task ConfigurePage()
    {
        PageConfiguration.UIFormName = "create";
        PageConfiguration.SubmitConfiguration.Label = "Apply";
        return base.ConfigurePage();
    }

    protected override async Task FinalizeInfoObject(
        UrlRedirectInfo infoObject,
        IFormFieldValueProvider fieldValueProvider,
        CancellationToken cancellationToken)
    {
        await base.FinalizeInfoObject(infoObject, fieldValueProvider, cancellationToken);

        var validation = await mediator.Send(
            new ValidateUrlRedirectQuery(infoObject.SystemUrl, infoObject.NewUrl, EditingRedirectId: null),
            cancellationToken);

        if (!validation.IsValid)
        {
            throw new InvalidOperationException(validation.ErrorMessage ?? "Invalid redirect configuration.");
        }

        infoObject.SystemUrl = validation.NormalizedSystemUrl;
        infoObject.NewUrl = validation.NormalizedNewUrl;
        infoObject.UrlRedirectGUID = infoObject.UrlRedirectGUID == Guid.Empty ? Guid.NewGuid() : infoObject.UrlRedirectGUID;
        infoObject.UrlRedirectLastModified = DateTime.UtcNow;
    }
}

public class UrlRedirectEditSection : EditSectionPage<UrlRedirectInfo> { }

[UIEvaluatePermission(SystemPermissions.UPDATE)]
public class UrlRedirectEditPage(
    IFormComponentMapper formComponentMapper,
    IFormDataBinder formDataBinder,
    IMediator mediator)
    : InfoEditPage<UrlRedirectInfo>(formComponentMapper, formDataBinder)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(UrlRedirectEditSection))]
    public override int ObjectId { get; set; }

    public override Task ConfigurePage()
    {
        PageConfiguration.UIFormName = "edit";
        PageConfiguration.SubmitConfiguration.Label = "Apply";
        return base.ConfigurePage();
    }

    protected override async Task FinalizeInfoObject(
        UrlRedirectInfo infoObject,
        IFormFieldValueProvider fieldValueProvider,
        CancellationToken cancellationToken)
    {
        await base.FinalizeInfoObject(infoObject, fieldValueProvider, cancellationToken);

        var validation = await mediator.Send(
            new ValidateUrlRedirectQuery(infoObject.SystemUrl, infoObject.NewUrl, EditingRedirectId: ObjectId),
            cancellationToken);

        if (!validation.IsValid)
        {
            throw new InvalidOperationException(validation.ErrorMessage ?? "Invalid redirect configuration.");
        }

        infoObject.SystemUrl = validation.NormalizedSystemUrl;
        infoObject.NewUrl = validation.NormalizedNewUrl;
        infoObject.UrlRedirectLastModified = DateTime.UtcNow;
    }
}
