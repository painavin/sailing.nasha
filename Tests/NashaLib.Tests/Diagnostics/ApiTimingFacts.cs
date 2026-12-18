/*
 * Module Name
 *
 *      ApiTimingFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 3
 *
 * Abstract
 *
 *      Request timing: phases, the Server-Timing format, the cold-start flag
 *      once per process, the slow-call warning at its threshold, the Cosmos and
 *      Blob activity listener, and no user data.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Helpers;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class ApiTimingFacts
{
    private static readonly DateTimeOffset _processStart = new(
        2026,
        12,
        9,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private sealed record Rig(
        FakeTimeProvider Clock,
        ProcessInfo Process,
        FakeLogger<ApiTiming> Log,
        ApiTiming Timing
    );

    private static Rig CreateRig(TimeSpan processAge)
    {
        FakeTimeProvider clock = new(_processStart + processAge);
        ProcessInfo process = new(_processStart, "instance-1", clock);
        FakeLogger<ApiTiming> log = new();
        return new Rig(clock, process, log, new ApiTiming(clock, process, log));
    }

    [Fact]
    public void ServerTimingListsPhasesThenTotal()
    {
        Rig rig = CreateRig(TimeSpan.FromMinutes(10));
        rig.Process.TryClaimFirstRequest(); // the cold start is spent

        RequestTimer timer = rig.Timing.Begin("ListProjects");
        using (timer.Phase("store"))
        {
            rig.Clock.Advance(TimeSpan.FromMilliseconds(120));
        }
        rig.Clock.Advance(TimeSpan.FromMilliseconds(30));

        Assert.False(timer.IsColdStart);
        Assert.Equal("store;dur=120, total;dur=150", timer.ToServerTiming());
    }

    [Fact]
    public void OnlyTheFirstRequestOfAProcessIsColdStart()
    {
        Rig rig = CreateRig(TimeSpan.FromMilliseconds(812));

        RequestTimer first = rig.Timing.Begin("Health");
        RequestTimer second = rig.Timing.Begin("Health");

        Assert.True(first.IsColdStart);
        Assert.False(second.IsColdStart);
        Assert.StartsWith(
            "coldstart;dur=812, ",
            first.ToServerTiming(),
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "coldstart",
            second.ToServerTiming(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ColdStartClaimIsUniqueUnderARace()
    {
        Rig rig = CreateRig(TimeSpan.FromSeconds(1));

        bool[] claims = await Task.WhenAll(
            Enumerable
                .Range(0, 64)
                .Select(_ => Task.Run(() => rig.Process.TryClaimFirstRequest()))
        );

        Assert.Equal(1, claims.Count(claimed => claimed));
    }

    [Fact]
    public void PhasesOfTheSameNameAddUpAndAreCountedAndNamesAreCleaned()
    {
        Rig rig = CreateRig(TimeSpan.FromMinutes(1));
        rig.Process.TryClaimFirstRequest();
        RequestTimer timer = rig.Timing.Begin("GetProject");

        timer.AddPhase("cosmos", TimeSpan.FromMilliseconds(40));
        timer.AddPhase("COSMOS", TimeSpan.FromMilliseconds(60));
        timer.AddPhase("bad name;dur=1, x\r\ny", TimeSpan.FromMilliseconds(5));

        Assert.Equal(
            "badnamedur1xy=5ms/1,cosmos=100ms/2",
            timer.PhaseSummary()
        );
        Assert.Equal(
            "badnamedur1xy;dur=5, cosmos;dur=100, total;dur=0",
            timer.ToServerTiming()
        );
    }

    [Fact]
    public void PhaseNamesAreCappedSoTheHeaderStaysBounded()
    {
        Rig rig = CreateRig(TimeSpan.FromMinutes(1));
        RequestTimer timer = rig.Timing.Begin("GetProject");

        foreach (int phaseIdx in Enumerable.Range(0, 30))
        {
            timer.AddPhase($"phase{phaseIdx}", TimeSpan.FromMilliseconds(1));
        }

        Assert.Equal(8, timer.Phases.Count);
    }

    [Fact]
    public void ACallJustOverTheThresholdWarnsWithFunctionPhasesAndColdFlag()
    {
        Rig rig = CreateRig(TimeSpan.FromMinutes(5));
        rig.Process.TryClaimFirstRequest();
        RequestTimer timer = rig.Timing.Begin("ListProjects");
        timer.AddPhase("cosmos", TimeSpan.FromSeconds(2));
        rig.Clock.Advance(
            ApiTiming.SlowThreshold + TimeSpan.FromMilliseconds(1)
        );

        rig.Timing.Finish(timer, 200);

        FakeLogRecord warning = Assert.Single(
            rig.Log.Collector.GetSnapshot(),
            record => record.Level == LogLevel.Warning
        );
        Assert.StartsWith(
            "ApiSlow ListProjects took 3001 ms",
            warning.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "coldStart False",
            warning.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "cosmos=2000ms/1",
            warning.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ACallExactlyOnTheThresholdDoesNotWarn()
    {
        Rig rig = CreateRig(TimeSpan.FromMinutes(5));
        rig.Process.TryClaimFirstRequest();
        RequestTimer timer = rig.Timing.Begin("ListProjects");
        rig.Clock.Advance(ApiTiming.SlowThreshold);

        rig.Timing.Finish(timer, 200);

        Assert.DoesNotContain(rig.Log.Collector.GetSnapshot(), record =>
            record.Level == LogLevel.Warning
        );
    }

    [Fact]
    public void TheColdStartCallIsLoggedEvenWhenFast()
    {
        Rig rig = CreateRig(TimeSpan.FromMilliseconds(900));
        RequestTimer timer = rig.Timing.Begin("Health");
        rig.Clock.Advance(TimeSpan.FromMilliseconds(20));

        rig.Timing.Finish(timer, 200);

        FakeLogRecord line = Assert.Single(rig.Log.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.StartsWith(
            "ApiColdStart Health first request of the process took 20 ms, 900 ms after process start",
            line.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void NothingButFixedTokensAndNumbersIsEverRendered()
    {
        Rig rig = CreateRig(TimeSpan.FromSeconds(2));
        RequestTimer timer = rig.Timing.Begin("GetProject");
        timer.AddPhase("cosmos", TimeSpan.FromMilliseconds(7));
        timer.AddPhase("blob", TimeSpan.FromMilliseconds(3));
        rig.Clock.Advance(TimeSpan.FromMilliseconds(15));

        rig.Timing.Finish(timer, 200);

        Assert.Matches(
            new Regex(
                @"^(coldstart|[a-z0-9]+|total);dur=\d+(, (coldstart|[a-z0-9]+|total);dur=\d+)*$"
            ),
            timer.ToServerTiming()
        );
        string text = string.Join(
            " ",
            rig.Log.Collector.GetSnapshot().Select(record => record.Message)
        );
        Assert.DoesNotContain("@", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/api", text, StringComparison.Ordinal);
    }

    [Fact]
    public void CosmosAndBlobActivitiesAddPhasesToTheRunningCallOnly()
    {
        Rig rig = CreateRig(TimeSpan.FromMinutes(5));
        rig.Process.TryClaimFirstRequest();
        using DependencyTimingListener listener =
            new DependencyTimingListener();
        using ActivitySource cosmos = new ActivitySource(
            DependencyTimingListener.CosmosSource
        );
        using ActivitySource blob = new ActivitySource(
            DependencyTimingListener.BlobSourcePrefix + ".BlobClient"
        );
        using ActivitySource other = new ActivitySource("Some.Other.Source");

        RequestTimer timer = rig.Timing.Begin("GetProject");
        using (timer.MakeCurrent())
        {
            using (cosmos.StartActivity("ReadItemAsync", ActivityKind.Client))
            {
                Pause();
            }
            using (blob.StartActivity("Download", ActivityKind.Client))
            {
                Pause();
            }
            using (other.StartActivity("Ignored", ActivityKind.Client))
            {
                Pause();
            }
        }

        using (cosmos.StartActivity("AfterTheCall", ActivityKind.Client))
        {
            Pause();
        }

        Assert.Equal(["blob", "cosmos"], timer.Phases.Keys.Order());
        Assert.Equal(1, timer.Phases["cosmos"].Count);
        Assert.Null(RequestTimer.Current);
    }

    [Fact]
    public void MakeCurrentRestoresThePreviousTimer()
    {
        Rig rig = CreateRig(TimeSpan.FromMinutes(5));
        RequestTimer outer = rig.Timing.Begin("Outer");
        RequestTimer inner = rig.Timing.Begin("Inner");

        using (outer.MakeCurrent())
        {
            using (inner.MakeCurrent())
            {
                Assert.Same(inner, RequestTimer.Current);
            }

            Assert.Same(outer, RequestTimer.Current);
        }

        Assert.Null(RequestTimer.Current);
    }

    [Fact]
    public async Task HostStartLogsProcessStartAndInstanceOnly()
    {
        Rig rig = CreateRig(TimeSpan.FromSeconds(3));
        FakeLogger<HostStartLogger> log = new();

        await new HostStartLogger(
            rig.Process,
            new ServiceIdentity("NashaFn", "1.2.3"),
            log
        ).StartAsync(default);

        FakeLogRecord line = Assert.Single(log.Collector.GetSnapshot());
        Assert.StartsWith(
            "HostStart NashaFn 1.2.3 instance instance-1 process started 2026-12-09T12:00:00.0000000+00:00, 3000 ms ago",
            line.Message,
            StringComparison.Ordinal
        );
    }

    // Gives the activity a measurable, non-zero duration.
    private static void Pause() => System.Threading.Thread.Sleep(2);
}
