using System;

namespace Jellyfin.Plugin.LocalTrailers.Models;

/// <summary>
/// Exception thrown when an external tool cannot be started, times out, or fails.
/// </summary>
public sealed class ExternalToolException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ExternalToolException"/> class.
    /// </summary>
    public ExternalToolException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ExternalToolException"/> class with a specified error message.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    public ExternalToolException(string? message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ExternalToolException"/> class with a specified error message and inner exception.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public ExternalToolException(string? message, Exception? innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Gets the name or path of the external tool that failed.
    /// </summary>
    public string? ToolName { get; init; }

    /// <summary>
    /// Gets a value indicating whether the failure occurred because the executable was missing or could not be launched.
    /// </summary>
    public bool IsMissingExecutable { get; init; }

    /// <summary>
    /// Gets the exit code returned by the external tool, if available.
    /// </summary>
    public int? ExitCode { get; init; }
}
