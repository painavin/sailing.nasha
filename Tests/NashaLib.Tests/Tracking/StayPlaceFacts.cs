/*
 * Module Name
 *
 *      StayPlaceFacts.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#kinds
 *
 * Abstract
 *
 *      The place name of a Stay: stored on Stays only with a source like the
 *      Stay kind, trimmed and capped, kept by an ordinary run, protected when
 *      the Owner set it (an ordinary run, an upsert and a Reprocess never
 *      overwrite it), carried to a new Stay by id and by overlap with the same
 *      confirmation as the kind, and told to everyone who may read segments
 *      (the public sees it only on a public Stay). Positions are made up.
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
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class StayPlaceStoreFacts
{
    private static CancellationToken None => CancellationToken.None;

    public static IEnumerable<object[]> Stores() =>
        SegmentCountryFacts.Stores();

    private static Segment Stay(int hour = 0) =>
        SegmentStoreContract.Make(hour, SegmentKind.Stay);

    private static async Task<Segment> OnlyAsync(ISegmentStore store) =>
        Assert.Single(
            (
                await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );

    [Theory]
    [MemberData(nameof(Stores))]
    internal async Task AStayStoresItsPlaceAndSourceAndALegIsRefusedBoth(
        ISegmentStore store
    )
    {
        Result<SegmentWriteCounts> stay = await store.UpsertAsync(
            Vessels.Nasha,
            [
                Stay() with
                {
                    Place = "Made-up Harbour",
                    PlaceSource = ValueSource.Detected,
                },
            ],
            None
        );
        Result<SegmentWriteCounts> legWithPlace = await store.UpsertAsync(
            Vessels.Nasha,
            [SegmentStoreContract.Make(5) with { Place = "Nowhere" }],
            None
        );
        Result<SegmentWriteCounts> legWithSource = await store.UpsertAsync(
            Vessels.Nasha,
            [
                SegmentStoreContract.Make(6) with
                {
                    PlaceSource = ValueSource.Owner,
                },
            ],
            None
        );

        Segment stored = await OnlyAsync(store);
        Assert.True(stay.IsSuccess);
        Assert.Equal(
            ("Made-up Harbour", ValueSource.Detected),
            (stored.Place, stored.PlaceSource!.Value)
        );
        Assert.Equal(ErrorKind.Validation, legWithPlace.Error!.Kind);
        Assert.Equal(ErrorKind.Validation, legWithSource.Error!.Kind);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    internal async Task ANameIsTrimmedCappedAt120AndAnEmptyOneReadsAsNone(
        ISegmentStore store
    )
    {
        string longName = new('x', 200);
        await store.UpsertAsync(
            Vessels.Nasha,
            [
                Stay(0) with
                {
                    Place = "  Padded Name  ",
                    PlaceSource = ValueSource.Detected,
                },
                Stay(10) with
                {
                    Place = longName,
                    PlaceSource = ValueSource.Detected,
                },
                Stay(20) with
                {
                    Place = "   ",
                },
                Stay(30) with
                {
                    Place = "No Source",
                },
            ],
            None
        );

        List<Segment> stored =
        [
            .. (
                await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value,
        ];

        Assert.Equal(
            ["Padded Name", new string('x', 120), null, "No Source"],
            stored.Select(segment => segment.Place)
        );
        Assert.Equal(
            [
                ValueSource.Detected,
                ValueSource.Detected,
                null,
                ValueSource.Detected,
            ],
            stored.Select(segment => segment.PlaceSource)
        );
    }

    [Fact]
    public void TheLengthCapIs120AndAnEmptyNameIsNone()
    {
        Assert.Equal(120, SegmentPlaces.MaxLength);
        Assert.Null(SegmentPlaces.OrNull(string.Empty));
        Assert.Null(SegmentPlaces.OrNull(null));
        Assert.Equal(120, SegmentPlaces.OrNull(new string('y', 500))!.Length);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    internal async Task AnOwnersPlaceIsNeverOverwrittenByAnOrdinaryUpsert(
        ISegmentStore store
    )
    {
        await store.UpsertAsync(
            Vessels.Nasha,
            [
                Stay() with
                {
                    Place = "Owner Name",
                    PlaceSource = ValueSource.Owner,
                },
            ],
            None
        );

        await store.UpsertAsync(
            Vessels.Nasha,
            [
                Stay() with
                {
                    Place = "Detected Name",
                    PlaceSource = ValueSource.Detected,
                    Open = true,
                },
            ],
            None
        );
        await store.UpsertAsync(
            Vessels.Nasha,
            [Stay() with { DistanceM = 9 }],
            None
        );

        Segment kept = await OnlyAsync(store);
        Assert.Equal(
            ("Owner Name", ValueSource.Owner, 9.0),
            (kept.Place, kept.PlaceSource!.Value, kept.DistanceM)
        );
    }

    [Theory]
    [MemberData(nameof(Stores))]
    internal async Task ADetectedPlaceIsKeptByAnOrdinaryRunAndAFreshOneIsTaken(
        ISegmentStore store
    )
    {
        await store.UpsertAsync(
            Vessels.Nasha,
            [
                Stay(0) with
                {
                    Place = "Stored Name",
                    PlaceSource = ValueSource.Detected,
                },
                Stay(10),
            ],
            None
        );

        await store.UpsertAsync(
            Vessels.Nasha,
            [
                Stay(0) with
                {
                    Place = "Newer Name",
                    PlaceSource = ValueSource.Detected,
                },
                Stay(10) with
                {
                    Place = "Fresh Name",
                    PlaceSource = ValueSource.Detected,
                },
            ],
            None
        );

        List<Segment> stored =
        [
            .. (
                await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value,
        ];
        Assert.Equal(
            ["Stored Name", "Fresh Name"],
            stored.Select(segment => segment.Place)
        );
    }

    [Theory]
    [MemberData(nameof(Stores))]
    internal async Task TheVisibilityListCarriesThePlaceAndItsSourceOfEveryStay(
        ISegmentStore store
    )
    {
        await store.UpsertAsync(
            Vessels.Nasha,
            [
                Stay() with
                {
                    Place = "Listed Name",
                    PlaceSource = ValueSource.Owner,
                },
            ],
            None
        );

        StoredLegVisibility listed = Assert.Single(
            (await store.ListVisibilityAsync(Vessels.Nasha, None)).Value
        );

        Assert.Equal(
            ("Listed Name", ValueSource.Owner, false),
            (listed.Place, listed.PlaceSource!.Value, listed.PlaceUnreadable)
        );
    }

    [Fact]
    public void AStoredPlaceIsReadTolerantlyAndAnUnreadablePairCountsAsUnreadable()
    {
        JsonObject good = new()
        {
            ["place"] = "Name",
            ["placeSource"] = "Owner",
        };
        JsonObject none = [];
        JsonObject sourceOnly = new() { ["placeSource"] = "Owner" };
        JsonObject nameOnly = new() { ["place"] = "Name" };
        JsonObject wrongType = new()
        {
            ["place"] = 7,
            ["placeSource"] = "Owner",
        };
        JsonObject unknownSource = new()
        {
            ["place"] = "Name",
            ["placeSource"] = "Robot",
        };

        Assert.Equal(
            ("Name", (ValueSource?)ValueSource.Owner, false),
            SegmentDocument.ReadPlace(good)
        );
        Assert.Equal((null, null, false), SegmentDocument.ReadPlace(none));
        Assert.True(SegmentDocument.ReadPlace(sourceOnly).Unreadable);
        Assert.True(SegmentDocument.ReadPlace(nameOnly).Unreadable);
        Assert.True(SegmentDocument.ReadPlace(wrongType).Unreadable);
        Assert.True(SegmentDocument.ReadPlace(unknownSource).Unreadable);
    }

    [Fact]
    public void AStoredStayWithASourceButNoNameFailsTheRead()
    {
        JsonObject document = SegmentDocument.ToDocument(Stay());
        document["placeSource"] = "Owner";

        Assert.Throws<System.IO.InvalidDataException>(() =>
            SegmentDocument.FromDocument(Vessels.Nasha, document)
        );
    }
}

public sealed class StayPlaceReprocessFacts
{
    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly LayoutSplitter _splitter = new();

    private string? _lookup = "Old Cove";

    // Answers a layout chosen by the test, hours after the start of the made-up
    // track.
    private sealed class LayoutSplitter : ILegStaySplitter
    {
        public List<(int Start, int Hours)> Stays { get; set; } = [];

        public LegStaySplit Split(SplitRequest request)
        {
            List<Segment> segments =
            [
                .. Stays.Select(stay =>
                    SegmentStoreContract.Make(
                        stay.Start,
                        SegmentKind.Stay,
                        hours: stay.Hours
                    )
                ),
            ];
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
        FakeCountries lookup = new((_, _) => "AA", (_, _) => _lookup);
        return (
            store,
            new PassageLogProcessor(
                _gpsFixes,
                store,
                _splitter,
                lookup,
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

    private static SegmentRunRequest Run(bool reprocess, bool confirm = true) =>
        new(Vessels.Nasha)
        {
            Apply = true,
            Reprocess = reprocess,
            ConfirmHiddenLoss = confirm,
        };

    private static async Task<List<Segment>> StaysAsync(ISegmentStore store) =>
        [
            .. (await store.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Where(segment => segment.Kind == SegmentKind.Stay)
                .OrderBy(segment => segment.Start),
        ];

    public static TheoryData<bool, bool> Modes() =>
        new()
        {
            { false, false },
            { true, false },
            { false, true },
            { true, true },
        };

    // The overlap carry and its counts are for a Reprocess (an ordinary run of an
    // unchanged layout has nothing newer to process), as the Stay kind tests
    // do.
    public static TheoryData<bool, bool> ReprocessModes() =>
        new() { { true, false }, { true, true } };

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AStayGetsItsNameFromTheLookupWithSourceDetectedAndALegGetsNone(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Stays = [(0, 30)];

        await processor.RunAsync(Run(reprocess), None);

        Segment stay = Assert.Single(await StaysAsync(store));
        Assert.Equal(
            ("Old Cove", ValueSource.Detected, "AA"),
            (stay.Place, stay.PlaceSource!.Value, stay.Country)
        );
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AnOwnersPlaceSurvivesARunAndAReprocessByIdWhileADetectedOneIsOnlyLookedUpAgainByAReprocess(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Stays = [(0, 30), (40, 30)];
        await processor.RunAsync(Run(false), None);
        List<Segment> first = await StaysAsync(store);
        await store.UpsertAsync(
            Vessels.Nasha,
            [
                first[0] with
                {
                    Place = "Owner Name",
                    PlaceSource = ValueSource.Owner,
                },
            ],
            None
        );
        _lookup = "New Cove";

        SegmentsRun run = (
            await processor.RunAsync(Run(reprocess), None)
        ).Value;

        List<Segment> after = await StaysAsync(store);
        Assert.Equal(
            ("Owner Name", ValueSource.Owner),
            (after[0].Place, after[0].PlaceSource!.Value)
        );
        Assert.Equal(
            (reprocess ? "New Cove" : "Old Cove", ValueSource.Detected),
            (after[1].Place, after[1].PlaceSource!.Value)
        );
        // An ordinary run restarts at the newest segment, so only a Reprocess
        // counts what it keeps.
        Assert.Equal(
            (reprocess ? 1 : 0, 0),
            (run.StayPlacesKept, run.StayPlacesLost)
        );
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ALookupThatFindsNothingClearsADetectedNameOnAReprocessButNeverAnOwnersAndAnOrdinaryRunKeepsBoth(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Stays = [(0, 30), (40, 30)];
        await processor.RunAsync(Run(false), None);
        List<Segment> first = await StaysAsync(store);
        await store.UpsertAsync(
            Vessels.Nasha,
            [
                first[0] with
                {
                    Place = "Owner Name",
                    PlaceSource = ValueSource.Owner,
                },
            ],
            None
        );
        _lookup = null;

        await processor.RunAsync(Run(reprocess), None);

        List<Segment> after = await StaysAsync(store);
        Assert.Equal("Owner Name", after[0].Place);
        Assert.Equal(
            (
                reprocess ? null : "Old Cove",
                reprocess ? null : (ValueSource?)ValueSource.Detected
            ),
            (after[1].Place, after[1].PlaceSource)
        );
    }

    [Theory]
    [MemberData(nameof(ReprocessModes))]
    public async Task AStayOverlappingAnOwnersPlaceStayTakesItAndALostOneWarnsAndAnApplyNeedsConfirmation(
        bool reprocess,
        bool cosmos
    )
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            cosmos
        );
        _splitter.Stays = [(0, 30)];
        await processor.RunAsync(Run(false), None);
        Segment stay = (await StaysAsync(store))[0];
        await store.UpsertAsync(
            Vessels.Nasha,
            [
                stay with
                {
                    Place = "Owner Name",
                    PlaceSource = ValueSource.Owner,
                },
            ],
            None
        );

        // The Stay starts later and ends later: a new id over the same time.
        _splitter.Stays = [(5, 30)];
        SegmentsRun run = (
            await processor.RunAsync(Run(reprocess), None)
        ).Value;

        Segment moved = Assert.Single(await StaysAsync(store), segment =>
            segment.Start == SyntheticTrack.Origin.AddHours(5)
        );
        Assert.Equal(
            ("Owner Name", ValueSource.Owner),
            (moved.Place, moved.PlaceSource!.Value)
        );
        Assert.Equal(1, run.StayPlacesByOverlap);
        Assert.Equal(1, run.StayPlacesLost);
    }

    [Fact]
    public async Task AnUnmatchedOwnerPlaceWarnsWithTheCountAndAnApplyNeedsConfirmation()
    {
        (ISegmentStore store, PassageLogProcessor processor) = await StartAsync(
            false
        );
        _splitter.Stays = [(0, 10), (100, 10)];
        await processor.RunAsync(Run(false), None);
        List<Segment> stays = await StaysAsync(store);
        await store.UpsertAsync(
            Vessels.Nasha,
            [
                stays[0] with
                {
                    Place = "One",
                    PlaceSource = ValueSource.Owner,
                },
                stays[1] with
                {
                    Place = "Two",
                    PlaceSource = ValueSource.Owner,
                },
            ],
            None
        );

        // None of the two starts at the same time any more, and none overlaps
        // another.
        _splitter.Stays = [(300, 10)];
        SegmentsRun dry = (
            await processor.RunAsync(
                new SegmentRunRequest(Vessels.Nasha) { Reprocess = true },
                None
            )
        ).Value;
        Result<SegmentsRun> refused = await processor.RunAsync(
            Run(true, confirm: false),
            None
        );
        Result<SegmentsRun> confirmed = await processor.RunAsync(
            Run(true),
            None
        );

        Assert.Equal(new OwnerChoiceLoss(0, 0, 0, 2), dry.Loss);
        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.Contains(
            "2 stay place names you set would be lost",
            refused.Error.Message,
            StringComparison.Ordinal
        );
        Assert.True(confirmed.IsSuccess);
        Assert.Equal("Old Cove", Assert.Single(await StaysAsync(store)).Place);
    }
}

public sealed class StayPlaceAnswerFacts
{
    private static readonly DateTimeOffset _now = SyntheticTrack.Origin.AddDays(
        10
    );

    private static CancellationToken None => CancellationToken.None;

    [Theory]
    [InlineData(LogbookCaller.Owner, true)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Crew, true)]
    [InlineData(LogbookCaller.Lookout, true)]
    [InlineData(LogbookCaller.Guest, false)]
    [InlineData(LogbookCaller.Anonymous, false)]
    public async Task TheStayAnswerCarriesThePlaceAndItsSourceForEveryoneWhoMayReadSegmentsAndNoOneElseGetsAnAnswerAtAll(
        LogbookCaller caller,
        bool allowed
    )
    {
        InMemorySegmentStore segments = new();
        await segments.UpsertAsync(
            Vessels.Nasha,
            [
                SegmentStoreContract.Make(0, SegmentKind.Stay) with
                {
                    Place = "Made-up Cove",
                    PlaceSource = ValueSource.Owner,
                    Country = "ZZ",
                },
                SegmentStoreContract.Make(5),
            ],
            None
        );
        SegmentsApi api = new(
            segments,
            new InMemoryGpsFixStore(),
            new TestOptionsMonitor<SegmentOptions>(new SegmentOptions()),
            new RoleGuard(),
            new FixedTimeProvider(_now),
            new Microsoft.Extensions.Logging.Testing.FakeLogger<SegmentsApi>()
        );

        Result<SegmentListResponse> list = await api.GetSegmentsAsync(
            LogbookApiFixture.As(caller),
            new SegmentsQuery
            {
                From = "2029-12-31T00:00:00Z",
                Until = "2030-01-05T00:00:00Z",
            },
            None
        );

        Assert.Equal(allowed, list.IsSuccess);
        if (allowed)
        {
            Assert.Equal(
                ["Made-up Cove", null],
                list.Value.Segments.Select(segment => segment.Place)
            );
            Assert.Equal(
                ["Owner", null],
                list.Value.Segments.Select(segment => segment.PlaceSource)
            );
            Assert.DoesNotContain(
                "ZZ",
                System.Text.Json.JsonSerializer.Serialize(list.Value),
                StringComparison.Ordinal
            );
        }
    }
}
