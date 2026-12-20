/*
 * Module Name
 *
 *      PinnedEndFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *
 * Abstract
 *
 *      A run reads the newest GPS fix time once, at its start, and reads
 *      nothing newer: a GPS fix written during a Process or a Reprocess is not
 *      read by that run, is handled by the next one and is never lost; a
 *      Reprocess counts what arrived while it ran. Positions are synthetic.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class PinnedEndFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static List<GpsFix> Track() =>
        new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320)
            .Sail(200)
            .Stay(900)
            .GpsFixes;

    private static async Task<List<Segment>> ReferenceAsync(
        IEnumerable<GpsFix> gpsFixes
    )
    {
        PassageLogRig reference = new();
        await reference.WriteAsync(gpsFixes);
        await reference.ReprocessAsync();
        return await reference.StoredAsync();
    }

    // Writes the GPS fixes once, right after the run's first read.
    private static void WriteDuringTheRun(
        PassageLogRig rig,
        IEnumerable<GpsFix> gpsFixes
    )
    {
        List<GpsFix> late = [.. gpsFixes];
        rig.GpsFixes.AfterRead = async () =>
        {
            rig.GpsFixes.AfterRead = null;
            await rig.WriteAsync(late);
        };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewerGpsFixWrittenDuringAProcessIsNotReadByItAndTheNextRunHandlesIt(
        bool smallChunks
    )
    {
        List<GpsFix> all = Track();
        int cut = all.Count * 2 / 3;
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Take(cut));
        WriteDuringTheRun(rig, all.Skip(cut));

        SegmentsRun first = await rig.ProcessAsync(
            smallChunks ? TimeSpan.FromHours(6) : null
        );

        Assert.Equal(all[cut - 1].Time, first.PinnedEnd);
        Assert.All(await rig.StoredAsync(), segment =>
            Assert.True(segment.End <= all[cut - 1].Time)
        );

        SegmentsRun second = await rig.ProcessAsync(
            smallChunks ? TimeSpan.FromHours(6) : null
        );

        Assert.Equal(all[^1].Time, second.PinnedEnd);
        Assert.Equal(await ReferenceAsync(all), await rig.StoredAsync());
    }

    [Fact]
    public async Task AnOlderGpsFixWrittenDuringAProcessIsNotReadByItAndOnlyAReprocessTakesItIn()
    {
        List<GpsFix> all = Track();
        int missing = all.Count / 3;
        GpsFix older = all[missing];
        List<GpsFix> others = [.. all.Where(gpsFix => gpsFix != older)];
        PassageLogRig rig = new();
        await rig.WriteAsync(others);
        WriteDuringTheRun(rig, [older]);

        SegmentsRun run = await rig.ProcessAsync();

        Assert.Equal(others.Count, run.Split.GpsFixesRead);
        Assert.Equal(others[^1].Time, run.PinnedEnd);

        // Never lost: a Reprocess reads it.
        SegmentsRun reprocessed = await rig.ReprocessAsync();

        Assert.Equal(all.Count, reprocessed.Split.GpsFixesRead);
        Assert.Equal(await ReferenceAsync(all), await rig.StoredAsync());
    }

    [Fact]
    public async Task ANewerGpsFixWrittenDuringAReprocessesReadIsNotHalfIncludedAndTheNextProcessHandlesIt()
    {
        List<GpsFix> all = Track();
        int cut = all.Count * 2 / 3;
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Take(cut));
        WriteDuringTheRun(rig, all.Skip(cut));

        SegmentsRun reprocessed = await rig.ReprocessAsync();

        Assert.Equal(cut, reprocessed.Split.GpsFixesRead);
        Assert.Equal(all[cut - 1].Time, reprocessed.PinnedEnd);
        Assert.Equal(0, reprocessed.LateDuringRun);

        await rig.ProcessAsync();

        Assert.Equal(await ReferenceAsync(all), await rig.StoredAsync());
    }

    [Fact]
    public async Task AnOlderGpsFixWrittenDuringAReprocessIsCountedAndTakenInByTheNextReprocess()
    {
        List<GpsFix> all = Track();
        GpsFix older = all[all.Count / 3];
        List<GpsFix> others = [.. all.Where(gpsFix => gpsFix != older)];
        PassageLogRig rig = new();
        await rig.WriteAsync(others);
        WriteDuringTheRun(rig, [older]);

        SegmentsRun reprocessed = await rig.ReprocessAsync();

        Assert.Equal(others.Count, reprocessed.Split.GpsFixesRead);
        Assert.Equal(1, reprocessed.LateDuringRun);

        SegmentsRun again = await rig.ReprocessAsync();

        Assert.Equal(0, again.LateDuringRun);
        Assert.Equal(await ReferenceAsync(all), await rig.StoredAsync());
    }

    [Fact]
    public async Task ARunWithNoGpsFixHasNoPinnedEnd()
    {
        PassageLogRig rig = new();

        SegmentsRun process = await rig.ProcessAsync();
        SegmentsRun reprocess = await rig.ReprocessAsync();

        Assert.True(process.NoGpsFixes);
        Assert.Null(process.PinnedEnd);
        Assert.True(reprocess.NoGpsFixes);
        Assert.Null(reprocess.PinnedEnd);
    }

    [Fact]
    public async Task AProcessWithNothingNewReplaysTheOpenSegmentAndChangesNothing()
    {
        List<GpsFix> all = Track();
        PassageLogRig rig = new();
        await rig.WriteAsync(all);
        await rig.ProcessAsync();
        List<Segment> before = await rig.StoredWithCheckpointsAsync();

        SegmentsRun again = await rig.ProcessAsync();

        Assert.Equal(all[^1].Time, again.PinnedEnd);
        Assert.Equal(before, await rig.StoredWithCheckpointsAsync());
        Assert.True(before[^1].Open);
    }

    [Fact]
    public async Task TheRunSummaryCarriesThePinnedEndAsTheProcessedUpToTime()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        DateTimeOffset newest = (
            await harness.GpsFixes.TimeBoundsAsync(Vessels.Nasha, None)
        )
            .Value!
            .Newest;

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                harness.Request(),
                None
            )
        ).Value;

        Assert.Equal(newest, summary.ProcessedUpTo);
        Assert.Equal(newest, summary.Steps[0].ProcessedUpTo);
        Assert.Null(summary.Steps[1].ProcessedUpTo);
    }

    [Fact]
    public async Task AReprocessThatCountedGpsFixesWrittenDuringItKeepsThemOnTheRunRecord()
    {
        List<GpsFix> all = Track();
        GpsFix older = all[all.Count / 3];
        ProcessHarness? holder = null;
        ProcessHarness harness = new(readHook: null);
        holder = harness;
        harness.GpsFixReads.AfterRead = async () =>
        {
            harness.GpsFixReads.AfterRead = null;
            await holder.GpsFixes.WriteAsync([older], None);
        };
        await harness.GpsFixes.WriteAsync(
            [.. all.Where(gpsFix => gpsFix != older)],
            None
        );

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                new ProcessRunRequest("owner-1", ProcessRunSource.Button)
                {
                    Reprocess = true,
                },
                None
            )
        ).Value;

        Assert.Equal(ProcessRunStatus.Done, summary.Status);
        Assert.Equal(1, summary.Steps[0].Counts["lateDuringRun"]);
        Assert.Equal(
            1,
            (await harness.RunStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .Run
                .LateGpsFixes
        );
    }
}
