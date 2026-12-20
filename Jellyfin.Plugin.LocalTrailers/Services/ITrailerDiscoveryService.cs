using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Models;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Discovers matching trailer candidates for a media item from TMDB.
/// </summary>
public interface ITrailerDiscoveryService
{
    /// <summary>
    /// Queries TMDB for videos matching <paramref name="request"/>, filters to YouTube trailers/teasers,
    /// and returns up to <see cref="PluginConfigurationSnapshot.MaxTrailersPerItem"/> ranked candidates.
    /// </summary>
    /// <param name="request">Media item lookup parameters.</param>
    /// <param name="config">Immutable configuration snapshot for the current run.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ordered trailer candidates, or an empty list when none qualify or discovery is skipped.</returns>
    Task<IReadOnlyList<TrailerCandidate>> DiscoverAsync(
        TrailerRequest request,
        PluginConfigurationSnapshot config,
        CancellationToken cancellationToken);
}
