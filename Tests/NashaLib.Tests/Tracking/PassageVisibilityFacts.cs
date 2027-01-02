/*
 * Module Name
 *
 *      PassageVisibilityFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      Hiding one passage, the flag stored on the Leg: the builder leaves a
 *      hidden Leg out (rules off too) and still holds other Legs back near it,
 *      the stamp changes with the flag, a run and a reprocess keep the flag by
 *      Leg id, a reprocess warns and needs a confirm when a hidden Leg's id is
 *      gone, and the toggle API is Owner only. Made-up positions near 10, 20.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class PassageVisibilityBuilderFacts
{
    private static readonly DateTimeOffset _t0 = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly DateTimeOffset _since = new(
        2025,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static int _id;

    private static GpsFix MakeGpsFix(
        DateTimeOffset time,
        double lat,
        double lon
    ) =>
        new(
            Vessels.Nasha,
            "sample",
            GpsFixSourceKind.Import,
            $"v{++_id}",
            time,
            lat,
            lon,
            true
        );

    private static PublicLeg Leg(
        DateTimeOffset start,
        double lat,
        double lon,
        bool visible = true,
        bool open = false
    )
    {
        List<GpsFix> line = Enumerable
            .Range(0, 4)
            .Select(stepIdx =>
                MakeGpsFix(start.AddHours(stepIdx), lat + stepIdx * 0.05, lon)
            )
            .ToList();
        return new PublicLeg(start, line[^1].Time, open, line, visible);
    }

    private static PublicPassagesResult Build(
        IReadOnlyList<PublicLeg> legs,
        bool rulesOff = false,
        double holdBackNm = 25
    ) =>
        PublicPassagesBuilder.Build(
            new PublicPassagesRequest(legs, [], _since, _t0.AddDays(60))
            {
                RulesOff = rulesOff,
                HoldBackNm = holdBackNm,
            }
        );

    // Three Legs far apart in the open ocean: the third is the latest, so two
    // are public when nothing is hidden.
    private static List<PublicLeg> Three(
        bool firstVisible = true,
        bool secondVisible = true
    ) =>
        [
            Leg(_t0, 10, 20, firstVisible),
            Leg(_t0.AddDays(5), 30, 20, secondVisible),
            Leg(_t0.AddDays(10), 50, 20),
        ];

    [Fact]
    public void AHiddenLegIsLeftOutAndCounted()
    {
        PublicPassagesResult result = Build(Three(firstVisible: false));

        PublicPassage kept = Assert.Single(result.Passages);
        Assert.True(kept.StartedAt >= _t0.AddDays(5));
        Assert.Equal(1, result.HiddenByOwner);
        Assert.Equal(2, Build(Three()).Passages.Count);
    }

    [Fact]
    public void AHiddenLegIsLeftOutWhenTheRulesAreOffToo()
    {
        PublicPassagesResult result = Build(
            Three(firstVisible: false),
            rulesOff: true
        );

        Assert.Equal(2, result.Passages.Count);
        Assert.Equal(1, result.HiddenByOwner);
        Assert.Equal(3, Build(Three(), rulesOff: true).Passages.Count);
    }

    [Fact]
    public void EveryLegHiddenLeavesNothingPublic()
    {
        PublicPassagesResult result = Build(
            [
                Leg(_t0, 10, 20, visible: false),
                Leg(_t0.AddDays(5), 30, 20, visible: false),
            ],
            rulesOff: true
        );

        Assert.Empty(result.Passages);
        Assert.Equal(2, result.HiddenByOwner);
    }

    [Fact]
    public void AHiddenLatestLegStillHoldsBackALegThatPassesNearItsMiddle()
    {
        // The hidden latest Leg has a point every degree (60 nm). The older Leg
        // sits about 1 nm from its second point and far from its last, so only
        // that reference holds it back.
        DateTimeOffset start = _t0.AddDays(2);
        List<GpsFix> line =
        [
            MakeGpsFix(start, 10, 20),
            MakeGpsFix(start.AddHours(1), 11, 20),
            MakeGpsFix(start.AddHours(2), 12, 20),
            MakeGpsFix(start.AddHours(3), 13, 20),
        ];
        PublicLeg hiddenLatest = new(start, line[^1].Time, false, line, false);
        PublicLeg nearby = Leg(_t0, 11.02, 20);

        PublicPassagesResult hidden = Build(
            [nearby, hiddenLatest],
            holdBackNm: 10
        );
        PublicPassagesResult visible = Build(
            [nearby, hiddenLatest with { PublicVisible = true }],
            holdBackNm: 10
        );

        Assert.Empty(hidden.Passages);
        Assert.Equal(1, hidden.WithheldNearLatestGpsFix);
        Assert.Equal(
            visible.WithheldNearLatestGpsFix,
            hidden.WithheldNearLatestGpsFix
        );
    }

    [Fact]
    public void AHiddenOpenLegStillHoldsBackALegNearIt()
    {
        PublicLeg open = Leg(
            _t0.AddDays(2),
            10.1,
            20,
            visible: false,
            open: true
        );

        PublicPassagesResult result = Build(
            [Leg(_t0, 10, 20), open],
            holdBackNm: 25
        );

        Assert.Empty(result.Passages);
        Assert.Equal(1, result.WithheldNearLatestGpsFix);
    }

    public static TheoryData<double, double> BadCoordinates() =>
        new()
        {
            { double.NaN, 20 },
            { 10, double.NaN },
            { double.PositiveInfinity, 20 },
            { 10, double.NegativeInfinity },
            { 90.0001, 20 },
            { -91, 20 },
            { 10, 180.0001 },
            { 10, -181 },
        };

    private static PublicPassagesRequest WithReferences(
        IReadOnlyList<PublicLeg> legs,
        IReadOnlyList<GpsFix> references,
        GeoPoint? segmentEnd = null
    ) =>
        new(legs, references, _since, _t0.AddDays(60))
        {
            NewestSegmentEnd = segmentEnd,
        };

    [Theory]
    [MemberData(nameof(BadCoordinates))]
    public void AReferenceWithABadCoordinateWithholdsEveryLegInsteadOfBeingSkipped(
        double lat,
        double lon
    )
    {
        List<PublicLeg> legs = Three();

        PublicPassagesResult withBadGpsFix = PublicPassagesBuilder.Build(
            WithReferences(legs, [MakeGpsFix(_t0.AddDays(11), lat, lon)])
        );
        PublicPassagesResult withBadSegmentEnd = PublicPassagesBuilder.Build(
            WithReferences(legs, [], new GeoPoint(lat, lon))
        );
        PublicPassagesResult fine = PublicPassagesBuilder.Build(
            WithReferences(legs, [MakeGpsFix(_t0.AddDays(11), 10, 20)])
        );

        Assert.Empty(withBadGpsFix.Passages);
        Assert.Empty(withBadSegmentEnd.Passages);
        Assert.NotEmpty(fine.Passages);
    }

    [Theory]
    [MemberData(nameof(BadCoordinates))]
    public void ALegWhoseLineHoldsABadCoordinateIsWithheldWholeAndTheOthersStayPublic(
        double lat,
        double lon
    )
    {
        List<PublicLeg> legs = Three();
        PublicLeg spoiled = legs[0] with
        {
            Line =
            [
                .. legs[0].Line,
                MakeGpsFix(legs[0].End.AddMinutes(1), lat, lon),
            ],
        };

        PublicPassagesResult result = PublicPassagesBuilder.Build(
            WithReferences([spoiled, legs[1], legs[2]], [])
        );

        PublicPassage only = Assert.Single(result.Passages);
        Assert.True(only.StartedAt >= _t0.AddDays(5));
    }
}

public sealed class PassageVisibilityProcessingFacts
{
    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly InMemorySegmentStore _segments = new();

    private readonly InMemoryAuditLog _audit = new();

    private PassageLogProcessor Processor(
        SegmentOptions? options = null,
        ISegmentStore? store = null
    ) =>
        new(
            _gpsFixes,
            store ?? _segments,
            new LegStaySplitter(FakeZones.Always("UTC")),
            NoPositionCountries.Instance,
            _audit,
            TestRules.Source(options, "UTC"),
            new SettingsReader(
                new InMemorySettingsStore(),
                TimeProvider.System
            ),
            TimeProvider.System
        );

    private static SegmentRunRequest Apply(
        bool reprocess = false,
        bool confirm = false
    ) =>
        new(Vessels.Nasha)
        {
            Apply = true,
            Reprocess = reprocess,
            ConfirmHiddenLoss = confirm,
        };

    private static async Task<Segment> LegOfAsync(ISegmentStore store) =>
        (
            await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value.Single(segment => segment.Kind == SegmentKind.Leg);

    private Task WriteTrackAsync(int firstStayMinutes, int sailMinutes = 120) =>
        _gpsFixes.WriteAsync(
            new SyntheticTrack()
                .Start()
                .Stay(firstStayMinutes)
                .Sail(sailMinutes)
                .Stay(1320)
                .GpsFixes,
            None
        );

    private async Task<Segment> SeedAndHideAsync(ISegmentStore? store = null)
    {
        await WriteTrackAsync(840);
        await Processor(store: store).RunAsync(Apply(), None);
        Segment leg = await LegOfAsync(store ?? _segments);
        Assert.True(
            (
                await (store ?? _segments).SetPublicVisibleAsync(
                    Vessels.Nasha,
                    leg.Id,
                    false,
                    None
                )
            ).Value
        );
        return leg;
    }

    [Fact]
    public async Task ARunKeepsTheFlagWhenTheLegGrowsAndWhenNothingChanges()
    {
        await _gpsFixes.WriteAsync(
            new SyntheticTrack().Start().Stay(840).Sail(120).GpsFixes,
            None
        );
        await Processor().RunAsync(Apply(), None);
        Segment leg = await LegOfAsync(_segments);
        await _segments.SetPublicVisibleAsync(
            Vessels.Nasha,
            leg.Id,
            false,
            None
        );

        SegmentsRun same = (await Processor().RunAsync(Apply(), None)).Value;
        await _gpsFixes.DeleteVesselAsync(Vessels.Nasha, None);
        await _gpsFixes.WriteAsync(
            new SyntheticTrack().Start().Stay(840).Sail(240).GpsFixes,
            None
        );
        SegmentsRun grown = (await Processor().RunAsync(Apply(), None)).Value;

        Segment after = await LegOfAsync(_segments);
        Assert.Equal(0, same.Written.Updated);
        Assert.True(grown.Written.Updated >= 1);
        Assert.Equal(leg.Id, after.Id);
        Assert.True(after.End > leg.End);
        Assert.False(after.PublicVisible);
        Assert.Equal((1, 0), (grown.HiddenKept, grown.HiddenLost));
    }

    [Fact]
    public async Task ARunWhoseHiddenLegDisappearsReportsItAndStillRuns()
    {
        await SeedAndHideAsync();
        await _gpsFixes.DeleteVesselAsync(Vessels.Nasha, None);
        await _gpsFixes.WriteAsync(
            new SyntheticTrack().Start().Stay(2280).GpsFixes,
            None
        );

        SegmentsRun run = (
            await Processor()
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha)
                    {
                        Apply = true,
                        Reprocess = true,
                        ConfirmHiddenLoss = true,
                    },
                    None
                )
        ).Value;

        Assert.Equal((0, 1), (run.HiddenKept, run.HiddenLost));
        Assert.DoesNotContain(
            SegmentKind.Leg,
            (
                await _segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value.Select(segment => segment.Kind)
        );
    }

    [Fact]
    public async Task AReprocessCarriesTheFlagToTheLegWithTheSameIdAndNeedsNoConfirm()
    {
        Segment leg = await SeedAndHideAsync();
        SegmentOptions changed = new() { GapHours = 2 };

        SegmentsRun dry = (
            await Processor(changed)
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha) { Reprocess = true },
                    None
                )
        ).Value;
        SegmentsRun reprocessed = (
            await Processor(changed).RunAsync(Apply(reprocess: true), None)
        ).Value;

        Assert.Equal((1, 0), (dry.HiddenKept, dry.HiddenLost));
        Assert.Equal((1, 0), (reprocessed.HiddenKept, reprocessed.HiddenLost));
        Segment after = await LegOfAsync(_segments);
        Assert.Equal(leg.Id, after.Id);
        Assert.False(after.PublicVisible);
        Assert.All(
            (
                await _segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value.Where(segment => segment.Kind == SegmentKind.Stay),
            stay => Assert.True(stay.PublicVisible)
        );
    }

    [Fact]
    public async Task AReprocessThatLosesAHiddenLegWarnsInTheDryRunAndRefusesAnApplyWithoutAConfirmBeforeChangingAnything()
    {
        Segment leg = await SeedAndHideAsync();
        await _gpsFixes.DeleteVesselAsync(Vessels.Nasha, None);
        await WriteTrackAsync(900);

        SegmentsRun dry = (
            await Processor()
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha) { Reprocess = true },
                    None
                )
        ).Value;
        Result<SegmentsRun> refused = await Processor()
            .RunAsync(Apply(reprocess: true), None);

        Assert.Equal((0, 1), (dry.HiddenKept, dry.HiddenLost));
        Assert.False(dry.Applied);
        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.Contains("confirm", refused.Error.FieldErrors!.Keys);
        Assert.Contains(
            "1 hidden passage has no matching leg",
            refused.Error.FieldErrors["confirm"][0],
            StringComparison.Ordinal
        );
        Assert.Contains(
            "hide again any that you want hidden",
            refused.Error.FieldErrors["confirm"][0],
            StringComparison.Ordinal
        );
        Segment untouched = await LegOfAsync(_segments);
        Assert.Equal((leg.Id, false), (untouched.Id, untouched.PublicVisible));
    }

    [Fact]
    public async Task AConfirmedReprocessThatLosesAHiddenLegIdHidesTheOverlappingNewLegAndSaysSo()
    {
        Segment leg = await SeedAndHideAsync();
        await _gpsFixes.DeleteVesselAsync(Vessels.Nasha, None);
        await WriteTrackAsync(900);

        SegmentsRun run = (
            await Processor()
                .RunAsync(Apply(reprocess: true, confirm: true), None)
        ).Value;

        Segment after = await LegOfAsync(_segments);
        Assert.NotEqual(leg.Id, after.Id);
        Assert.False(after.PublicVisible);
        Assert.Equal((0, 1), (run.HiddenKept, run.HiddenLost));
    }

    [Fact]
    public async Task TheDryRunAndTheApplyOfAReprocessReportTheSameCounts()
    {
        await SeedAndHideAsync();

        SegmentsRun dry = (
            await Processor()
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha) { Reprocess = true },
                    None
                )
        ).Value;
        SegmentsRun applied = (
            await Processor().RunAsync(Apply(reprocess: true), None)
        ).Value;

        // The dry run does not compare with the stored segments, so it counts
        // every one as created; the apply says what the store did.
        Assert.Equal(
            dry.Written.Created + dry.Written.Updated + dry.Written.Unchanged,
            applied.Written.Created
                + applied.Written.Updated
                + applied.Written.Unchanged
        );
        Assert.Equal(dry.Removed, applied.Removed);
        Assert.Equal(0, applied.Removed);
    }

    [Fact]
    public async Task AReprocessReadsTheFlagsTolerantlyFromDocumentsInAnOldShapeAndAMalformedFlagStaysHidden()
    {
        FakeLogbookDocuments documents = new();
        CosmosSegmentStore store = new(documents);
        Segment leg = await SeedAndHideAsync(store);
        Segment stay = (
            await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value.First(segment => segment.Kind == SegmentKind.Stay);

        // The Leg's document loses a field the reader needs; the Stay's flag
        // becomes a string.
        StoredDocument legDocument = (
            await documents.ReadAsync(Vessels.Nasha, leg.Id, None)
        )!;
        JsonObject old = (JsonObject)legDocument.Body.DeepClone();
        old.Remove("gpsFixes");
        await documents.ReplaceAsync(
            Vessels.Nasha,
            old,
            legDocument.ETag,
            None
        );
        StoredDocument stayDocument = (
            await documents.ReadAsync(Vessels.Nasha, stay.Id, None)
        )!;
        JsonObject malformed = (JsonObject)stayDocument.Body.DeepClone();
        malformed["publicVisible"] = "false";
        await documents.ReplaceAsync(
            Vessels.Nasha,
            malformed,
            stayDocument.ETag,
            None
        );

        SegmentsRun dry = (
            await Processor(store: store)
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha) { Reprocess = true },
                    None
                )
        ).Value;
        SegmentsRun run = (
            await Processor(store: store).RunAsync(Apply(reprocess: true), None)
        ).Value;

        Assert.Equal(
            (1, 0, 1, 0),
            (
                dry.HiddenKept,
                dry.HiddenLost,
                dry.HiddenStaysKept,
                dry.HiddenStaysLost
            )
        );
        Assert.Equal(
            (1, 0, 1, 0),
            (
                run.HiddenKept,
                run.HiddenLost,
                run.HiddenStaysKept,
                run.HiddenStaysLost
            )
        );
        IReadOnlyList<Segment> after = (
            await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value;
        Assert.Contains(after, segment =>
            segment.Id == leg.Id && !segment.PublicVisible
        );
        Assert.Contains(after, segment =>
            segment.Id == stay.Id && !segment.PublicVisible
        );
    }

    [Fact]
    public async Task TheVerbWarnsInADryRunRefusesWithoutConfirmAndAppliesWithIt()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.PassageLog.RunAsync(Apply(), None);
        Segment leg = await LegOfAsync(harness.Segments);
        await harness.Segments.SetPublicVisibleAsync(
            Vessels.Nasha,
            leg.Id,
            false,
            None
        );
        await harness.GpsFixes.DeleteVesselAsync(Vessels.Nasha, None);
        await harness.GpsFixes.WriteAsync(
            new SyntheticTrack()
                .Start()
                .Stay(900)
                .Sail(120)
                .Stay(1320)
                .GpsFixes,
            None
        );
        FakeConsole console = new(isInputInteractive: false);
        ProcessCommand command = new(
            harness.PassageLog,
            harness.Runner,
            console,
            HandRun.Guard(console),
            HandRun.Local
        );

        Result dry = await command.RunAsync(
            new SegmentRunRequest(Vessels.Nasha) { Reprocess = true },
            None
        );
        Result refused = await command.RunAsync(Apply(reprocess: true), None);
        Result confirmed = await command.RunAsync(
            Apply(reprocess: true, confirm: true),
            None
        );

        string output = console.OutWriter.ToString();
        Assert.True(dry.IsSuccess);
        Assert.Contains(
            "WARNING: 1 hidden passage has no matching leg",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "what --apply would lose",
            output,
            StringComparison.Ordinal
        );
        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.True(confirmed.IsSuccess);
        Assert.False((await LegOfAsync(harness.Segments)).PublicVisible);
    }

    [Fact]
    public async Task TheRunnerRefusesTheSameReprocessAtStepOneAndChangesNothingUntilItIsConfirmed()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);
        Segment leg = await LegOfAsync(harness.Segments);
        await harness.Segments.SetPublicVisibleAsync(
            Vessels.Nasha,
            leg.Id,
            false,
            None
        );
        await harness.GpsFixes.DeleteVesselAsync(Vessels.Nasha, None);
        await harness.GpsFixes.WriteAsync(
            new SyntheticTrack()
                .Start()
                .Stay(900)
                .Sail(120)
                .Stay(1320)
                .GpsFixes,
            None
        );

        ProcessRunSummary refused = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                new ProcessRunRequest("owner-1", ProcessRunSource.Button)
                {
                    Reprocess = true,
                },
                None
            )
        ).Value;
        Segment untouched = await LegOfAsync(harness.Segments);
        ProcessRunSummary done = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                new ProcessRunRequest("owner-1", ProcessRunSource.Button)
                {
                    Reprocess = true,
                    ConfirmHiddenLoss = true,
                },
                None
            )
        ).Value;

        Assert.Equal(
            (ProcessRunStatus.Failed, 1),
            (refused.Status, refused.FailedStep)
        );
        Assert.Equal((leg.Id, false), (untouched.Id, untouched.PublicVisible));
        Assert.Equal(ProcessRunStatus.Done, done.Status);
        Assert.Equal(1, done.Steps[0].Counts["hiddenLost"]);
    }

    [Fact]
    public async Task TheButtonApiAsksForASecondConfirmWithTheCountAndSaysWhichPassagesNeedHidingAgain()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);
        await harness.Segments.SetPublicVisibleAsync(
            Vessels.Nasha,
            (await LegOfAsync(harness.Segments)).Id,
            false,
            None
        );
        await harness.GpsFixes.DeleteVesselAsync(Vessels.Nasha, None);
        await harness.GpsFixes.WriteAsync(
            new SyntheticTrack()
                .Start()
                .Stay(900)
                .Sail(120)
                .Stay(1320)
                .GpsFixes,
            None
        );
        ProcessApi api = new(
            harness.Runner,
            harness.Requests,
            harness.RunStore,
            new TestOptionsMonitor<ProcessOptions>(harness.ProcessOptions),
            new RoleGuard(),
            harness.Time
        );

        Result<ProcessQueuedResponse> first = await api.RequestAsync(
            LogbookApiFixture.Owner,
            new ProcessPositionsRequest(Reprocess: true, Confirm: true),
            None
        );
        Assert.Empty(harness.Queue.Sent);
        Result<ProcessQueuedResponse> second = await api.RequestAsync(
            LogbookApiFixture.Owner,
            new ProcessPositionsRequest(
                Reprocess: true,
                Confirm: true,
                ConfirmHidden: true
            ),
            None
        );
        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);
        ProcessRunResponse finished = (
            await api.LastAsync(LogbookApiFixture.Owner, None)
        )
            .Value
            .Last!;

        Assert.Equal(ErrorKind.Validation, first.Error!.Kind);
        Assert.Contains("confirmHidden", first.Error.FieldErrors!.Keys);
        Assert.Contains(
            "1 hidden passage has no matching leg",
            first.Error.FieldErrors["confirmHidden"][0],
            StringComparison.Ordinal
        );
        Assert.Single(((InMemoryAuditLog)harness.Audit).Entries, audit =>
            audit.Action == AuditActions.TrackingProcessReprocess
        );
        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.Contains(
            "1 hidden passage had no matching leg (a leg over the same time is hidden in its place, but one whose time could not be read is not replaced hidden): check the passages and hide again any you want hidden",
            finished.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnUnconfirmedReprocessWithNothingToLoseNeedsNoSecondConfirm()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        ProcessApi api = new(
            harness.Runner,
            harness.Requests,
            harness.RunStore,
            new TestOptionsMonitor<ProcessOptions>(harness.ProcessOptions),
            new RoleGuard(),
            harness.Time
        );

        Result<ProcessQueuedResponse> queued = await api.RequestAsync(
            LogbookApiFixture.Owner,
            new ProcessPositionsRequest(Reprocess: true, Confirm: true),
            None
        );

        Assert.True(queued.IsSuccess, queued.Error?.Message);
        Assert.Single(harness.Queue.Sent);
    }
}

public sealed class PassageVisibilityOverlapFacts
{
    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly LayoutSplitter _splitter = new();

    // Answers a layout chosen by the test, so a split, a merge or a shifted
    // start is exact (hours after the start of the made-up track).
    private sealed class LayoutSplitter : ILegStaySplitter
    {
        public List<(int Start, int Hours)> Legs { get; set; } = [];

        public LegStaySplit Split(SplitRequest request)
        {
            SplitRules rules = request.Rules;
            List<Segment> segments =
            [
                SegmentStoreContract.Make(0, SegmentKind.Stay, hours: 1),
            ];
            segments.AddRange(
                Legs.Select(leg =>
                    SegmentStoreContract.Make(
                        leg.Start,
                        SegmentKind.Leg,
                        hours: leg.Hours
                    )
                )
            );
            return new LegStaySplit(
                segments,
                request.GpsFixes.Count,
                0,
                0,
                0,
                request.GpsFixes.Count,
                0,
                0,
                0
            );
        }
    }

    private async Task<(
        ISegmentStore Store,
        PassageLogProcessor Processor
    )> StartAsync(bool cosmos)
    {
        ISegmentStore store = cosmos
            ? new CosmosSegmentStore(new FakeLogbookDocuments())
            : new InMemorySegmentStore();
        await _gpsFixes.WriteAsync(
            [
                new GpsFix(
                    Vessels.Nasha,
                    "sample",
                    GpsFixSourceKind.Import,
                    "g1",
                    SyntheticTrack.Origin,
                    10,
                    20,
                    true
                ),
                // A later GPS fix, so the range covers the made-up segments.
                new GpsFix(
                    Vessels.Nasha,
                    "sample",
                    GpsFixSourceKind.Import,
                    "g2",
                    SyntheticTrack.Origin.AddHours(500),
                    10,
                    20,
                    true
                ),
            ],
            None
        );
        return (
            store,
            new PassageLogProcessor(
                _gpsFixes,
                store,
                _splitter,
                NoPositionCountries.Instance,
                new InMemoryAuditLog(),
                TestRules.Source(null, "UTC"),
                new SettingsReader(
                    new InMemorySettingsStore(),
                    TimeProvider.System
                ),
                TimeProvider.System
            )
        );
    }

    private static async Task<List<Segment>> LegsAsync(ISegmentStore store) =>
        [
            .. (
                await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value.Where(segment => segment.Kind == SegmentKind.Leg),
        ];

    private static SegmentRunRequest Run(bool reprocess) =>
        new(Vessels.Nasha)
        {
            Apply = true,
            Reprocess = reprocess,
            ConfirmHiddenLoss = true,
        };

    private async Task HideAsync(ISegmentStore store, int legIdx)
    {
        List<Segment> legs = await LegsAsync(store);
        Assert.True(
            (
                await store.SetPublicVisibleAsync(
                    Vessels.Nasha,
                    legs[legIdx].Id,
                    false,
                    None
                )
            ).Value
        );
    }

    // Every case in a reprocess (the only run that re-splits what is stored),
    // over memory and over the Cosmos store on its fake.
    public static TheoryData<bool, bool> Modes() =>
        new() { { true, false }, { true, true } };

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AHiddenLegThatSplitsIntoTwoOrThreeIsHiddenInEveryPart(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Legs = [(2, 40)];
        await processor.RunAsync(Run(false), None);
        await HideAsync(store, 0);

        _splitter.Legs = [(2, 10), (20, 22)];
        SegmentsRun two = (
            await processor.RunAsync(Run(reprocess), None)
        ).Value;
        List<Segment> afterTwo = await LegsAsync(store);
        _splitter.Legs = [(2, 10), (20, 10), (34, 8)];
        SegmentsRun three = (
            await processor.RunAsync(Run(reprocess), None)
        ).Value;
        List<Segment> afterThree = await LegsAsync(store);

        Assert.Equal(2, afterTwo.Count);
        Assert.All(afterTwo, leg => Assert.False(leg.PublicVisible));
        Assert.Equal(1, two.HiddenByOverlap);
        Assert.Equal(3, afterThree.Count);
        Assert.All(afterThree, leg => Assert.False(leg.PublicVisible));
        Assert.Equal(1, three.HiddenByOverlap);
        Assert.All(
            (
                await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value.Where(segment => segment.Kind == SegmentKind.Stay),
            stay => Assert.True(stay.PublicVisible)
        );
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task MergingAHiddenLegWithAVisibleNeighbourHidesTheWholeLegHiddenWins(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Legs = [(2, 10), (20, 22)];
        await processor.RunAsync(Run(false), None);
        await HideAsync(store, 1);

        _splitter.Legs = [(2, 40)];
        await processor.RunAsync(Run(reprocess), None);

        Segment merged = Assert.Single(await LegsAsync(store));
        Assert.False(merged.PublicVisible);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ALegWhoseStartMovedReplacesAHiddenOneAndIsHiddenToo(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Legs = [(2, 20)];
        await processor.RunAsync(Run(false), None);
        Segment before = Assert.Single(await LegsAsync(store));
        await HideAsync(store, 0);

        _splitter.Legs = [(5, 20)];
        SegmentsRun run = (
            await processor.RunAsync(Run(reprocess), None)
        ).Value;

        Segment after = Assert.Single(await LegsAsync(store));
        Assert.NotEqual(before.Id, after.Id);
        Assert.False(after.PublicVisible);
        Assert.Equal(1, run.HiddenLost);
        Assert.Equal(1, run.HiddenByOverlap);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AHiddenLegRemovedAltogetherLeavesNothingNew(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Legs = [(2, 20)];
        await processor.RunAsync(Run(false), None);
        await HideAsync(store, 0);

        _splitter.Legs = [];
        SegmentsRun run = (
            await processor.RunAsync(Run(reprocess), None)
        ).Value;

        Assert.Empty(await LegsAsync(store));
        Assert.Equal(1, run.HiddenLost);
        Assert.Equal(0, run.HiddenByOverlap);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ANeighbourThatDoesNotOverlapStaysVisibleWhenAHiddenLegSplits(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Legs = [(2, 10), (30, 20)];
        await processor.RunAsync(Run(false), None);
        await HideAsync(store, 1);

        _splitter.Legs = [(2, 10), (30, 8), (40, 10)];
        await processor.RunAsync(Run(reprocess), None);

        List<Segment> legs = await LegsAsync(store);
        Assert.Equal(3, legs.Count);
        Assert.True(legs[0].PublicVisible);
        Assert.False(legs[1].PublicVisible);
        Assert.False(legs[2].PublicVisible);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task LegsThatMerelyTouchAHiddenOneAreNotHidden(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Legs = [(2, 10), (12, 10)];
        await processor.RunAsync(Run(false), None);
        await HideAsync(store, 0);

        _splitter.Legs = [(2, 10), (12, 11)];
        await processor.RunAsync(Run(reprocess), None);

        List<Segment> legs = await LegsAsync(store);
        Assert.False(legs[0].PublicVisible);
        Assert.True(legs[1].PublicVisible);
    }

    [Fact]
    public async Task ARunTwiceChangesNothingMoreAndAShownLegStaysShown()
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            false
        );
        _splitter.Legs = [(2, 40)];
        await processor.RunAsync(Run(false), None);
        await HideAsync(store, 0);
        _splitter.Legs = [(2, 10), (20, 22)];
        await processor.RunAsync(Run(true), None);
        SegmentsRun again = (await processor.RunAsync(Run(true), None)).Value;

        List<Segment> legs = await LegsAsync(store);
        await store.SetPublicVisibleAsync(
            Vessels.Nasha,
            legs[1].Id,
            true,
            None
        );
        SegmentsRun afterShow = (
            await processor.RunAsync(Run(true), None)
        ).Value;

        Assert.Equal(0, again.HiddenByOverlap);
        Assert.False((await LegsAsync(store))[0].PublicVisible);
        Assert.True((await LegsAsync(store))[1].PublicVisible);
    }
}

public sealed class PassageVisibilityApiFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly DateTimeOffset _now = SyntheticTrack.Origin.AddDays(
        2
    );

    private readonly InMemorySegmentStore _segments = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly RecordingCache _requests = new();

    private PassageVisibilityApi Api =>
        new(
            _segments,
            _requests,
            _audit,
            new RunLock(
                new InMemoryProcessRunStore(),
                new InMemoryAuditLog(),
                TimeProvider.System
            ),
            new RoleGuard(),
            new FixedTimeProvider(_now)
        );

    private async Task<(Segment Leg, Segment Stay)> SeedAsync()
    {
        Segment leg = SegmentStoreContract.Make(5);
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay);
        await _segments.UpsertAsync(Vessels.Nasha, [stay, leg], None);
        return (leg, stay);
    }

    private sealed class RecordingCache : IPublicAnswerCache
    {
        public int Count { get; private set; }

        public void Clear() => Count++;
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    [InlineData(LogbookCaller.Editor)]
    public async Task OnlyTheOwnerCanChangeItAndNothingChangesForAnyoneElse(
        LogbookCaller caller
    )
    {
        (Segment leg, _) = await SeedAsync();

        Result<PassageVisibilityResponse> result = await Api.SetAsync(
            LogbookApiFixture.As(caller),
            leg.Id,
            new PassageVisibilityRequest(false),
            None
        );

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.True(
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Single(segment => segment.Id == leg.Id)
                .PublicVisible
        );
        Assert.Empty(_audit.Entries);
        Assert.Equal(0, _requests.Count);
    }

    [Fact]
    public async Task TheOwnerHidesAndShowsALegIdempotentlyAuditedAndAskingForARun()
    {
        (Segment leg, _) = await SeedAsync();

        Result<PassageVisibilityResponse> hidden = await Api.SetAsync(
            LogbookApiFixture.Owner,
            leg.Id,
            new PassageVisibilityRequest(false),
            None
        );
        Result<PassageVisibilityResponse> again = await Api.SetAsync(
            LogbookApiFixture.Owner,
            leg.Id,
            new PassageVisibilityRequest(false),
            None
        );
        bool stored = (
            await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        )
            .Value.Single(segment => segment.Id == leg.Id)
            .PublicVisible;
        Result<PassageVisibilityResponse> shown = await Api.SetAsync(
            LogbookApiFixture.Owner,
            leg.Id,
            new PassageVisibilityRequest(true),
            None
        );

        Assert.False(hidden.Value.Visible);
        Assert.False(again.Value.Visible);
        Assert.False(stored);
        Assert.True(shown.Value.Visible);
        Assert.True(
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Single(segment => segment.Id == leg.Id)
                .PublicVisible
        );
        Assert.Equal(3, _requests.Count);
        Assert.All(_audit.Entries, entry =>
            Assert.Equal(AuditActions.TrackingPassageVisibility, entry.Action)
        );
        Assert.Equal(
            ["hidden", "hidden", "shown"],
            _audit.Entries.Select(entry => Assert.Single(entry.ChangedFields))
        );
        Assert.DoesNotContain(
            leg.Id,
            string.Join('|', _audit.Entries.Select(entry => entry.TargetId)),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnUnknownIdAndAnIdOfTheWrongSizeAreNotFoundAndAMissingValueIsRefused()
    {
        (_, Segment stay) = await SeedAsync();
        NashaPrincipal owner = LogbookApiFixture.Owner;

        Result<PassageVisibilityResponse> unknown = await Api.SetAsync(
            owner,
            "segment:nasha:leg:1",
            new PassageVisibilityRequest(false),
            None
        );
        Result<PassageVisibilityResponse> tooLong = await Api.SetAsync(
            owner,
            new string('x', PassageVisibilityRoutes.MaxSegmentIdLength + 1),
            new PassageVisibilityRequest(false),
            None
        );
        Result<PassageVisibilityResponse> noValue = await Api.SetAsync(
            owner,
            stay.Id,
            new PassageVisibilityRequest(null),
            None
        );
        Result<PassageVisibilityResponse> noBody = await Api.SetAsync(
            owner,
            stay.Id,
            null,
            None
        );

        Assert.Equal(ErrorKind.NotFound, unknown.Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, tooLong.Error!.Kind);
        Assert.Equal(ErrorKind.Validation, noValue.Error!.Kind);
        Assert.Equal(ErrorKind.Validation, noBody.Error!.Kind);
        Assert.True(
            (
                await _segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value.All(segment => segment.PublicVisible)
        );
        Assert.Equal(0, _requests.Count);
    }

    [Fact]
    public async Task ARefusedHideLeavesNoAuditEntryAndFreesTheLockForTheNextCall()
    {
        (Segment leg, _) = await SeedAsync();
        PassageVisibilityApi api = Api;

        Result<PassageVisibilityResponse> refused = await api.SetAsync(
            LogbookApiFixture.Owner,
            "no-such-segment",
            new PassageVisibilityRequest(false),
            None
        );
        Assert.Equal(ErrorKind.NotFound, refused.Error!.Kind);
        Assert.Empty(_audit.Entries);

        Result<PassageVisibilityResponse> next = await api.SetAsync(
            LogbookApiFixture.Owner,
            leg.Id,
            new PassageVisibilityRequest(false),
            None
        );
        Assert.True(next.IsSuccess);
        Assert.Equal(["hidden"], Assert.Single(_audit.Entries).ChangedFields);
    }

    [Fact]
    public async Task ASuccessfulHideAuditsOnce()
    {
        (Segment leg, _) = await SeedAsync();

        await Api.SetAsync(
            LogbookApiFixture.Owner,
            leg.Id,
            new PassageVisibilityRequest(false),
            None
        );

        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal(AuditActions.TrackingPassageVisibility, entry.Action);
    }

    [Fact]
    public async Task AFailedAuditAppendAfterTheChangeFailsLoudlyAndTheHideStands()
    {
        (Segment leg, _) = await SeedAsync();
        PassageVisibilityApi api = new(
            _segments,
            _requests,
            new ThrowingAuditLog(),
            new RunLock(
                new InMemoryProcessRunStore(),
                new InMemoryAuditLog(),
                TimeProvider.System
            ),
            new RoleGuard(),
            new FixedTimeProvider(_now)
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            api.SetAsync(
                LogbookApiFixture.Owner,
                leg.Id,
                new PassageVisibilityRequest(false),
                None
            )
        );

        // The audit follows the change, so a failed append is loud but the
        // change stands.
        Assert.False(
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Single(segment => segment.Id == leg.Id)
                .PublicVisible
        );
    }

    [Theory]
    [InlineData(LogbookCaller.Owner, true)]
    [InlineData(LogbookCaller.Editor, false)]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Lookout, false)]
    public async Task OnlyTheOwnerIsToldWhichLegsAreHiddenAndOnlyOnLegs(
        LogbookCaller caller,
        bool told
    )
    {
        InMemoryGpsFixStore gpsFixes = new();
        SplitRules rules = new(new SegmentOptions(), "UTC");
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320);
        await gpsFixes.WriteAsync(track.GpsFixes, None);
        await _segments.UpsertAsync(
            Vessels.Nasha,
            new LegStaySplitter(FakeZones.Always("UTC"))
                .Split(Vessels.Nasha, track.GpsFixes, rules)
                .Segments,
            None
        );
        Segment leg = (
            await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value.Single(segment => segment.Kind == SegmentKind.Leg);
        await _segments.SetPublicVisibleAsync(
            Vessels.Nasha,
            leg.Id,
            false,
            None
        );
        SegmentsApi segmentsApi = new(
            _segments,
            gpsFixes,
            new TestOptionsMonitor<SegmentOptions>(rules.Segments),
            new RoleGuard(),
            new FixedTimeProvider(_now),
            new Microsoft.Extensions.Logging.Testing.FakeLogger<SegmentsApi>()
        );

        Result<SegmentListResponse> list = await segmentsApi.GetSegmentsAsync(
            LogbookApiFixture.As(caller),
            new SegmentsQuery(),
            None
        );

        Assert.True(list.IsSuccess);
        // A Stay has its own flag, told to the Owner only; the
        // kind and its source are on Stays only and are told to everyone
        // allowed to read.
        Assert.Equal(
            told
                ? new bool?[] { true, false, true }
                : new bool?[] { null, null, null },
            list.Value.Segments.Select(segment => segment.PublicVisible)
        );
        Assert.Equal(
            ["Marina", null, "Marina"],
            list.Value.Segments.Select(segment => segment.StayKind)
        );
        Assert.Equal(
            ["Default", null, "Default"],
            list.Value.Segments.Select(segment => segment.StayKindSource)
        );
    }

    [Fact]
    public async Task AStayCanBeHiddenAndShownByTheSameCallAndHidingALegLeavesTheStaysAtItsEnds()
    {
        (Segment leg, Segment stay) = await SeedAsync();
        NashaPrincipal owner = LogbookApiFixture.Owner;

        Result<PassageVisibilityResponse> hideStay = await Api.SetAsync(
            owner,
            stay.Id,
            new PassageVisibilityRequest(false),
            None
        );
        Result<PassageVisibilityResponse> hideLeg = await Api.SetAsync(
            owner,
            leg.Id,
            new PassageVisibilityRequest(false),
            None
        );
        Result<PassageVisibilityResponse> showStay = await Api.SetAsync(
            owner,
            stay.Id,
            new PassageVisibilityRequest(true),
            None
        );

        Assert.True(
            hideStay.IsSuccess && hideLeg.IsSuccess && showStay.IsSuccess
        );
        IReadOnlyList<Segment> stored = (
            await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value;
        Assert.False(
            stored.Single(segment => segment.Id == leg.Id).PublicVisible
        );
        Assert.All(
            stored.Where(segment => segment.Kind == SegmentKind.Stay),
            segment => Assert.True(segment.PublicVisible)
        );
    }
}
