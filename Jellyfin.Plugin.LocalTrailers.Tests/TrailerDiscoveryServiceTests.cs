using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Models;
using Jellyfin.Plugin.LocalTrailers.Services;
using Jellyfin.Plugin.LocalTrailers.State;
using MediaBrowser.Controller;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Jellyfin.Plugin.LocalTrailers.Tests;

public class TrailerDiscoveryServiceTests
{
    private const string SecretApiKey = "super-secret-tmdb-key-123";

    [Theory]
    [InlineData(TrailerMediaKind.Movie, "550", null, "/3/movie/550/videos")]
    [InlineData(TrailerMediaKind.Series, "1399", null, "/3/tv/1399/videos")]
    [InlineData(TrailerMediaKind.Season, "1399", 0, "/3/tv/1399/season/0/episode/1/videos")]
    [InlineData(TrailerMediaKind.Season, "1399", 2, "/3/tv/1399/season/2/episode/1/videos")]
    public async Task BuildsExpectedTmdbEndpointForMediaKind(
        TrailerMediaKind kind,
        string tmdbId,
        int? seasonNumber,
        string expectedPath)
    {
        var handler = new StubHttpMessageHandler((_, _) => JsonResponse("""{"results":[]}"""));
        var service = CreateService(handler);

        var result = await service.DiscoverAsync(
            new TrailerRequest { MediaKind = kind, TmdbId = tmdbId, SeasonNumber = seasonNumber, Title = "Test" },
            CreateConfig(),
            CancellationToken.None);

        Assert.Empty(result);
        var requestUri = Assert.Single(handler.RequestedUris);
        Assert.Equal(expectedPath, requestUri.AbsolutePath);
        Assert.Contains($"api_key={SecretApiKey}", requestUri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingApiKeySkipsHttpCallAndReturnsEmpty()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new InvalidOperationException("Should not call HTTP"));
        var service = CreateService(handler);

        var result = await service.DiscoverAsync(
            new TrailerRequest { MediaKind = TrailerMediaKind.Movie, TmdbId = "550" },
            CreateConfig(apiKey: null),
            CancellationToken.None);

        Assert.Empty(result);
        Assert.Empty(handler.RequestedUris);
    }

    [Theory]
    [InlineData(TrailerMediaKind.Movie, "", null)]
    [InlineData(TrailerMediaKind.Movie, "abc", null)]
    [InlineData(TrailerMediaKind.Movie, "550/../secret", null)]
    [InlineData(TrailerMediaKind.Season, "1399", null)]
    [InlineData(TrailerMediaKind.Season, "1399", -1)]
    public async Task InvalidRequestParametersSkipHttpCallAndReturnsEmpty(
        TrailerMediaKind kind,
        string tmdbId,
        int? seasonNumber)
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new InvalidOperationException("Should not call HTTP"));
        var service = CreateService(handler);

        var result = await service.DiscoverAsync(
            new TrailerRequest { MediaKind = kind, TmdbId = tmdbId, SeasonNumber = seasonNumber },
            CreateConfig(),
            CancellationToken.None);

        Assert.Empty(result);
        Assert.Empty(handler.RequestedUris);
    }

    [Fact]
    public async Task FiltersNonYouTubeUnsupportedTypesAndMalformedKeys()
    {
        const string json = """
            {
              "results": [
                { "key": "vimeo1", "name": "Vimeo Trailer", "iso_639_1": "en", "site": "Vimeo", "type": "Trailer", "official": true },
                { "key": "clip1", "name": "Cool Clip", "iso_639_1": "en", "site": "YouTube", "type": "Clip", "official": true },
                { "key": "feat1", "name": "Featurette", "iso_639_1": "en", "site": "YouTube", "type": "Featurette", "official": true },
                { "key": "bad/key", "name": "Bad Key", "iso_639_1": "en", "site": "YouTube", "type": "Trailer", "official": true },
                { "key": "   ", "name": "Empty Key", "iso_639_1": "en", "site": "YouTube", "type": "Trailer", "official": true },
                { "key": "teaser1", "name": "Valid Teaser", "iso_639_1": "en", "site": "YouTube", "type": "teaser", "official": false }
              ]
            }
            """;

        var service = CreateService(new StubHttpMessageHandler((_, _) => JsonResponse(json)));
        var result = await service.DiscoverAsync(
            new TrailerRequest { MediaKind = TrailerMediaKind.Movie, TmdbId = "550" },
            CreateConfig(maxTrailers: 5),
            CancellationToken.None);

        var candidate = Assert.Single(result);
        Assert.Equal("teaser1", candidate.Key);
        Assert.Equal("Teaser", candidate.Type);
        Assert.Equal("YouTube", candidate.Site);
    }

    [Fact]
    public async Task PrefersLanguageTierThenTrailerOverTeaser()
    {
        const string json = """
            {
              "results": [
                { "key": "nl_teaser", "name": "NL Teaser", "iso_639_1": "nl", "site": "YouTube", "type": "Teaser", "official": true },
                { "key": "ja_trailer", "name": "JA Trailer", "iso_639_1": "ja", "site": "YouTube", "type": "Trailer", "official": true },
                { "key": "en_unofficial", "name": "EN Unofficial", "iso_639_1": "en", "site": "YouTube", "type": "Trailer", "official": false, "published_at": "2026-02-01T00:00:00Z" },
                { "key": "en_official_old", "name": "EN Old", "iso_639_1": "en", "site": "YouTube", "type": "Trailer", "official": true, "published_at": "2025-01-01T00:00:00Z" },
                { "key": "en_official_new", "name": "EN New", "iso_639_1": "en", "site": "YouTube", "type": "Trailer", "official": true, "published_at": "2026-01-01T00:00:00Z" },
                { "key": "en_teaser", "name": "EN Teaser", "iso_639_1": "en", "site": "YouTube", "type": "Teaser", "official": true },
                { "key": "fr_teaser", "name": "FR Teaser", "iso_639_1": "fr", "site": "YouTube", "type": "Teaser", "official": true },
                { "key": "fr_trailer", "name": "FR Trailer", "iso_639_1": "fr", "site": "YouTube", "type": "Trailer", "official": true },
                { "key": "fr_trailer", "name": "FR Duplicate", "iso_639_1": "fr", "site": "YouTube", "type": "Trailer", "official": false }
              ]
            }
            """;

        var service = CreateService(new StubHttpMessageHandler((_, _) => JsonResponse(json)));
        var config = CreateConfig(preferredLanguages: ["de", "fr"], maxTrailers: 10);

        var result = await service.DiscoverAsync(
            new TrailerRequest { MediaKind = TrailerMediaKind.Movie, TmdbId = "550" },
            config,
            CancellationToken.None);

        Assert.Equal(
            ["fr_trailer", "fr_teaser", "en_official_new", "en_official_old", "en_unofficial", "en_teaser", "ja_trailer", "nl_teaser"],
            result.Select(c => c.Key).ToArray());

        var single = await service.DiscoverAsync(
            new TrailerRequest { MediaKind = TrailerMediaKind.Movie, TmdbId = "550" },
            CreateConfig(preferredLanguages: ["de", "fr"], maxTrailers: 1),
            CancellationToken.None);

        Assert.Equal(["fr_trailer"], single.Select(c => c.Key).ToArray());
    }

    [Fact]
    public async Task NotFoundReturnsEmptyList()
    {
        var service = CreateService(new StubHttpMessageHandler((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound)));

        var result = await service.DiscoverAsync(
            new TrailerRequest { MediaKind = TrailerMediaKind.Season, TmdbId = "1399", SeasonNumber = 4 },
            CreateConfig(),
            CancellationToken.None);

        Assert.Empty(result);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task AuthFailureThrowsWithoutLeakingApiKey(HttpStatusCode statusCode)
    {
        var logger = new RecordingLogger<TrailerDiscoveryService>();
        var service = CreateService(new StubHttpMessageHandler((_, _) => new HttpResponseMessage(statusCode)), logger);

        var ex = await Assert.ThrowsAsync<TmdbAuthenticationException>(() =>
            service.DiscoverAsync(
                new TrailerRequest { MediaKind = TrailerMediaKind.Movie, TmdbId = "550" },
                CreateConfig(),
                CancellationToken.None));

        Assert.DoesNotContain(SecretApiKey, ex.Message, StringComparison.Ordinal);
        Assert.All(logger.Entries, entry => Assert.DoesNotContain(SecretApiKey, entry.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task RetriesOnRateLimitAndHonorsRetryAfterThenExponentialBackoff()
    {
        var timeProvider = new FakeTimeProvider(autoAdvance: true);
        var logger = new RecordingLogger<TrailerDiscoveryService>();
        var attempt = 0;

        var handler = new StubHttpMessageHandler((_, _) =>
        {
            attempt++;
            if (attempt == 1)
            {
                var r1 = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                r1.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(5));
                return r1;
            }

            if (attempt == 2)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            return JsonResponse("""{"results":[{"key":"ok123","name":"Trailer","iso_639_1":"en","site":"YouTube","type":"Trailer","official":true}]}""");
        });

        var service = CreateService(handler, logger, timeProvider);
        var result = await service.DiscoverAsync(
            new TrailerRequest { MediaKind = TrailerMediaKind.Movie, TmdbId = "550" },
            CreateConfig(debugMode: true),
            CancellationToken.None);

        var candidate = Assert.Single(result);
        Assert.Equal("ok123", candidate.Key);
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(2)], timeProvider.RecordedDelays);
        Assert.All(logger.Entries, entry => Assert.DoesNotContain(SecretApiKey, entry.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExhaustedRetriesThrowSanitizedHttpRequestException()
    {
        var timeProvider = new FakeTimeProvider(autoAdvance: true);
        var handler = new StubHttpMessageHandler((_, _) => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        var service = CreateService(handler, timeProvider: timeProvider);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.DiscoverAsync(
                new TrailerRequest { MediaKind = TrailerMediaKind.Movie, TmdbId = "550" },
                CreateConfig(),
                CancellationToken.None));

        Assert.Equal(HttpStatusCode.TooManyRequests, ex.StatusCode);
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)], timeProvider.RecordedDelays);
        Assert.DoesNotContain(SecretApiKey, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NetworkExceptionRetriesAndSanitizesSecretApiKey()
    {
        var timeProvider = new FakeTimeProvider(autoAdvance: true);
        var logger = new RecordingLogger<TrailerDiscoveryService>();
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new HttpRequestException($"Connection failed for https://api.themoviedb.org/3/movie/550/videos?api_key={SecretApiKey}"));
        var service = CreateService(handler, logger, timeProvider);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.DiscoverAsync(
                new TrailerRequest { MediaKind = TrailerMediaKind.Movie, TmdbId = "550" },
                CreateConfig(),
                CancellationToken.None));

        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)], timeProvider.RecordedDelays);
        Assert.Null(ex.InnerException);
        Assert.DoesNotContain(SecretApiKey, ex.Message, StringComparison.Ordinal);
        Assert.All(logger.Entries, entry => Assert.DoesNotContain(SecretApiKey, entry.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancellationDuringRetryDelayPropagatesOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        var timeProvider = new FakeTimeProvider(autoAdvance: false, onDelay: _ => cts.Cancel());
        var handler = new StubHttpMessageHandler((_, _) => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        var service = CreateService(handler, timeProvider: timeProvider);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.DiscoverAsync(
                new TrailerRequest { MediaKind = TrailerMediaKind.Movie, TmdbId = "550" },
                CreateConfig(),
                cts.Token));
    }

    [Fact]
    public async Task DebugModeEnabled_LogsTmdbEndpointAtInformationLevel()
    {
        var handler = new StubHttpMessageHandler((_, _) => JsonResponse("""{"results":[]}"""));
        var logger = new RecordingLogger<TrailerDiscoveryService>();
        var service = CreateService(handler, logger);

        await service.DiscoverAsync(
            new TrailerRequest { MediaKind = TrailerMediaKind.Movie, TmdbId = "550", Title = "Fight Club" },
            CreateConfig(debugMode: true),
            CancellationToken.None);

        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Information
                && entry.Message.Contains("/movie/550/videos", StringComparison.Ordinal));
        Assert.All(logger.Entries, entry => Assert.DoesNotContain(SecretApiKey, entry.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task DebugModeDisabled_DoesNotLogTmdbEndpointAtInformationLevel()
    {
        var handler = new StubHttpMessageHandler((_, _) => JsonResponse("""{"results":[]}"""));
        var logger = new RecordingLogger<TrailerDiscoveryService>();
        var service = CreateService(handler, logger);

        await service.DiscoverAsync(
            new TrailerRequest { MediaKind = TrailerMediaKind.Movie, TmdbId = "550", Title = "Fight Club" },
            CreateConfig(debugMode: false),
            CancellationToken.None);

        Assert.DoesNotContain(
            logger.Entries,
            entry => entry.Level == LogLevel.Information
                && entry.Message.Contains("/movie/550/videos", StringComparison.Ordinal));
    }

    [Fact]
    public void PluginServiceRegistratorRegistersDiscoveryAndConfigServices()
    {
        var services = new ServiceCollection();
        var registrator = new PluginServiceRegistrator();

        registrator.RegisterServices(services, null!);

        Assert.Contains(services, d => d.ServiceType == typeof(TimeProvider) && d.Lifetime == ServiceLifetime.Singleton);
        Assert.Contains(services, d => d.ServiceType == typeof(IPluginConfigurationProvider) && d.ImplementationType == typeof(PluginConfigurationProvider));
        Assert.Contains(services, d => d.ServiceType == typeof(IPluginPaths) && d.ImplementationType == typeof(PluginPaths));
        Assert.Contains(services, d => d.ServiceType == typeof(ITrailerStateStore) && d.ImplementationType == typeof(TrailerStateStore));
        Assert.Contains(services, d => d.ServiceType == typeof(IDebugLogWriter) && d.ImplementationType == typeof(DebugLogWriter));
        Assert.Contains(services, d => d.ServiceType == typeof(IProcessRunner) && d.ImplementationType == typeof(ProcessRunner));
        Assert.Contains(services, d => d.ServiceType == typeof(IMediaLibraryAdapter) && d.ImplementationType == typeof(JellyfinMediaLibraryAdapter));
        Assert.Contains(services, d => d.ServiceType == typeof(ITrailerDiscoveryService) && d.ImplementationType == typeof(TrailerDiscoveryService));
        Assert.Contains(services, d => d.ServiceType == typeof(ITrailerDownloadService) && d.ImplementationType == typeof(TrailerDownloadService));
        Assert.Contains(services, d => d.ServiceType == typeof(ITrailerConvertService) && d.ImplementationType == typeof(TrailerConvertService));
        Assert.Contains(services, d => d.ServiceType == typeof(ITrailerPipeline) && d.ImplementationType == typeof(TrailerPipeline));
    }

    private static TrailerDiscoveryService CreateService(
        HttpMessageHandler handler,
        RecordingLogger<TrailerDiscoveryService>? logger = null,
        FakeTimeProvider? timeProvider = null)
    {
        var factory = new StubHttpClientFactory(handler);
        return new TrailerDiscoveryService(
            factory,
            logger ?? new RecordingLogger<TrailerDiscoveryService>(),
            timeProvider ?? new FakeTimeProvider(autoAdvance: true));
    }

    private static PluginConfigurationSnapshot CreateConfig(
        string? apiKey = SecretApiKey,
        IReadOnlyList<string>? preferredLanguages = null,
        int maxTrailers = 1,
        bool debugMode = false)
    {
        return new PluginConfigurationSnapshot
        {
            TmdbApiKey = apiKey,
            PreferredLanguages = preferredLanguages ?? PluginConfigurationSnapshot.DefaultPreferredLanguages,
            MaxTrailersPerItem = maxTrailers,
            DebugMode = debugMode,
        };
    }

    private static HttpResponseMessage JsonResponse(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        public List<Uri> RequestedUris { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is not null)
            {
                RequestedUris.Add(request.RequestUri);
            }

            return Task.FromResult(responder(request, cancellationToken));
        }
    }

    private sealed class FakeTimeProvider(bool autoAdvance, Action<TimeSpan>? onDelay = null) : TimeProvider
    {
        public List<TimeSpan> RecordedDelays { get; } = [];

        public override DateTimeOffset GetUtcNow() => new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            RecordedDelays.Add(dueTime);
            onDelay?.Invoke(dueTime);

            if (autoAdvance)
            {
                _ = Task.Run(() => callback(state));
            }

            return new NoOpTimer();
        }

        private sealed class NoOpTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
