using CMS.ContactManagement;
using CMS.DataEngine;
using System.Text.Json;

namespace ETG.Web.Services;

public sealed class ContactTagService(IInfoProvider<ContactInfo> contactProvider)
{
    public const string TagWebsiteConsumer = "Website Consumer";
    public const string TagWebsiteTrade    = "Website Trade";

    private const string TagsField    = "Tags";
    private const string IsAgentField = "ContactIsAgent";

    public async Task<ContactInfo?> TagEnquireContactAsync(
        string email,
        string firstName,
        string lastName,
        string phone,
        bool subscribeToNewsletter,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        var contact = await GetOrCreateContactAsync(email, cancellationToken);

        if (!string.IsNullOrWhiteSpace(firstName))
        {
            contact.ContactFirstName = firstName;
        }

        if (!string.IsNullOrWhiteSpace(lastName))
        {
            contact.ContactLastName = lastName;
        }

        if (string.IsNullOrWhiteSpace(contact.ContactMobilePhone) &&
            !string.IsNullOrWhiteSpace(phone))
        {
            contact.ContactMobilePhone = phone;
        }

        if (subscribeToNewsletter)
        {
            AppendTag(contact, TagWebsiteConsumer);
        }

        await contactProvider.SetAsync(contact, cancellationToken: cancellationToken);

        return contact;
    }

    public async Task TagCompetitionContactAsync(
        string email,
        string firstName,
        string lastName,
        bool isAgent,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        var contact = await GetOrCreateContactAsync(email, cancellationToken);

        if (!string.IsNullOrWhiteSpace(firstName) &&
            string.IsNullOrWhiteSpace(contact.ContactFirstName))
        {
            contact.ContactFirstName = firstName;
        }

        if (!string.IsNullOrWhiteSpace(lastName) &&
            string.IsNullOrWhiteSpace(contact.ContactLastName))
        {
            contact.ContactLastName = lastName;
        }

        contact.SetValue(IsAgentField, isAgent);

        AppendTag(contact, isAgent ? TagWebsiteTrade : TagWebsiteConsumer);

        await contactProvider.SetAsync(contact, cancellationToken: cancellationToken);
    }

    private async Task<ContactInfo> GetOrCreateContactAsync(
        string email,
        CancellationToken cancellationToken)
    {
        email = email.Trim();

        var currentContact = ContactManagementContext.GetCurrentContact(false);
        if (currentContact is not null &&
            (string.IsNullOrWhiteSpace(currentContact.ContactEmail) ||
             string.Equals(currentContact.ContactEmail.Trim(), email, StringComparison.OrdinalIgnoreCase)))
        {
            currentContact.ContactEmail = email;
            return currentContact;
        }

        var results = await contactProvider.Get()
            .WhereEquals(nameof(ContactInfo.ContactEmail), email)
            .OrderByDescending(nameof(ContactInfo.ContactLastModified))
            .TopN(1)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

        var contact = results.FirstOrDefault();

        if (contact is not null)
        {
            return contact;
        }

        contact = new ContactInfo { ContactEmail = email };
        await contactProvider.SetAsync(contact, cancellationToken: cancellationToken);
        return contact;
    }

    private static void AppendTag(ContactInfo contact, string tag)
    {
        var raw = contact.GetStringValue(TagsField, string.Empty);

        List<string> tags = [];

        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                tags = JsonSerializer.Deserialize<List<string>>(raw) ?? [];
            }
            catch (JsonException)
            {
                tags = [];
            }
        }

        if (!tags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)))
        {
            tags.Add(tag);
        }

        contact.SetValue(TagsField, JsonSerializer.Serialize(tags));
    }
}
