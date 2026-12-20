using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Serialization;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Serialization;
using Xunit;

namespace Jellyfin.Plugin.LocalTrailers.Tests;

public class PluginConfigurationTests
{
    private static readonly JsonSerializerOptions JellyfinJsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public void DefaultsMatchDocumentedSemantics()
    {
        var config = new PluginConfiguration();

        Assert.Null(config.TmdbApiKey);
        Assert.Empty(config.PreferredLanguages);
        Assert.Equal(1, config.MaxTrailersPerItem);
        Assert.Equal(TranscodeProfile.HevcEac3, config.TranscodeProfile);
        Assert.Equal(HardwareAcceleration.None, config.HardwareAcceleration);
        Assert.True(config.AutoRefreshLibrary);
        Assert.Empty(config.EnabledLibraries);
        Assert.Null(config.YtDlpPath);
        Assert.Null(config.FfmpegPath);
        Assert.Null(config.YtDlpCookiesFile);
        Assert.False(config.DebugMode);
        Assert.Equal(1, config.MaxConcurrency);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    public void NumericPropertiesClampValuesBelowOne(int input, int expected)
    {
        var config = new PluginConfiguration
        {
            MaxTrailersPerItem = input,
            MaxConcurrency = input,
        };

        Assert.Equal(expected, config.MaxTrailersPerItem);
        Assert.Equal(expected, config.MaxConcurrency);
    }

    [Fact]
    public void XmlSerializerRoundTripPreservesListsWithoutDuplication()
    {
        var emptyConfig = new PluginConfiguration();
        var roundTrippedEmpty = RoundTripXml(emptyConfig);
        Assert.Empty(roundTrippedEmpty.PreferredLanguages);
        Assert.Empty(roundTrippedEmpty.EnabledLibraries);

        var populated = new PluginConfiguration
        {
            TmdbApiKey = "abc123",
            PreferredLanguages = ["nl", "en"],
            MaxTrailersPerItem = 2,
            TranscodeProfile = TranscodeProfile.HevcAc3,
            HardwareAcceleration = HardwareAcceleration.Vaapi,
            AutoRefreshLibrary = false,
            EnabledLibraries = ["lib-1", "lib-2"],
            YtDlpPath = "/usr/bin/yt-dlp",
            FfmpegPath = "/usr/bin/ffmpeg",
            YtDlpCookiesFile = "/etc/jellyfin/cookies.txt",
            DebugMode = true,
            MaxConcurrency = 4,
        };

        var roundTripped = RoundTripXml(populated);

        Assert.Equal("abc123", roundTripped.TmdbApiKey);
        Assert.Equal(["nl", "en"], roundTripped.PreferredLanguages);
        Assert.Equal(2, roundTripped.MaxTrailersPerItem);
        Assert.Equal(TranscodeProfile.HevcAc3, roundTripped.TranscodeProfile);
        Assert.Equal(HardwareAcceleration.Vaapi, roundTripped.HardwareAcceleration);
        Assert.False(roundTripped.AutoRefreshLibrary);
        Assert.Equal(["lib-1", "lib-2"], roundTripped.EnabledLibraries);
        Assert.Equal("/usr/bin/yt-dlp", roundTripped.YtDlpPath);
        Assert.Equal("/usr/bin/ffmpeg", roundTripped.FfmpegPath);
        Assert.Equal("/etc/jellyfin/cookies.txt", roundTripped.YtDlpCookiesFile);
        Assert.True(roundTripped.DebugMode);
        Assert.Equal(4, roundTripped.MaxConcurrency);
    }

    [Fact]
    public void XmlSerializerNilListsCoerceToEmptyLists()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <PreferredLanguages xsi:nil="true" />
              <EnabledLibraries xsi:nil="true" />
            </PluginConfiguration>
            """;

        var serializer = new XmlSerializer(typeof(PluginConfiguration));
        using var reader = new StringReader(xml);
        var config = Assert.IsType<PluginConfiguration>(serializer.Deserialize(reader));

        Assert.NotNull(config.PreferredLanguages);
        Assert.Empty(config.PreferredLanguages);
        Assert.NotNull(config.EnabledLibraries);
        Assert.Empty(config.EnabledLibraries);
    }

    [Fact]
    public void JsonRoundTripHandlesNullListsAndStringEnums()
    {
        const string json = """
            {
              "TmdbApiKey": "key-1",
              "PreferredLanguages": null,
              "MaxTrailersPerItem": 0,
              "TranscodeProfile": "Copy",
              "HardwareAcceleration": "Qsv",
              "AutoRefreshLibrary": false,
              "EnabledLibraries": null,
              "MaxConcurrency": -2
            }
            """;

        var deserialized = JsonSerializer.Deserialize<PluginConfiguration>(json, JellyfinJsonOptions);
        Assert.NotNull(deserialized);
        Assert.NotNull(deserialized.PreferredLanguages);
        Assert.Empty(deserialized.PreferredLanguages);
        Assert.NotNull(deserialized.EnabledLibraries);
        Assert.Empty(deserialized.EnabledLibraries);
        Assert.Equal(1, deserialized.MaxTrailersPerItem);
        Assert.Equal(1, deserialized.MaxConcurrency);
        Assert.Equal(TranscodeProfile.Copy, deserialized.TranscodeProfile);
        Assert.Equal(HardwareAcceleration.Qsv, deserialized.HardwareAcceleration);

        var reserialized = JsonSerializer.Serialize(deserialized, JellyfinJsonOptions);
        Assert.Contains("\"TranscodeProfile\":\"Copy\"", reserialized, StringComparison.Ordinal);
        Assert.Contains("\"HardwareAcceleration\":\"Qsv\"", reserialized, StringComparison.Ordinal);
    }

    [Fact]
    public void NormalizeTrimsStringsAndDeduplicatesListsInOrder()
    {
        var config = new PluginConfiguration
        {
            TmdbApiKey = "  my-key  ",
            YtDlpPath = "  /usr/bin/yt-dlp ",
            FfmpegPath = null,
            YtDlpCookiesFile = "  /tmp/cookies.txt  ",
            PreferredLanguages = [" NL ", string.Empty, "en", "nl", "  EN ", "de"],
            EnabledLibraries = [" lib-a ", " ", "lib-b", "lib-a"],
            MaxTrailersPerItem = 0,
            MaxConcurrency = -3,
        };

        config.Normalize();

        Assert.Equal("my-key", config.TmdbApiKey);
        Assert.Equal("/usr/bin/yt-dlp", config.YtDlpPath);
        Assert.Null(config.FfmpegPath);
        Assert.Equal("/tmp/cookies.txt", config.YtDlpCookiesFile);
        Assert.Equal(["nl", "en", "de"], config.PreferredLanguages);
        Assert.Equal(["lib-a", "lib-b"], config.EnabledLibraries);
        Assert.Equal(1, config.MaxTrailersPerItem);
        Assert.Equal(1, config.MaxConcurrency);
    }

    [Fact]
    public void PluginGetPagesAndUpdateConfigurationWorkEndToEnd()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "jellyfin-localtrailers-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            var paths = new StubApplicationPaths(tempRoot);
            var xml = new StubXmlSerializer();
            var plugin = new Plugin(paths, xml);

            Assert.Equal("Local Trailers", plugin.Name);
            Assert.Equal(Guid.Parse("e7823ea9-08bc-42ef-9eb4-558469c66827"), plugin.Id);

            var pages = plugin.GetPages().ToList();
            var page = Assert.Single(pages);
            Assert.Equal("Local Trailers", page.Name);

            using var resourceStream = typeof(Plugin).Assembly.GetManifestResourceStream(page.EmbeddedResourcePath);
            Assert.NotNull(resourceStream);
            using var reader = new StreamReader(resourceStream, Encoding.UTF8);
            var html = reader.ReadToEnd();
            Assert.Contains("e7823ea9-08bc-42ef-9eb4-558469c66827", html, StringComparison.Ordinal);

            var updated = new PluginConfiguration
            {
                TmdbApiKey = "  trimmed-key ",
                PreferredLanguages = [" NL ", "en", "nl"],
                MaxTrailersPerItem = 0,
                MaxConcurrency = 0,
            };

            plugin.UpdateConfiguration(updated);

            Assert.Equal("trimmed-key", plugin.Configuration.TmdbApiKey);
            Assert.Equal(["nl", "en"], plugin.Configuration.PreferredLanguages);
            Assert.Equal(1, plugin.Configuration.MaxTrailersPerItem);
            Assert.Equal(1, plugin.Configuration.MaxConcurrency);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static PluginConfiguration RoundTripXml(PluginConfiguration source)
    {
        var serializer = new XmlSerializer(typeof(PluginConfiguration));
        using var writer = new StringWriter();
        serializer.Serialize(writer, source);
        using var reader = new StringReader(writer.ToString());
        return Assert.IsType<PluginConfiguration>(serializer.Deserialize(reader));
    }

    private sealed class StubApplicationPaths : IApplicationPaths
    {
        public StubApplicationPaths(string root)
        {
            ProgramDataPath = root;
            WebPath = root;
            ProgramSystemPath = root;
            DataPath = root;
            ImageCachePath = root;
            PluginsPath = root;
            PluginConfigurationsPath = root;
            LogDirectoryPath = root;
            ConfigurationDirectoryPath = root;
            SystemConfigurationFilePath = Path.Combine(root, "system.xml");
            CachePath = root;
            TempDirectory = root;
            VirtualDataPath = root;
            TrickplayPath = root;
            BackupPath = root;
        }

        public string ProgramDataPath { get; }

        public string WebPath { get; }

        public string ProgramSystemPath { get; }

        public string DataPath { get; }

        public string ImageCachePath { get; }

        public string PluginsPath { get; }

        public string PluginConfigurationsPath { get; }

        public string LogDirectoryPath { get; }

        public string ConfigurationDirectoryPath { get; }

        public string SystemConfigurationFilePath { get; }

        public string CachePath { get; }

        public string TempDirectory { get; }

        public string VirtualDataPath { get; }

        public string TrickplayPath { get; }

        public string BackupPath { get; }

        public void MakeSanityCheckOrThrow()
        {
        }

        public void CreateAndCheckMarker(string path, string markerName, bool recursive = false)
        {
        }
    }

    private sealed class StubXmlSerializer : IXmlSerializer
    {
        public object DeserializeFromStream(Type type, Stream stream)
        {
            var serializer = new XmlSerializer(type);
            return serializer.Deserialize(stream)!;
        }

        public void SerializeToStream(object obj, Stream stream)
        {
            var serializer = new XmlSerializer(obj.GetType());
            serializer.Serialize(stream, obj);
        }

        public void SerializeToFile(object obj, string file)
        {
            using var stream = File.Create(file);
            SerializeToStream(obj, stream);
        }

        public object DeserializeFromFile(Type type, string file)
        {
            using var stream = File.OpenRead(file);
            return DeserializeFromStream(type, stream);
        }

        public object DeserializeFromBytes(Type type, byte[] buffer)
        {
            using var stream = new MemoryStream(buffer);
            return DeserializeFromStream(type, stream);
        }
    }
}
