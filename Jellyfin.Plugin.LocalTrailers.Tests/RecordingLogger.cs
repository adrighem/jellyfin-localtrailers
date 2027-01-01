using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LocalTrailers.Tests;

/// <summary>
/// An <see cref="ILogger{T}"/> test double that records every log entry's level and formatted message.
/// </summary>
/// <typeparam name="T">The category type name parameter.</typeparam>
public sealed class RecordingLogger<T> : ILogger<T>
{
    /// <summary>
    /// Gets the recorded log entries in emission order.
    /// </summary>
    public List<RecordingLoggerEntry> Entries { get; } = [];

    /// <inheritdoc />
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    /// <inheritdoc />
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc />
    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Entries.Add(new RecordingLoggerEntry(logLevel, formatter(state, exception)));
    }
}

/// <summary>
/// A single entry recorded by <see cref="RecordingLogger{T}"/>.
/// </summary>
/// <param name="Level">The log level the entry was emitted at.</param>
/// <param name="Message">The formatted log message.</param>
public readonly record struct RecordingLoggerEntry(LogLevel Level, string Message);