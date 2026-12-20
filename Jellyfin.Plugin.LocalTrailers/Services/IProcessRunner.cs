using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Models;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Executes external processes without shell interpretation.
/// </summary>
public interface IProcessRunner
{
    /// <summary>
    /// Runs an external process according to the specified request.
    /// </summary>
    /// <param name="request">Process execution parameters.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The execution result including exit code, bounded output, and timing.</returns>
    Task<ProcessExecutionResult> RunAsync(ProcessExecutionRequest request, CancellationToken cancellationToken);
}
