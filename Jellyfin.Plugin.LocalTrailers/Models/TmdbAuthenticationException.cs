using System;

namespace Jellyfin.Plugin.LocalTrailers.Models;

/// <summary>
/// Exception thrown when TMDB rejects the configured API key (HTTP 401 or 403).
/// </summary>
public sealed class TmdbAuthenticationException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TmdbAuthenticationException"/> class.
    /// </summary>
    public TmdbAuthenticationException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TmdbAuthenticationException"/> class with a specified error message.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    public TmdbAuthenticationException(string? message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TmdbAuthenticationException"/> class with a specified error message and inner exception.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public TmdbAuthenticationException(string? message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
