using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Models;
using MediaBrowser.Common.Net;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// TMDB-backed implementation of <see cref="ITrailerDiscoveryService"/>.
/// </summary>
public sealed partial class TrailerDiscoveryService : ITrailerDiscoveryService
{
    private const string TmdbApiBaseUrl = "https://api.themoviedb.org/3";
    private const int MaxRetries = 3;

    private static readonly TimeSpan MaxRetryAfterDelay = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions JsonOptions = new();

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<TrailerDiscoveryService> _logger;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrailerDiscoveryService"/> class.
    /// </summary>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    /// <param name="logger">Logger instance.</param>
    /// <param name="timeProvider">Time provider used for retry delays.</param>
    public TrailerDiscoveryService(
        IHttpClientFactory httpClientFactory,
        ILogger<TrailerDiscoveryService> logger,
        TimeProvider timeProvider)
    {
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TrailerCandidate>> DiscoverAsync(
        TrailerRequest request,
        PluginConfigurationSnapshot config,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(config);

        if (string.IsNullOrWhiteSpace(config.TmdbApiKey))
        {
            _logger.LogWarning("Skipping trailer discovery for {Title}: TMDB API key is not configured.", request.Title ?? request.TmdbId);
            return Array.Empty<TrailerCandidate>();
        }

        var endpointPath = TryBuildEndpointPath(request);
        if (endpointPath is null)
        {
            _logger.LogWarning(
                "Skipping trailer discovery for {Title}: invalid TMDB parameters (MediaKind={MediaKind}, TmdbId={TmdbId}, SeasonNumber={SeasonNumber}).",
                request.Title ?? "<unknown>",
                request.MediaKind,
                request.TmdbId,
                request.SeasonNumber);
            return Array.Empty<TrailerCandidate>();
        }

        // Keep the API key strictly in the outbound request URI; logs and exception messages only reference endpointPath.
        var requestUri = new Uri($"{TmdbApiBaseUrl}{endpointPath}?api_key={Uri.EscapeDataString(config.TmdbApiKey)}");

        if (config.DebugMode)
        {
            // Information (not Debug) so DebugMode detail is visible in Jellyfin's stock
            // Information-level log; the API key stays out of the message (issue #7).
            _logger.LogInformation("Discovering TMDB trailers at {Endpoint} for {Title}.", endpointPath, request.Title ?? request.TmdbId);
        }

        var videos = await FetchVideosAsync(requestUri, endpointPath, cancellationToken).ConfigureAwait(false);
        if (videos.Count == 0)
        {
            return Array.Empty<TrailerCandidate>();
        }

        var selected = SelectCandidates(videos, config.PreferredLanguages, config.MaxTrailersPerItem);

        if (config.DebugMode)
        {
            _logger.LogInformation(
                "TMDB discovery at {Endpoint} returned {RawCount} videos; selected {SelectedCount} candidate(s).",
                endpointPath,
                videos.Count,
                selected.Count);
        }

        return selected;
    }

    private static string? TryBuildEndpointPath(TrailerRequest request)
    {
        var tmdbId = request.TmdbId?.Trim();
        if (string.IsNullOrEmpty(tmdbId) || !TmdbIdRegex().IsMatch(tmdbId))
        {
            return null;
        }

        return request.MediaKind switch
        {
            TrailerMediaKind.Movie => string.Create(CultureInfo.InvariantCulture, $"/movie/{tmdbId}/videos"),
            TrailerMediaKind.Series => string.Create(CultureInfo.InvariantCulture, $"/tv/{tmdbId}/videos"),
            TrailerMediaKind.Season when request.SeasonNumber is >= 0 =>
                string.Create(CultureInfo.InvariantCulture, $"/tv/{tmdbId}/season/{request.SeasonNumber.Value}/episode/1/videos"),
            _ => null,
        };
    }

    private static IReadOnlyList<TrailerCandidate> SelectCandidates(
        IReadOnlyList<TmdbVideoDto> videos,
        IReadOnlyList<string> preferredLanguages,
        int maxCount)
    {
        var languageRanks = BuildLanguageRanks(preferredLanguages);
        var limit = maxCount < 1 ? 1 : maxCount;
        var ranked = new List<(TrailerCandidate Candidate, int TypeRank, int LanguageRank)>();

        foreach (var video in videos)
        {
            if (!string.Equals(video.Site?.Trim(), "YouTube", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var key = video.Key?.Trim();
            if (string.IsNullOrEmpty(key) || !YouTubeKeyRegex().IsMatch(key))
            {
                continue;
            }

            var type = NormalizeType(video.Type);
            if (type is null)
            {
                continue;
            }

            var language = video.Iso6391?.Trim().ToLowerInvariant() ?? string.Empty;
            var typeRank = string.Equals(type, "Trailer", StringComparison.Ordinal) ? 0 : 1;
            var languageRank = language.Length > 0 && languageRanks.TryGetValue(language, out var rank)
                ? rank
                : int.MaxValue;

            ranked.Add((
                new TrailerCandidate
                {
                    Key = key,
                    Name = video.Name?.Trim() ?? string.Empty,
                    Language = language,
                    Type = type,
                    Site = "YouTube",
                    Official = video.Official,
                    PublishedAt = video.PublishedAt,
                },
                typeRank,
                languageRank));
        }

        if (ranked.Count == 0)
        {
            return Array.Empty<TrailerCandidate>();
        }

        var ordered = ranked
            .OrderBy(item => item.LanguageRank)
            .ThenBy(item => item.TypeRank)
            .ThenByDescending(item => item.Candidate.Official)
            .ThenByDescending(item => item.Candidate.PublishedAt ?? DateTimeOffset.MinValue)
            .ThenBy(item => item.Candidate.Key, StringComparer.Ordinal);

        var selected = new List<TrailerCandidate>(Math.Min(limit, ranked.Count));
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in ordered)
        {
            if (!seenKeys.Add(item.Candidate.Key))
            {
                continue;
            }

            selected.Add(item.Candidate);
            if (selected.Count >= limit)
            {
                break;
            }
        }

        return selected.AsReadOnly();
    }

    private static IReadOnlyDictionary<string, int> BuildLanguageRanks(IReadOnlyList<string> preferredLanguages)
    {
        var ranks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var nextRank = 0;

        foreach (var language in preferredLanguages)
        {
            if (string.IsNullOrWhiteSpace(language))
            {
                continue;
            }

            var normalized = language.Trim().ToLowerInvariant();
            if (ranks.TryAdd(normalized, nextRank))
            {
                nextRank++;
            }
        }

        ranks.TryAdd("en", nextRank);
        return ranks;
    }

    private static string? NormalizeType(string? rawType)
    {
        var trimmed = rawType?.Trim();
        if (string.Equals(trimmed, "Trailer", StringComparison.OrdinalIgnoreCase))
        {
            return "Trailer";
        }

        if (string.Equals(trimmed, "Teaser", StringComparison.OrdinalIgnoreCase))
        {
            return "Teaser";
        }

        return null;
    }

    private static bool IsTransientStatus(HttpStatusCode statusCode)
        => statusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable;

    [GeneratedRegex(@"^\d+$")]
    private static partial Regex TmdbIdRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex YouTubeKeyRegex();

    private async Task<IReadOnlyList<TmdbVideoDto>> FetchVideosAsync(
        Uri requestUri,
        string endpointPath,
        CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(NamedClient.Default);

        for (var attempt = 0; attempt <= MaxRetries; attempt++)
        {
            using var httpRequest = new HttpRequestMessage(HttpMethod.Get, requestUri);

            HttpResponseMessage response;
            try
            {
                response = await client.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                await HandleTransportFailureAsync(ex, endpointPath, attempt, cancellationToken).ConfigureAwait(false);
                continue;
            }

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    _logger.LogDebug("TMDB returned 404 Not Found for {Endpoint}.", endpointPath);
                    return Array.Empty<TmdbVideoDto>();
                }

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    _logger.LogError(
                        "TMDB rejected the configured API key with HTTP {StatusCode} at {Endpoint}.",
                        (int)response.StatusCode,
                        endpointPath);
                    throw new TmdbAuthenticationException(
                        string.Create(CultureInfo.InvariantCulture, $"TMDB authentication failed with HTTP {(int)response.StatusCode} for {endpointPath}."));
                }

                if (IsTransientStatus(response.StatusCode) && attempt < MaxRetries)
                {
                    var delay = ComputeRetryDelay(response, attempt);
                    _logger.LogWarning(
                        "TMDB returned HTTP {StatusCode} for {Endpoint}; retrying attempt {Attempt}/{MaxRetries} after {DelayMs} ms.",
                        (int)response.StatusCode,
                        endpointPath,
                        attempt + 1,
                        MaxRetries,
                        (int)delay.TotalMilliseconds);

                    if (delay > TimeSpan.Zero)
                    {
                        await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new HttpRequestException(
                        string.Create(CultureInfo.InvariantCulture, $"TMDB request to {endpointPath} failed with HTTP {(int)response.StatusCode}."),
                        inner: null,
                        statusCode: response.StatusCode);
                }

                try
                {
                    var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                    await using (stream.ConfigureAwait(false))
                    {
                        var payload = await JsonSerializer.DeserializeAsync<TmdbVideosResponse>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
                        return payload?.Results ?? [];
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException)
                {
                    await HandleTransportFailureAsync(ex, endpointPath, attempt, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return Array.Empty<TmdbVideoDto>();
    }

    private async Task HandleTransportFailureAsync(
        Exception exception,
        string endpointPath,
        int attempt,
        CancellationToken cancellationToken)
    {
        if (attempt < MaxRetries)
        {
            var delay = TimeSpan.FromSeconds(1 << attempt);
            _logger.LogWarning(
                "TMDB network error for {Endpoint} on attempt {Attempt}/{MaxRetries}; retrying after {DelayMs} ms.",
                endpointPath,
                attempt + 1,
                MaxRetries,
                (int)delay.TotalMilliseconds);
            await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
            return;
        }

        // Drop inner exception so any request URI containing api_key is never surfaced.
        throw new HttpRequestException(
            string.Create(CultureInfo.InvariantCulture, $"TMDB request to {endpointPath} failed due to a network error."),
            inner: null,
            statusCode: (exception as HttpRequestException)?.StatusCode);
    }

    private TimeSpan ComputeRetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter is not null)
        {
            TimeSpan? headerDelay = retryAfter.Delta ?? (retryAfter.Date.HasValue ? retryAfter.Date.Value - _timeProvider.GetUtcNow() : null);
            if (headerDelay.HasValue)
            {
                if (headerDelay.Value <= TimeSpan.Zero)
                {
                    return TimeSpan.Zero;
                }

                return headerDelay.Value > MaxRetryAfterDelay ? MaxRetryAfterDelay : headerDelay.Value;
            }
        }

        return TimeSpan.FromSeconds(1 << attempt);
    }

    private sealed class TmdbVideosResponse
    {
        [JsonPropertyName("results")]
        public List<TmdbVideoDto>? Results { get; set; }
    }

    private sealed class TmdbVideoDto
    {
        [JsonPropertyName("key")]
        public string? Key { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("iso_639_1")]
        public string? Iso6391 { get; set; }

        [JsonPropertyName("site")]
        public string? Site { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("official")]
        public bool Official { get; set; }

        [JsonPropertyName("published_at")]
        public DateTimeOffset? PublishedAt { get; set; }
    }
}
