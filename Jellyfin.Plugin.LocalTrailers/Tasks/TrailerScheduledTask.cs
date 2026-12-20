using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Models;
using Jellyfin.Plugin.LocalTrailers.Services;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LocalTrailers.Tasks;

/// <summary>
/// Scheduled task that finds, downloads, and converts missing local trailers.
/// </summary>
public sealed class TrailerScheduledTask : IScheduledTask
{
    private readonly ITrailerPipeline _pipeline;
    private readonly ILogger<TrailerScheduledTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrailerScheduledTask"/> class.
    /// </summary>
    /// <param name="pipeline">The trailer processing pipeline.</param>
    /// <param name="logger">The logger.</param>
    public TrailerScheduledTask(ITrailerPipeline pipeline, ILogger<TrailerScheduledTask> logger)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(logger);
        _pipeline = pipeline;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Download missing local trailers";

    /// <inheritdoc />
    public string Key => "LocalTrailersDownloadMissing";

    /// <inheritdoc />
    public string Description => "Finds, downloads, and converts missing local trailers for configured movie and TV libraries.";

    /// <inheritdoc />
    public string Category => "Local Trailers";

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        return
        [
            new TaskTriggerInfo
            {
                Type = TaskTriggerInfoType.DailyTrigger,
                TimeOfDayTicks = TimeSpan.FromHours(3).Ticks,
            },
        ];
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting scheduled local trailer processing.");
        var summary = await _pipeline.ProcessAllAsync(force: false, progress, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation(
            "Scheduled local trailer processing finished. Processed={Processed}, Downloaded={Downloaded}, Skipped={Skipped}, Failed={Failed}, AbortedOnAuthFailure={AbortedOnAuthFailure}.",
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
