using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CMS.ContentEngine;
using CMS.Websites;
using ETG.Core.Content;
using ETG.Core.Operations;
using Kentico.Content.Web.Mvc;

namespace ETG.Web.Features.Destinations.Operations;

public record MainDestinationsQuery(
    RoutedWebPage Page,
    string WebsiteChannelName,
    string ParentPath)
    : WebPageRoutedQuery<IReadOnlyList<Destination>>(Page);

public class MainDestinationsQueryHandler(WebPageQueryTools tools)
    : WebPageQueryHandler<
        MainDestinationsQuery,
        IReadOnlyList<Destination>>(tools)
{
    private static readonly ContentQueryExecutionOptions PublishedOnlyQueryOptions =
        new()
        {
            ForPreview = false
        };

    public override async Task<IReadOnlyList<Destination>> Handle(
        MainDestinationsQuery request,
        CancellationToken cancellationToken = default)
    {
        var query = new ContentItemQueryBuilder()
            .ForContentType(
                Destination.CONTENT_TYPE_NAME,
                builder =>
                {
                    builder.ForWebsite(request.WebsiteChannelName);
                    builder.WithLinkedItems(1);
                })
            .InLanguage(request.Page.LanguageName);

        var result = await Executor.GetMappedWebPageResult<Destination>(
            query,
            PublishedOnlyQueryOptions,
            cancellationToken);

        var destinations = result
            .Where(destination =>
                !string.IsNullOrWhiteSpace(
                    destination.SystemFields.WebPageItemTreePath))
            .ToList();

        if (destinations.Count == 0)
        {
            return Array.Empty<Destination>();
        }

        // Find the common ancestor of the destinations' parent paths.
        // With your hierarchy, this is Destination Folder.
        var folderSegments = GetParentPath(
                destinations[0].SystemFields.WebPageItemTreePath)
            .Split('/', StringSplitOptions.RemoveEmptyEntries);

        foreach (var destination in destinations.Skip(1))
        {
            var parentSegments = GetParentPath(
                    destination.SystemFields.WebPageItemTreePath)
                .Split('/', StringSplitOptions.RemoveEmptyEntries);

            var commonLength = 0;

            while (commonLength < folderSegments.Length &&
                   commonLength < parentSegments.Length &&
                   string.Equals(
                       folderSegments[commonLength],
                       parentSegments[commonLength],
                       StringComparison.OrdinalIgnoreCase))
            {
                commonLength++;
            }

            folderSegments = folderSegments
                .Take(commonLength)
                .ToArray();
        }

        // Do not accidentally list channel-root pages.
        if (folderSegments.Length == 0)
        {
            return Array.Empty<Destination>();
        }

        var folderPath = "/" + string.Join("/", folderSegments);

        return destinations
            .Where(destination =>
                string.Equals(
                    GetParentPath(
                        destination.SystemFields.WebPageItemTreePath),
                    folderPath,
                    StringComparison.OrdinalIgnoreCase))
            .OrderBy(destination =>
                destination.SystemFields.WebPageItemOrder)
            .ToList();
    }

    private static string GetParentPath(string treePath)
    {
        var path = treePath.TrimEnd('/');
        var lastSlashIndex = path.LastIndexOf('/');

        return lastSlashIndex > 0
            ? path.Substring(0, lastSlashIndex)
            : string.Empty;
    }

    protected override ICacheDependencyKeysBuilder AddDependencyKeys(
        MainDestinationsQuery query,
        IReadOnlyList<Destination> result,
        ICacheDependencyKeysBuilder builder)
    {
        builder = base.AddDependencyKeys(query, result, builder);

        return builder
            .AllContentItems(Destination.CONTENT_TYPE_NAME)
            .AllWebPages(query.WebsiteChannelName);
    }
}