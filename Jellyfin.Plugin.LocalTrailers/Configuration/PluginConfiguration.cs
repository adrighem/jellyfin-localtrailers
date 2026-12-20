using System;
using System.Collections.Generic;
using System.Globalization;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.LocalTrailers.Configuration;

/// <summary>
/// Transcoding profile used to produce the local trailer file.
/// </summary>
public enum TranscodeProfile
{
    /// <summary>
    /// HEVC (x265) video with Dolby Digital Plus (EAC3) audio. Default.
    /// </summary>
    HevcEac3,

    /// <summary>
    /// HEVC (x265) video with Dolby Digital (AC3) audio.
    /// </summary>
    HevcAc3,

    /// <summary>
    /// No transcoding; the downloaded file is used as-is.
    /// </summary>
    Copy
}

/// <summary>
/// Hardware acceleration backend for transcoding.
/// </summary>
public enum HardwareAcceleration
{
    /// <summary>
    /// No hardware acceleration (CPU only). Default.
    /// </summary>
    None,

    /// <summary>
    /// NVIDIA NVENC.
    /// </summary>
    Nvenc,

    /// <summary>
    /// Intel Quick Sync Video.
    /// </summary>
    Qsv,

    /// <summary>
    /// VAAPI (Linux, Intel/AMD).
    /// </summary>
    Vaapi
}

/// <summary>
/// Plugin configuration.
/// </summary>
/// <remarks>
/// List properties are initialized empty on purpose: the XML serializer appends
/// deserialized items to a pre-populated collection instead of replacing it, so
/// defaults that live in the initializer would duplicate on every config load.
/// Empty lists therefore mean "use the built-in default" (see each property).
/// </remarks>
public class PluginConfiguration : BasePluginConfiguration
{
    private List<string> _preferredLanguages = new();
    private List<string> _enabledLibraries = new();
    private int _maxTrailersPerItem = 1;
    private int _maxConcurrency = 1;

    /// <summary>
    /// Gets or sets the TMDB API key (v3 key). Null or empty disables trailer discovery.
    /// </summary>
    public string? TmdbApiKey { get; set; }

    /// <summary>
    /// Gets or sets the preferred language codes in priority order (for example nl, en).
    /// An empty list means the default preference order (nl, en). Null assignments are coerced to an empty list.
    /// </summary>
    public List<string> PreferredLanguages
    {
        get => _preferredLanguages;
        set => _preferredLanguages = value ?? new();
    }

    /// <summary>
    /// Gets or sets the maximum number of trailers to download per item. Values below 1 are clamped to 1.
    /// </summary>
    public int MaxTrailersPerItem
    {
        get => _maxTrailersPerItem;
        set => _maxTrailersPerItem = value < 1 ? 1 : value;
    }

    /// <summary>
    /// Gets or sets the transcoding profile.
    /// </summary>
    public TranscodeProfile TranscodeProfile { get; set; } = TranscodeProfile.HevcEac3;

    /// <summary>
    /// Gets or sets the hardware acceleration backend.
    /// </summary>
    public HardwareAcceleration HardwareAcceleration { get; set; } = HardwareAcceleration.None;

    /// <summary>
    /// Gets or sets a value indicating whether the library is refreshed automatically after processing.
    /// </summary>
    public bool AutoRefreshLibrary { get; set; } = true;

    /// <summary>
    /// Gets or sets the list of enabled library IDs. An empty list means all libraries.
    /// Null assignments are coerced to an empty list.
    /// </summary>
    public List<string> EnabledLibraries
    {
        get => _enabledLibraries;
        set => _enabledLibraries = value ?? new();
    }

    /// <summary>
    /// Gets or sets the path to the yt-dlp executable. Null or empty means search PATH.
    /// </summary>
    public string? YtDlpPath { get; set; }

    /// <summary>
    /// Gets or sets the path to the ffmpeg executable. Null or empty means search PATH.
    /// </summary>
    public string? FfmpegPath { get; set; }

    /// <summary>
    /// Gets or sets the path to a Netscape-format cookies file passed to yt-dlp as --cookies (for age- or geo-restricted trailers). Null or empty means no cookies.
    /// </summary>
    public string? YtDlpCookiesFile { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether debug logging is enabled.
    /// </summary>
    public bool DebugMode { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of items processed concurrently. Values below 1 are clamped to 1.
    /// </summary>
    public int MaxConcurrency
    {
        get => _maxConcurrency;
        set => _maxConcurrency = value < 1 ? 1 : value;
    }

    /// <summary>
    /// Trims string fields, normalizes and deduplicates list entries, and clamps numeric bounds.
    /// </summary>
    public void Normalize()
    {
        TmdbApiKey = TmdbApiKey?.Trim();
        YtDlpPath = YtDlpPath?.Trim();
        FfmpegPath = FfmpegPath?.Trim();
        YtDlpCookiesFile = YtDlpCookiesFile?.Trim();

        _preferredLanguages = NormalizeStringList(_preferredLanguages, lowercase: true);
        _enabledLibraries = NormalizeStringList(_enabledLibraries, lowercase: false);
        _maxTrailersPerItem = _maxTrailersPerItem < 1 ? 1 : _maxTrailersPerItem;
        _maxConcurrency = _maxConcurrency < 1 ? 1 : _maxConcurrency;
    }

    internal static List<string> NormalizeStringList(IEnumerable<string> source, bool lowercase)
    {
        var result = new List<string>();
        var comparer = lowercase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);

        foreach (var entry in source)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            var trimmed = entry.Trim();
            var normalized = lowercase ? trimmed.ToLower(CultureInfo.InvariantCulture) : trimmed;
            if (seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }
}
