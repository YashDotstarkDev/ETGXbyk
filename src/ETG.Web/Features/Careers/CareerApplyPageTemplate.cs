using CMS.ContentEngine;
using CMS.Websites;
using CMS.Websites.Routing;
using ETG.Core.Content;
using ETG.Web.Infrastructure;
using Kentico.Content.Web.Mvc;
using Kentico.Content.Web.Mvc.Routing;
using Kentico.PageBuilder.Web.Mvc.PageTemplates;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

[assembly: RegisterWebPageRoute(
    contentTypeName: Page.CONTENT_TYPE_NAME,
    controllerType: typeof(ETG.Web.Features.Careers.CareerApplyPageTemplateController),
    Path = "/careers/apply",
    WebsiteChannelNames = new[] { "ETG" }
)]

namespace ETG.Web.Features.Careers;

public sealed class CareerApplyPageTemplateProperties : IPageTemplateProperties
{
}

public sealed class CareerApplyPageTemplateController(
    IWebPageDataContextRetriever contextRetriever,
    IWebPageDataContextInitializer contextInitializer,
    IContentQueryExecutor queryExecutor,
    IWebsiteChannelContext channelContext,
    ILogger<CareerApplyPageTemplateController> logger,
    WebPageMetaService metaService) : Controller
{
    [HttpGet("~/careers/apply")]
    public async Task<IActionResult> Index()
    {
        return await HandleCareerApply(null);
    }

    [HttpGet("~/careers/{roleAlias}/apply")]
    public async Task<IActionResult> ApplyForRole(string roleAlias)
    {
        return await HandleCareerApply(roleAlias);
    }

    private async Task<IActionResult> HandleCareerApply(string? roleAlias)
    {
        try
        {
            Page? page = null;
            bool hasWebPageContext = false;

            if (contextRetriever.TryRetrieve(out var data) && data?.WebPage != null)
            {
                hasWebPageContext = true;
                var query = new ContentItemQueryBuilder()
                    .ForContentType(
                        Page.CONTENT_TYPE_NAME,
                        config => config
                            .ForWebsite(channelContext.WebsiteChannelName)
                            .WithLinkedItems(1)
                            .Where(w => w.WhereEquals("WebPageItemID", data.WebPage.WebPageItemID)));

                var result = await queryExecutor.GetMappedWebPageResult<Page>(
                    query,
                    cancellationToken: HttpContext.RequestAborted);
                page = result?.FirstOrDefault();
            }

            if (page == null)
            {
                var query = new ContentItemQueryBuilder()
                    .ForContentType(
                        Page.CONTENT_TYPE_NAME,
                        config => config
                            .ForWebsite(channelContext.WebsiteChannelName, PathMatch.Single("/careers/apply"))
                            .WithLinkedItems(1));

                var result = await queryExecutor.GetMappedWebPageResult<Page>(
                    query,
                    cancellationToken: HttpContext.RequestAborted);
                page = result?.FirstOrDefault();

                if (page != null)
                {
                    var routedPage = new RoutedWebPage
                    {
                        WebPageItemID = page.SystemFields.WebPageItemID,
                        WebPageItemGUID = page.SystemFields.WebPageItemGUID,
                        LanguageID = page.SystemFields.ContentItemCommonDataContentLanguageID,
                        LanguageName = "en",
                        ContentTypeName = Page.CONTENT_TYPE_NAME,
                        WebsiteChannelName = !string.IsNullOrWhiteSpace(channelContext.WebsiteChannelName)
                            ? channelContext.WebsiteChannelName
                            : "ETG"
                    };

                    contextInitializer.Initialize(routedPage);
                }
            }

            if (page == null)
            {
                logger.LogWarning("Unable to retrieve Career Apply page context.");
                return NotFound();
            }

            var roleTitle = Request.Query["role"].ToString();
            if (string.IsNullOrWhiteSpace(roleTitle))
            {
                if (string.IsNullOrWhiteSpace(roleAlias) && RouteData.Values.TryGetValue("roleAlias", out var roleAliasObj))
                {
                    roleAlias = roleAliasObj?.ToString();
                }

                if (!string.IsNullOrWhiteSpace(roleAlias))
                {
                    try
                    {
                        var rolesQuery = new ContentItemQueryBuilder()
                            .ForContentType(
                                CareerRole.CONTENT_TYPE_NAME,
                                config => config.ForWebsite(channelContext.WebsiteChannelName));

                        var roles = await queryExecutor.GetMappedWebPageResult<CareerRole>(
                            rolesQuery,
                            cancellationToken: HttpContext.RequestAborted);

                        var matchedRole = roles?.FirstOrDefault(r =>
                            string.Equals(
                                r.SystemFields.WebPageItemTreePath?.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault(),
                                roleAlias,
                                StringComparison.OrdinalIgnoreCase)
                            || string.Equals(r.SystemFields.WebPageItemName, roleAlias, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(r.CareerRoleTitle?.Replace(" ", "-"), roleAlias, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(r.DocumentName?.Replace(" ", "-"), roleAlias, StringComparison.OrdinalIgnoreCase));

                        if (matchedRole != null)
                        {
                            roleTitle = !string.IsNullOrWhiteSpace(matchedRole.CareerRoleTitle)
                                ? matchedRole.CareerRoleTitle
                                : matchedRole.DocumentName ?? matchedRole.SystemFields.WebPageItemName;
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Failed to resolve CareerRole by alias {RoleAlias}", roleAlias);
                    }

                    if (string.IsNullOrWhiteSpace(roleTitle))
                    {
                        roleTitle = roleAlias.Replace("-", " ");
                    }
                }
            }

            var viewModel = new CareerApplyPageViewModel
            {
                Page = page,
                HasWebPageContext = hasWebPageContext,
                Role = !string.IsNullOrWhiteSpace(roleTitle)
                    ? new CareerRoleInfoViewModel { Title = roleTitle.Trim() }
                    : null,
                Form = new CareerApplyFormViewModel
                {
                    Role = roleTitle?.Trim() ?? string.Empty,
                    PreferredContactMethod = "Email"
                }
            };

            if (page is IMetaDataSchema metaFields)
            {
                var heroImage = page.PageHeroImage?.OfType<ETG.Core.Content.MediaFile>().FirstOrDefault();
                metaService.SetMeta(metaFields, heroImage?.LegacyMediaFileAsset?.Url);
            }

            return View("~/Features/Careers/CareerApplyPage.cshtml", viewModel);
        }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            return new EmptyResult();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error loading Career Apply page.");
            return StatusCode(500);
        }
    }
}


public sealed class CareerApplyPageViewModel
{
    public Page Page { get; set; } = default!;
    public CareerRoleInfoViewModel? Role { get; set; }
    public CareerApplyFormViewModel Form { get; set; } = new();
    public bool HasWebPageContext { get; set; }
}

public sealed class CareerRoleInfoViewModel
{
    public string Title { get; set; } = string.Empty;
}
public sealed class CareerApplyFormViewModel
    : System.ComponentModel.DataAnnotations.IValidatableObject
{
    public string Role { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string PreferredContactMethod { get; set; } = "Email";
    public string Comments { get; set; } = string.Empty;
    public IFormFile? CVFile { get; set; }

    public string Friend { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;

    public IEnumerable<System.ComponentModel.DataAnnotations.ValidationResult>
        Validate(
            System.ComponentModel.DataAnnotations.ValidationContext
                validationContext)
    {
        const string namePattern =
            @"^\p{L}[\p{L}\p{M}]*(?:[ '\u2019-][\p{L}\p{M}]+)*$";

        foreach (var field in new[]
        {
            (Name: nameof(FirstName), Value: FirstName, Label: "first name"),
            (Name: nameof(LastName), Value: LastName, Label: "last name")
        })
        {
            if (string.IsNullOrWhiteSpace(field.Value) ||
                field.Value.Length > 100 ||
                !System.Text.RegularExpressions.Regex.IsMatch(
                    field.Value.Trim(),
                    namePattern,
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(100)))
            {
                yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                    $"Please enter a valid {field.Label} using letters, spaces, apostrophes or hyphens (maximum 100 characters).",
                    new[] { field.Name });
            }
        }

        // Retains the existing career handler's required email rule.
        if (string.IsNullOrWhiteSpace(Email) ||
            Email.Length > 254 ||
            Email.Any(char.IsWhiteSpace) ||
            Email.Any(char.IsControl) ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute()
                .IsValid(Email))
        {
            yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                "Please enter a valid email address.",
                new[] { nameof(Email) });
        }

        // Country code is optional.
        if (string.IsNullOrWhiteSpace(Phone))
        {
            yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                "Please enter your phone number.",
                new[] { nameof(Phone) });
        }
        else if (Phone.Length > 40)
        {
            yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                "Please enter a valid phone number.",
                new[] { nameof(Phone) });
        }
        else
        {
            string phone = Phone.Trim();

            int digitCount = phone.Count(c => c >= '0' && c <= '9');

            bool invalidFormat =
                !System.Text.RegularExpressions.Regex.IsMatch(
                    phone,
                    @"^\+?[0-9 ()-]+$",
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(100));

            bool insideParentheses = false;
            bool hasDigitInside = false;

            foreach (char character in phone)
            {
                if (character == '(')
                {
                    if (insideParentheses)
                    {
                        invalidFormat = true;
                        break;
                    }

                    insideParentheses = true;
                    hasDigitInside = false;
                }
                else if (character == ')')
                {
                    if (!insideParentheses || !hasDigitInside)
                    {
                        invalidFormat = true;
                        break;
                    }

                    insideParentheses = false;
                }
                else if (insideParentheses &&
                         character >= '0' && character <= '9')
                {
                    hasDigitInside = true;
                }
            }

            if (invalidFormat || insideParentheses || digitCount == 0)
            {
                yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                    "Please enter a valid phone number.",
                    new[] { nameof(Phone) });
            }
            else if (digitCount > 15)
            {
                yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                    "Please enter a valid phone number.",
                    new[] { nameof(Phone) });
            }
        }

        if (PreferredContactMethod != "Email" &&
            PreferredContactMethod != "Phone")
        {
            yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                "Please select Email or Phone.",
                new[] { nameof(PreferredContactMethod) });
        }

        if (!string.IsNullOrEmpty(Comments) &&
            (Comments.Length > 4000 ||
             Comments.Any(c =>
                 char.IsControl(c) &&
                 c != '\r' &&
                 c != '\n' &&
                 c != '\t')))
        {
            yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                "Comments must not exceed 4,000 characters or contain unsupported control characters.",
                new[] { nameof(Comments) });
        }
        // Reject SQL/XSS query payloads in comments without blocking normal text.
        else if (!string.IsNullOrEmpty(Comments) &&
                 System.Text.RegularExpressions.Regex.IsMatch(
                     Comments,
                     @"(\b(SELECT\s+\*|SELECT\s+.+\s+FROM|INSERT\s+INTO|UPDATE\s+.+\s+SET|DELETE\s+FROM|DROP\s+(TABLE|DATABASE)|ALTER\s+TABLE|TRUNCATE\s+TABLE|UNION(\s+ALL)?\s+SELECT|EXEC(UTE)?\s+)\b|(\bOR\b\s+['""]?\d+['""]?\s*=\s*['""]?\d+)|<\/?script\b|javascript:|on\w+\s*=)",
                     System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                     System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                     TimeSpan.FromMilliseconds(100)))
        {
            yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                "Please enter a valid message without script or query syntax.",
                new[] { nameof(Comments) });
        }

        if (!string.IsNullOrEmpty(Role) &&
            (Role.Length > 200 || Role.Any(char.IsControl)))
        {
            yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                "Please select a valid role.",
                new[] { nameof(Role) });
        }

        if (!string.IsNullOrEmpty(Friend))
        {
            yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                "Unable to submit this form.",
                new[] { nameof(Friend) });
        }

        if (CVFile == null || CVFile.Length == 0)
        {
            yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                "Please choose a CV file.",
                new[] { nameof(CVFile) });
        }
        else if (CVFile.Length > 10 * 1024 * 1024)
        {
            yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                "File size must not exceed 10 MB.",
                new[] { nameof(CVFile) });
        }
        else
        {
            string extension = System.IO.Path
                .GetExtension(CVFile.FileName)
                .ToLowerInvariant();

            if (extension != ".pdf" &&
                extension != ".doc" &&
                extension != ".docx")
            {
                yield return new System.ComponentModel.DataAnnotations.ValidationResult(
                    "Only PDF, DOC, and DOCX files are allowed.",
                    new[] { nameof(CVFile) });
            }
        }
    }
}