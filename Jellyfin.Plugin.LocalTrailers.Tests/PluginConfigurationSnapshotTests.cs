using System.Collections.Generic;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Xunit;

namespace Jellyfin.Plugin.LocalTrailers.Tests;

public class PluginConfigurationSnapshotTests
{
    [Fact]
    public void EmptyPreferredLanguagesFallsBackToBuiltInDefaults()
    {
        var config = new PluginConfiguration
        {
            TmdbApiKey = "   ",
            PreferredLanguages = [],
        };

        var snapshot = PluginConfigurationSnapshot.FromConfiguration(config);

        Assert.Null(snapshot.TmdbApiKey);
        Assert.Equal(["nl", "en"], snapshot.PreferredLanguages);
    }

    [Fact]
    public void FromConfigurationNormalizesAndIsolatesWithoutMutatingSource()
    {
        var sourceLanguages = new List<string> { " DE ", " ", "fr", "de" };
        var sourceLibraries = new List<string> { " lib-1 ", "lib-2", "lib-1" };
        var config = new PluginConfiguration
        {
            TmdbApiKey = "  secret-key  ",
            PreferredLanguages = sourceLanguages,
            EnabledLibraries = sourceLibraries,
            YtDlpPath = " /usr/bin/yt-dlp ",
            FfmpegPath = "  ",
            YtDlpCookiesFile = " /tmp/cookies.txt ",
            MaxTrailersPerItem = 2,
            MaxConcurrency = 3,
            TranscodeProfile = TranscodeProfile.HevcAc3,
            HardwareAcceleration = HardwareAcceleration.Vaapi,
            AutoRefreshLibrary = false,
            DebugMode = true,
        };

        var snapshot = PluginConfigurationSnapshot.FromConfiguration(config);

        sourceLanguages.Add("ja");
        sourceLibraries.Add("lib-3");

        Assert.Equal("secret-key", snapshot.TmdbApiKey);
        Assert.Equal(["de", "fr"], snapshot.PreferredLanguages);
        Assert.Equal(["lib-1", "lib-2"], snapshot.EnabledLibraries);
        Assert.Equal("/usr/bin/yt-dlp", snapshot.YtDlpPath);
        Assert.Null(snapshot.FfmpegPath);
        Assert.Equal("/tmp/cookies.txt", snapshot.YtDlpCookiesFile);
        Assert.Equal(2, snapshot.MaxTrailersPerItem);
        Assert.Equal(3, snapshot.MaxConcurrency);
        Assert.Equal(TranscodeProfile.HevcAc3, snapshot.TranscodeProfile);
        Assert.Equal(HardwareAcceleration.Vaapi, snapshot.HardwareAcceleration);
        Assert.False(snapshot.AutoRefreshLibrary);
        Assert.True(snapshot.DebugMode);

        // Source list preserved its original dirty elements untouched (plus our subsequent Add).
        Assert.Equal([" DE ", " ", "fr", "de", "ja"], config.PreferredLanguages);
        Assert.Equal("  secret-key  ", config.TmdbApiKey);
    }
}
