using CMS.ContentEngine;
using CMS.Websites;
using CMS.Websites.Routing;
using ETG.Core.Content;

namespace ETG.Web.Services.Email;

public interface IDestinationNotificationEmailService
{
    Task<string?> GetNotificationEmailAsync(
        string? destinationName,
        CancellationToken cancellationToken = default);
}

public sealed class DestinationNotificationEmailService(
    IContentQueryExecutor contentQueryExecutor,
    IWebsiteChannelContext channelContext,
    ILogger<DestinationNotificationEmailService> logger) : IDestinationNotificationEmailService
{
    public async Task<string?> GetNotificationEmailAsync(
        string? destinationName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(destinationName))
        {
            return null;
        }

        var trimmedName = destinationName.Trim();
        var channelName = string.IsNullOrWhiteSpace(channelContext.WebsiteChannelName)
            ? "ETG"
            : channelContext.WebsiteChannelName;

        try
        {
            var query = new ContentItemQueryBuilder()
                .ForContentType(
                    Destination.CONTENT_TYPE_NAME,
                    config => config
                        .ForWebsite(channelName)
                        .Where(where => where.WhereEquals(nameof(Destination.DestinationName), trimmedName))
                        .Columns(
                            nameof(Destination.DestinationName),
                            nameof(Destination.DestinationEnquiryNotificationEmail))
                        .TopN(1));

            var destinations = await contentQueryExecutor.GetMappedWebPageResult<Destination>(
                query,
                cancellationToken: cancellationToken);

            var matchedDestination = destinations.FirstOrDefault();

            var email = matchedDestination?.DestinationEnquiryNotificationEmail?.Trim();
            logger.LogInformation(
                "Destination notification lookup for '{DestinationName}' (Channel: {Channel}): Matched={Matched}, Email='{Email}'.",
                trimmedName,
                channelName,
                matchedDestination != null,
                email ?? string.Empty);

            return string.IsNullOrWhiteSpace(email) ? null : email;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Failed to resolve DestinationEnquiryNotificationEmail for destination '{DestinationName}'.",
                trimmedName);

            return null;
        }
    }
}
