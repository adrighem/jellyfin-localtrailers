using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Thread-safe, best-effort implementation of <see cref="IDebugLogWriter"/> with secret redaction.
/// </summary>
public sealed partial class DebugLogWriter : IDebugLogWriter, IDisposable
{
    private readonly IPluginPaths _pluginPaths;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<DebugLogWriter> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="DebugLogWriter"/> class.
    /// </summary>
    /// <param name="pluginPaths">Plugin filesystem paths provider.</param>
    /// <param name="timeProvider">Time provider for UTC timestamps.</param>
    /// <param name="logger">Logger instance.</param>
    public DebugLogWriter(
        IPluginPaths pluginPaths,
        TimeProvider timeProvider,
        ILogger<DebugLogWriter> logger)
    {
        _pluginPaths = pluginPaths ?? throw new ArgumentNullException(nameof(pluginPaths));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task WriteAsync(string message, PluginConfigurationSnapshot config, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(config);

        if (!config.DebugMode)
        {
            return;
        }

        var utcNow = _timeProvider.GetUtcNow().ToUniversalTime();
        var redacted = RedactSecrets(message, config.TmdbApiKey);
        var line = string.Create(CultureInfo.InvariantCulture, $"[{utcNow:O}] {redacted}{Environment.NewLine}");
        var logFileName = string.Create(CultureInfo.InvariantCulture, $"debug-{utcNow:yyyy-MM-dd}.log");
        var logPath = Path.Combine(_pluginPaths.LogsDirectory, logFileName);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_pluginPaths.LogsDirectory);
            await File.AppendAllTextAsync(logPath, line, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Failed to write debug log entry to {LogPath}.", logPath);
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Access denied writing debug log entry to {LogPath}.", logPath);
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

    private static string RedactSecrets(string message, string? apiKey)
    {
        var sanitized = message
            .Replace('\r', ' ')
            .Replace('\n', ' ');

        var redacted = ApiKeyQueryRegex().Replace(sanitized, "api_key=[REDACTED]");
        if (!string.IsNullOrEmpty(apiKey))
        {
            redacted = redacted.Replace(apiKey, "[REDACTED]", StringComparison.Ordinal);
        }

        return redacted;
    }

    [GeneratedRegex(@"api_key=[^&\s]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyQueryRegex();
}
