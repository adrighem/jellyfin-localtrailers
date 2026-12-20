using System;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Models;
using Jellyfin.Plugin.LocalTrailers.Services;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LocalTrailers.Tasks;

/// <summary>
/// Post-scan task that processes missing local trailers after a Jellyfin library scan completes.
/// </summary>
public sealed class TrailerLibraryPostScanTask : ILibraryPostScanTask
{
    private readonly ITrailerPipeline _pipeline;
    private readonly ILogger<TrailerLibraryPostScanTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrailerLibraryPostScanTask"/> class.
    /// </summary>
    /// <param name="pipeline">The trailer processing pipeline.</param>
    /// <param name="logger">The logger.</param>
    public TrailerLibraryPostScanTask(ITrailerPipeline pipeline, ILogger<TrailerLibraryPostScanTask> logger)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(logger);
        _pipeline = pipeline;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task Run(IProgress<double> progress, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting post-scan local trailer processing.");
        var summary = await _pipeline.ProcessAllAsync(force: false, progress, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation(
            "Post-scan local trailer processing finished. Processed={Processed}, Downloaded={Downloaded}, Skipped={Skipped}, Failed={Failed}, AbortedOnAuthFailure={AbortedOnAuthFailure}.",
            summary.Processed,
            summary.Downloaded,
            summary.Skipped,
            summary.Failed,
            summary.AbortedOnAuthFailure);

        if (summary.AbortedOnAuthFailure)
        {
            throw new TmdbAuthenticationException("TMDB rejected the configured API key. Check plugin settings.");
        }
    }
}
