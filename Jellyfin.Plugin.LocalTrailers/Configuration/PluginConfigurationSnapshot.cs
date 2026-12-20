using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.LocalTrailers.Configuration;

/// <summary>
/// Immutable, normalized snapshot of <see cref="PluginConfiguration"/> for a single operation or task run.
/// </summary>
public sealed record PluginConfigurationSnapshot
{
    /// <summary>
    /// Built-in default language preference order applied when <see cref="PluginConfiguration.PreferredLanguages"/> is empty.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultPreferredLanguages = Array.AsReadOnly(["nl", "en"]);

    /// <summary>
    /// Gets the trimmed TMDB API key (v3 key), or null/empty if unconfigured.
    /// </summary>
    public string? TmdbApiKey { get; init; }

    /// <summary>
    /// Gets the normalized language codes in priority order. Never empty.
    /// </summary>
    public IReadOnlyList<string> PreferredLanguages { get; init; } = DefaultPreferredLanguages;

    /// <summary>
    /// Gets the maximum number of trailers to download per item (&gt;= 1).
    /// </summary>
    public int MaxTrailersPerItem { get; init; } = 1;

    /// <summary>
    /// Gets the transcoding profile.
    /// </summary>
    public TranscodeProfile TranscodeProfile { get; init; } = TranscodeProfile.HevcEac3;

    /// <summary>
    /// Gets the hardware acceleration backend.
    /// </summary>
    public HardwareAcceleration HardwareAcceleration { get; init; } = HardwareAcceleration.None;

    /// <summary>
    /// Gets a value indicating whether the library is refreshed automatically after processing.
    /// </summary>
    public bool AutoRefreshLibrary { get; init; } = true;

    /// <summary>
    /// Gets the normalized list of enabled library IDs. Empty means all libraries.
    /// </summary>
    public IReadOnlyList<string> EnabledLibraries { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Gets the trimmed path to the yt-dlp executable, or null/empty to search PATH.
    /// </summary>
    public string? YtDlpPath { get; init; }

    /// <summary>
    /// Gets the trimmed path to the ffmpeg executable, or null/empty to search PATH.
    /// </summary>
    public string? FfmpegPath { get; init; }

    /// <summary>
    /// Gets the trimmed path to the yt-dlp cookies file, or null/empty when unused.
    /// </summary>
    public string? YtDlpCookiesFile { get; init; }

    /// <summary>
    /// Gets a value indicating whether debug logging is enabled.
    /// </summary>
    public bool DebugMode { get; init; }

    /// <summary>
    /// Gets the maximum number of items processed concurrently (&gt;= 1).
    /// </summary>
    public int MaxConcurrency { get; init; } = 1;

    /// <summary>
    /// Creates an immutable snapshot from a mutable <see cref="PluginConfiguration"/> without mutating the source instance.
    /// </summary>
    /// <param name="configuration">Source plugin configuration.</param>
    /// <returns>An immutable normalized snapshot.</returns>
    public static PluginConfigurationSnapshot FromConfiguration(PluginConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var languages = PluginConfiguration.NormalizeStringList(configuration.PreferredLanguages, lowercase: true);
        var libraries = PluginConfiguration.NormalizeStringList(configuration.EnabledLibraries, lowercase: false);

        return new PluginConfigurationSnapshot
        {
            TmdbApiKey = NormalizeOptionalString(configuration.TmdbApiKey),
            PreferredLanguages = languages.Count > 0 ? languages.AsReadOnly() : DefaultPreferredLanguages,
            MaxTrailersPerItem = configuration.MaxTrailersPerItem < 1 ? 1 : configuration.MaxTrailersPerItem,
            TranscodeProfile = configuration.TranscodeProfile,
            HardwareAcceleration = configuration.HardwareAcceleration,
            AutoRefreshLibrary = configuration.AutoRefreshLibrary,
            EnabledLibraries = libraries.AsReadOnly(),
            YtDlpPath = NormalizeOptionalString(configuration.YtDlpPath),
            FfmpegPath = NormalizeOptionalString(configuration.FfmpegPath),
            YtDlpCookiesFile = NormalizeOptionalString(configuration.YtDlpCookiesFile),
            DebugMode = configuration.DebugMode,
            MaxConcurrency = configuration.MaxConcurrency < 1 ? 1 : configuration.MaxConcurrency,
        };
    }

    private static string? NormalizeOptionalString(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
