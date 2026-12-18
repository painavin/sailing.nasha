/*
 * Module Name
 *
 *      SplitTraceFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      Facts about the splitter's trace hooks: the observer changes nothing,
 *      and each event says what the loops decided. Made-up positions only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class SplitTraceFacts
{
    private static readonly SplitRules _defaults = new(
        new SegmentOptions(),
        "UTC"
    );

    private static LegStaySplitter Splitter() => new(FakeZones.Always("UTC"));

    private static (
        LegStaySplit Split,
        IReadOnlyList<SplitTraceEvent> Events
    ) Traced(IReadOnlyList<GpsFix> gpsFixes, SplitRules? rules = null)
    {
        SplitTraceLog log = new();
        LegStaySplit split = Splitter()
            .Split(
                new SplitRequest(Vessels.Nasha, gpsFixes, rules ?? _defaults)
                {
                    Trace = log,
                }
            );
        return (split, log.Events);
    }

    private static void AssertSame(LegStaySplit plain, LegStaySplit traced)
    {
        Assert.Equal(plain.Segments, traced.Segments);
        Assert.Equal(
            (
                plain.GpsFixesRead,
                plain.Invalid,
                plain.Duplicates,
                plain.Outliers,
                plain.Accepted,
                plain.Gaps,
                plain.DroppedLegs,
                plain.DroppedLegGpsFixes,
                plain.ResumeRejected
            ),
            (
                traced.GpsFixesRead,
                traced.Invalid,
                traced.Duplicates,
                traced.Outliers,
                traced.Accepted,
                traced.Gaps,
                traced.DroppedLegs,
                traced.DroppedLegGpsFixes,
                traced.ResumeRejected
            )
        );
    }

    private static List<GpsFix> Dirty()
    {
        SyntheticTrack track = new SyntheticTrack().Start().Sail(60);
        List<GpsFix> gpsFixes = [.. track.GpsFixes];
        GpsFix last = gpsFixes[^1];
        gpsFixes.Add(
            last with
            {
                SourceGpsFixId = "invalid",
                Time = last.Time.AddMinutes(1),
                Valid = false,
            }
        );
        gpsFixes.Add(last with { Time = last.Time.AddMinutes(2) });
        gpsFixes.Add(
            last with
            {
                SourceGpsFixId = "same-time",
                Time = last.Time,
            }
        );
        gpsFixes.Add(
            last with
            {
                SourceGpsFixId = "teleport",
                Time = last.Time.AddMinutes(3),
                Latitude = last.Latitude + 1,
            }
        );
        gpsFixes.Add(
            last with
            {
                SourceGpsFixId = "after",
                Time = last.Time.AddMinutes(5),
            }
        );
        return gpsFixes;
    }

    // The scenarios of the brief: a departure, an arrival, a night at anchor
    // with and without a midnight, a gap with the tracker off, a gap underway,
    // a Leg dropped.
    private static IEnumerable<(
        string Name,
        List<GpsFix> GpsFixes,
        SplitRules Rules
    )> Scenarios()
    {
        SplitRules shortLegsDropped = new(
            new SegmentOptions { MinLegGpsFixes = 20 },
            "UTC"
        );
        yield return (
            "departure",
            new SyntheticTrack().Start().Stay(1260).Sail(180).GpsFixes,
            _defaults
        );
        yield return (
            "arrival",
            new SyntheticTrack().Start().Sail(180).Stay(1260).GpsFixes,
            _defaults
        );
        yield return (
            "night with midnight",
            new SyntheticTrack().Start().Sail(60).Stay(1000).Sail(60).GpsFixes,
            _defaults
        );
        yield return (
            "stop without midnight",
            new SyntheticTrack().Start().Sail(60).Stay(240).Sail(60).GpsFixes,
            _defaults
        );
        yield return (
            "gap tracker off",
            new SyntheticTrack()
                .Start()
                .Stay(120)
                .Silence(TimeSpan.FromHours(18), moveNorthM: 3_000)
                .Stay(120)
                .GpsFixes,
            _defaults
        );
        yield return (
            "gap underway",
            new SyntheticTrack()
                .Start()
                .Sail(60)
                .Silence(TimeSpan.FromHours(3), moveNorthM: 20_000)
                .Stay(60)
                .GpsFixes,
            _defaults
        );
        yield return (
            "short leg dropped",
            new SyntheticTrack()
                .Start()
                .Stay(1000)
                .Sail(60)
                .Stay(1300)
                .GpsFixes,
            shortLegsDropped
        );
        yield return (
            "fast GPS fix after a gap",
            new SyntheticTrack()
                .Start()
                .Stay(840)
                .Silence(TimeSpan.FromMinutes(101), moveNorthM: 100)
                .Ping(TimeSpan.Zero, sogKn: 3.2)
                .Sail(60)
                .GpsFixes,
            _defaults
        );
        yield return (
            "stopped GPS fix after an untracked passage",
            new SyntheticTrack()
                .Start()
                .Sail(60)
                .Silence(TimeSpan.FromHours(3), moveNorthM: 20_000)
                .Ping(TimeSpan.Zero, sogKn: 0)
                .Stay(840)
                .GpsFixes,
            _defaults
        );
        yield return (
            "no speed over ground",
            new SyntheticTrack(withSog: false)
                .Start()
                .Stay(1260)
                .Sail(180)
                .Stay(1260)
                .GpsFixes,
            _defaults
        );
        yield return ("invalid, duplicate and outlier", Dirty(), _defaults);
        yield return ("trip", Trip(), _defaults);
        for (int seed = 1; seed <= 40; seed++)
        {
            yield return ($"random {seed}", Random(seed), _defaults);
        }
    }

    private static List<GpsFix> Trip()
    {
        SyntheticTrack track = new SyntheticTrack().Start();
        for (int pairIdx = 0; pairIdx < 4; pairIdx++)
        {
            track.Stay(1260).Sail(180);
        }

        return track.GpsFixes;
    }

    private static List<GpsFix> Random(int seed)
    {
        System.Random random = new(seed);
        SyntheticTrack track = new SyntheticTrack(random.Next(2) == 0).Start();
        for (int pieceIdx = 0; pieceIdx < 12; pieceIdx++)
        {
            switch (random.Next(4))
            {
                case 0:
                    track.Stay(
                        random.Next(10, 1500),
                        wobbleM: random.Next(5, 300)
                    );
                    break;
                case 1:
                    track.Sail(
                        random.Next(5, 300),
                        knots: 0.2 + random.NextDouble() * 6
                    );
                    break;
                case 2:
                    track.Silence(
                        TimeSpan.FromMinutes(random.Next(30, 1100)),
                        random.Next(2) * random.Next(0, 90_000)
                    );
                    track.Ping(
                        TimeSpan.FromMinutes(1),
                        sogKn: random.Next(2) * 4
                    );
                    break;
                default:
                    track.Sail(random.Next(5, 60), knots: 4, east: true);
                    break;
            }
        }

        return track.GpsFixes;
    }

    [Fact]
    public void WithAnObserverSplitReturnsTheSameSegmentsAsWithout()
    {
        int compared = 0;
        foreach (
            (
                string name,
                List<GpsFix> gpsFixes,
                SplitRules rules
            ) in Scenarios()
        )
        {
            LegStaySplit plain = Splitter()
                .Split(Vessels.Nasha, gpsFixes, rules);
            (LegStaySplit traced, IReadOnlyList<SplitTraceEvent> events) =
                Traced(gpsFixes, rules);

            AssertSame(plain, traced);
            Assert.True(events.Count > 0, name);
            compared++;
        }

        Assert.True(compared >= 50);
    }

    [Fact]
    public void ARunWithAnObserverIsRepeatableAndTheObserverSeesEveryKindOfDecision()
    {
        HashSet<string> seen = [];
        foreach ((_, List<GpsFix> gpsFixes, SplitRules rules) in Scenarios())
        {
            IReadOnlyList<SplitTraceEvent> events = Traced(
                gpsFixes,
                rules
            ).Events;
            Assert.Equal(events, Traced(gpsFixes, rules).Events);
            foreach (SplitTraceEvent traceEvent in events)
            {
                seen.Add(
                    traceEvent switch
                    {
                        CleanVerdictEvent clean => $"clean:{clean.Verdict}",
                        LabelStepEvent label =>
                            $"label:gap={label.IsGap}:candidate={label.CandidateFirstIdx >= 0}:{label.SpeedSource}",
                        BackdateEvent backdate => $"backdate:{backdate.Moving}",
                        StayAttemptEvent attempt => $"stay:{attempt.Verdict}",
                        SegmentBuiltEvent built => $"segment:{built.Kind}",
                        _ => traceEvent.GetType().Name,
                    }
                );
            }
        }

        string[] wanted =
        [
            "clean:Kept",
            "clean:Invalid",
            "clean:Duplicate",
            "clean:Outlier",
            "label:gap=True:candidate=False:Sog",
            "label:gap=False:candidate=True:Sog",
            "label:gap=False:candidate=True:Derived",
            "backdate:True",
            "backdate:False",
            "stay:Stay",
            "stay:TooShort",
            "stay:NoMidnight",
            "segment:Leg",
            "segment:Stay",
            "StopRunEvent",
            "LegDroppedEvent",
            "CheckpointEvent",
        ];
        Assert.All(wanted, name => Assert.Contains(name, seen));
    }

    [Fact]
    public void AResumedOpenLegIsTheSameWithAnObserver()
    {
        SyntheticTrack track = new SyntheticTrack().Start().Sail(240);
        LegStaySplit first = Splitter()
            .Split(Vessels.Nasha, track.GpsFixes, _defaults);
        Segment open = first.Segments.Single();
        Assert.NotNull(open.Checkpoint);
        int fromIdx = track.GpsFixes.FindIndex(gpsFix =>
            gpsFix.Time == open.Checkpoint.Time
        );
        track.Sail(120);
        IReadOnlyList<GpsFix> later = track.GpsFixes.Skip(fromIdx).ToList();

        LegStaySplit plain = Splitter()
            .Split(
                new SplitRequest(Vessels.Nasha, later, _defaults)
                {
                    Resume = open,
                }
            );
        SplitTraceLog log = new();
        LegStaySplit traced = Splitter()
            .Split(
                new SplitRequest(Vessels.Nasha, later, _defaults)
                {
                    Resume = open,
                    Trace = log,
                }
            );

        Assert.False(plain.ResumeRejected);
        AssertSame(plain, traced);
        Assert.Contains(log.Events, traceEvent =>
            traceEvent is SegmentBuiltEvent { Kind: SegmentKind.Leg }
        );
    }

    [Fact]
    public void ARestartAtIsTheSameWithAnObserver()
    {
        List<GpsFix> gpsFixes = Trip();
        DateTimeOffset restart = gpsFixes[gpsFixes.Count / 2].Time;

        LegStaySplit plain = Splitter()
            .Split(
                new SplitRequest(Vessels.Nasha, gpsFixes, _defaults)
                {
                    RestartAt = restart,
                }
            );
        LegStaySplit traced = Splitter()
            .Split(
                new SplitRequest(Vessels.Nasha, gpsFixes, _defaults)
                {
                    RestartAt = restart,
                    Trace = new SplitTraceLog(),
                }
            );

        AssertSame(plain, traced);
    }

    [Fact]
    public void WithoutAnObserverTheSplitterAllocatesNothingForTracing()
    {
        List<GpsFix> gpsFixes = Trip();
        SplitRequest plain = new(Vessels.Nasha, gpsFixes, _defaults);
        SplitRequest observed = new(Vessels.Nasha, gpsFixes, _defaults)
        {
            Trace = new SplitTraceLog(),
        };
        LegStaySplitter splitter = Splitter();
        for (int warmIdx = 0; warmIdx < 3; warmIdx++)
        {
            splitter.Split(plain);
            splitter.Split(observed);
        }

        long Allocated(SplitRequest request)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            splitter.Split(request);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        // A tiered recompile can land inside one sample on a busy machine, so
        // the two smallest of several samples are compared.
        long[] samples =
        [
            .. Enumerable.Range(0, 7).Select(_ => Allocated(plain)).Order(),
        ];
        long first = samples[0];
        long second = samples[1];
        long withObserver = Allocated(observed);

        Assert.InRange(Math.Abs(first - second), 0, 1024);
        Assert.True(
            withObserver > first * 1.5,
            $"tracing {withObserver} bytes against {first} without"
        );
    }

    [Fact]
    public void TheCleanerGivesAVerdictAndAReasonForEveryInputGpsFix()
    {
        List<GpsFix> gpsFixes = Dirty();
        (LegStaySplit split, IReadOnlyList<SplitTraceEvent> events) = Traced(
            gpsFixes
        );

        List<CleanVerdictEvent> verdicts = events
            .OfType<CleanVerdictEvent>()
            .ToList();
        Assert.Equal(gpsFixes.Count, verdicts.Count);
        Assert.Equal(
            split.Invalid,
            verdicts.Count(verdict => verdict.Verdict == CleanVerdict.Invalid)
        );
        Assert.Equal(
            split.Duplicates,
            verdicts.Count(verdict => verdict.Verdict == CleanVerdict.Duplicate)
        );
        Assert.Equal(
            split.Outliers,
            verdicts.Count(verdict => verdict.Verdict == CleanVerdict.Outlier)
        );
        Assert.Equal(
            split.Accepted,
            verdicts.Count(verdict => verdict.Verdict == CleanVerdict.Kept)
        );
        Assert.All(
            verdicts.Where(verdict => verdict.Verdict != CleanVerdict.Kept),
            verdict => Assert.False(string.IsNullOrEmpty(verdict.Reason))
        );
        CleanVerdictEvent outlier = verdicts.Single(verdict =>
            verdict.Verdict == CleanVerdict.Outlier
        );
        Assert.True(outlier.ImpliedSpeedMps > outlier.GateMps);
        Assert.Equal(
            Enumerable.Range(0, split.Accepted),
            verdicts
                .Where(verdict => verdict.AcceptedIdx is not null)
                .Select(verdict => verdict.AcceptedIdx!.Value)
        );
    }

    [Fact]
    public void TheCleanerSaysNothingOfASpeedAcrossAGap()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(30)
            .Silence(TimeSpan.FromHours(5), moveNorthM: 100_000)
            .Ping(TimeSpan.FromMinutes(1));

        CleanVerdictEvent last = Traced(track.GpsFixes)
            .Events.OfType<CleanVerdictEvent>()
            .Last();

        Assert.Equal(CleanVerdict.Kept, last.Verdict);
        Assert.Null(last.ImpliedSpeedMps);
    }

    [Fact]
    public void ALabelStepShowsTheCandidateGrowingThenTheBackdateThatRelabelsIt()
    {
        // Stopped, then 5 knots from GPS fix 7: the candidate lasts
        // MovingMinutes (10) before it counts, and then counts from where it
        // began.
        SyntheticTrack track = new SyntheticTrack().Start().Stay(30).Sail(30);
        (LegStaySplit _, IReadOnlyList<SplitTraceEvent> events) = Traced(
            track.GpsFixes
        );

        BackdateEvent backdate = events
            .OfType<BackdateEvent>()
            .First(item => item.Moving);
        List<LabelStepEvent> steps = events.OfType<LabelStepEvent>().ToList();
        List<LabelStepEvent> candidate = steps
            .Where(step =>
                step.CandidateFirstIdx == backdate.FirstIdx
                && step.GpsFixIdx <= backdate.ConfirmedAtIdx
            )
            .ToList();

        Assert.True(backdate.ConfirmedAtIdx > backdate.FirstIdx);
        Assert.Equal(backdate.FirstIdx, candidate.First().GpsFixIdx);
        Assert.All(candidate.Take(candidate.Count - 1), step =>
            Assert.False(step.Moving)
        );
        Assert.All(candidate, step => Assert.True(step.Fast));
        Assert.Equal(0, candidate.First().CandidateSeconds);
        LabelStepEvent confirmed = steps.Single(step =>
            step.GpsFixIdx == backdate.ConfirmedAtIdx
        );
        Assert.True(confirmed.Moving);
        Assert.Equal(-1, confirmed.CandidateFirstIdx);
        Assert.True(
            candidate[^2].CandidateSeconds < candidate[^2].MovingSpanSeconds
        );
    }

    [Fact]
    public void AGapStepCarriesTheImpliedSpeedAndTheDecision()
    {
        SyntheticTrack stopped = new SyntheticTrack()
            .Start()
            .Stay(30)
            .Silence(TimeSpan.FromHours(3), moveNorthM: 100)
            .Stay(30);
        SyntheticTrack underway = new SyntheticTrack()
            .Start()
            .Sail(30)
            .Silence(TimeSpan.FromHours(3), moveNorthM: 20_000)
            .Sail(30);

        LabelStepEvent stoppedGap = Traced(stopped.GpsFixes)
            .Events.OfType<LabelStepEvent>()
            .Single(step => step.IsGap);
        LabelStepEvent underwayGap = Traced(underway.GpsFixes)
            .Events.OfType<LabelStepEvent>()
            .Single(step => step.IsGap);

        Assert.False(stoppedGap.Moving);
        Assert.True(stoppedGap.GapSpeedMps < stoppedGap.ThresholdMps);
        Assert.True(underwayGap.Moving);
        Assert.True(underwayGap.GapSpeedMps > underwayGap.ThresholdMps);
        Assert.Equal(-1, underwayGap.CandidateFirstIdx);
    }

    [Fact]
    public void TheGpsFixAfterAGapIsJudgedOnItsOwnSpeedAndTheTraceSaysSo()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Silence(TimeSpan.FromMinutes(101), moveNorthM: 100);
        int pingIdx = track.GpsFixes.Count;
        track.Ping(TimeSpan.Zero, sogKn: 3.2).Sail(60);

        (LegStaySplit _, IReadOnlyList<SplitTraceEvent> events) = Traced(
            track.GpsFixes
        );
        LabelStepEvent step = events
            .OfType<LabelStepEvent>()
            .Single(item => item.GpsFixIdx == pingIdx);

        Assert.True(step.IsGap);
        Assert.True(step.GapSpeedMps < step.ThresholdMps);
        Assert.True(step.Fast);
        Assert.Equal(pingIdx, step.CandidateFirstIdx);
        Assert.False(step.Moving);
        Assert.Equal(
            pingIdx,
            events.OfType<BackdateEvent>().First(item => item.Moving).FirstIdx
        );
    }

    [Fact]
    public void AStayAttemptReportsTheDiameterTheDurationAndTheMidnightTest()
    {
        // 12:00 start: a 16 hour stop spans the UTC midnight; a 4 hour stop
        // does not.
        (LegStaySplit _, IReadOnlyList<SplitTraceEvent> events) = Traced(
            new SyntheticTrack().Start().Stay(960).GpsFixes
        );
        StayAttemptEvent stay = events.OfType<StayAttemptEvent>().First();

        Assert.Equal(StayVerdict.Stay, stay.Verdict);
        Assert.True(stay.MidnightTested);
        Assert.True(stay.SpansMidnight);
        Assert.Equal("UTC", stay.ZoneId);
        Assert.Equal(TimeSpan.Zero, stay.LocalFirst!.Value.Offset);
        Assert.True(stay.DurationSeconds >= stay.StayMinSeconds);
        Assert.InRange(stay.DiameterM, 1, stay.StayDiameterM);
        Assert.Null(stay.BrokenByIdx);
        Assert.Equal(stay.LastIdx + 1, stay.NextAnchorIdx);

        StayAttemptEvent noMidnight = Traced(
            new SyntheticTrack().Start().Stay(240).GpsFixes
        )
            .Events.OfType<StayAttemptEvent>()
            .First();
        Assert.Equal(StayVerdict.NoMidnight, noMidnight.Verdict);
        Assert.True(noMidnight.MidnightTested);
        Assert.False(noMidnight.SpansMidnight);
        Assert.Equal(noMidnight.AnchorIdx + 1, noMidnight.NextAnchorIdx);

        StayAttemptEvent tooShort = Traced(
            new SyntheticTrack().Start().Stay(20).GpsFixes
        )
            .Events.OfType<StayAttemptEvent>()
            .First();
        Assert.Equal(StayVerdict.TooShort, tooShort.Verdict);
        Assert.False(tooShort.MidnightTested);
        Assert.Null(tooShort.ZoneId);
        Assert.Null(tooShort.LocalFirst);
    }

    [Fact]
    public void AStayAttemptNamesTheGpsFixThatBrokeTheDiameter()
    {
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(60)
            .Ping(TimeSpan.FromMinutes(5), sogKn: 0, offEastM: 900);

        (LegStaySplit _, IReadOnlyList<SplitTraceEvent> events) = Traced(
            track.GpsFixes
        );
        StayAttemptEvent first = events.OfType<StayAttemptEvent>().First();

        Assert.Equal(track.GpsFixes.Count - 1, first.BrokenByIdx);
        Assert.True(first.BrokenByDistanceM > first.StayDiameterM);
        Assert.True(first.DiameterM <= first.StayDiameterM);
    }

    [Fact]
    public void TheBuiltSegmentsTheDropsAndTheCheckpointAreReported()
    {
        SplitRules rules = new(
            new SegmentOptions { MinLegGpsFixes = 20 },
            "UTC"
        );
        (LegStaySplit split, IReadOnlyList<SplitTraceEvent> events) = Traced(
            new SyntheticTrack()
                .Start()
                .Stay(1000)
                .Sail(60)
                .Stay(1300)
                .GpsFixes,
            rules
        );

        List<SegmentBuiltEvent> built = events
            .OfType<SegmentBuiltEvent>()
            .ToList();
        Assert.Equal(
            split.Segments.Select(segment =>
                (segment.Kind, segment.Start, segment.End, segment.GpsFixes)
            ),
            built.Select(item =>
                (item.Kind, item.Start, item.End, item.GpsFixes)
            )
        );
        Assert.All(built, item => Assert.Equal("UTC", item.StartTimeZone));
        LegDroppedEvent dropped = events.OfType<LegDroppedEvent>().Single();
        Assert.Equal(split.DroppedLegGpsFixes, dropped.Count);
        Assert.Equal(20, dropped.MinLegGpsFixes);

        (LegStaySplit open, IReadOnlyList<SplitTraceEvent> openEvents) = Traced(
            new SyntheticTrack().Start().Sail(240).GpsFixes
        );
        CheckpointEvent checkpoint = openEvents
            .OfType<CheckpointEvent>()
            .Single();
        Assert.Equal(
            open.Segments.Single().Checkpoint!.GpsFixes,
            checkpoint.GpsFixes
        );
    }

    [Fact]
    public void TheEventsSerialiseWithATypeNameForThePage()
    {
        (LegStaySplit _, IReadOnlyList<SplitTraceEvent> events) = Traced(
            new SyntheticTrack().Start().Stay(960).Sail(60).GpsFixes
        );

        string json = JsonSerializer.Serialize(
            events,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        Assert.Contains("\"type\":\"clean\"", json, StringComparison.Ordinal);
        Assert.Contains("\"type\":\"label\"", json, StringComparison.Ordinal);
        Assert.Contains(
            "\"type\":\"stayAttempt\"",
            json,
            StringComparison.Ordinal
        );
        Assert.Contains("\"verdict\":\"Kept\"", json, StringComparison.Ordinal);
    }
}
