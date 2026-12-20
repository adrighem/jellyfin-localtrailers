using System;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Models;
using Jellyfin.Plugin.LocalTrailers.Services;
using Xunit;

namespace Jellyfin.Plugin.LocalTrailers.Tests;

public sealed class ProcessRunnerTests
{
    [Fact]
    public async Task RunAsync_CapturesStdoutAndStderr()
    {
        var runner = new ProcessRunner(TimeProvider.System);
        var request = new ProcessExecutionRequest
        {
            Executable = "/bin/sh",
            Arguments = ["-c", "printf 'hello stdout\\n'; printf 'hello stderr\\n' >&2"],
        };

        var result = await runner.RunAsync(request, CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.False(result.TimedOut);
        Assert.Equal("hello stdout\n", result.StandardOutput);
        Assert.Equal("hello stderr\n", result.StandardError);
        Assert.True(result.Duration >= TimeSpan.Zero);
    }

    [Fact]
    public async Task RunAsync_ReturnsNonZeroExitCode()
    {
        var runner = new ProcessRunner(TimeProvider.System);
        var request = new ProcessExecutionRequest
        {
            Executable = "/bin/sh",
            Arguments = ["-c", "printf 'boom' >&2; exit 42"],
        };

        var result = await runner.RunAsync(request, CancellationToken.None);

        Assert.Equal(42, result.ExitCode);
        Assert.False(result.TimedOut);
        Assert.Equal("boom", result.StandardError);
    }

    [Fact]
    public async Task RunAsync_MissingExecutableThrowsExternalToolException()
    {
        var runner = new ProcessRunner(TimeProvider.System);
        var missingPath = $"/nonexistent/tool-{Guid.NewGuid():N}";
        var request = new ProcessExecutionRequest
        {
            Executable = missingPath,
            Arguments = [],
        };

        var ex = await Assert.ThrowsAsync<ExternalToolException>(
            () => runner.RunAsync(request, CancellationToken.None));

        Assert.True(ex.IsMissingExecutable);
        Assert.Equal(missingPath, ex.ToolName);
    }

    [Fact]
    public async Task RunAsync_TimeoutReturnsTimedOutResult()
    {
        var runner = new ProcessRunner(TimeProvider.System);
        var request = new ProcessExecutionRequest
        {
            Executable = "/bin/sh",
            Arguments = ["-c", "sleep 10"],
            Timeout = TimeSpan.FromMilliseconds(150),
        };

        var result = await runner.RunAsync(request, CancellationToken.None);

        Assert.True(result.TimedOut);
        Assert.Equal(-1, result.ExitCode);
    }

    [Fact]
    public async Task RunAsync_CallerCancellationThrowsOperationCanceledException()
    {
        var runner = new ProcessRunner(TimeProvider.System);
        var request = new ProcessExecutionRequest
        {
            Executable = "/bin/sh",
            Arguments = ["-c", "sleep 10"],
            Timeout = TimeSpan.FromSeconds(30),
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runner.RunAsync(request, cts.Token));
    }

    [Fact]
    public async Task RunAsync_LargeStdoutTruncatesWithoutDeadlock()
    {
        var runner = new ProcessRunner(TimeProvider.System);
        var request = new ProcessExecutionRequest
        {
            Executable = "/bin/sh",
            Arguments =
            [
                "-c",
                "i=0; while [ $i -lt 2500 ]; do printf '0123456789abcdef0123456789abcdef\\n'; i=$((i+1)); done",
            ],
            MaxCapturedOutputChars = 1024,
            Timeout = TimeSpan.FromSeconds(10),
        };

        var result = await runner.RunAsync(request, CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.False(result.TimedOut);
        Assert.Equal(1024, result.StandardOutput.Length);
    }

    [Fact]
    public async Task RunAsync_LargeSimultaneousStdoutAndStderrDrainWithoutDeadlock()
    {
        var runner = new ProcessRunner(TimeProvider.System);
        var request = new ProcessExecutionRequest
        {
            Executable = "/bin/sh",
            Arguments =
            [
                "-c",
                "i=0; while [ $i -lt 2500 ]; do printf 'out-0123456789abcdef0123456789ab\\n'; printf 'err-0123456789abcdef0123456789ab\\n' >&2; i=$((i+1)); done",
            ],
            MaxCapturedOutputChars = 512,
            Timeout = TimeSpan.FromSeconds(10),
        };

        var result = await runner.RunAsync(request, CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.False(result.TimedOut);
        Assert.Equal(512, result.StandardOutput.Length);
        Assert.Equal(512, result.StandardError.Length);
    }

    [Fact]
    public async Task RunAsync_TimeoutDoesNotHangWhenDescendantKeepsPipeOpen()
    {
        var runner = new ProcessRunner(TimeProvider.System);
        var request = new ProcessExecutionRequest
        {
            Executable = "/bin/sh",
            Arguments = ["-c", "(sleep 10) & echo started; sleep 10"],
            Timeout = TimeSpan.FromMilliseconds(200),
        };

        var result = await runner.RunAsync(request, CancellationToken.None);

        Assert.True(result.TimedOut);
        Assert.Equal(-1, result.ExitCode);
    }
}
