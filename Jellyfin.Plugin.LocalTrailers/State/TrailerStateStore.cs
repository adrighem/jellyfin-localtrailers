using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Models;
using Jellyfin.Plugin.LocalTrailers.Services;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LocalTrailers.State;

/// <summary>
/// JSON file-backed implementation of <see cref="ITrailerStateStore"/> with atomic writes and corrupt-file recovery.
/// </summary>
public sealed class TrailerStateStore : ITrailerStateStore, IDisposable
{
    private const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IPluginPaths _pluginPaths;
    private readonly ILogger<TrailerStateStore> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private Dictionary<string, TrailerStateEntry>? _entries;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrailerStateStore"/> class.
    /// </summary>
    /// <param name="pluginPaths">Plugin filesystem paths provider.</param>
    /// <param name="logger">Logger instance.</param>
    public TrailerStateStore(IPluginPaths pluginPaths, ILogger<TrailerStateStore> logger)
    {
        _pluginPaths = pluginPaths ?? throw new ArgumentNullException(nameof(pluginPaths));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Builds a deterministic, rename-stable state key for a media item.
    /// </summary>
    /// <param name="libraryId">Jellyfin library identifier.</param>
    /// <param name="mediaKind">Media item category.</param>
    /// <param name="tmdbId">TMDB identifier.</param>
    /// <param name="seasonNumber">Optional season number for <see cref="TrailerMediaKind.Season"/> items.</param>
    /// <returns>The normalized state key.</returns>
    public static string BuildStateKey(string libraryId, TrailerMediaKind mediaKind, string tmdbId, int? seasonNumber)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tmdbId);

        var normalizedLibraryId = Guid.TryParse(libraryId, out var parsedGuid)
            ? parsedGuid.ToString("N")
            : libraryId?.Trim().ToLowerInvariant() ?? string.Empty;

        var normalizedTmdbId = tmdbId.Trim();
        var baseKey = string.Create(
            CultureInfo.InvariantCulture,
            $"{normalizedLibraryId}:{mediaKind}:{normalizedTmdbId}");

        if (mediaKind == TrailerMediaKind.Season && seasonNumber.HasValue)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{baseKey}:S{seasonNumber.Value}");
        }

        return baseKey;
    }

    /// <inheritdoc />
    public async Task<TrailerStateEntry?> GetAsync(string stateKey, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateKey);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            return entries.GetValueOrDefault(stateKey);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task UpsertAsync(TrailerStateEntry entry, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(entry);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            entries[entry.StateKey] = entry;
            await PersistAsync(entries, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TrailerStateEntry>> GetRecentFailuresAsync(int maxCount, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var limit = Math.Clamp(maxCount, 1, 100);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            return entries.Values
                .Where(static entry => entry.Status == TrailerItemStatus.Failed)
                .OrderByDescending(static entry => entry.UpdatedAt)
                .ThenByDescending(static entry => entry.StateKey, StringComparer.Ordinal)
                .Take(limit)
                .ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
    }

    private async Task<Dictionary<string, TrailerStateEntry>> EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        if (_entries is not null)
        {
            return _entries;
        }

        var stateFilePath = _pluginPaths.StateFilePath;
        if (!File.Exists(stateFilePath))
        {
            _entries = new Dictionary<string, TrailerStateEntry>(StringComparer.Ordinal);
            return _entries;
        }

        try
        {
            var stream = new FileStream(
                stateFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                useAsync: true);
            await using (stream.ConfigureAwait(false))
            {
                var document = await JsonSerializer.DeserializeAsync<TrailerStateDocument>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
                _entries = document?.Entries is not null
                    ? new Dictionary<string, TrailerStateEntry>(document.Entries, StringComparer.Ordinal)
                    : new Dictionary<string, TrailerStateEntry>(StringComparer.Ordinal);
            }
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Trailer state file {StateFilePath} is corrupt; backing up and resetting state.", stateFilePath);
            TryBackupCorruptFile(stateFilePath);
            _entries = new Dictionary<string, TrailerStateEntry>(StringComparer.Ordinal);
        }

        return _entries;
    }

    private async Task PersistAsync(Dictionary<string, TrailerStateEntry> entries, CancellationToken cancellationToken)
    {
        var stateFilePath = _pluginPaths.StateFilePath;
        var directory = Path.GetDirectoryName(stateFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempFileName = string.Create(CultureInfo.InvariantCulture, $".trailer-state.{Guid.NewGuid():N}.tmp");
        var tempFilePath = string.IsNullOrEmpty(directory)
            ? tempFileName
            : Path.Combine(directory, tempFileName);

        var document = new TrailerStateDocument
        {
            SchemaVersion = CurrentSchemaVersion,
            Entries = entries,
        };

        try
        {
            var stream = new FileStream(
                tempFilePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: true);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, document, JsonOptions, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempFilePath, stateFilePath, overwrite: true);
        }
        catch
        {
            TryDeleteTempFile(tempFilePath);
            throw;
        }
    }

    private void TryBackupCorruptFile(string stateFilePath)
    {
        var corruptPath = $"{stateFilePath}.corrupt";
        try
        {
            File.Move(stateFilePath, corruptPath, overwrite: true);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Failed to rename corrupt trailer state file {StateFilePath}.", stateFilePath);
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Access denied renaming corrupt trailer state file {StateFilePath}.", stateFilePath);
        }
    }

    private static void TryDeleteTempFile(string tempFilePath)
    {
        try
        {
            if (File.Exists(tempFilePath))
            {
                File.Delete(tempFilePath);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class TrailerStateDocument
    {
        public int SchemaVersion { get; init; } = CurrentSchemaVersion;

        public Dictionary<string, TrailerStateEntry> Entries { get; init; } = new(StringComparer.Ordinal);
    }
}
