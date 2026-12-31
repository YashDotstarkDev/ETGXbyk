using CMS.ContentEngine;
using CMS.FormEngine;
using CMS.Helpers;
using CMS.OnlineForms;
using CMS.OnlineForms.Types;
using CMS.Websites;
using ETG.Core;
using ETG.Core.Content;
using ETG.Core.Content.Forms;
using ETG.Core.Models;
using ETG.Core.Models.Tour;
using ETG.Web.Automation;
using ETG.Web.Components.ViewComponents.SubscribeNow;
using ETG.Web.Infrastructure;
using ETG.Web.Services;
using ETG.Web.Services.Email;
using ETG.Web.Services.Storage;
using ETG.Web.Services.Tour;
using ETG.Web.Services.Utm;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations;
namespace ETG.Web.Controllers;

[Route("form")]
[EnableRateLimiting("FormSubmission")]
public class FormController : Controller
{
    private readonly IContentQueryExecutor _executor;
    private readonly IContentQueryExecutionOptionsCreator _queryOptionsCreator;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ReCaptchaSettings _captchaOptions;

    private readonly CaptchaValidator _captchaValidator;
    private readonly ILogger<FormController> logger;
    private readonly IUtmService _utmService;
    private readonly IShareLinksService _shareLinksService;
    private readonly IBlobStorageService _blobStorageService;
    private readonly IFormEmailService _formEmailService;
    private readonly IDestinationNotificationEmailService _destinationNotificationEmailService;
    private readonly ContactTagService _contactTagService;
    private readonly EnquiryAutomationService _enquiryAutomationService;
    private readonly FormAutomationService _formAutomationService;

    public FormController(
        IContentQueryExecutor executor,
        IContentQueryExecutionOptionsCreator queryOptionsCreator,
        IHttpContextAccessor httpContextAccessor,
        ILogger<FormController> logger,
        IUtmService utmService,
        IShareLinksService shareLinksService,
        IBlobStorageService blobStorageService,
        IOptions<ReCaptchaSettings> captchaOptions,
        IFormEmailService formEmailService,
        IDestinationNotificationEmailService destinationNotificationEmailService,
        CaptchaValidator captchaValidator,
        ContactTagService contactTagService,
        EnquiryAutomationService enquiryAutomationService,
        FormAutomationService formAutomationService)
    {
        _executor = executor;
        _utmService = utmService;
        _shareLinksService = shareLinksService;
        _blobStorageService = blobStorageService;
        _queryOptionsCreator = queryOptionsCreator;
        _httpContextAccessor = httpContextAccessor;
        _captchaOptions = captchaOptions.Value;
        _formEmailService = formEmailService;
        _destinationNotificationEmailService = destinationNotificationEmailService;
        _captchaValidator = captchaValidator;
        _contactTagService = contactTagService;
        _enquiryAutomationService = enquiryAutomationService;
        _formAutomationService = formAutomationService;
        this.logger = logger;
    }

    #region[Competition/Subscribe now VC]
    [HttpPost("~/api/competition/subscribe")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SubscribeNow([FromForm] SubscribeNowViewModel model)
    {
        // Honeypot check
        if (!string.IsNullOrWhiteSpace(model.Friend))
        {
            logger.LogWarning("Honeypot validation failed for Subscribe Now.");
            return BadRequest(new
            {
                success = false,
                message = "Please check your details."
            });
        }

        // Validate reCAPTCHA
        var (isCaptchaValid, captchaError, captchaErrorCode) = await ValidateRecaptcha("subscribe_now_submit");
        if (!isCaptchaValid)
        {
            logger.LogWarning(
                "Subscribe Now failed reCAPTCHA validation: {Error} (Code: {Code})",
                captchaError,
                captchaErrorCode);

            return BadRequest(new
            {
                success = false,
                message = captchaError,
                errorCode = captchaErrorCode
            });
        }

        if (!ModelState.IsValid)
        {
            var error = ModelState[nameof(model.EmailAddress)]?.Errors
                             .FirstOrDefault()?.ErrorMessage
                         ?? ModelState[nameof(model.IsTravelAgent)]?.Errors
                             .FirstOrDefault()?.ErrorMessage
                         ?? ModelState[nameof(model.FirstName)]?.Errors
                             .FirstOrDefault()?.ErrorMessage
                         ?? ModelState[nameof(model.LastName)]?.Errors
                             .FirstOrDefault()?.ErrorMessage
                         ?? "Please check your details.";

            return BadRequest(new
            {
                success = false,
                message = error
            });
        }

        var agentSelection = model.IsTravelAgent?.Trim();

        if (agentSelection != "Yes" && agentSelection != "No")
        {
            return BadRequest(new
            {
                success = false,
                message = "Please check your details."
            });
        }

        try
        {
            model.EmailAddress = model.EmailAddress.Trim();
            model.IsTravelAgent = agentSelection;

            var saved = await GetSubscribeNowQuery.SaveAsync(model, _formEmailService, logger, _contactTagService, _formAutomationService);

            if (!saved)
            {
                return StatusCode(500, new
                {
                    success = false,
                    message = "Subscription could not be saved."
                });
            }

            Response.Cookies.Append(
                "ETGSubscriptionCompleted",
                "true",
                new CookieOptions
                {
                    Expires = DateTimeOffset.UtcNow.AddYears(1),
                    Path = "/",
                    HttpOnly = true,
                    Secure = Request.IsHttps,
                    SameSite = SameSiteMode.Lax,
                    IsEssential = false
                });

            return Ok(new
            {
                success = true,
                message = "Thank you for subscribing to Entire Travel Group.\n\n" +
                  "We have just sent an email to the address you provided. If you do not receive it, check your junk email folder, and if the email arrives there please make sure you mark our email as a safe sender.\n\n" +
                  "The Team at Entire Travel Group"
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Subscribe Now submission failed");

            return StatusCode(500, new
            {
                success = false,
                message = "Subscription could not be saved. Please try again."
            });
        }
    }

    #endregion

    #region Tour Enquiry

    [HttpPost("~/enquire/submit")]
    [ActionName("TourEnquire")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(TourEnquireViewModel model)
    {
        if (model?.Form == null)
        {
            return BadRequest();
        }

        // Honeypot check
        if (!string.IsNullOrWhiteSpace(model.Form.Friend))
        {
            logger.LogWarning("Honeypot validation failed for Tour Enquiry.");
            model.Form.ErrorMessage = "Please enter valid values.";
            return await ReturnEnquireView(model);
        }

        // 1. Validate reCAPTCHA
        var (isCaptchaValid, captchaError, captchaErrorCode) = await ValidateRecaptcha("tour_enquire_submit");
        if (!isCaptchaValid)
        {
            logger.LogWarning("Tour enquiry failed reCAPTCHA validation: {Error} (Code: {Code})", captchaError, captchaErrorCode);
            model.Form.ErrorMessage = captchaError;
            return await ReturnEnquireView(model);
        }

        if (!ModelState.IsValid)
        {
            model.Form.ErrorMessage = ModelState.Values
                .SelectMany(value => value.Errors)
                .Select(error =>
                    string.IsNullOrWhiteSpace(error.ErrorMessage)
                        ? "Invalid value."
                        : error.ErrorMessage)
                .FirstOrDefault()
                ?? "Please correct the validation errors.";

            return await ReturnEnquireView(model);
        }

        if (string.IsNullOrWhiteSpace(model.Form.FirstName))
        {
            model.Form.ErrorMessage = "Please enter your first name.";
            return await ReturnEnquireView(model);
        }

        if (model.Form.FirstName.Any(char.IsDigit))
        {
            model.Form.ErrorMessage = "First name cannot contain numbers.";
            return await ReturnEnquireView(model);
        }

        if (string.IsNullOrWhiteSpace(model.Form.LastName))
        {
            model.Form.ErrorMessage = "Please enter your last name.";
            return await ReturnEnquireView(model);
        }

        if (model.Form.LastName.Any(char.IsDigit))
        {
            model.Form.ErrorMessage = "Last name cannot contain numbers.";
            return await ReturnEnquireView(model);
        }

        if (string.Equals(model.Form.FirstName.Trim(), model.Form.LastName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            model.Form.ErrorMessage = "First and last name cannot be the same.";
            return await ReturnEnquireView(model);
        }

        if (model.Form.FirstName.Contains("http", StringComparison.OrdinalIgnoreCase) ||
            model.Form.LastName.Contains("http", StringComparison.OrdinalIgnoreCase))
        {
            model.Form.ErrorMessage = "Please enter valid values.";
            return await ReturnEnquireView(model);
        }

        var isEmailPreferred = string.Equals(
            model.Form.PreferredContactMethod,
            "Email",
            StringComparison.OrdinalIgnoreCase);

        var isPhonePreferred = string.Equals(
            model.Form.PreferredContactMethod,
            "Phone",
            StringComparison.OrdinalIgnoreCase);

        if (!isEmailPreferred && !isPhonePreferred)
        {
            model.Form.ErrorMessage = "Please select Email or Phone.";
            return await ReturnEnquireView(model);
        }

        // Email is required only when Email is preferred.
        if (isEmailPreferred &&
            string.IsNullOrWhiteSpace(model.Form.Email))
        {
            model.Form.ErrorMessage = "Please enter your email address.";
            return await ReturnEnquireView(model);
        }

        // Validate email whenever one is supplied.
        if (!string.IsNullOrEmpty(model.Form.Email))
        {
            var email = model.Form.Email;

            if (email.Length > 254 ||
                email.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) ||
                !new EmailAddressAttribute().IsValid(email))
            {
                model.Form.ErrorMessage = "Please enter a valid email address.";
                return await ReturnEnquireView(model);
            }

            var atIndex = email.LastIndexOf('@');

            if (atIndex <= 0 ||
                atIndex > 64 ||
                atIndex >= email.Length - 1)
            {
                model.Form.ErrorMessage = "Please enter a valid email address.";
                return await ReturnEnquireView(model);
            }

            var domain = email[(atIndex + 1)..];

            if (!domain.Contains('.') ||
                domain.EndsWith(".", StringComparison.Ordinal) ||
                Uri.CheckHostName(domain) != UriHostNameType.Dns)
            {
                model.Form.ErrorMessage =
                    "Please enter an email address with a valid domain, such as name@example.com.";
                return await ReturnEnquireView(model);
            }
        }

        // Phone is required only when Phone is preferred.
        if (isPhonePreferred &&
            string.IsNullOrWhiteSpace(model.Form.Phone))
        {
            model.Form.ErrorMessage = "Please enter your phone number.";
            return await ReturnEnquireView(model);
        }

        // Validate phone whenever one is supplied.
        if (!string.IsNullOrEmpty(model.Form.Phone))
        {
            // Maximum 15 digits, with an optional leading +.
            if (!System.Text.RegularExpressions.Regex.IsMatch(
                    model.Form.Phone,
                    @"\A\+?[0-9]{1,15}\z"))
            {
                model.Form.ErrorMessage =
                    "Enter up to 15 digits, including the country code, with an optional leading +.";
                return await ReturnEnquireView(model);
            }

            if (model.Form.Phone.StartsWith("+", StringComparison.Ordinal) &&
                model.Form.Phone[1] == '0')
            {
                model.Form.ErrorMessage =
                    "An international country code cannot start with zero.";
                return await ReturnEnquireView(model);
            }
        }

        var enquireItem = new EnquireItem
        {
            Firstname = model.Form.FirstName.Trim(),
            Lastname = model.Form.LastName.Trim(),
            Email = model.Form.Email?.Trim() ?? string.Empty,
            Phone = model.Form.Phone?.Trim() ?? string.Empty,
            PreferredContactMethod = model.Form.PreferredContactMethod,
            TourCode = model.Form.TourCode,
            TourName = model.Form.TourName,
            TourClass = model.Form.TourClass,
            TourDepartureCity = model.Form.TourDepartureCity,
            TourQuotedPrice = ParseQuotedPrice(model.Form.TourQuotedPrice),
            PriceCurrency = string.IsNullOrWhiteSpace(model.Form.PriceCurrency)
                            ? "AUD"
                            : model.Form.PriceCurrency,
            PreferredDestination = model.Form.PreferredDestination,
            TourDiscountText = model.Form.TourDiscountText,
            TourDate = model.Form.TourDate,
            DepartureDate = model.Form.DepartureDate,
            ReturnDate = model.Form.ReturnDate,
            SubscribeToNewsletter = model.Form.SubscribeToNewsletter,
            Message = model.Form.Message?.Trim() ?? string.Empty
        };
        var tourUrl = model.Form.TourLink;
        enquireItem.TourLink = tourUrl;

        var utm = _utmService.GetUtmCookie();
        if (utm != null)
        {
            enquireItem.UTMSource =
                utm.utm_source ?? string.Empty;

            enquireItem.UTMMedium =
                utm.utm_medium ?? string.Empty;

            enquireItem.UTMCampaign =
                utm.utm_campaign ?? string.Empty;

            enquireItem.UTMContent =
                utm.utm_content ?? string.Empty;

            enquireItem.UTMTerm =
                utm.utm_term ?? string.Empty;
        }

        var overrideNotificationEmail = await _destinationNotificationEmailService
            .GetNotificationEmailAsync(enquireItem.PreferredDestination, HttpContext.RequestAborted);

        using (DestinationNotificationEmailOverride.BeginScope(overrideNotificationEmail))
        {
            BizFormItemProvider.SetItem(enquireItem);
        }

        CMS.ContactManagement.ContactInfo? enquiryContact = null;
        try
        {
            enquiryContact = await _contactTagService.TagEnquireContactAsync(
                enquireItem.Email,
                enquireItem.Firstname,
                enquireItem.Lastname,
                enquireItem.Phone,
                enquireItem.SubscribeToNewsletter,
                HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Tour enquiry contact tagging failed. ItemID: {ItemID}", enquireItem.ItemID);
        }

        await _enquiryAutomationService.FireEnquirySubmittedAsync(
            enquiryContact, enquireItem, EnquirySources.TourEnquiry, HttpContext.RequestAborted);

        var formData = new Dictionary<string, string?>
        {
            ["Firstname"] = enquireItem.Firstname,
            ["Lastname"] = enquireItem.Lastname,
            ["Email"] = enquireItem.Email,
            ["Phone"] = enquireItem.Phone,
            ["PreferredContactMethod"] = enquireItem.PreferredContactMethod,
            ["TourCode"] = enquireItem.TourCode,
            ["TourName"] = enquireItem.TourName,
            ["TourClass"] = enquireItem.TourClass,
            ["TourDepartureCity"] = enquireItem.TourDepartureCity,
            ["TourQuotedPrice"] = enquireItem.TourQuotedPrice.ToString(),
            ["PriceCurrency"] = enquireItem.PriceCurrency,
            ["PreferredDestination"] = enquireItem.PreferredDestination,
            ["TourDiscountText"] = enquireItem.TourDiscountText,
            ["TourDate"] = enquireItem.TourDate?.ToString(),
            ["DepartureDate"] = enquireItem.DepartureDate?.ToString(),
            ["ReturnDate"] = enquireItem.ReturnDate?.ToString(),
            ["SubscribeToNewsletter"] =
    enquireItem.SubscribeToNewsletter.ToString(),
            ["Message"] = enquireItem.Message
        };
        try
        {
            if (!string.IsNullOrWhiteSpace(enquireItem.Email))
            {
                await _formEmailService.SendCustomerConfirmationAsync(
                    FormEmailNames.Enquire,
                    enquireItem.Email,
                    formData);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Enquire confirmation email failed. ItemID: {ItemID}",
                enquireItem.ItemID);
        }
        if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
        {
            return Json(new { success = true, redirectUrl = "/enquire/thank-you" });
        }
        return Redirect("/enquire/thank-you");
    }

    private async Task<Tour?> GetTour(string tourCode)
    {
        if (string.IsNullOrWhiteSpace(tourCode))
        {
            return null;
        }

        var query = new ContentItemQueryBuilder()
            .ForContentType(
                Tour.CONTENT_TYPE_NAME,
                config => config
                    .ForWebsite("ETG")
                    .WithLinkedItems(2)
                    .Where(where =>
                        where.WhereEquals(
                            nameof(Tour.TourCode),
                            tourCode)));

        var tours = await _executor.GetMappedWebPageResult<Tour>(query, _queryOptionsCreator.Create());
        return tours.FirstOrDefault();
    }

    private async Task<IActionResult> ReturnEnquireView(TourEnquireViewModel model)
    {
        var tour = await GetTour(model.Form.TourCode);
        if (tour == null)
        {
            return NotFound();
        }
        model.Tour = tour;
        ViewData["BreadCrumbTour"] = tour;
        return View("~/Features/TourPackage/TourEnquire.cshtml", model);
    }
    private static int ParseQuotedPrice(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return 0;
        }

        return int.TryParse(value, out var price) ? price : 0;
    }
    #endregion

    #region Main Enquiry
    [HttpPost("~/form/enquire")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GenericEnquire(EnquireFormPageViewModel model)
    {
        if (model?.Form == null)
        {
            return Json(new
            {
                success = false,
                message = "Invalid form submission."
            });
        }

        // Honeypot check
        if (!string.IsNullOrWhiteSpace(model.Form.Friend))
        {
            logger.LogWarning("Honeypot validation failed for Generic Enquiry.");
            return Json(new
            {
                success = false,
                message = "Please enter valid values."
            });
        }

        // Run the existing custom validation method explicitly.
        if (!model.Form.Validate())
        {
            return Json(new
            {
                success = false,
                message = model.Form.ErrorMessage
            });
        }

        var errors = new Dictionary<string, string>();

        if (string.IsNullOrWhiteSpace(model.Form.FirstName))
        {
            errors["firstName"] = "Please enter a valid first name";
        }

        if (string.IsNullOrWhiteSpace(model.Form.LastName))
        {
            errors["lastName"] = "Please enter a valid last name";
        }

        if (model.Form.PreferredContactType == "Email" &&
            string.IsNullOrWhiteSpace(model.Form.Email))
        {
            errors["email"] = "Please enter your email address.";
        }
        else if (!string.IsNullOrEmpty(model.Form.Email) &&
                 !new EmailAddressAttribute().IsValid(model.Form.Email.Trim()))
        {
            errors["email"] = "Email must be a valid e-mail";
        }

        if (model.Form.PreferredContactType == "Phone" &&
            string.IsNullOrWhiteSpace(model.Form.Phone))
        {
            errors["phone"] = "Please enter your phone number.";
        }

        if (!string.IsNullOrWhiteSpace(model.Form.FirstName) &&
            model.Form.FirstName.Any(char.IsDigit))
        {
            errors["firstName"] =
                "First name cannot contain numbers.";
        }

        if (!string.IsNullOrWhiteSpace(model.Form.LastName) &&
            model.Form.LastName.Any(char.IsDigit))
        {
            errors["lastName"] =
                "Last name cannot contain numbers.";
        }

        if (errors.Count > 0)
        {
            return Json(new
            {
                success = false,
                errors
            });
        }

        var (isCaptchaValid, captchaError, captchaErrorCode) = await ValidateRecaptcha("generic_enquire_submit");
        if (!isCaptchaValid)
        {
            return Json(new
            {
                success = false,
                message = captchaError,
                errorCode = captchaErrorCode
            });
        }

        if (string.Equals(model.Form.FirstName.Trim(), model.Form.LastName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return Json(new
            {
                success = false,
                errors = new Dictionary<string, string>
                {
                    ["firstName"] = "First and last name cannot be the same.",
                    ["lastName"] = "First and last name cannot be the same."
                }
            });
        }

        if (model.Form.FirstName.Contains(
                "http",
                StringComparison.OrdinalIgnoreCase) ||
            model.Form.LastName.Contains(
                "http",
                StringComparison.OrdinalIgnoreCase))
        {
            return Json(new
            {
                success = false,
                message = "Please enter valid values."
            });
        }

        if (string.IsNullOrWhiteSpace(model.Form.Email) &&
            string.Equals(
                model.Form.PreferredContactType,
                "Email",
                StringComparison.OrdinalIgnoreCase))
        {
            return Json(new
            {
                success = false,
                message = "Please enter your email address."
            });
        }

        var enquireItem = new EnquireItem
        {
            Firstname = model.Form.FirstName.Trim(),
            Lastname = model.Form.LastName.Trim(),

            Email = model.Form.Email?.Trim() ?? string.Empty,
            Phone = model.Form.Phone?.Trim() ?? string.Empty,

            DepartureDate = null,
            ReturnDate = null,

            PreferredContactMethod =
                model.Form.PreferredContactType,

            PreferredTourType =
                model.Form.PreferredTourType,

            PreferredDestination =
                model.Form.PreferredDestination,

            PreferredExperience =
                model.Form.PreferredExperience,

            Message =
                model.Form.Message?.Trim() ?? string.Empty,

            SubscribeToNewsletter =
                model.Form.SubscribeToNewsletter
        };

        var utm = _utmService.GetUtmCookie();
        if (utm != null)
        {
            enquireItem.UTMSource =
                utm.utm_source ?? string.Empty;

            enquireItem.UTMMedium =
                utm.utm_medium ?? string.Empty;

            enquireItem.UTMCampaign =
                utm.utm_campaign ?? string.Empty;

            enquireItem.UTMContent =
                utm.utm_content ?? string.Empty;

            enquireItem.UTMTerm =
                utm.utm_term ?? string.Empty;
        }

        var overrideNotificationEmail = await _destinationNotificationEmailService
            .GetNotificationEmailAsync(enquireItem.PreferredDestination, HttpContext.RequestAborted);

        using (DestinationNotificationEmailOverride.BeginScope(overrideNotificationEmail))
        {
            BizFormItemProvider.SetItem(enquireItem);
        }

        CMS.ContactManagement.ContactInfo? enquiryContact = null;
        try
        {
            enquiryContact = await _contactTagService.TagEnquireContactAsync(
                enquireItem.Email,
                enquireItem.Firstname,
                enquireItem.Lastname,
                enquireItem.Phone,
                enquireItem.SubscribeToNewsletter,
                HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Generic enquiry contact tagging failed. ItemID: {ItemID}", enquireItem.ItemID);
        }

        await _enquiryAutomationService.FireEnquirySubmittedAsync(
            enquiryContact, enquireItem, EnquirySources.EnquirePage, HttpContext.RequestAborted);

        return Redirect("/enquire/thank-you");
    }
    #endregion

    #region Contact Us Enquiry

    [HttpPost("~/form/contact")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ContactEnquire([Bind(Prefix = "Form")] ContactUsFormViewModel form)
    {
        if (form == null)
        {
            logger.LogWarning(
                "Contact Us enquiry submission received with an invalid model.");

            return BadRequest(new
            {
                success = false,
                message = "Invalid form submission."
            });
        }

        if (!ModelState.IsValid)
        {
            return Json(new
            {
                success = false,
                message = "Please correct the validation errors.",
                errors = ModelState
                    .Where(entry => entry.Value != null &&
                                    entry.Value.Errors.Count > 0)
                    .ToDictionary(
                        entry => entry.Key,
                        entry => entry.Value!.Errors
                            .Select(error =>
                                string.IsNullOrWhiteSpace(error.ErrorMessage)
                                    ? "Invalid value."
                                    : error.ErrorMessage)
                            .ToArray())
            });
        }

        try
        {
            var (isCaptchaValid, captchaError, captchaErrorCode) = await ValidateRecaptcha("contact_us_submit");

            if (!isCaptchaValid)
            {
                logger.LogWarning(
                    "Contact Us enquiry failed reCAPTCHA validation: {Error} (Code: {Code})",
                    captchaError,
                    captchaErrorCode);

                return Json(new
                {
                    success = false,
                    message = captchaError,
                    errorCode = captchaErrorCode
                });
            }

            var errors = new Dictionary<string, string>();

            if (string.IsNullOrWhiteSpace(form.FirstName))
            {
                errors["firstName"] = "Please enter a valid first name";
            }

            if (string.IsNullOrWhiteSpace(form.LastName))
            {
                errors["lastName"] = "Please enter a valid last name";
            }

            if (form.PreferredContactType == "Email" &&
           string.IsNullOrWhiteSpace(form.Email))
            {
                errors["email"] = "Please enter your email address.";
            }
            else if (!string.IsNullOrWhiteSpace(form.Email) &&
                     !new EmailAddressAttribute().IsValid(form.Email))
            {
                errors["email"] = "Please enter a valid email address.";
            }

            //if (string.IsNullOrWhiteSpace(form.Email))
            //{
            //    errors["email"] = "Email must be a valid e-mail";
            //}
            //else if (!new EmailAddressAttribute().IsValid(form.Email))
            //{
            //    errors["email"] = "Email must be a valid e-mail";
            //}

            if (!string.IsNullOrWhiteSpace(form.FirstName) &&
                form.FirstName.Any(char.IsDigit))
            {
                errors["firstName"] = "First name cannot contain numbers.";
            }

            if (!string.IsNullOrWhiteSpace(form.LastName) &&
                form.LastName.Any(char.IsDigit))
            {
                errors["lastName"] = "Last name cannot contain numbers.";
            }

            if (errors.Count > 0)
            {
                return Json(new
                {
                    success = false,
                    message = "Please correct the validation errors.",
                    errors
                });
            }

            if (form.FirstName.Contains(
                    "http",
                    StringComparison.OrdinalIgnoreCase) ||
                form.LastName.Contains(
                    "http",
                    StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning(
                    "Potential spam detected in Contact Us enquiry.");

                return Json(new
                {
                    success = false,
                    message = "Please enter valid values."
                });
            }

            if (!string.IsNullOrWhiteSpace(form.Friend))
            {
                logger.LogWarning(
                    "Honeypot validation failed for Contact Us enquiry.");

                return Json(new
                {
                    success = false,
                    message = "Please enter valid values."
                });
            }

            var enquireItem = new EnquireItem
            {
                Firstname = form.FirstName.Trim(),
                Lastname = form.LastName.Trim(),
                Email = form.Email?.Trim() ?? string.Empty,
                Phone = form.Phone?.Trim() ?? string.Empty,
                PreferredContactMethod = form.PreferredContactType,
                Message = form.Message?.Trim() ?? string.Empty,
                SubscribeToNewsletter = form.SubscribeToNewsletter,
                StoreView = "Contact Us",
                Status = "New"
            };

            var utm = _utmService.GetUtmCookie();

            if (utm != null)
            {
                enquireItem.UTMSource = utm.utm_source ?? string.Empty;
                enquireItem.UTMMedium = utm.utm_medium ?? string.Empty;
                enquireItem.UTMCampaign = utm.utm_campaign ?? string.Empty;
                enquireItem.UTMContent = utm.utm_content ?? string.Empty;
                enquireItem.UTMTerm = utm.utm_term ?? string.Empty;
            }

            BizFormItemProvider.SetItem(enquireItem);

            CMS.ContactManagement.ContactInfo? enquiryContact = null;

            try
            {
                enquiryContact = await _contactTagService.TagEnquireContactAsync(
                    enquireItem.Email,
                    enquireItem.Firstname,
                    enquireItem.Lastname,
                    enquireItem.Phone,
                    enquireItem.SubscribeToNewsletter,
                    HttpContext.RequestAborted);
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Contact Us enquiry contact tagging failed. ItemID: {ItemID}",
                    enquireItem.ItemID);
            }

            await _enquiryAutomationService.FireEnquirySubmittedAsync(
                enquiryContact,
                enquireItem,
                EnquirySources.ContactUs,
                HttpContext.RequestAborted);

            if (enquireItem.ItemID <= 0)
            {
                logger.LogError(
                    "Contact Us enquiry could not be saved to the Enquire BizForm.");

                return StatusCode(500, new
                {
                    success = false,
                    message = "Your enquiry could not be saved. Please try again."
                });
            }

            logger.LogInformation(
                "Contact Us enquiry saved successfully. Enquire Item ID: {ItemID}",
                enquireItem.ItemID);

            var formData = new Dictionary<string, string?>
            {
                ["Firstname"] = enquireItem.Firstname,
                ["Lastname"] = enquireItem.Lastname,
                ["Email"] = enquireItem.Email,
                ["Phone"] = enquireItem.Phone,
                ["PreferredContactMethod"] = enquireItem.PreferredContactMethod,
                ["TourCode"] = enquireItem.TourCode,
                ["TourName"] = enquireItem.TourName,
                ["TourClass"] = enquireItem.TourClass,
                ["TourDepartureCity"] = enquireItem.TourDepartureCity,
                ["TourQuotedPrice"] = enquireItem.TourQuotedPrice.ToString(),
                ["PriceCurrency"] = enquireItem.PriceCurrency,
                ["PreferredDestination"] = enquireItem.PreferredDestination,
                ["TourDiscountText"] = enquireItem.TourDiscountText,
                ["TourDate"] = enquireItem.TourDate?.ToString(),
                ["DepartureDate"] = enquireItem.DepartureDate?.ToString(),
                ["ReturnDate"] = enquireItem.ReturnDate?.ToString(),
                ["SubscribeToNewsletter"] =
                    enquireItem.SubscribeToNewsletter.ToString(),
                ["Message"] = enquireItem.Message
            };

            try
            {
                await _formEmailService.SendCustomerConfirmationAsync(
                    FormEmailNames.Enquire,
                    enquireItem.Email,
                    formData);
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Enquire confirmation email failed. ItemID: {ItemID}",
                    enquireItem.ItemID);
            }

            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
            {
                return Json(new
                {
                    success = true,
                    redirectUrl = "/contact-us/thank-you"
                });
            }

            return Redirect("/contact-us/thank-you");
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Error while processing Contact Us enquiry.");

            return StatusCode(500, new
            {
                success = false,
                message = "Something went wrong while submitting your enquiry. Please try again."
            });
        }
    }

    #endregion

    #region Career Application Form

    [HttpPost("career-apply")]
    [HttpPost("~/api/careers/apply")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CareerApply([FromForm] ETG.Web.Features.Careers.CareerApplyFormViewModel form)
    {
        if (form == null)
        {
            return BadRequest(new { success = false, message = "Invalid form submission." });
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(form.Friend))
            {
                logger.LogWarning("Honeypot validation failed for Career Application.");
                return Json(new { success = false, message = "Please enter valid values." });
            }

            var (isCaptchaValid, captchaError, captchaErrorCode) = await ValidateRecaptcha("career_apply_submit");
            if (!isCaptchaValid)
            {
                return Json(new { success = false, message = captchaError, errorCode = captchaErrorCode });
            }

            if (!ModelState.IsValid)
            {
                return Json(new
                {
                    success = false,
                    message = "Please correct the validation errors.",
                    errors = ModelState
                        .Where(entry => entry.Value != null &&
                                        entry.Value.Errors.Count > 0)
                        .ToDictionary(
                            entry => entry.Key,
                            entry => entry.Value!.Errors
                                .Select(error =>
                                    string.IsNullOrWhiteSpace(error.ErrorMessage)
                                        ? "Invalid value."
                                        : error.ErrorMessage)
                                .First())
                });
            }

            var errors = new Dictionary<string, string>();

            if (string.IsNullOrWhiteSpace(form.FirstName) || !HasVowel(form.FirstName))
                errors["firstName"] = "Please enter a valid first name";

            if (string.IsNullOrWhiteSpace(form.LastName) || !HasVowel(form.LastName))
                errors["lastName"] = "Please enter a valid last name";

            if (string.IsNullOrWhiteSpace(form.Email) || !new EmailAddressAttribute().IsValid(form.Email))
                errors["email"] = "Please enter a valid email address";

            if (string.IsNullOrWhiteSpace(form.Phone))
                errors["phone"] = "Please enter a valid value";

            if (form.CVFile == null || form.CVFile.Length == 0)
            {
                errors["cvFile"] = "Please choose a file";
            }
            else
            {
                const long MaxFileSizeBytes = 10 * 1024 * 1024;
                if (form.CVFile.Length > MaxFileSizeBytes)
                {
                    errors["cvFile"] = "File size must not exceed 10 MB";
                }
                else
                {
                    var allowedExtensions = new[] { ".pdf", ".doc", ".docx" };
                    var extension = Path.GetExtension(form.CVFile.FileName).ToLowerInvariant();
                    if (!allowedExtensions.Contains(extension))
                    {
                        errors["cvFile"] = "Only PDF, DOC, and DOCX files are allowed.";
                    }
                    else if (!IsValidFileContent(form.CVFile, extension))
                    {
                        logger.LogWarning("Invalid file content detected for extension {Extension}", extension);
                        errors["cvFile"] = "File content does not match the file type. Please upload a valid document.";
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(form.Friend))
            {
                return Json(new { success = false, message = "Please enter valid values." });
            }

            if (errors.Any())
            {
                return Json(new { success = false, errors });
            }

            var cvRelativePath = await _blobStorageService.UploadCvAsync(form.CVFile!, "jobs");
            var cvFullUrl = Uri.TryCreate(cvRelativePath, UriKind.Absolute, out _)
                ? cvRelativePath
                : cvRelativePath.RelativePathToAbsoluteURL(Request);

            var applicationItem = new ETG.Core.Content.Forms.CareerRoleApplicationItem
            {
                FirstName = form.FirstName.Trim(),
                LastName = form.LastName.Trim(),
                Phone = form.Phone.Trim(),
                Email = form.Email.Trim(),
                PreferredContactMethod = form.PreferredContactMethod ?? "Email",
                Comments = form.Comments?.Trim() ?? string.Empty,
                CVFilePath = cvFullUrl,
                Role = form.Role?.Trim() ?? string.Empty
            };

            BizFormItemProvider.SetItem(applicationItem);

            await _formAutomationService.FireFormSubmittedAsync(
                applicationItem,
                ETG.Core.Content.Forms.CareerRoleApplicationItem.CLASS_NAME,
                email: applicationItem.Email,
                cancellationToken: HttpContext.RequestAborted);
            var formData = new Dictionary<string, string?>
            {
                ["Firstname"] = applicationItem.FirstName,
                ["Lastname"] = applicationItem.LastName,
                ["Email"] = applicationItem.Email,
                ["Phone"] = applicationItem.Phone,
                ["CVFilePath"] = applicationItem.CVFilePath,
                ["Role"] = applicationItem.CVFilePath,
                ["PreferredContactMethod"] = applicationItem.PreferredContactMethod,
                ["Message"] = applicationItem.Comments
            };
            try
            {
                await _formEmailService.SendCustomerConfirmationAsync(
        FormEmailNames.CareerRoleApplication,
        applicationItem.Email,
        formData);
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Enquire confirmation email failed. ItemID: {ItemID}",
                    applicationItem.ItemID);
            }
            if (applicationItem.ItemID <= 0)
            {
                logger.LogError("Career application could not be saved to BizForm.CareerRoleApplication.");
                return StatusCode(500, new { success = false, message = "Your application could not be saved. Please try again." });
            }

            logger.LogInformation(
                "Career application saved successfully. Career Item ID: {ItemID}",
                applicationItem.ItemID);

            return Json(new { success = true, redirectUrl = "/careers/apply/thank-you" });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error while processing career application.");
            return StatusCode(500, new { success = false, message = "Something went wrong while submitting your application. Please try again." });
        }
    }

    #endregion

    private async Task<(bool IsValid, string ErrorMessage, string? ErrorCode)> ValidateRecaptcha(string expectedAction)
    {
        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext == null)
        {
            return (false, "Unable to validate reCAPTCHA.", "no_http_context");
        }

        var responseToken = httpContext.Request.Form["g-recaptcha-response"].FirstOrDefault();
        var result = await _captchaValidator.ValidateCaptcha(responseToken, expectedAction);

        if (!result.IsSuccess)
        {
            logger.LogWarning(
                "reCAPTCHA validation failed for action '{Action}'. Error: '{Error}', Code: '{Code}', Score: {Score}, Hostname: '{Hostname}'",
                expectedAction,
                result.ErrorMessage,
                result.ErrorCode,
                result.Score,
                result.Hostname);
        }

        return (result.IsSuccess, result.ErrorMessage ?? string.Empty, result.ErrorCode);
    }
    private static bool HasVowel(string? input) =>
        !string.IsNullOrWhiteSpace(input) && input.Any(c => "aeiouyAEIOUY".Contains(c));

    private static bool IsValidFileContent(IFormFile file, string extension)
    {
        const int SignatureSize = 8;
        var buffer = new byte[SignatureSize];

        using (var stream = file.OpenReadStream())
        {
            var bytesRead = stream.Read(buffer, 0, SignatureSize);
            if (bytesRead < 4)
            {
                return false;
            }
        }

        if (extension == ".pdf")
        {
            return buffer[0] == 0x25 && buffer[1] == 0x50 &&
                   buffer[2] == 0x44 && buffer[3] == 0x46;
        }

        if (extension == ".doc" || extension == ".docx")
        {
            bool isDoc = buffer[0] == 0xD0 && buffer[1] == 0xCF &&
                        buffer[2] == 0x11 && buffer[3] == 0xE0;

            bool isDocx = buffer[0] == 0x50 && buffer[1] == 0x4B &&
                         (buffer[2] == 0x03 || buffer[2] == 0x05);

            return isDoc || isDocx;
        }

        return false;
    }
}
