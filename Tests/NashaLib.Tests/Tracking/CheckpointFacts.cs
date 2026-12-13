// The checkpoint in an open Leg (open item #86 follow-up): a run carries on from the running totals of a settled GPS fix and reads only what is after it, and gives what a Rebuild gives.
// Long made-up tracks, processed in many steps. Positions are synthetic.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

internal static class LongTracks
{
    // A track of about `days` days: long passages, short pauses, silences, jump GPS fixes and a few nights at anchor; the device sends speed or not.
    public static List<GpsFix> Make(int seed, int days, int stepMinutes, bool? withSog = null)
    {
        Random random = new(seed);
        SyntheticTrack track = new SyntheticTrack(withSog ?? random.Next(2) == 0).Start();
        while ((track.Now - SyntheticTrack.Origin).TotalDays < days)
        {
            int pick = random.Next(100);
            if (pick < 55)
            {
                track.Sail(random.Next(720, 4320), 3 + random.NextDouble() * 4, stepMinutes, random.Next(2) == 0);
            }
            else if (pick < 70)
            {
                track.Stay(random.Next(30, 90), stepMinutes, 20, 0);
            }
            else if (pick < 80)
            {
                track.Silence(TimeSpan.FromHours(random.Next(1, 5)), random.Next(2) == 0 ? 0 : 5000);
                track.Ping(TimeSpan.FromMinutes(stepMinutes), 3, 0, 0);
            }
            else if (pick < 85)
            {
                track.Ping(TimeSpan.FromMinutes(stepMinutes), 5, 60_000, 0);
                track.Ping(TimeSpan.FromMinutes(stepMinutes), 4, 0, 0);
            }
            else
            {
                track.Stay(random.Next(600, 1800), Math.Max(stepMinutes, 5), 30, 0);
            }
        }

        return track.GpsFixes;
    }
}

public sealed class CheckpointFacts
{
    private static CancellationToken None => CancellationToken.None;

    // Steps from a few GPS fixes to many hours, so some end inside a pause or a candidate Stay.
    private static List<int> Cuts(int count, int seed)
    {
        Random random = new(seed);
        List<int> cuts = [];
        int at = Math.Min(count - 1, random.Next(20, 400));
        while (at < count)
        {
            cuts.Add(at);
            at += random.Next(0, 3) == 0 ? random.Next(1, 8) : random.Next(10, Math.Max(11, count / 8));
        }

        cuts.Add(count);
        return [.. cuts.Distinct().Order()];
    }

    private static async Task AssertStepsEqualARebuildAsync(List<GpsFix> all, int seed, TimeSpan? chunk = null)
    {
        PassageLogRig incremental = new();
        PassageLogRig reference = new();
        int written = 0;
        foreach (int cut in Cuts(all.Count, seed))
        {
            List<GpsFix> part = [.. all.Skip(written).Take(cut - written)];
            written = cut;
            await incremental.WriteAsync(part);
            await reference.WriteAsync(part);
            await incremental.ProcessAsync(chunk);
            await reference.RebuildAsync();

            List<Segment> expected = await reference.StoredAsync();
            List<Segment> actual = await incremental.StoredAsync();
            Assert.True(expected.SequenceEqual(actual), $"seed {seed}, after {cut} of {all.Count} GPS fixes: Process positions differs from a Rebuild ({expected.Count} against {actual.Count} segments).");
        }
    }

    [Fact]
    public async Task LongRandomTracksOfTenMinuteGpsFixesGiveWhatARebuildGivesAfterEveryStep()
    {
        for (int seed = 0; seed < 6; seed++)
        {
            await AssertStepsEqualARebuildAsync(LongTracks.Make(seed, 45, 10), seed);
        }
    }

    [Fact]
    public async Task ALongRandomTrackInChunksGivesWhatARebuildGivesToo()
    {
        await AssertStepsEqualARebuildAsync(LongTracks.Make(11, 30, 10), 11, TimeSpan.FromDays(4));
    }

    [Fact]
    public async Task AFortyFiveDayTrackOfTwoMinuteGpsFixesGivesWhatARebuildGivesAfterEveryStep()
    {
        await AssertStepsEqualARebuildAsync(LongTracks.Make(21, 45, 2, withSog: true), 21);
    }

    private static List<GpsFix> OneLongLeg() => new SyntheticTrack().Start().Sail(45 * 1440, 5, 10, east: true).GpsFixes;

    [Fact]
    public async Task ARunAfterThreeNewGpsFixesOnAFortyFiveDayLegReadsOnlyThemAndTheContext()
    {
        List<GpsFix> all = OneLongLeg();
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Take(all.Count - 3));
        await rig.ProcessAsync();
        await rig.WriteAsync(all.Skip(all.Count - 3));
        rig.GpsFixes.ResetCounts();

        await rig.ProcessAsync();
        int withCheckpoint = rig.GpsFixes.GpsFixesRead;

        // The same run without the checkpoint reads the whole Leg.
        PassageLogRig without = new();
        await without.WriteAsync(all.Take(all.Count - 3));
        await without.ProcessAsync();
        Segment leg = (await without.StoredWithCheckpointsAsync()).Single();
        await without.Inner.UpsertAsync(Vessels.Nasha, [leg with { Checkpoint = null }], None);
        await without.WriteAsync(all.Skip(all.Count - 3));
        without.GpsFixes.ResetCounts();
        await without.ProcessAsync();
        int withoutCheckpoint = without.GpsFixes.GpsFixesRead;

        Assert.True(withCheckpoint <= 40, $"with a checkpoint {withCheckpoint} GPS fixes were read");
        Assert.True(withoutCheckpoint > all.Count - 10, $"without one {withoutCheckpoint} of {all.Count} were read");
        Assert.Equal(await without.StoredAsync(), await rig.StoredAsync());
        Assert.Equal(all.Count, (await rig.StoredAsync()).Single().GpsFixes);
    }

    [Fact]
    public async Task OnlyAnOpenLegEndingAtTheEndOfTheDataKeepsACheckpointAndAClosedSegmentOrAStayKeepsNone()
    {
        List<GpsFix> all = new SyntheticTrack().Start().Sail(3000, 5, 10).Stay(1500, 10).Sail(3000, 5, 10).GpsFixes;
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Take(all.Count / 3));
        await rig.ProcessAsync();
        Assert.NotNull((await rig.StoredWithCheckpointsAsync()).Single().Checkpoint);

        await rig.WriteAsync(all.Skip(all.Count / 3));
        await rig.ProcessAsync();

        List<Segment> stored = await rig.StoredWithCheckpointsAsync();
        Assert.Equal([SegmentKind.Leg, SegmentKind.Stay, SegmentKind.Leg], stored.Select(segment => segment.Kind));
        Assert.Null(stored[0].Checkpoint);
        Assert.Null(stored[1].Checkpoint);
        Assert.NotNull(stored[2].Checkpoint);
    }

    [Fact]
    public async Task AKillBetweenWritingTheSegmentAndTheRestLeavesAStateTheNextRunRepairs()
    {
        List<GpsFix> all = LongTracks.Make(3, 12, 10);
        PassageLogRig rig = new();
        PassageLogRig reference = new();
        await rig.WriteAsync(all.Take(all.Count / 2));
        await rig.ProcessAsync();
        await rig.WriteAsync(all.Skip(all.Count / 2));
        rig.Segments.ThrowAfterNextUpsert = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.ProcessAsync());
        await rig.ProcessAsync();

        await reference.WriteAsync(all);
        await reference.RebuildAsync();
        Assert.Equal(await reference.StoredAsync(), await rig.StoredAsync());
    }

    [Fact]
    public async Task ACheckpointBuiltUnderOtherRulesIsIgnoredAndTheLegIsSplitAgainFromItsStart()
    {
        List<GpsFix> all = OneLongLeg();
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Take(all.Count - 3));
        await rig.ProcessAsync();
        Segment before = (await rig.StoredWithCheckpointsAsync()).Single();
        Assert.NotNull(before.Checkpoint);

        // A new build with another threshold: the checkpoint keeps the rules it was built with, so it is not used; the current segment is judged afresh from its start.
        PassageLogRig later = new(new SegmentOptions { StayMinMinutes = 45 });
        await later.WriteAsync(all);
        await later.Inner.UpsertAsync(Vessels.Nasha, [before], None);
        later.GpsFixes.ResetCounts();
        await later.ProcessAsync();

        PassageLogRig reference = new(new SegmentOptions { StayMinMinutes = 45 });
        await reference.WriteAsync(all);
        await reference.RebuildAsync();
        Assert.True(later.GpsFixes.GpsFixesRead > all.Count - 10);
        Assert.Equal(await reference.StoredAsync(), await later.StoredAsync());
    }

    [Fact]
    public async Task ACheckpointThatDoesNotMatchTheGpsFixesIsRejectedAndTheResultIsStillARebuildsResult()
    {
        List<GpsFix> all = OneLongLeg();
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Take(all.Count - 3));
        await rig.ProcessAsync();
        Segment leg = (await rig.StoredWithCheckpointsAsync()).Single();
        await rig.Inner.UpsertAsync(Vessels.Nasha, [leg with { Checkpoint = leg.Checkpoint! with { Latitude = leg.Checkpoint.Latitude + 0.5 } }], None);
        await rig.WriteAsync(all.Skip(all.Count - 3));

        await rig.ProcessAsync();

        PassageLogRig reference = new();
        await reference.WriteAsync(all);
        await reference.RebuildAsync();
        Assert.Equal(await reference.StoredAsync(), await rig.StoredAsync());
    }

    [Fact]
    public async Task AMalformedStoredCheckpointReadsAsAbsentAndNeverFailsARead()
    {
        Segment leg = SegmentStoreContract.Make(0) with { Checkpoint = new SegmentCheckpoint("4;x", SyntheticTrack.Origin, 1, 2, 5, 100, 10, 10, 0, 0, 1, 1, 1) };
        JsonObject document = SegmentDocument.ToDocument(leg);

        Assert.NotNull(SegmentDocument.FromDocument(Vessels.Nasha, (JsonObject)document.DeepClone()).Checkpoint);
        foreach (string broken in new[] { "{\"Rules\":5}", "\"text\"", "{\"rules\":\"\",\"gpsFixes\":0}" })
        {
            JsonObject bad = (JsonObject)document.DeepClone();
            bad["checkpoint"] = JsonNode.Parse(broken);
            Assert.Null(SegmentDocument.FromDocument(Vessels.Nasha, bad).Checkpoint);
        }

        Assert.False((leg.Checkpoint! with { DistanceM = -1 }).IsUsable);
        Assert.False((leg.Checkpoint with { East = double.NaN }).IsUsable);
        Assert.False((leg.Checkpoint with { GpsFixes = 0 }).IsUsable);
    }

    [Fact]
    public void ACheckpointIsInNoApiResponseAndNoPublicTypeAndInNoLogOrAuditText()
    {
        IEnumerable<Type> contracts = typeof(NashaApi.Apis.SegmentsApi).Assembly.GetTypes()
            .Concat(typeof(PublicPassageSet).Assembly.GetTypes().Where(type => type.Name.StartsWith("Public", StringComparison.Ordinal)))
            .Concat([typeof(ProcessRunSummary), typeof(ProcessStepSummary), typeof(AuditEntry)]);

        Assert.DoesNotContain(contracts.SelectMany(type => type.GetProperties()), property => property.Name.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase));
    }
}
