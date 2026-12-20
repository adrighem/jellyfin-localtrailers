using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Models;

namespace Jellyfin.Plugin.LocalTrailers.State;

/// <summary>
/// Persists and queries per-item trailer processing state across plugin runs.
/// </summary>
public interface ITrailerStateStore
{
    /// <summary>
    /// Retrieves a persisted state entry by its deterministic key.
    /// </summary>
    /// <param name="stateKey">Deterministic state key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matching state entry, or null when not found.</returns>
    Task<TrailerStateEntry?> GetAsync(string stateKey, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts or updates a state entry and persists the store atomically.
    /// </summary>
    /// <param name="entry">State entry to store.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task UpsertAsync(TrailerStateEntry entry, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the most recent failed state entries ordered by update timestamp descending.
    /// </summary>
    /// <param name="maxCount">Maximum number of entries to return (clamped to [1, 100]).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A read-only list of recent failed entries.</returns>
    Task<IReadOnlyList<TrailerStateEntry>> GetRecentFailuresAsync(int maxCount, CancellationToken cancellationToken);
}
