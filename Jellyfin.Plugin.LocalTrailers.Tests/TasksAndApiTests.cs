using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Api;
using Jellyfin.Plugin.LocalTrailers.Models;
using Jellyfin.Plugin.LocalTrailers.Services;
using Jellyfin.Plugin.LocalTrailers.State;
using Jellyfin.Plugin.LocalTrailers.Tasks;
using MediaBrowser.Common.Api;
using MediaBrowser.Model.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.LocalTrailers.Tests;

public sealed class TasksAndApiTests
{
    [Fact]
    public async Task LibraryPostScanTask_Run_DelegatesToPipelineWithForceFalse()
    {
        var pipeline = new FakeTrailerPipeline();
        var task = new TrailerLibraryPostScanTask(pipeline, NullLogger<TrailerLibraryPostScanTask>.Instance);
        var progress = new Progress<double>();
        using var cts = new CancellationTokenSource();

        await task.Run(progress, cts.Token);

        Assert.Equal(1, pipeline.ProcessAllCalls);
        Assert.False(pipeline.LastForce);
        Assert.Same(progress, pipeline.LastProgress);
        Assert.Equal(cts.Token, pipeline.LastCancellationToken);
    }

    [Fact]
    public void ScheduledTask_Metadata_MatchesExpectedValues()
    {
        var task = new TrailerScheduledTask(new FakeTrailerPipeline(), NullLogger<TrailerScheduledTask>.Instance);

        Assert.Equal("Download missing local trailers", task.Name);
        Assert.Equal("LocalTrailersDownloadMissing", task.Key);
        Assert.Equal("Local Trailers", task.Category);
        Assert.Equal(
            "Finds, downloads, and converts missing local trailers for configured movie and TV libraries.",
            task.Description);
    }

    [Fact]
    public void ScheduledTask_GetDefaultTriggers_ReturnsDaily3AmTrigger()
    {
        var task = new TrailerScheduledTask(new FakeTrailerPipeline(), NullLogger<TrailerScheduledTask>.Instance);

        var triggers = task.GetDefaultTriggers().ToList();

        var trigger = Assert.Single(triggers);
        Assert.Equal(TaskTriggerInfoType.DailyTrigger, trigger.Type);
        Assert.Equal(TimeSpan.FromHours(3).Ticks, trigger.TimeOfDayTicks);
    }

    [Fact]
    public async Task ScheduledTask_ExecuteAsync_DelegatesToPipelineWithForceFalse()
    {
        var pipeline = new FakeTrailerPipeline();
        var task = new TrailerScheduledTask(pipeline, NullLogger<TrailerScheduledTask>.Instance);
        var progress = new Progress<double>();
        using var cts = new CancellationTokenSource();

        await task.ExecuteAsync(progress, cts.Token);

        Assert.Equal(1, pipeline.ProcessAllCalls);
        Assert.False(pipeline.LastForce);
        Assert.Same(progress, pipeline.LastProgress);
        Assert.Equal(cts.Token, pipeline.LastCancellationToken);
    }

    [Fact]
    public async Task ScheduledAndPostScanTasks_ThrowTmdbAuthenticationExceptionWhenAuthAborted()
    {
        var pipeline = new FakeTrailerPipeline
        {
            SummaryToReturn = new TrailerRunSummary
            {
                Processed = 1,
                AbortedOnAuthFailure = true,
            },
        };

        var scheduled = new TrailerScheduledTask(pipeline, NullLogger<TrailerScheduledTask>.Instance);
        var postScan = new TrailerLibraryPostScanTask(pipeline, NullLogger<TrailerLibraryPostScanTask>.Instance);

        await Assert.ThrowsAsync<TmdbAuthenticationException>(() => scheduled.ExecuteAsync(new Progress<double>(), CancellationToken.None));
        await Assert.ThrowsAsync<TmdbAuthenticationException>(() => postScan.Run(new Progress<double>(), CancellationToken.None));
    }

    [Fact]
    public void ApiController_HasAuthorizeRequiresElevationAttribute()
    {
        var authorize = typeof(TrailerApiController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(authorize);
        Assert.Equal(Policies.RequiresElevation, authorize.Policy);
    }

    [Fact]
    public async Task ApiController_ProcessItem_EmptyGuid_ReturnsBadRequest()
    {
        var pipeline = new FakeTrailerPipeline();
        var controller = new TrailerApiController(pipeline, new FakeTrailerStateStore());

        var result = await controller.ProcessItem(Guid.Empty, force: true, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(0, pipeline.ProcessItemCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApiController_ProcessItem_ValidGuid_ForwardsToPipelineAndReturnsOk(bool force)
    {
        var pipeline = new FakeTrailerPipeline();
        var controller = new TrailerApiController(pipeline, new FakeTrailerStateStore());
        var itemId = Guid.NewGuid();
        using var cts = new CancellationTokenSource();

        var result = await controller.ProcessItem(itemId, force, cts.Token);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Same(pipeline.SummaryToReturn, ok.Value);
        Assert.Equal(1, pipeline.ProcessItemCalls);
        Assert.Equal(itemId, pipeline.LastItemId);
        Assert.Equal(force, pipeline.LastForce);
        Assert.Equal(cts.Token, pipeline.LastCancellationToken);
    }

    [Fact]
    public async Task ApiController_ProcessLibrary_EmptyGuid_ReturnsBadRequest()
    {
        var pipeline = new FakeTrailerPipeline();
        var controller = new TrailerApiController(pipeline, new FakeTrailerStateStore());

        var result = await controller.ProcessLibrary(Guid.Empty, force: true, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(0, pipeline.ProcessLibraryCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApiController_ProcessLibrary_ValidGuid_ForwardsToPipelineAndReturnsOk(bool force)
    {
        var pipeline = new FakeTrailerPipeline();
        var controller = new TrailerApiController(pipeline, new FakeTrailerStateStore());
        var libraryId = Guid.NewGuid();
        using var cts = new CancellationTokenSource();

        var result = await controller.ProcessLibrary(libraryId, force, cts.Token);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Same(pipeline.SummaryToReturn, ok.Value);
        Assert.Equal(1, pipeline.ProcessLibraryCalls);
        Assert.Equal(libraryId, pipeline.LastLibraryId);
        Assert.Equal(force, pipeline.LastForce);
        Assert.Null(pipeline.LastProgress);
        Assert.Equal(cts.Token, pipeline.LastCancellationToken);
    }

    [Theory]
    [InlineData(-10, 1)]
    [InlineData(0, 1)]
    [InlineData(20, 20)]
    [InlineData(100, 100)]
    [InlineData(250, 100)]
    public async Task ApiController_GetRecentErrors_ClampsLimitAndReturnsOk(int requestedLimit, int expectedLimit)
    {
        var stateStore = new FakeTrailerStateStore();
        var controller = new TrailerApiController(new FakeTrailerPipeline(), stateStore);
        using var cts = new CancellationTokenSource();

        var result = await controller.GetRecentErrors(requestedLimit, cts.Token);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Same(stateStore.FailuresToReturn, ok.Value);
        Assert.Equal(expectedLimit, stateStore.LastMaxCount);
        Assert.Equal(cts.Token, stateStore.LastCancellationToken);
    }

    private sealed class FakeTrailerPipeline : ITrailerPipeline
    {
        public TrailerRunSummary SummaryToReturn { get; init; } = new()
        {
            Processed = 1,
            Downloaded = 1,
            Skipped = 0,
            Failed = 0,
            AbortedOnAuthFailure = false,
            Errors = [],
        };

        public int ProcessAllCalls { get; private set; }

        public int ProcessLibraryCalls { get; private set; }

        public int ProcessItemCalls { get; private set; }

        public Guid LastLibraryId { get; private set; }

        public Guid LastItemId { get; private set; }

        public bool LastForce { get; private set; }

        public IProgress<double>? LastProgress { get; private set; }

        public CancellationToken LastCancellationToken { get; private set; }

        public Task<TrailerRunSummary> ProcessAllAsync(bool force, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            ProcessAllCalls++;
            LastForce = force;
            LastProgress = progress;
            LastCancellationToken = cancellationToken;
            return Task.FromResult(SummaryToReturn);
        }

        public Task<TrailerRunSummary> ProcessLibraryAsync(Guid libraryId, bool force, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            ProcessLibraryCalls++;
            LastLibraryId = libraryId;
            LastForce = force;
            LastProgress = progress;
            LastCancellationToken = cancellationToken;
            return Task.FromResult(SummaryToReturn);
        }

        public Task<TrailerRunSummary> ProcessItemAsync(Guid itemId, bool force, CancellationToken cancellationToken)
        {
            ProcessItemCalls++;
            LastItemId = itemId;
            LastForce = force;
            LastCancellationToken = cancellationToken;
            return Task.FromResult(SummaryToReturn);
        }
    }

    private sealed class FakeTrailerStateStore : ITrailerStateStore
    {
        public IReadOnlyList<TrailerStateEntry> FailuresToReturn { get; } =
        [
            new TrailerStateEntry
            {
                StateKey = "movie:123",
                ItemId = Guid.NewGuid().ToString("N"),
                LibraryId = Guid.NewGuid().ToString("N"),
                MediaKind = TrailerMediaKind.Movie,
                TmdbId = "123",
                Title = "Sample Movie",
                Status = TrailerItemStatus.Failed,
                Attempts = 2,
                LastError = "Download failed.",
                UpdatedAt = DateTimeOffset.UtcNow,
            },
        ];

        public int LastMaxCount { get; private set; }

        public CancellationToken LastCancellationToken { get; private set; }

        public Task<TrailerStateEntry?> GetAsync(string stateKey, CancellationToken cancellationToken)
        {
            return Task.FromResult<TrailerStateEntry?>(null);
        }

        public Task UpsertAsync(TrailerStateEntry entry, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<TrailerStateEntry>> GetRecentFailuresAsync(int maxCount, CancellationToken cancellationToken)
        {
            LastMaxCount = maxCount;
            LastCancellationToken = cancellationToken;
            return Task.FromResult(FailuresToReturn);
        }
    }
}
