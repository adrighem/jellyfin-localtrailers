using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Models;
using Jellyfin.Plugin.LocalTrailers.Services;
using Jellyfin.Plugin.LocalTrailers.State;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.LocalTrailers.Api;

/// <summary>
/// REST API controller for triggering local trailer processing and inspecting recent failures.
/// </summary>
[ApiController]
[Route("LocalTrailers")]
[Authorize(Policy = Policies.RequiresElevation)]
public sealed class TrailerApiController : ControllerBase
{
    private readonly ITrailerPipeline _pipeline;
    private readonly ITrailerStateStore _stateStore;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrailerApiController"/> class.
    /// </summary>
    /// <param name="pipeline">The trailer processing pipeline.</param>
    /// <param name="stateStore">The trailer state store.</param>
    public TrailerApiController(ITrailerPipeline pipeline, ITrailerStateStore stateStore)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(stateStore);
        _pipeline = pipeline;
        _stateStore = stateStore;
    }

    /// <summary>
    /// Processes local trailers for a single library item.
    /// </summary>
    /// <param name="itemId">The Jellyfin item identifier.</param>
    /// <param name="force">Whether to re-process items that already have a recorded state.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A summary of the processing run.</returns>
    [HttpPost("Process/{itemId:guid}")]
    [ProducesResponseType(typeof(TrailerRunSummary), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<TrailerRunSummary>> ProcessItem(
        [FromRoute] Guid itemId,
        [FromQuery] bool force = false,
        CancellationToken cancellationToken = default)
    {
        if (itemId == Guid.Empty)
        {
            return BadRequest("Item ID must not be empty.");
        }

        var summary = await _pipeline.ProcessItemAsync(itemId, force, cancellationToken).ConfigureAwait(false);
        return Ok(summary);
    }

    /// <summary>
    /// Processes local trailers for all eligible items in a library.
    /// </summary>
    /// <param name="libraryId">The Jellyfin library identifier.</param>
    /// <param name="force">Whether to re-process items that already have a recorded state.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A summary of the processing run.</returns>
    [HttpPost("ProcessLibrary/{libraryId:guid}")]
    [ProducesResponseType(typeof(TrailerRunSummary), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<TrailerRunSummary>> ProcessLibrary(
        [FromRoute] Guid libraryId,
        [FromQuery] bool force = false,
        CancellationToken cancellationToken = default)
    {
        if (libraryId == Guid.Empty)
        {
            return BadRequest("Library ID must not be empty.");
        }

        var summary = await _pipeline.ProcessLibraryAsync(libraryId, force, null, cancellationToken).ConfigureAwait(false);
        return Ok(summary);
    }

    /// <summary>
    /// Gets recent trailer processing failures.
    /// </summary>
    /// <param name="limit">The maximum number of failure entries to return (clamped to 1..100).</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The most recent failure entries.</returns>
    [HttpGet("Errors")]
    [ProducesResponseType(typeof(IReadOnlyList<TrailerStateEntry>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<TrailerStateEntry>>> GetRecentErrors(
        [FromQuery] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var clampedLimit = Math.Clamp(limit, 1, 100);
        var failures = await _stateStore.GetRecentFailuresAsync(clampedLimit, cancellationToken).ConfigureAwait(false);
        return Ok(failures);
    }
}
