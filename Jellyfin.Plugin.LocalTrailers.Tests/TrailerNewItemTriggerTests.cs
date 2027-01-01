using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Models;
using Jellyfin.Plugin.LocalTrailers.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.LocalTrailers.Tests;

public sealed class TrailerNewItemTriggerTests
{
    private static readonly Guid LibraryA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid LibraryB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task ItemUpdated_MetadataImport_ProcessesItemOnDrain()
    {
        var itemId = Guid.NewGuid();
        var fixture = new TriggerFixture();
        fixture.Adapter.Items[itemId] = CreateTarget(itemId, LibraryA, "101");

        RaiseUpdate(fixture.LibraryManager, itemId, ItemUpdateType.MetadataImport);
        await fixture.Trigger.DrainPendingItemsAsync(CancellationToken.None);

        Assert.Equal(1, fixture.Pipeline.ProcessItemCalls);
        Assert.Equal(itemId, fixture.Pipeline.LastItemId);
        Assert.False(fixture.Pipeline.LastForce);
    }

    [Fact]
    public async Task ItemUpdated_ImageUpdate_DoesNotEnqueue()
    {
        var itemId = Guid.NewGuid();
        var fixture = new TriggerFixture();
        fixture.Adapter.Items[itemId] = CreateTarget(itemId, LibraryA, "101");

        RaiseUpdate(fixture.LibraryManager, itemId, ItemUpdateType.ImageUpdate);
        await fixture.Trigger.DrainPendingItemsAsync(CancellationToken.None);

        Assert.Equal(0, fixture.Pipeline.ProcessItemCalls);
    }

    [Fact]
    public async Task ItemUpdated_MetadataEdit_DoesNotEnqueue()
    {
        var itemId = Guid.NewGuid();
        var fixture = new TriggerFixture();
        fixture.Adapter.Items[itemId] = CreateTarget(itemId, LibraryA, "101");

        RaiseUpdate(fixture.LibraryManager, itemId, ItemUpdateType.MetadataEdit);
        await fixture.Trigger.DrainPendingItemsAsync(CancellationToken.None);

        Assert.Equal(0, fixture.Pipeline.ProcessItemCalls);
    }

    [Fact]
    public async Task ItemAdded_EnqueuesRegardlessOfUpdateReason()
    {
        var itemId = Guid.NewGuid();
        var fixture = new TriggerFixture();
        fixture.Adapter.Items[itemId] = CreateTarget(itemId, LibraryA, "101");

        fixture.LibraryManager.RaiseItemAdded(
            fixture.LibraryManager,
            new ItemChangeEventArgs { Item = new Movie { Id = itemId }, UpdateReason = ItemUpdateType.None });
        await fixture.Trigger.DrainPendingItemsAsync(CancellationToken.None);

        Assert.Equal(1, fixture.Pipeline.ProcessItemCalls);
        Assert.Equal(itemId, fixture.Pipeline.LastItemId);
    }

    [Fact]
    public async Task UnsupportedItem_AdapterReturnsNull_DoesNotProcess()
    {
        var itemId = Guid.NewGuid();
        var fixture = new TriggerFixture();
        // Adapter has no mapping for itemId -> unsupported (e.g. an Episode) or removed.

        RaiseUpdate(fixture.LibraryManager, itemId, ItemUpdateType.MetadataImport);
        await fixture.Trigger.DrainPendingItemsAsync(CancellationToken.None);

        Assert.Equal(0, fixture.Pipeline.ProcessItemCalls);
    }

    [Fact]
    public async Task MultipleEvents_AreBatchedAndProcessedOnSingleDrain()
    {
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var id3 = Guid.NewGuid();
        var fixture = new TriggerFixture();
        fixture.Adapter.Items[id1] = CreateTarget(id1, LibraryA, "1");
        fixture.Adapter.Items[id2] = CreateTarget(id2, LibraryA, "2");
        fixture.Adapter.Items[id3] = CreateTarget(id3, LibraryA, "3");

        RaiseUpdate(fixture.LibraryManager, id1, ItemUpdateType.MetadataImport);
        RaiseUpdate(fixture.LibraryManager, id2, ItemUpdateType.MetadataImport);
        RaiseUpdate(fixture.LibraryManager, id3, ItemUpdateType.MetadataImport);

        // Events alone must not process anything; processing happens on drain.
        Assert.Equal(0, fixture.Pipeline.ProcessItemCalls);

        await fixture.Trigger.DrainPendingItemsAsync(CancellationToken.None);

        Assert.Equal(3, fixture.Pipeline.ProcessItemCalls);
        Assert.Equal(new[] { id1, id2, id3 }, fixture.Pipeline.ProcessedItemIds);
    }

    [Fact]
    public async Task DuplicateItemId_IsEnqueuedOnlyOnce()
    {
        var itemId = Guid.NewGuid();
        var fixture = new TriggerFixture();
        fixture.Adapter.Items[itemId] = CreateTarget(itemId, LibraryA, "101");

        RaiseUpdate(fixture.LibraryManager, itemId, ItemUpdateType.MetadataImport);
        RaiseUpdate(fixture.LibraryManager, itemId, ItemUpdateType.MetadataDownload);
        await fixture.Trigger.DrainPendingItemsAsync(CancellationToken.None);

        Assert.Equal(1, fixture.Pipeline.ProcessItemCalls);
    }

    [Fact]
    public async Task QueueCap_DropsItemsBeyondCap()
    {
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var id3 = Guid.NewGuid();
        var fixture = new TriggerFixture(maxPendingItems: 2);
        fixture.Adapter.Items[id1] = CreateTarget(id1, LibraryA, "1");
        fixture.Adapter.Items[id2] = CreateTarget(id2, LibraryA, "2");
        fixture.Adapter.Items[id3] = CreateTarget(id3, LibraryA, "3");

        RaiseUpdate(fixture.LibraryManager, id1, ItemUpdateType.MetadataImport);
        RaiseUpdate(fixture.LibraryManager, id2, ItemUpdateType.MetadataImport);
        RaiseUpdate(fixture.LibraryManager, id3, ItemUpdateType.MetadataImport);
        await fixture.Trigger.DrainPendingItemsAsync(CancellationToken.None);

        // Only the first two fit within the cap; the third is dropped.
        Assert.Equal(2, fixture.Pipeline.ProcessItemCalls);
        Assert.Equal(new[] { id1, id2 }, fixture.Pipeline.ProcessedItemIds);
    }

    [Fact]
    public async Task DisabledLibrary_IsNotProcessed()
    {
        var itemId = Guid.NewGuid();
        var fixture = new TriggerFixture(enabledLibraries: [LibraryB.ToString("N")]);
        fixture.Adapter.Items[itemId] = CreateTarget(itemId, LibraryA, "101");

        RaiseUpdate(fixture.LibraryManager, itemId, ItemUpdateType.MetadataImport);
        await fixture.Trigger.DrainPendingItemsAsync(CancellationToken.None);

        Assert.Equal(0, fixture.Pipeline.ProcessItemCalls);
    }

    [Fact]
    public async Task EmptyEnabledLibraries_ProcessesAnyLibrary()
    {
        var itemId = Guid.NewGuid();
        var fixture = new TriggerFixture(enabledLibraries: []);
        fixture.Adapter.Items[itemId] = CreateTarget(itemId, LibraryA, "101");

        RaiseUpdate(fixture.LibraryManager, itemId, ItemUpdateType.MetadataImport);
        await fixture.Trigger.DrainPendingItemsAsync(CancellationToken.None);

        Assert.Equal(1, fixture.Pipeline.ProcessItemCalls);
    }

    [Fact]
    public async Task EnabledLibrary_MatchesAcrossGuidFormats()
    {
        var itemId = Guid.NewGuid();
        var fixture = new TriggerFixture(enabledLibraries: [LibraryA.ToString("D").ToUpperInvariant()]);
        fixture.Adapter.Items[itemId] = CreateTarget(itemId, LibraryA, "101");

        RaiseUpdate(fixture.LibraryManager, itemId, ItemUpdateType.MetadataImport);
        await fixture.Trigger.DrainPendingItemsAsync(CancellationToken.None);

        Assert.Equal(1, fixture.Pipeline.ProcessItemCalls);
    }

    [Fact]
    public async Task DebounceTimer_ProcessesAutomaticallyWithoutManualDrain()
    {
        var itemId = Guid.NewGuid();
        var fixture = new TriggerFixture(debounceInterval: TimeSpan.FromMilliseconds(25));
        fixture.Adapter.Items[itemId] = CreateTarget(itemId, LibraryA, "101");

        RaiseUpdate(fixture.LibraryManager, itemId, ItemUpdateType.MetadataImport);

        var processed = await WaitForAsync(() => fixture.Pipeline.ProcessItemCalls >= 1, TimeSpan.FromSeconds(5));

        Assert.True(processed, "Debounce timer did not trigger processing within the timeout.");
        Assert.Equal(itemId, fixture.Pipeline.LastItemId);

        await fixture.Trigger.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task StopAsync_UnsubscribesFromLibraryEvents()
    {
        var itemId = Guid.NewGuid();
        var fixture = new TriggerFixture(debounceInterval: TimeSpan.FromSeconds(30));
        fixture.Adapter.Items[itemId] = CreateTarget(itemId, LibraryA, "101");

        await fixture.Trigger.StopAsync(CancellationToken.None);

        RaiseUpdate(fixture.LibraryManager, itemId, ItemUpdateType.MetadataImport);
        await fixture.Trigger.DrainPendingItemsAsync(CancellationToken.None);

        Assert.Equal(0, fixture.Pipeline.ProcessItemCalls);
    }

    private static TrailerTargetItem CreateTarget(Guid itemId, Guid libraryId, string tmdbId) => new()
    {
        ItemId = itemId,
        LibraryId = libraryId.ToString("N"),
        MediaKind = TrailerMediaKind.Movie,
        TmdbId = tmdbId,
        Title = "Movie " + tmdbId,
        MediaFolderPath = "/media/" + tmdbId,
    };

    private static void RaiseUpdate(FakeLibraryManager libraryManager, Guid itemId, ItemUpdateType reason)
    {
        libraryManager.RaiseItemUpdated(
            libraryManager,
            new ItemChangeEventArgs { Item = new Movie { Id = itemId }, UpdateReason = reason });
    }

    private static async Task<bool> WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(25).ConfigureAwait(false);
        }

        return condition();
    }

    private sealed class TriggerFixture
    {
        public TriggerFixture(
            IReadOnlyList<string>? enabledLibraries = null,
            TimeSpan? debounceInterval = null,
            int maxPendingItems = 500)
        {
            LibraryManager = new FakeLibraryManager();
            Adapter = new StubAdapter();
            Pipeline = new RecordingPipeline();
            Configuration = new StubConfigurationProvider(enabledLibraries ?? []);
            Trigger = new TrailerNewItemTrigger(
                LibraryManager,
                Adapter,
                Pipeline,
                Configuration,
                NullLogger<TrailerNewItemTrigger>.Instance,
                debounceInterval,
                maxPendingItems);
            Trigger.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        }

        public FakeLibraryManager LibraryManager { get; }

        public StubAdapter Adapter { get; }

        public RecordingPipeline Pipeline { get; }

        public StubConfigurationProvider Configuration { get; }

        public TrailerNewItemTrigger Trigger { get; }
    }

    private sealed class StubAdapter : IMediaLibraryAdapter
    {
        public Dictionary<Guid, TrailerTargetItem> Items { get; } = new();

        public IReadOnlyList<TrailerTargetItem> GetEligibleItems(IReadOnlyList<string> enabledLibraries) => [.. Items.Values];

        public IReadOnlyList<TrailerTargetItem> GetLibraryItems(Guid libraryId) => [.. Items.Values];

        public string? GetLibraryName(Guid libraryId) => null;

        public TrailerTargetItem? GetItem(Guid itemId) => Items.TryGetValue(itemId, out var item) ? item : null;

        public Task RefreshItemAsync(Guid itemId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class RecordingPipeline : ITrailerPipeline
    {
        public int ProcessItemCalls { get; private set; }

        public Guid LastItemId { get; private set; }

        public bool LastForce { get; private set; }

        public List<Guid> ProcessedItemIds { get; } = [];

        public Task<TrailerRunSummary> ProcessAllAsync(bool force, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }

        public Task<TrailerRunSummary> ProcessLibraryAsync(Guid libraryId, bool force, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }

        public Task<TrailerRunSummary> ProcessItemAsync(Guid itemId, bool force, CancellationToken cancellationToken)
        {
            ProcessItemCalls++;
            LastItemId = itemId;
            LastForce = force;
            ProcessedItemIds.Add(itemId);
            return Task.FromResult(new TrailerRunSummary());
        }
    }

    private sealed class StubConfigurationProvider(IReadOnlyList<string> enabledLibraries) : IPluginConfigurationProvider
    {
        public PluginConfigurationSnapshot GetSnapshot() => new()
        {
            TmdbApiKey = "test-key",
            EnabledLibraries = enabledLibraries,
        };
    }
}