using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.LocalTrailers.Models;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Jellyfin-backed implementation of <see cref="IMediaLibraryAdapter"/>.
/// </summary>
public sealed class JellyfinMediaLibraryAdapter : IMediaLibraryAdapter
{
    private static readonly BaseItemKind[] SupportedItemTypes =
    [
        BaseItemKind.Movie,
        BaseItemKind.Series,
        BaseItemKind.Season,
    ];

    private readonly ILibraryManager _libraryManager;
    private readonly IProviderManager _providerManager;
    private readonly IDirectoryService _directoryService;
    private readonly ILogger<JellyfinMediaLibraryAdapter> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="JellyfinMediaLibraryAdapter"/> class.
    /// </summary>
    /// <param name="libraryManager">Jellyfin library manager.</param>
    /// <param name="providerManager">Jellyfin provider manager.</param>
    /// <param name="directoryService">Jellyfin directory service.</param>
    /// <param name="logger">Logger instance.</param>
    public JellyfinMediaLibraryAdapter(
        ILibraryManager libraryManager,
        IProviderManager providerManager,
        IDirectoryService directoryService,
        ILogger<JellyfinMediaLibraryAdapter> logger)
    {
        _libraryManager = libraryManager ?? throw new ArgumentNullException(nameof(libraryManager));
        _providerManager = providerManager ?? throw new ArgumentNullException(nameof(providerManager));
        _directoryService = directoryService ?? throw new ArgumentNullException(nameof(directoryService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public IReadOnlyList<TrailerTargetItem> GetEligibleItems(IReadOnlyList<string> enabledLibraries)
    {
        ArgumentNullException.ThrowIfNull(enabledLibraries);

        var parsedLibraryIds = new List<Guid>();
        foreach (var entry in enabledLibraries)
        {
            if (Guid.TryParse(entry?.Trim(), out var parsedId) && parsedId != Guid.Empty)
            {
                parsedLibraryIds.Add(parsedId);
            }
        }

        if (enabledLibraries.Count > 0 && parsedLibraryIds.Count == 0)
        {
            _logger.LogWarning(
                "EnabledLibraries contains {ConfiguredCount} entries, but none could be parsed as valid library GUIDs; returning no items.",
                enabledLibraries.Count);
            return Array.Empty<TrailerTargetItem>();
        }

        var query = new InternalItemsQuery
        {
            IncludeItemTypes = SupportedItemTypes,
            Recursive = true,
            IsVirtualItem = false,
            TopParentIds = parsedLibraryIds.Count > 0 ? parsedLibraryIds.ToArray() : [],
        };

        return MapItems(_libraryManager.GetItemList(query));
    }

    /// <inheritdoc />
    public IReadOnlyList<TrailerTargetItem> GetLibraryItems(Guid libraryId)
    {
        var query = new InternalItemsQuery
        {
            IncludeItemTypes = SupportedItemTypes,
            Recursive = true,
            IsVirtualItem = false,
            AncestorIds = [libraryId],
        };

        return MapItems(_libraryManager.GetItemList(query));
    }

    /// <inheritdoc />
    public string? GetLibraryName(Guid libraryId)
    {
        return _libraryManager.GetItemById(libraryId)?.Name;
    }

    /// <inheritdoc />
    public TrailerTargetItem? GetItem(Guid itemId)
    {
        var item = _libraryManager.GetItemById(itemId);
        return MapToTarget(item);
    }

    /// <inheritdoc />
    public Task RefreshItemAsync(Guid itemId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var item = _libraryManager.GetItemById(itemId);
        if (item is null)
        {
            return Task.CompletedTask;
        }

        _providerManager.QueueRefresh(
            item.Id,
            new MetadataRefreshOptions(_directoryService)
            {
                MetadataRefreshMode = MetadataRefreshMode.Default,
                ImageRefreshMode = MetadataRefreshMode.None,
                ReplaceAllMetadata = false,
            },
            RefreshPriority.Low);

        return Task.CompletedTask;
    }

    private static IReadOnlyList<TrailerTargetItem> MapItems(IReadOnlyList<BaseItem> items)
    {
        if (items.Count == 0)
        {
            return Array.Empty<TrailerTargetItem>();
        }

        var mapped = new List<TrailerTargetItem>(items.Count);
        foreach (var item in items)
        {
            var target = MapToTarget(item);
            if (target is not null)
            {
                mapped.Add(target);
            }
        }

        return mapped.AsReadOnly();
    }

    private static TrailerTargetItem? MapToTarget(BaseItem? item)
    {
        if (item is null)
        {
            return null;
        }

        var libraryId = item.GetTopParent()?.Id.ToString("N", CultureInfo.InvariantCulture) ?? string.Empty;

        switch (item)
        {
            case Movie movie:
                return new TrailerTargetItem
                {
                    ItemId = movie.Id,
                    LibraryId = libraryId,
                    MediaKind = TrailerMediaKind.Movie,
                    TmdbId = movie.GetProviderId(MetadataProvider.Tmdb),
                    SeasonNumber = null,
                    Title = movie.Name ?? string.Empty,
                    MediaFolderPath = movie.ContainingFolderPath ?? string.Empty,
                };

            case Series series:
                return new TrailerTargetItem
                {
                    ItemId = series.Id,
                    LibraryId = libraryId,
                    MediaKind = TrailerMediaKind.Series,
                    TmdbId = series.GetProviderId(MetadataProvider.Tmdb),
                    SeasonNumber = null,
                    Title = series.Name ?? string.Empty,
                    MediaFolderPath = series.Path ?? string.Empty,
                };

            case Season season:
                var parentSeries = season.Series;
                var mediaFolderPath = !string.IsNullOrWhiteSpace(season.Path) && Directory.Exists(season.Path)
                    ? season.Path
                    : (parentSeries?.Path ?? string.Empty);
                var title = parentSeries is not null
                    ? $"{parentSeries.Name} - {season.Name}"
                    : (season.Name ?? string.Empty);

                return new TrailerTargetItem
                {
                    ItemId = season.Id,
                    LibraryId = libraryId,
                    MediaKind = TrailerMediaKind.Season,
                    TmdbId = parentSeries?.GetProviderId(MetadataProvider.Tmdb),
                    SeasonNumber = season.IndexNumber,
                    Title = title,
                    MediaFolderPath = mediaFolderPath,
                };

            default:
                return null;
        }
    }
}
