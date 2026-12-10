using CMS.Base;
using CMS.ContactManagement;
using CMS.ContentEngine;
using CMS.ContentEngine.Internal;
using CMS.Core;
using CMS.DataEngine;
using CMS.EmailEngine;
using CMS.EmailEngine.Internal;
using CMS.EmailLibrary;
using CMS.EmailLibrary.Internal;
using CMS.EmailMarketing;
using CMS.EmailMarketing.Internal;
using CMS.Helpers;
using CMS.Membership;
using CMS.OnlineForms.Types;
using ETG.Core.Content.Forms;
using Kentico.Xperience.Admin.DigitalMarketing.Internal;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ETG.Admin.Features.EnquiryManagement.Enquires;

/// <summary>
/// Sends the existing Xperience Email Channel email to the newly assigned consultant.
/// Each failure stage is logged separately so the Event Log identifies the failing step.
/// </summary>
public sealed class EnquiryAssignmentEmailService
{
    private const string AssignmentEmailCodeName = "EnquiryConsultantNotification-q22kuw5q";

    private static readonly Regex MacroPlaceholderRegex = new(
        @"\{%\s*([A-Za-z0-9_.]+)\s*%\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex DynamicTextPlaceholderRegex = new(
        @"\{\{\s*([A-Za-z0-9_.]+)(?:\s*,\s*([^}]*?))?\s*\}\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly IEmailService emailService;
    private readonly IUserInfoProvider users;
    private readonly IEventLogService eventLog;

    public EnquiryAssignmentEmailService(
        IEmailService emailService,
        IUserInfoProvider users,
        Microsoft.Extensions.Configuration.IConfiguration configuration,
        IEventLogService eventLog)
    {
        this.emailService = emailService ?? throw new ArgumentNullException(nameof(emailService));
        this.users = users ?? throw new ArgumentNullException(nameof(users));
        this.eventLog = eventLog ?? throw new ArgumentNullException(nameof(eventLog));
    }

    /// <returns>True when Kentico's email service accepts the message; false when a stage fails.</returns>
    public async Task<bool> SendAssignmentEmailAsync(EnquireItem enquiry, Guid assignedUserGuid)
    {
        if (enquiry is null || assignedUserGuid == Guid.Empty)
        {
            return false;
        }

        string stage = "RECIPIENT_VALIDATION";
        try
        {
            var consultant = users.Get()
                .WhereEquals(nameof(UserInfo.UserGUID), assignedUserGuid)
                .FirstOrDefault();

            if (consultant is null)
            {
                throw new InvalidOperationException(
                    $"Assigned consultant '{assignedUserGuid}' was not found. Enquiry ID: {enquiry.ItemID}.");
            }

            string recipientEmail = ValidationHelper.GetString(
                consultant.GetValue(nameof(UserInfo.Email)), string.Empty).Trim();

            if (!ValidationHelper.IsEmail(recipientEmail))
            {
                throw new InvalidOperationException(
                    $"Assigned consultant '{consultant.UserName}' has an invalid or empty email address. Enquiry ID: {enquiry.ItemID}.");
            }

            // A. EMAIL CONFIGURATION LOOKUP
            stage = "EMAIL_CONFIGURATION_LOOKUP";
            var emailConfigurationProvider = Service.Resolve<IInfoProvider<EmailConfigurationInfo>>();
            if (emailConfigurationProvider is null)
            {
                throw new InvalidOperationException("IInfoProvider<EmailConfigurationInfo> is not registered.");
            }

            var emailConfiguration = await emailConfigurationProvider.GetAsync(AssignmentEmailCodeName);
            if (emailConfiguration is null)
            {
                throw new InvalidOperationException(
                    $"Email configuration '{AssignmentEmailCodeName}' was not found. Verify the exact Code name and that the email configuration is available in this environment.");
            }

            if (emailConfiguration.EmailConfigurationContentItemID <= 0)
            {
                throw new InvalidOperationException(
                    $"Email configuration '{AssignmentEmailCodeName}' has no valid content item ID.");
            }

            if (emailConfiguration.EmailConfigurationEmailChannelID <= 0)
            {
                throw new InvalidOperationException(
                    $"Email configuration '{AssignmentEmailCodeName}' has no valid email channel ID.");
            }

            // B. EMAIL TEMPLATE RENDERING
            stage = "EMAIL_TEMPLATE_RENDERING";
            var contentItems = Service.Resolve<IInfoProvider<ContentItemInfo>>();
            var emailChannels = Service.Resolve<IInfoProvider<EmailChannelInfo>>();
            var emailChannelSenders = Service.Resolve<IInfoProvider<EmailChannelSenderInfo>>();
            var emailTemplates = Service.Resolve<IInfoProvider<EmailTemplateInfo>>();
            var contactProvider = Service.Resolve<IInfoProvider<ContactInfo>>();
            var emailContentResolverFactory = Service.Resolve<IEmailContentResolverFactory>();
            var markupBuilderFactory = Service.Resolve<IEmailMarkupBuilderFactory>();
            var languageRetriever = Service.Resolve<IEmailChannelLanguageRetriever>();
            var contentItemDataRetriever = Service.Resolve<IContentItemDataInfoRetriever>();
            var senderEmailProvider = Service.Resolve<IEmailChannelSenderEmailProvider>();

            var contentItem = await contentItems.GetAsync(emailConfiguration.EmailConfigurationContentItemID);
            if (contentItem is null)
            {
                throw new InvalidOperationException(
                    $"Content item ID '{emailConfiguration.EmailConfigurationContentItemID}' for '{AssignmentEmailCodeName}' was not found.");
            }

            var contentLanguage = await languageRetriever.GetEmailChannelLanguageInfoOrThrow(
                emailConfiguration.EmailConfigurationEmailChannelID);

            // Prefer published email data, falling back to latest draft when the email is saved as a draft.
            var contentItemData = await contentItemDataRetriever.GetContentItemData(
                contentItem,
                contentLanguage.ContentLanguageID,
                false);

            if (contentItemData is null)
            {
                contentItemData = await contentItemDataRetriever.GetContentItemData(
                    contentItem,
                    contentLanguage.ContentLanguageID,
                    true);
            }
            else
            {
                var publishedValues = new EmailContentTypeSpecificFieldValues(contentItemData);
                if (publishedValues.EmailSenderID <= 0)
                {
                    var latestData = await contentItemDataRetriever.GetContentItemData(
                        contentItem,
                        contentLanguage.ContentLanguageID,
                        true);
                    if (latestData is not null)
                    {
                        contentItemData = latestData;
                    }
                }
            }

            if (contentItemData is null)
            {
                throw new InvalidOperationException("Email content item data could not be loaded for the channel language.");
            }

            var emailFieldValues = new EmailContentTypeSpecificFieldValues(contentItemData);
            if (string.IsNullOrWhiteSpace(emailFieldValues.EmailSubject))
            {
                throw new InvalidOperationException(
                    $"Email '{AssignmentEmailCodeName}' has an empty subject.");
            }

            var emailChannel = (await emailChannels.Get()
                    .WhereEquals(nameof(EmailChannelInfo.EmailChannelID), emailConfiguration.EmailConfigurationEmailChannelID)
                    .GetEnumerableTypedResultAsync())
                .FirstOrDefault();
            if (emailChannel is null)
            {
                throw new InvalidOperationException(
                    $"Email channel ID '{emailConfiguration.EmailConfigurationEmailChannelID}' for '{AssignmentEmailCodeName}' was not found.");
            }

            var sender = await emailChannelSenders.GetAsync(emailFieldValues.EmailSenderID);
            if (sender is null)
            {
                throw new InvalidOperationException(
                    $"Sender ID '{emailFieldValues.EmailSenderID}' selected in '{AssignmentEmailCodeName}' was not found. Select a Sender in the email's Properties in Kentico Admin.");
            }

            string senderAddress = await senderEmailProvider.GetEmailAddress(
                emailChannel.EmailChannelID,
                sender.EmailChannelSenderName);
            if (!ValidationHelper.IsEmail(senderAddress))
            {
                throw new InvalidOperationException(
                    $"The sender configured in '{AssignmentEmailCodeName}' has an invalid or empty email address.");
            }

            var currentContact = (await contactProvider.Get()
                    .WhereEquals(nameof(ContactInfo.ContactEmail), recipientEmail)
                    .GetEnumerableTypedResultAsync())
                .FirstOrDefault()
                ?? new ContactInfo { ContactEmail = recipientEmail };

            var recipient = new Recipient
            {
                Email = recipientEmail,
                FirstName = consultant.FirstName,
                LastName = consultant.LastName
            };

            AbstractEmailDataContext dataContext = emailConfiguration.EmailConfigurationPurpose switch
            {
                EmailPurpose.Automation => new AutomationEmailDataContext { Recipient = recipient },
                EmailPurpose.Regular => new RegularEmailDataContext { Recipient = recipient },
                _ => new FormAutoresponderEmailDataContext { Recipient = recipient }
            };

            var placeholders = BuildPlaceholders(enquiry, consultant, recipientEmail);
            string mergedTemplate = string.Empty;

            // For macro-based email templates, read the raw template code first so Kentico's MacroResolver
            // and UnresolvedMacrosRemover do not strip enquiry placeholders like {%id%} or {%firstname%}.
            if (emailFieldValues.EmailTemplateID.HasValue && emailFieldValues.EmailTemplateID.Value > 0 && emailTemplates is not null)
            {
                var emailTemplate = await emailTemplates.GetAsync(emailFieldValues.EmailTemplateID.Value);
                if (emailTemplate is not null && !string.IsNullOrWhiteSpace(emailTemplate.EmailTemplateCode))
                {
                    mergedTemplate = ReplaceContentTypeFieldMacros(
                        emailTemplate.EmailTemplateCode,
                        contentItemData,
                        placeholders);
                }
            }

            if (string.IsNullOrWhiteSpace(mergedTemplate))
            {
                var markupBuilder = await markupBuilderFactory.Create(emailConfiguration);
                if (markupBuilder is null)
                {
                    throw new InvalidOperationException("Email markup builder could not be created.");
                }

                mergedTemplate = await markupBuilder.BuildEmailForSending(
                    emailConfiguration,
                    SetEmailContext(dataContext.MailoutGuid, currentContact, recipientEmail, emailConfiguration));
            }

            if (string.IsNullOrWhiteSpace(mergedTemplate))
            {
                throw new InvalidOperationException(
                    $"Email template returned empty markup for '{AssignmentEmailCodeName}'.");
            }

            mergedTemplate = ReplaceEnquiryPlaceholders(mergedTemplate, placeholders, htmlEncode: true);

            var contentResolver = await emailContentResolverFactory.Create(emailConfiguration, default);
            if (contentResolver is null)
            {
                throw new InvalidOperationException("Email content resolver could not be created.");
            }

            string emailBody = await contentResolver.Resolve(
                emailConfiguration,
                mergedTemplate,
                EmailContentFilterType.Sending,
                dataContext);

            if (string.IsNullOrWhiteSpace(emailBody))
            {
                throw new InvalidOperationException(
                    $"Email rendered an empty email body for '{AssignmentEmailCodeName}'. Check the email template source code and content.");
            }

            string subject = ReplaceEnquiryPlaceholders(emailFieldValues.EmailSubject, placeholders, htmlEncode: false);
            string itemIdText = enquiry.ItemID.ToString(CultureInfo.InvariantCulture);
            if (!subject.Contains(itemIdText, StringComparison.OrdinalIgnoreCase))
            {
                subject = $"{subject} - Enquiry #{itemIdText}";
            }

            string? plainTextBody = string.IsNullOrWhiteSpace(emailFieldValues.EmailPlainText)
                ? null
                : ReplaceEnquiryPlaceholders(emailFieldValues.EmailPlainText, placeholders, htmlEncode: false);

            // C. EMAIL SENDING
            stage = "EMAIL_SENDING";
            using var message = new EmailMessage
            {
                From = $"\"{sender.EmailChannelSenderDisplayName}\" <{senderAddress}>",
                Recipients = recipientEmail,
                Subject = subject,
                Body = emailBody,
                PlainTextBody = plainTextBody,
                EmailFormat = string.IsNullOrWhiteSpace(plainTextBody) ? EmailFormatEnum.Html : EmailFormatEnum.Both,
                EmailConfigurationID = emailConfiguration.EmailConfigurationID,
                MailoutGuid = dataContext.MailoutGuid
            };

            await emailService.SendEmail(message);
            return true;
        }
        catch (Exception ex)
        {
            // The stage code makes it possible to distinguish lookup, rendering and transport failures.
            eventLog.LogException(
                nameof(EnquiryAssignmentEmailService),
                $"ASSIGNMENT_{stage}_FAILED",
                new InvalidOperationException(
                    $"Assignment email failed at stage '{stage}'. Enquiry ID: {enquiry.ItemID}; assigned user GUID: {assignedUserGuid}.", ex));
            return false;
        }
    }

    private static Dictionary<string, string> BuildPlaceholders(
        EnquireItem enquiry,
        UserInfo consultant,
        string consultantEmail)
    {
        string id = enquiry.ItemID.ToString(CultureInfo.InvariantCulture);
        string status = string.IsNullOrWhiteSpace(enquiry.Status) ? "New" : enquiry.Status.Trim();
        string firstName = enquiry.Firstname?.Trim() ?? string.Empty;
        string lastName = enquiry.Lastname?.Trim() ?? string.Empty;
        string phone = enquiry.Phone?.Trim() ?? string.Empty;
        string email = enquiry.Email?.Trim() ?? string.Empty;

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = id,
            ["enquiryid"] = id,
            ["enquiry_id"] = id,
            ["itemid"] = id,
            ["status"] = status,
            ["firstname"] = firstName,
            ["first_name"] = firstName,
            ["lastname"] = lastName,
            ["last_name"] = lastName,
            ["phone"] = phone,
            ["phonenumber"] = phone,
            ["phone_number"] = phone,
            ["phonename"] = phone,
            ["email"] = email,
            ["emailaddress"] = email,
            ["email_address"] = email,
            ["preferreddestination"] = enquiry.PreferredDestination?.Trim() ?? string.Empty,
            ["destination"] = enquiry.PreferredDestination?.Trim() ?? string.Empty,
            ["tourcode"] = enquiry.TourCode?.Trim() ?? string.Empty,
            ["tourname"] = enquiry.TourName?.Trim() ?? string.Empty,
            ["message"] = enquiry.Message?.Trim() ?? string.Empty,
            ["consultantname"] = EnquiryWorkflow.DisplayName(consultant),
            ["consultantfirstname"] = consultant.FirstName?.Trim() ?? string.Empty,
            ["consultantlastname"] = consultant.LastName?.Trim() ?? string.Empty,
            ["consultantemail"] = consultantEmail
        };
    }

    private static string ReplaceContentTypeFieldMacros(
        string templateCode,
        IDataContainer contentItemData,
        IReadOnlyDictionary<string, string> enquiryPlaceholders)
    {
        return MacroPlaceholderRegex.Replace(templateCode, match =>
        {
            string key = match.Groups[1].Value;
            if (enquiryPlaceholders.ContainsKey(key))
            {
                return match.Value;
            }

            if (contentItemData.TryGetValue(key, out object? rawValue) && rawValue is not null)
            {
                return Convert.ToString(rawValue, CultureInfo.InvariantCulture) ?? string.Empty;
            }

            return match.Value;
        });
    }

    private static string ReplaceEnquiryPlaceholders(
        string input,
        IReadOnlyDictionary<string, string> placeholders,
        bool htmlEncode)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        string withMacrosReplaced = MacroPlaceholderRegex.Replace(input, match =>
        {
            string key = match.Groups[1].Value;
            if (!placeholders.TryGetValue(key, out string? value))
            {
                return match.Value;
            }

            return htmlEncode ? WebUtility.HtmlEncode(value) : value;
        });

        return DynamicTextPlaceholderRegex.Replace(withMacrosReplaced, match =>
        {
            string key = match.Groups[1].Value;
            if (!placeholders.TryGetValue(key, out string? value))
            {
                return match.Value;
            }

            if (string.IsNullOrEmpty(value) && match.Groups[2].Success)
            {
                value = match.Groups[2].Value;
            }

            return htmlEncode ? WebUtility.HtmlEncode(value) : value;
        });
    }

    private static Func<IServiceProvider, Task> SetEmailContext(
        Guid mailoutGuid,
        ContactInfo currentContact,
        string contactEmail,
        EmailConfigurationInfo emailConfiguration)
    {
        return async serviceProvider =>
        {
            var emailRecipientContextProvider = serviceProvider.GetRequiredService<IEmailRecipientContextProvider>();
            var recipientContextAccessor = serviceProvider.GetRequiredService<IEmailRecipientContextAccessor>();
            var recipientContactGroupAccessor = serviceProvider.GetRequiredService<IEmailRecipientContactGroupContextAccessor>();

            var emailRecipientContext = await emailRecipientContextProvider.Get(
                currentContact.ContactID,
                contactEmail,
                emailConfiguration,
                mailoutGuid,
                default);
            recipientContextAccessor.SetContext(emailRecipientContext);

            if (recipientContactGroupAccessor is EmailRecipientContactGroupContextAccessor accessor)
            {
                accessor.Context = new EmailRecipientContactGroupContext
                {
                    ContactGroupNames = currentContact.ContactGroups
                        .Select(group => group.ContactGroupName)
                        .ToList()
                };
            }
        };
    }
}
