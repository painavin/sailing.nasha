// The restart margin (open item #94, decision #116): a boundary within MovingSpan of the end of the stored data is provisional, so a run restarts at the latest segment that began
// MovingSpan or more before it. Every cut of a departure and an arrival, the seeded random gate with cuts near state flips, the chunk loop and the checkpoint edge give what a Rebuild gives.
// Positions are synthetic; the zone is fixed to UTC so midnights are where the tracks say.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

// Tracks of 1 to 5 minute intervals whose phases are recorded, so a test can cut right where the boat starts or stops.
internal static class FlipTracks
{
    // 0.05 m/s in knots.
    public const double StillKn = 0.05 * 3600 / 1852;

    public static (List<GpsFix> GpsFixes, List<int> Flips) Make(int seed)
    {
        Random random = new(seed);
        SyntheticTrack track = new(random.Next(3) != 0);
        track.Silence(TimeSpan.FromMinutes(random.Next(0, 1440)));
        track.Start();
        List<int> flips = [];
        int phases = random.Next(3, 7);
        for (int phaseIdx = 0; phaseIdx < phases; phaseIdx++)
        {
            flips.Add(track.GpsFixes.Count);
            int step = random.Next(1, 6);
            switch (random.Next(7))
            {
                case 0:
                case 1:
                    track.Stay(random.Next(step * 5, 150), step, 5 + random.NextDouble() * (random.Next(4) == 0 ? 400 : 40), random.Next(3) == 0 ? null : random.Next(2) * StillKn);
                    break;
                case 2:
                case 3:
                    track.Sail(random.Next(step * 4, 120), 0.2 + random.NextDouble() * 7.8, step, random.Next(2) == 0);
                    break;
                case 4:
                    // Speeds alternating around the 0.5 knot threshold.
                    int pieces = random.Next(2, 5);
                    for (int pieceIdx = 0; pieceIdx < pieces; pieceIdx++)
                    {
                        track.Sail(random.Next(step * 2, 60), pieceIdx % 2 == 0 ? 0.3 : 0.8, step, false);
                    }

                    break;
                case 5:
                    track.Silence(TimeSpan.FromHours(random.Next(1, 6)), new[] { 0, 100, 5000, 40000 }[random.Next(4)]);
                    track.Ping(TimeSpan.FromMinutes(step), 3, 0, 0);
                    break;
                default:
                    track.Ping(TimeSpan.FromMinutes(step), 5, 60_000, 0);
                    track.Ping(TimeSpan.FromMinutes(step), 0, 0, 0);
                    break;
            }
        }

        return (track.GpsFixes, flips);
    }
}

public sealed class RestartMarginFacts
{
    // Settings of the gate: the default, and each threshold the margin could depend on, moved to its other side.
    private static readonly (string Name, SegmentOptions Options)[] _settings =
    [
        ("default", new SegmentOptions()),
        ("stay 5 min, moving 20 min", new SegmentOptions { StayMinMinutes = 5, MovingMinutes = 20 }),
        ("minleg 4", new SegmentOptions { MinLegGpsFixes = 4 }),
        ("moving 1 min, 100 m", new SegmentOptions { MovingMinutes = 1, StayDiameterM = 100 }),
        ("gap 0.25 h", new SegmentOptions { GapHours = 0.25 }),
        ("gate 5 kn", new SegmentOptions { MaxPlausibleSpeedKn = 5 }),
    ];

    // The Owner's choices on closed segments only: the newest segment can still turn from a Leg into a Stay and back, and a choice on it is then lost by a run and kept by a Rebuild (reported, decision #116).
    private static readonly Func<PassageLogRig, Task>[] _choices =
    [
        _ => Task.CompletedTask,
        rig => ChooseAsync(rig, first: true, StayKind.Anchor),
        rig => ChooseAsync(rig, first: false, StayKind.Mooring),
    ];

    private static async Task ChooseAsync(PassageLogRig rig, bool first, StayKind kind)
    {
        List<Segment> closed = [.. (await rig.StoredAsync()).SkipLast(1)];
        List<Segment> legs = [.. closed.Where(segment => segment.Kind == SegmentKind.Leg)];
        List<Segment> stays = [.. closed.Where(segment => segment.Kind == SegmentKind.Stay)];
        if (legs.Count > 0)
        {
            await rig.Inner.SetPublicVisibleAsync(Vessels.Nasha, (first ? legs[0] : legs[^1]).Id, false, CancellationToken.None);
        }

        if (stays.Count > 0)
        {
            await rig.Inner.SetStayKindAsync(Vessels.Nasha, (first ? stays[0] : stays[^1]).Id, kind, CancellationToken.None);
        }
    }

    // Seeds per setting in the normal run; NASHA_RESTART_SOAK_SEEDS sets them for a soak (for example 20000), which takes many minutes.
    private static int SeedsPerSetting(int normal) => int.TryParse(Environment.GetEnvironmentVariable("NASHA_RESTART_SOAK_SEEDS"), out int soak) ? soak : normal;

    private static SyntheticTrack StartedAt(int hour) => new SyntheticTrack().Silence(TimeSpan.FromHours(hour - 12)).Start();

    // A Stay of 6 hours across UTC midnight (jitter about 10 m, 0.05 m/s), then a straight departure at 3 knots.
    private static List<GpsFix> Departure(int minutes) => StartedAt(21).Stay(360, 1, 10, FlipTracks.StillKn).Sail(minutes, 3, 1).GpsFixes;

    // A Leg at 3 knots, then a Stay of the given minutes across UTC midnight.
    private static List<GpsFix> Arrival(int minutes) => StartedAt(21).Sail(120, 3, 1).Stay(minutes, 1, 10, FlipTracks.StillKn).GpsFixes;

    private static string Describe(IEnumerable<Segment> segments) =>
        string.Join(" | ", segments.Select(segment => $"{segment.Kind.ToString()[0]} {(segment.Start - SyntheticTrack.Origin).TotalMinutes:0}-{(segment.End - SyntheticTrack.Origin).TotalMinutes:0} n{segment.GpsFixes}{(segment.Open ? " open" : string.Empty)}{(segment.PublicVisible ? string.Empty : " hidden")}"));

    private static async Task AssertEqualAsync(PassageLogRig reference, PassageLogRig incremental, string what)
    {
        List<Segment> expected = await reference.StoredAsync();
        List<Segment> actual = await incremental.StoredAsync();
        Assert.True(expected.SequenceEqual(actual), $"{what}: Process positions differs from a Rebuild.\nRebuild: {Describe(expected)}\nProcess:  {Describe(actual)}");
    }

    // The old GPS fixes processed, then the new ones one by one in `steps` runs and the rest in one: after every run the stored state is what a Rebuild of the same GPS fixes gives.
    private static async Task AssertEveryRunEqualsARebuildAsync(IReadOnlyList<GpsFix> all, int cut, int steps, SegmentOptions? options, string what, TimeSpan? chunk = null)
    {
        PassageLogRig incremental = new(options);
        await incremental.WriteAsync(all.Take(cut));
        await incremental.ProcessAsync(chunk);
        int written = cut;
        for (int stepIdx = 0; stepIdx <= steps && written < all.Count; stepIdx++)
        {
            int next = stepIdx == steps ? all.Count : written + 1;
            await incremental.WriteAsync(all.Skip(written).Take(next - written));
            written = next;
            await incremental.ProcessAsync(chunk);
            PassageLogRig reference = new(options);
            await reference.WriteAsync(all.Take(written));
            await reference.RebuildAsync();
            await AssertEqualAsync(reference, incremental, $"{what}, after {written} of {all.Count} GPS fixes");
        }
    }

    [Theory]
    [InlineData(30, 10)]
    [InlineData(5, 20)]
    [InlineData(5, 60)]
    [InlineData(30, 1)]
    public async Task ACutAtEveryGpsFixOfADepartureGivesWhatARebuildGives(int stayMinutes, int movingMinutes)
    {
        SegmentOptions options = new() { StayMinMinutes = stayMinutes, MovingMinutes = movingMinutes };
        List<GpsFix> all = Departure(90);

        // The cut starts 5 GPS fixes before the departure and walks across it; each cut is run on its own (the old GPS fixes, then the rest).
        for (int cut = 355; cut <= 421; cut++)
        {
            await AssertEveryRunEqualsARebuildAsync(all, cut, 0, options, $"departure, cut {cut}, stay {stayMinutes}, moving {movingMinutes}");
        }

        await AssertEveryRunEqualsARebuildAsync(all, 355, 70, options, $"departure one GPS fix at a time, stay {stayMinutes}, moving {movingMinutes}");
    }

    [Theory]
    [InlineData(30, 10)]
    [InlineData(5, 20)]
    [InlineData(5, 60)]
    [InlineData(30, 1)]
    public async Task ACutAtEveryGpsFixOfAnArrivalGivesWhatARebuildGives(int stayMinutes, int movingMinutes)
    {
        SegmentOptions options = new() { StayMinMinutes = stayMinutes, MovingMinutes = movingMinutes };
        List<GpsFix> all = Arrival(480);

        for (int cut = 115; cut <= 190; cut++)
        {
            await AssertEveryRunEqualsARebuildAsync(all, cut, 0, options, $"arrival, cut {cut}, stay {stayMinutes}, moving {movingMinutes}");
        }

        await AssertEveryRunEqualsARebuildAsync(all, 115, 75, options, $"arrival one GPS fix at a time, stay {stayMinutes}, moving {movingMinutes}");
    }

    [Fact]
    public async Task TheCutsThatDifferedWithoutTheMarginNowAgree()
    {
        // 7 to 10 GPS fixes into the departure the Stay has just passed 400 m but the move is not yet confirmed: the Stay end and the Leg start were 5 minutes late.
        List<GpsFix> all = Departure(40);
        for (int departureGpsFixes = 1; departureGpsFixes <= 14; departureGpsFixes++)
        {
            await AssertEveryRunEqualsARebuildAsync(all, 361 + departureGpsFixes, 0, null, $"{departureGpsFixes} departure GPS fixes first");
        }
    }

    [Fact]
    public async Task ADepartureInChunksWhoseEndsFallInsideTheUnconfirmedWindowGivesWhatARebuildGives()
    {
        List<GpsFix> all = Departure(60);
        PassageLogRig reference = new();
        await reference.WriteAsync(all);
        await reference.RebuildAsync();

        // The chunk is cut from the first GPS fix on, so every span puts a chunk end at another minute of the departure.
        for (int minutes = 340; minutes <= 420; minutes++)
        {
            PassageLogRig chunked = new();
            await chunked.WriteAsync(all);
            await chunked.ProcessAsync(TimeSpan.FromMinutes(minutes));
            await AssertEqualAsync(reference, chunked, $"chunk span {minutes} minutes");
        }
    }

    [Fact]
    public async Task TheQueueLoopThatStopsAfterEveryChunkAndIsRunAgainGivesWhatARebuildGives()
    {
        List<GpsFix> all = [.. Departure(60), .. new SyntheticTrack().Silence(TimeSpan.FromDays(40)).Start().Stay(900, 1, 10, 0).GpsFixes.Select(gpsFix => gpsFix with { SourceGpsFixId = "later-" + gpsFix.SourceGpsFixId })];
        PassageLogRig reference = new();
        await reference.WriteAsync(all);
        await reference.RebuildAsync();

        foreach (int minutes in new[] { 355, 363, 368, 371, 377, 400, 500 })
        {
            PassageLogRig queued = new();
            await queued.WriteAsync(all);
            int runs = 0;
            SegmentsRun run;
            do
            {
                // A stop at "now": the loop writes one chunk and stops, as the queue does at its deadline; the next message runs again.
                run = await queued.ProcessAsync(TimeSpan.FromMinutes(minutes), queued.Time.GetUtcNow());
                runs++;
            }
            while (!run.NothingToProcess && runs < 400);

            Assert.True(runs < 400, $"span {minutes}: the loop did not finish");
            await AssertEqualAsync(reference, queued, $"queue loop with chunks of {minutes} minutes ({runs} runs)");
        }
    }

    [Fact]
    public async Task AHiddenLegWhoseStartMovesStaysHiddenAndTheStayKeepsItsKindAsInARebuild()
    {
        // The Owner hides the Leg and sets the Stay kind while the departure is unconfirmed; the confirmed boundaries change an id, and the Leg over the same time stays hidden, as in a Rebuild.
        List<GpsFix> all = Departure(90);
        for (int cut = 362; cut <= 372; cut++)
        {
            PassageLogRig incremental = new();
            PassageLogRig reference = new();
            foreach (PassageLogRig rig in new[] { incremental, reference })
            {
                await rig.WriteAsync(all.Take(cut));
                await rig.ProcessAsync();
                await rig.KindOfStayAsync(0, StayKind.Anchor);
                await rig.HideLegAsync(int.MaxValue);
                await rig.WriteAsync(all.Skip(cut));
            }

            await incremental.ProcessAsync();
            await reference.RebuildAsync();
            await AssertEqualAsync(reference, incremental, $"hidden Leg and Stay kind, cut {cut}");
            List<Segment> stored = await incremental.StoredAsync();
            Assert.Equal(StayKind.Anchor, stored.First(segment => segment.Kind == SegmentKind.Stay).StayKind);
        }
    }

    [Fact]
    public async Task ARandomTrackCutNearItsStateFlipsGivesWhatARebuildGivesInEverySettingAndChunkSpan()
    {
        TimeSpan?[] chunks = [null, TimeSpan.FromHours(1), TimeSpan.FromHours(3), TimeSpan.FromHours(12), TimeSpan.FromHours(30)];
        List<(int SettingIdx, int Seed)> cases = [];
        for (int settingIdx = 0; settingIdx < _settings.Length; settingIdx++)
        {
            cases.AddRange(Enumerable.Range(0, SeedsPerSetting(settingIdx == 0 ? 2000 : 400)).Select(seed => (settingIdx, seed)));
        }

        // The seeds are independent (each has its own stores), so they run side by side; the first failure is the one reported.
        ConcurrentQueue<string> failures = new();
        await Parallel.ForEachAsync(cases, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, async (item, _) =>
        {
            (string name, SegmentOptions options) = _settings[item.SettingIdx];
            int seed = item.Seed;
            (List<GpsFix> all, List<int> flips) = FlipTracks.Make(seed + item.SettingIdx * 100_000);
            Random random = new(seed + 7);
            int cut = Math.Clamp(flips[random.Next(flips.Count)] + random.Next(-3, 14), 2, Math.Max(2, all.Count - 1));
            TimeSpan? chunk = chunks[seed % chunks.Length];
            try
            {
                await RunGateAsync(all, cut, 25, options, _choices[seed % 3], $"{name}, seed {seed}, cut {cut}, chunk {chunk}", chunk, seed % 12 == 0);
            }
            catch (Exception ex) when (ex is Xunit.Sdk.XunitException)
            {
                failures.Enqueue(ex.Message);
            }
        });

        Assert.True(failures.IsEmpty, $"{failures.Count} of {cases.Count} cases differ. First: {failures.FirstOrDefault()}");
    }

    // One GPS fix per run for `steps` runs, then the rest; the choices are made on the old state, as the Owner would. The end state (and with everyRun each one) equals a Rebuild's.
    private static async Task RunGateAsync(IReadOnlyList<GpsFix> all, int cut, int steps, SegmentOptions options, Func<PassageLogRig, Task> choose, string what, TimeSpan? chunk, bool everyRun)
    {
        PassageLogRig incremental = new(options);
        PassageLogRig reference = new(options);
        await incremental.WriteAsync(all.Take(cut));
        await reference.WriteAsync(all.Take(cut));
        await incremental.ProcessAsync(chunk);
        await reference.ProcessAsync(chunk);
        await choose(incremental);
        await choose(reference);
        int written = cut;
        for (int stepIdx = 0; stepIdx <= steps && written < all.Count; stepIdx++)
        {
            int next = stepIdx == steps ? all.Count : written + 1;
            await incremental.WriteAsync(all.Skip(written).Take(next - written));
            await reference.WriteAsync(all.Skip(written).Take(next - written));
            written = next;
            await incremental.ProcessAsync(chunk);
            if (everyRun || written == all.Count)
            {
                await reference.RebuildAsync();
                await AssertEqualAsync(reference, incremental, $"{what}, after {written} of {all.Count} GPS fixes");
            }

            AssertCheckpointsAreSettled(await incremental.StoredWithCheckpointsAsync(), options, what);
        }
    }

    // The checkpoint of an open Leg is at least MovingSpan plus Gap behind the end of the stored data, so it never sits in the window the next run rewrites.
    private static void AssertCheckpointsAreSettled(List<Segment> stored, SegmentOptions options, string what)
    {
        if (stored.Count == 0)
        {
            return;
        }

        DateTimeOffset end = stored[^1].End;
        foreach (Segment segment in stored.Where(segment => segment.Checkpoint is not null))
        {
            Assert.True(segment.Checkpoint!.Time <= end - options.MovingSpan - options.Gap, $"{what}: a checkpoint at {segment.Checkpoint.Time:O} is inside the unconfirmed window before {end:O}");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(7)]
    public void TheCheckpointIsTheLatestGpsFixAtOrBeforeMovingSpanPlusGapBehindTheLastOne(int stepMinutes)
    {
        SegmentOptions options = new();
        List<GpsFix> track = new SyntheticTrack().Start().Sail(1000, 5, stepMinutes).GpsFixes;
        SplitRules rules = new(options);
        LegStaySplitter splitter = new(FakeZones.Always("UTC"));

        Segment leg = splitter.Split(Vessels.Nasha, track, rules).Segments.Single();

        // 70 minutes is a whole number of steps for 1, 5 and 10: then the margin edge itself is a GPS fix and it is the checkpoint.
        DateTimeOffset latest = track[^1].Time - options.MovingSpan - options.Gap;
        DateTimeOffset expected = track.Where(gpsFix => gpsFix.Time <= latest).Max(gpsFix => gpsFix.Time);
        Assert.Equal(expected, leg.Checkpoint!.Time);
        Assert.Equal(70 % stepMinutes == 0, expected == latest);

        // One GPS fix fewer at the end moves the margin back by one step; one GPS fix more moves it forward by one.
        Segment shorter = splitter.Split(Vessels.Nasha, [.. track.Take(track.Count - 1)], rules).Segments.Single();
        Assert.Equal(track.Where(gpsFix => gpsFix.Time <= track[^2].Time - options.MovingSpan - options.Gap).Max(gpsFix => gpsFix.Time), shorter.Checkpoint!.Time);
    }

    [Fact]
    public async Task ARunWhoseOpenLegBeganAboutMovingSpanBeforeTheEndOfTheDataGivesWhatARebuildGives()
    {
        // The Leg begins within a step or two of exactly MovingSpan before the end of the stored data: the restart is the Leg or the Stay before it, and both agree with a Rebuild.
        List<GpsFix> all = new SyntheticTrack().Start().Stay(900, 1, 10, FlipTracks.StillKn).Sail(300, 4, 1).GpsFixes;
        int departure = all.FindIndex(gpsFix => gpsFix.SogMps > 1);
        for (int offset = -3; offset <= 3; offset++)
        {
            await AssertEveryRunEqualsARebuildAsync(all, departure + 10 + offset, 8, null, $"margin edge, offset {offset}");
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStayOfTwoGpsFixesAcrossAGapThatTheNextGapTurnsIntoMovingJoinsTheLegsAsARebuildDoes(int minLegGpsFixes)
    {
        // The two stopped GPS fixes either side of a 4 hour gap are a Stay across midnight; a GPS fix after another gap, with the boat 5 km further on, makes the second one moving, and then everything is one Leg.
        List<GpsFix> all = StartedAt(20).Sail(60, 4, 1).Ping(TimeSpan.FromMinutes(1), 0).Silence(TimeSpan.FromHours(4)).Ping(TimeSpan.FromMinutes(1), 0).Silence(TimeSpan.FromMinutes(70), 5000).Ping(TimeSpan.FromMinutes(1), 3).GpsFixes;
        SegmentOptions options = new() { MinLegGpsFixes = minLegGpsFixes };
        int stayEnd = all.Count - 2;

        await AssertEveryRunEqualsARebuildAsync(all, stayEnd + 1, 1, options, $"Stay vanishes, minleg {minLegGpsFixes}");
        PassageLogRig rig = new(options);
        await rig.WriteAsync(all.Take(stayEnd + 1));
        await rig.ProcessAsync();
        Assert.Contains(await rig.StoredAsync(), segment => segment.Kind == SegmentKind.Stay);
        await rig.WriteAsync(all.Skip(stayEnd + 1));
        await rig.ProcessAsync();
        Assert.DoesNotContain(await rig.StoredAsync(), segment => segment.Kind == SegmentKind.Stay);
    }

    [Fact]
    public async Task ALegThatShrinksBelowTheMinimumWhenAStayFormsAfterItsCheckpointIsDroppedAsInARebuild()
    {
        // The Leg is two GPS fixes either side of a gap with a checkpoint on the second; the Stay that forms later at the midnight takes everything after it, so the Leg has 2 GPS fixes and the minimum is 4.
        List<GpsFix> all = StartedAt(20).Silence(TimeSpan.FromHours(2), 20_000).Ping(TimeSpan.FromMinutes(1), 3).Stay(300, 5, 10, 0).GpsFixes;
        SegmentOptions options = new() { MinLegGpsFixes = 4 };
        PassageLogRig rig = new(options);
        await rig.WriteAsync(all.Take(20));
        await rig.ProcessAsync();
        Assert.NotNull((await rig.StoredWithCheckpointsAsync()).Single().Checkpoint);

        await AssertEveryRunEqualsARebuildAsync(all, 20, all.Count, options, "Leg dropped from its checkpoint");
    }

    [Fact]
    public async Task ARunInTheNormalCaseReadsOnlyTheCurrentSegmentAndNearAFlipTheStayBeforeToo()
    {
        List<GpsFix> all = new SyntheticTrack().Start().Stay(2400, 10, 10, FlipTracks.StillKn).Sail(240, 4, 1).Stay(2400, 10, 10, 0).GpsFixes;
        int departure = all.FindIndex(gpsFix => gpsFix.SogMps > 1);

        // Normal: the Leg began long ago, the restart is the Leg and the run reads about it.
        PassageLogRig rig = new();
        await rig.WriteAsync(all.Take(departure + 100));
        await rig.ProcessAsync();
        await rig.WriteAsync(all.Skip(departure + 100).Take(2));
        rig.GpsFixes.ResetCounts();
        await rig.ProcessAsync();
        int normal = rig.GpsFixes.GpsFixesRead;

        // Near a flip: 3 GPS fixes into a departure the Stay of 240 GPS fixes is read again.
        PassageLogRig flip = new();
        await flip.WriteAsync(all.Take(departure + 3));
        await flip.ProcessAsync();
        await flip.WriteAsync(all.Skip(departure + 3).Take(1));
        flip.GpsFixes.ResetCounts();
        await flip.ProcessAsync();
        int nearFlip = flip.GpsFixes.GpsFixesRead;

        Assert.InRange(normal, 1, 100);
        Assert.InRange(nearFlip, 200, 400);
    }

    [Fact]
    public async Task ADuplicateGpsFixIdWithALaterTimeInALaterRunIsTakenAsNewByProcessPositionsAndDroppedByARebuild()
    {
        // Known difference (reported, not patched): the earlier copy is before the restart, so the run cannot see it; a Rebuild keeps the earlier one and counts the later a duplicate.
        List<GpsFix> all = new SyntheticTrack().Start().Stay(900, 5, 10, 0).Sail(300, 4, 5).GpsFixes;
        GpsFix again = all[^1] with { Time = all[^1].Time.AddMinutes(5), Latitude = all[^1].Latitude + 0.02, SourceGpsFixId = all[3].SourceGpsFixId };
        PassageLogRig incremental = new();
        PassageLogRig reference = new();
        await incremental.WriteAsync(all);
        await incremental.ProcessAsync();
        await incremental.WriteAsync([again]);
        await incremental.ProcessAsync();
        await reference.WriteAsync([.. all, again]);
        await reference.RebuildAsync();

        Segment viaRun = (await incremental.StoredAsync()).Last();
        Segment viaRebuild = (await reference.StoredAsync()).Last();
        Assert.Equal(viaRebuild.GpsFixes + 1, viaRun.GpsFixes);
        Assert.Equal(again.Time, viaRun.End);

        // A Rebuild of the run's own data gives the Rebuild's result: the next Rebuild repairs it.
        await incremental.RebuildAsync();
        Assert.Equal(await reference.StoredAsync(), await incremental.StoredAsync());
    }
}
