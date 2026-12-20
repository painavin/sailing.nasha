/*
 * Module Name
 *
 *      SegmentStoreContract.cs
 *
 * Abstract
 *
 *      Tests: the segment store contract.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The contract every ISegmentStore keeps (D0), run against memory, the Cosmos
// store over the document fake, and Sqlite; plus the stored shape.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public abstract class SegmentStoreContract
{
    private static CancellationToken None => CancellationToken.None;

    private ISegmentStore? _store;

    protected ISegmentStore Store => _store ??= CreateStore();

    internal abstract ISegmentStore CreateStore();

    internal static Segment Make(
        int startHour,
        SegmentKind kind = SegmentKind.Leg,
        string vessel = Vessels.Nasha,
        int hours = 2
    ) =>
        new(
            vessel,
            kind,
            SyntheticTrack.Origin.AddHours(startHour),
            SyntheticTrack.Origin.AddHours(startHour + hours),
            new GeoPoint(1.0, -30.0),
            new GeoPoint(1.1, -30.0),
            12,
            1234.5,
            1200,
            3600,
            3600,
            1.5,
            2.5,
            kind == SegmentKind.Leg ? 10.0 : null,
            1,
            4000,
            false
        )
        {
            Centre =
                kind == SegmentKind.Stay ? new GeoPoint(1.05, -30.0) : null,
            RadiusM = kind == SegmentKind.Stay ? 40.0 : null,
            StayKind =
                kind == SegmentKind.Stay ? Tracking.StayKind.Marina : null,
            StayKindSource =
                kind == SegmentKind.Stay ? Tracking.ValueSource.Default : null,
        };

    [Fact]
    public async Task NothingStoredListsAsEmpty()
    {
        Result<IReadOnlyList<Segment>> listed = await Store.ListAsync(
            Vessels.Nasha,
            new SegmentRange(),
            None
        );

        Assert.True(listed.IsSuccess);
        Assert.Empty(listed.Value);
    }

    [Fact]
    public async Task StoredSegmentsReadBackWithEveryFieldOldestFirst()
    {
        Segment stay = Make(0, SegmentKind.Stay);
        Segment leg = Make(3);

        Result<SegmentWriteCounts> written = await Store.UpsertAsync(
            Vessels.Nasha,
            [leg, stay],
            None
        );

        Assert.Equal(new SegmentWriteCounts(2, 0, 0), written.Value);
        Assert.Equal(
            [stay, leg],
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
    }

    [Fact]
    public async Task ARerunChangesNothing()
    {
        await Store.UpsertAsync(
            Vessels.Nasha,
            [Make(0), Make(3, SegmentKind.Stay)],
            None
        );

        Result<SegmentWriteCounts> again = await Store.UpsertAsync(
            Vessels.Nasha,
            [Make(0), Make(3, SegmentKind.Stay)],
            None
        );

        Assert.Equal(new SegmentWriteCounts(0, 0, 2), again.Value);
    }

    [Fact]
    public async Task AChangedSegmentWithTheSameIdIsReplaced()
    {
        await Store.UpsertAsync(Vessels.Nasha, [Make(0)], None);

        Segment changed = Make(0) with
        {
            End = SyntheticTrack.Origin.AddHours(5),
            Open = true,
        };
        Result<SegmentWriteCounts> written = await Store.UpsertAsync(
            Vessels.Nasha,
            [changed],
            None
        );

        Assert.Equal(new SegmentWriteCounts(0, 1, 0), written.Value);
        Assert.Equal(
            [changed],
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
    }

    [Fact]
    public async Task ARangeReturnsOnlyWhatOverlapsIt()
    {
        await Store.UpsertAsync(
            Vessels.Nasha,
            [Make(0), Make(10), Make(20)],
            None
        );

        // [10h, 12h] overlaps a query from 12h exactly (touching counts), but
        // not one from 12h + 1 ms; Until is exclusive.
        IReadOnlyList<Segment> from12 = (
            await Store.ListAsync(
                Vessels.Nasha,
                new SegmentRange(From: SyntheticTrack.Origin.AddHours(12)),
                None
            )
        ).Value;
        IReadOnlyList<Segment> after12 = (
            await Store.ListAsync(
                Vessels.Nasha,
                new SegmentRange(
                    From: SyntheticTrack.Origin.AddHours(12).AddMilliseconds(1)
                ),
                None
            )
        ).Value;
        IReadOnlyList<Segment> until10 = (
            await Store.ListAsync(
                Vessels.Nasha,
                new SegmentRange(Until: SyntheticTrack.Origin.AddHours(10)),
                None
            )
        ).Value;

        Assert.Equal(2, from12.Count);
        Assert.Single(after12);
        Assert.Single(until10);
        Assert.Equal(SyntheticTrack.Origin, until10[0].Start);
    }

    [Fact]
    public async Task DeleteRemovesTheNamedOnesAndSkipsIdsAlreadyGone()
    {
        Segment first = Make(0);
        await Store.UpsertAsync(Vessels.Nasha, [first, Make(3)], None);

        Result<int> removed = await Store.DeleteAsync(
            Vessels.Nasha,
            [first.Id, "segment:nasha:leg:1"],
            None
        );

        Assert.Equal(1, removed.Value);
        Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
    }

    [Fact]
    public async Task VesselsAreKeptApart()
    {
        await Store.UpsertAsync(Vessels.Nasha, [Make(0)], None);
        await Store.UpsertAsync(
            Vessels.Sim,
            [Make(0, vessel: Vessels.Sim)],
            None
        );

        Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
        Assert.Equal(
            Vessels.Sim,
            (await Store.ListAsync(Vessels.Sim, new SegmentRange(), None))
                .Value[0]
                .VesselId
        );
    }

    [Fact]
    public async Task AnUnknownVesselOrAForeignSegmentIsRefused()
    {
        Assert.Equal(
            ErrorKind.NotFound,
            (await Store.ListAsync("nope", new SegmentRange(), None))
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await Store.UpsertAsync(
                    Vessels.Nasha,
                    [Make(0, vessel: Vessels.Sim)],
                    None
                )
            )
                .Error!
                .Kind
        );
    }

    private static SegmentUpsertOptions Refresh =>
        new() { RefreshDerived = true };

    [Fact]
    public async Task RefreshDerivedKeepsTheOwnersFieldsAndTakesTheDerivedOnes()
    {
        Segment stay = Make(0, SegmentKind.Stay) with
        {
            StartTimeZone = "Asia/Tokyo",
            Country = "JP",
            Place = "Owner name",
            PlaceSource = ValueSource.Owner,
            StayKind = StayKind.Mooring,
            StayKindSource = ValueSource.Owner,
            PublicVisible = false,
        };
        await Store.UpsertAsync(Vessels.Nasha, [stay], None);
        Segment incoming = Make(0, SegmentKind.Stay) with
        {
            StartTimeZone = "Europe/Paris",
            Country = "FR",
            Place = "New name",
            PlaceSource = ValueSource.Detected,
            RadiusM = 55,
        };

        await Store.UpsertAsync(Vessels.Nasha, [incoming], Refresh, None);

        Segment stored = Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
        Assert.False(stored.PublicVisible);
        Assert.Equal(StayKind.Mooring, stored.StayKind);
        Assert.Equal(ValueSource.Owner, stored.StayKindSource);
        Assert.Equal("Owner name", stored.Place);
        Assert.Equal(ValueSource.Owner, stored.PlaceSource);
        Assert.Equal("Europe/Paris", stored.StartTimeZone);
        Assert.Equal("FR", stored.Country);
        Assert.Equal(55, stored.RadiusM);
    }

    [Fact]
    public async Task RefreshDerivedTakesADetectedKindAndPlaceButKeepsTheFlag()
    {
        Segment stay = Make(0, SegmentKind.Stay) with
        {
            Place = "Old detected",
            PlaceSource = ValueSource.Detected,
            PublicVisible = false,
        };
        await Store.UpsertAsync(Vessels.Nasha, [stay], None);
        Segment incoming = Make(0, SegmentKind.Stay) with
        {
            StayKind = StayKind.Anchor,
            StayKindSource = ValueSource.Detected,
            Place = "New detected",
            PlaceSource = ValueSource.Detected,
        };

        await Store.UpsertAsync(Vessels.Nasha, [incoming], Refresh, None);

        Segment stored = Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
        Assert.False(stored.PublicVisible);
        Assert.Equal(StayKind.Anchor, stored.StayKind);
        Assert.Equal(ValueSource.Detected, stored.StayKindSource);
        Assert.Equal("New detected", stored.Place);
    }

    [Fact]
    public async Task RefreshDerivedKeepsALegsHiddenFlagAndRefreshesItsZones()
    {
        Segment leg = Make(0) with
        {
            StartTimeZone = "Asia/Tokyo",
            EndTimeZone = "Asia/Tokyo",
            PublicVisible = false,
        };
        await Store.UpsertAsync(Vessels.Nasha, [leg], None);

        await Store.UpsertAsync(
            Vessels.Nasha,
            [
                Make(0) with
                {
                    StartTimeZone = "Europe/Paris",
                    EndTimeZone = "Europe/Paris",
                    DistanceM = 9999,
                },
            ],
            Refresh,
            None
        );

        Segment stored = Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
        Assert.False(stored.PublicVisible);
        Assert.Equal("Europe/Paris", stored.StartTimeZone);
        Assert.Equal("Europe/Paris", stored.EndTimeZone);
        Assert.Equal(9999, stored.DistanceM);
    }

    [Fact]
    public async Task RefreshDerivedHidesAStayThatHasJustTurnedLaidUp()
    {
        await Store.UpsertAsync(
            Vessels.Nasha,
            [Make(0, SegmentKind.Stay)],
            None
        );

        await Store.UpsertAsync(
            Vessels.Nasha,
            [
                Make(0, SegmentKind.Stay) with
                {
                    StayKind = StayKind.LaidUp,
                    StayKindSource = ValueSource.Detected,
                    PublicVisible = false,
                },
            ],
            Refresh,
            None
        );

        Segment stored = Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
        Assert.False(stored.PublicVisible);
        Assert.Equal(StayKind.LaidUp, stored.StayKind);
    }

    [Fact]
    public async Task ADefaultUpsertStillKeepsTheStoredZonesCountryAndDetectedPlace()
    {
        Segment stay = Make(0, SegmentKind.Stay) with
        {
            StartTimeZone = "Asia/Tokyo",
            Country = "JP",
            Place = "Kept",
            PlaceSource = ValueSource.Detected,
        };
        await Store.UpsertAsync(Vessels.Nasha, [stay], None);

        await Store.UpsertAsync(
            Vessels.Nasha,
            [
                Make(0, SegmentKind.Stay) with
                {
                    StartTimeZone = "Europe/Paris",
                    Country = "FR",
                    Place = "Dropped",
                    PlaceSource = ValueSource.Detected,
                },
            ],
            None
        );

        Segment stored = Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
        Assert.Equal("Asia/Tokyo", stored.StartTimeZone);
        Assert.Equal("JP", stored.Country);
        Assert.Equal("Kept", stored.Place);
    }

    [Fact]
    public async Task ADefaultUpsertStillKeepsTheStoredFlagAndTheOwnersKind()
    {
        Segment stay = Make(0, SegmentKind.Stay) with
        {
            StayKind = StayKind.Mooring,
            StayKindSource = ValueSource.Owner,
            PublicVisible = false,
        };
        await Store.UpsertAsync(Vessels.Nasha, [stay], None);

        await Store.UpsertAsync(
            Vessels.Nasha,
            [Make(0, SegmentKind.Stay)],
            None
        );

        Segment stored = Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
        Assert.False(stored.PublicVisible);
        Assert.Equal(StayKind.Mooring, stored.StayKind);
    }

    [Fact]
    public async Task DeleteByIdRemovesTheListedSegmentsOfOneVesselAndNoOther()
    {
        await Store.UpsertAsync(
            Vessels.Nasha,
            [Make(0), Make(3, SegmentKind.Stay)],
            None
        );
        await Store.UpsertAsync(
            Vessels.Sim,
            [Make(0, vessel: Vessels.Sim)],
            None
        );

        List<string> ids = (
            await Store.ListVisibilityAsync(Vessels.Nasha, None)
        )
            .Value.Select(item => item.Id)
            .ToList();
        Result<int> removed = await Store.DeleteAsync(Vessels.Nasha, ids, None);

        Assert.Equal(2, removed.Value);
        Assert.Empty(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
        Assert.Single(
            (await Store.ListAsync(Vessels.Sim, new SegmentRange(), None)).Value
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await Store.DeleteAsync("nope", ["x"], None)).Error!.Kind
        );
    }

    [Fact]
    public async Task ASegmentWithTheSameIdOverwritesAndTheRestCanBeDeleted()
    {
        await Store.UpsertAsync(Vessels.Nasha, [Make(0), Make(3)], None);

        await Store.UpsertAsync(
            Vessels.Nasha,
            [Make(0) with { DistanceM = 99 }],
            None
        );
        IReadOnlyList<Segment> listed = (
            await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value;

        Assert.Equal([99, 1234.5], listed.Select(segment => segment.DistanceM));
    }

    [Fact]
    public async Task ALegIsVisibleByDefaultAndSettingTheFlagChangesOnlyThatLeg()
    {
        Segment hiddenOne = Make(0);
        Segment other = Make(5);
        await Store.UpsertAsync(Vessels.Nasha, [hiddenOne, other], None);

        Result<bool> hidden = await Store.SetPublicVisibleAsync(
            Vessels.Nasha,
            hiddenOne.Id,
            false,
            None
        );
        Result<bool> again = await Store.SetPublicVisibleAsync(
            Vessels.Nasha,
            hiddenOne.Id,
            false,
            None
        );

        Assert.True(other.PublicVisible);
        Assert.True(hidden.Value);
        Assert.False(again.Value);
        IReadOnlyList<Segment> listed = (
            await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value;
        Assert.Equal(
            [false, true],
            listed.Select(segment => segment.PublicVisible)
        );
        Assert.Equal(hiddenOne with { PublicVisible = false }, listed[0]);
    }

    [Fact]
    public async Task AnUpsertNeverChangesTheStoredFlagWhetherTheSegmentGrowsOrIsRewritten()
    {
        Segment leg = Make(0);
        await Store.UpsertAsync(Vessels.Nasha, [leg], None);
        await Store.SetPublicVisibleAsync(Vessels.Nasha, leg.Id, false, None);

        Result<SegmentWriteCounts> same = await Store.UpsertAsync(
            Vessels.Nasha,
            [leg],
            None
        );
        Result<SegmentWriteCounts> grown = await Store.UpsertAsync(
            Vessels.Nasha,
            [leg with { End = leg.End.AddHours(1), GpsFixes = 20 }],
            None
        );

        Assert.Equal(new SegmentWriteCounts(0, 0, 1), same.Value);
        Assert.Equal(new SegmentWriteCounts(0, 1, 0), grown.Value);
        Segment stored = Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
        Assert.False(stored.PublicVisible);
        Assert.Equal(20, stored.GpsFixes);
    }

    [Fact]
    public async Task ANewLegTakesTheFlagItIsWrittenWith()
    {
        Segment leg = Make(0) with { PublicVisible = false };

        await Store.UpsertAsync(Vessels.Nasha, [leg], None);

        Assert.False(
            Assert
                .Single(
                    (
                        await Store.ListAsync(
                            Vessels.Nasha,
                            new SegmentRange(),
                            None
                        )
                    ).Value
                )
                .PublicVisible
        );
    }

    [Fact]
    public async Task AnUnknownIdOrAnotherVesselCannotBeHiddenAndAStayHasItsOwnFlag()
    {
        Segment stay = Make(0, SegmentKind.Stay);
        await Store.UpsertAsync(Vessels.Nasha, [stay], None);

        Result<bool> unknown = await Store.SetPublicVisibleAsync(
            Vessels.Nasha,
            "segment:nasha:leg:1",
            false,
            None
        );
        Result<bool> otherVessel = await Store.SetPublicVisibleAsync(
            "nope",
            stay.Id,
            false,
            None
        );
        Result<bool> forStay = await Store.SetPublicVisibleAsync(
            Vessels.Nasha,
            stay.Id,
            false,
            None
        );
        Result<bool> again = await Store.SetPublicVisibleAsync(
            Vessels.Nasha,
            stay.Id,
            false,
            None
        );

        Assert.Equal(ErrorKind.NotFound, unknown.Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, otherVessel.Error!.Kind);
        Assert.True(forStay.Value);
        Assert.False(again.Value);
        Assert.False(
            Assert
                .Single(
                    (
                        await Store.ListAsync(
                            Vessels.Nasha,
                            new SegmentRange(),
                            None
                        )
                    ).Value
                )
                .PublicVisible
        );
    }

    [Fact]
    public async Task AStayKindIsSetByTheOwnerOnAStayOnlyAndASecondSetChangesNothing()
    {
        Segment stay = Make(0, SegmentKind.Stay);
        Segment leg = Make(5);
        await Store.UpsertAsync(Vessels.Nasha, [stay, leg], None);

        Result<bool> set = await Store.SetStayKindAsync(
            Vessels.Nasha,
            stay.Id,
            StayKind.Anchor,
            None
        );
        Result<bool> again = await Store.SetStayKindAsync(
            Vessels.Nasha,
            stay.Id,
            StayKind.Anchor,
            None
        );
        Result<bool> forLeg = await Store.SetStayKindAsync(
            Vessels.Nasha,
            leg.Id,
            StayKind.Anchor,
            None
        );
        Result<bool> unknown = await Store.SetStayKindAsync(
            Vessels.Nasha,
            "segment:nasha:stay:1",
            StayKind.Anchor,
            None
        );
        Result<bool> otherVessel = await Store.SetStayKindAsync(
            "nope",
            stay.Id,
            StayKind.Anchor,
            None
        );
        Result<bool> undefined = await Store.SetStayKindAsync(
            Vessels.Nasha,
            stay.Id,
            (StayKind)9,
            None
        );

        Segment stored = (
            await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value.Single(segment => segment.Kind == SegmentKind.Stay);
        Assert.True(set.Value);
        Assert.False(again.Value);
        Assert.All(new[] { forLeg, unknown, otherVessel, undefined }, result =>
            Assert.Equal(ErrorKind.NotFound, result.Error!.Kind)
        );
        Assert.Equal(
            (StayKind.Anchor, ValueSource.Owner),
            (stored.StayKind!.Value, stored.StayKindSource!.Value)
        );
    }

    [Fact]
    public async Task AnOwnersKindAndFlagSurviveAnUpsertButAGuessIsReplaced()
    {
        Segment stay = Make(0, SegmentKind.Stay);
        await Store.UpsertAsync(Vessels.Nasha, [stay], None);
        await Store.SetStayKindAsync(
            Vessels.Nasha,
            stay.Id,
            StayKind.Mooring,
            None
        );
        await Store.SetPublicVisibleAsync(Vessels.Nasha, stay.Id, false, None);

        Result<SegmentWriteCounts> same = await Store.UpsertAsync(
            Vessels.Nasha,
            [stay],
            None
        );
        Result<SegmentWriteCounts> changed = await Store.UpsertAsync(
            Vessels.Nasha,
            [stay with { DistanceM = 1 }],
            None
        );
        Segment kept = Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );

        Assert.Equal(new SegmentWriteCounts(0, 0, 1), same.Value);
        Assert.Equal(new SegmentWriteCounts(0, 1, 0), changed.Value);
        Assert.Equal(
            (StayKind.Mooring, ValueSource.Owner, false, 1.0),
            (
                kept.StayKind!.Value,
                kept.StayKindSource!.Value,
                kept.PublicVisible,
                kept.DistanceM
            )
        );

        Segment other = Make(10, SegmentKind.Stay);
        await Store.UpsertAsync(Vessels.Nasha, [other], None);
        await Store.UpsertAsync(
            Vessels.Nasha,
            [
                other with
                {
                    StayKind = StayKind.Anchor,
                    StayKindSource = ValueSource.Detected,
                },
            ],
            None
        );
        Segment guessed = (
            await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value.Single(segment => segment.Id == other.Id);
        Assert.Equal(
            (StayKind.Anchor, ValueSource.Detected),
            (guessed.StayKind!.Value, guessed.StayKindSource!.Value)
        );
    }

    [Fact]
    public async Task AStayWithNoKindIsStoredAsMarinaDefaultAndABadCombinationIsRefused()
    {
        Segment bare = Make(0, SegmentKind.Stay) with
        {
            StayKind = null,
            StayKindSource = null,
        };

        await Store.UpsertAsync(Vessels.Nasha, [bare], None);
        Result<SegmentWriteCounts> halfSet = await Store.UpsertAsync(
            Vessels.Nasha,
            [Make(5, SegmentKind.Stay) with { StayKindSource = null }],
            None
        );
        Result<SegmentWriteCounts> legWithKind = await Store.UpsertAsync(
            Vessels.Nasha,
            [
                Make(9) with
                {
                    StayKind = StayKind.Anchor,
                    StayKindSource = ValueSource.Owner,
                },
            ],
            None
        );
        Result<SegmentWriteCounts> undefined = await Store.UpsertAsync(
            Vessels.Nasha,
            [Make(12, SegmentKind.Stay) with { StayKind = (StayKind)7 }],
            None
        );

        Segment stored = Assert.Single(
            (
                await Store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
        Assert.Equal(
            (StayKind.Marina, ValueSource.Default),
            (stored.StayKind!.Value, stored.StayKindSource!.Value)
        );
        Assert.All(new[] { halfSet, legWithKind, undefined }, result =>
            Assert.Equal(ErrorKind.Validation, result.Error!.Kind)
        );
    }

    [Fact]
    public async Task TheVisibilityListHasEverySegmentIdWithItsFlagAndAVesselNeverSeesAnothers()
    {
        Segment first = Make(0);
        Segment second = Make(5);
        await Store.UpsertAsync(Vessels.Nasha, [first, second], None);
        await Store.SetPublicVisibleAsync(
            Vessels.Nasha,
            second.Id,
            false,
            None
        );

        IReadOnlyList<StoredLegVisibility> listed = (
            await Store.ListVisibilityAsync(Vessels.Nasha, None)
        ).Value;

        Assert.Equal(
            [
                (first.Id, true, first.Start, first.End),
                (second.Id, false, second.Start, second.End),
            ],
            listed
                .OrderBy(item => item.Id, StringComparer.Ordinal)
                .Select(item =>
                    (item.Id, item.PublicVisible, item.Start, item.End)
                )
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await Store.ListVisibilityAsync("nope", None)).Error!.Kind
        );
    }
}

public sealed class InMemorySegmentStoreContractFacts : SegmentStoreContract
{
    internal override ISegmentStore CreateStore() => new InMemorySegmentStore();
}

public sealed class CosmosSegmentStoreContractFacts : SegmentStoreContract
{
    internal override ISegmentStore CreateStore() =>
        new CosmosSegmentStore(new FakeLogbookDocuments());
}

public sealed class SqliteSegmentStoreContractFacts
    : SegmentStoreContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override ISegmentStore CreateStore() =>
        new CosmosSegmentStore(
            new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System)
        );

    public void Dispose() => _file.Dispose();
}

public sealed class SegmentDocumentFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static async Task<(
        FakeLogbookDocuments Documents,
        Segment Segment
    )> StoredOneAsync()
    {
        FakeLogbookDocuments documents = new();
        Segment segment = SegmentStoreContract.Make(0, SegmentKind.Stay);
        await new CosmosSegmentStore(documents).UpsertAsync(
            Vessels.Nasha,
            [segment],
            None
        );
        return (documents, segment);
    }

    private static async Task<Segment> RefreshOverOldShapeAsync(
        FakeLogbookDocuments documents,
        Segment segment,
        Action<JsonObject> damage
    )
    {
        StoredDocument stored = (
            await documents.ReadAsync(Vessels.Nasha, segment.Id, None)
        )!;
        JsonObject old = (JsonObject)stored.Body.DeepClone();
        old.Remove("gpsFixes");
        damage(old);
        await documents.ReplaceAsync(Vessels.Nasha, old, stored.ETag, None);
        CosmosSegmentStore store = new(documents);

        Result<SegmentWriteCounts> written = await store.UpsertAsync(
            Vessels.Nasha,
            [segment],
            new SegmentUpsertOptions { RefreshDerived = true },
            None
        );

        Assert.Equal(1, written.Value.Updated);
        return Assert.Single(
            (
                await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
    }

    [Fact]
    public async Task RefreshDerivedReplacesADocumentInAnOldShapeWithTheSameIdAndAnOrdinaryUpsertStillThrows()
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();
        CosmosSegmentStore plain = new(documents);
        StoredDocument first = (
            await documents.ReadAsync(Vessels.Nasha, segment.Id, None)
        )!;
        JsonObject broken = (JsonObject)first.Body.DeepClone();
        broken.Remove("gpsFixes");
        await documents.ReplaceAsync(Vessels.Nasha, broken, first.ETag, None);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            plain.UpsertAsync(Vessels.Nasha, [segment], None)
        );
        Segment stored = await RefreshOverOldShapeAsync(documents, segment, _ =>
        { });

        Assert.Equal(segment, stored);
    }

    [Fact]
    public async Task RefreshDerivedOverAnUnreadableDocumentReadsAMalformedFlagAsHidden()
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();

        Segment stored = await RefreshOverOldShapeAsync(
            documents,
            segment,
            body => body["publicVisible"] = "yes"
        );

        Assert.False(stored.PublicVisible);
    }

    [Fact]
    public async Task RefreshDerivedOverAnUnreadableDocumentKeepsAHiddenFlagAndTheOwnersKindAndPlace()
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();

        Segment stored = await RefreshOverOldShapeAsync(
            documents,
            segment,
            body =>
            {
                body["publicVisible"] = false;
                body["stayKind"] = "Mooring";
                body["stayKindSource"] = "Owner";
                body["place"] = "Owner name";
                body["placeSource"] = "Owner";
            }
        );

        Assert.False(stored.PublicVisible);
        Assert.Equal(StayKind.Mooring, stored.StayKind);
        Assert.Equal(ValueSource.Owner, stored.StayKindSource);
        Assert.Equal("Owner name", stored.Place);
        Assert.Equal(ValueSource.Owner, stored.PlaceSource);
    }

    [Fact]
    public async Task RefreshDerivedOverAnUnreadableDocumentDoesNotCarryAnUnreadableKind()
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();

        Segment stored = await RefreshOverOldShapeAsync(
            documents,
            segment,
            body =>
            {
                body["stayKind"] = "Nonsense";
                body["stayKindSource"] = "Owner";
            }
        );

        Assert.Equal(segment.StayKind, stored.StayKind);
        Assert.Equal(segment.StayKindSource, stored.StayKindSource);
    }

    [Theory]
    [InlineData((int)DocumentStatus.PreconditionFailed)]
    [InlineData((int)DocumentStatus.AlreadyExists)]
    public async Task ADeleteThatIsNeitherDoneNorAlreadyGoneFailsLoudly(
        int status
    )
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();
        documents.DeleteStatus = (DocumentStatus)status;
        CosmosSegmentStore store = new(documents);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.DeleteAsync(Vessels.Nasha, [segment.Id], None)
        );
        Assert.Single(
            (
                await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
    }

    [Fact]
    public async Task AnIdAlreadyGoneIsNotAFailureOfADelete()
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();
        CosmosSegmentStore store = new(documents);

        Assert.Equal(
            0,
            (await store.DeleteAsync(Vessels.Nasha, ["leg:none"], None)).Value
        );
    }

    [Fact]
    public async Task DeleteByIdRemovesADocumentInAnOldShapeThatCannotBeRead()
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();
        JsonObject body = (
            await documents.ReadAsync(Vessels.Nasha, segment.Id, None)
        )!.Body;
        JsonObject old = (JsonObject)body.DeepClone();
        old.Remove("gpsFixes");
        await documents.ReplaceAsync(
            Vessels.Nasha,
            old,
            (await documents.ReadAsync(Vessels.Nasha, segment.Id, None))!.ETag,
            None
        );
        CosmosSegmentStore store = new(documents);

        Assert.Throws<InvalidDataException>(() =>
            store
                .ListAsync(Vessels.Nasha, new SegmentRange(), None)
                .GetAwaiter()
                .GetResult()
        );
        Assert.Equal(
            1,
            (await store.DeleteAsync(Vessels.Nasha, [segment.Id], None)).Value
        );
        Assert.Empty(
            (
                await store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            ).Value
        );
    }

    [Fact]
    public async Task TheDocumentIsTypedSegmentInTheVesselPartitionWithEpochMillisecondDates()
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();

        JsonObject body = (
            await documents.ReadAsync(Vessels.Nasha, segment.Id, None)
        )!.Body;

        Assert.Equal(
            ("segment", Vessels.Nasha, "Stay"),
            (
                (string?)body["type"],
                (string?)body["vesselId"],
                (string?)body["kind"]
            )
        );
        Assert.Equal(
            segment.Start.ToUnixTimeMilliseconds(),
            (long)body["start"]!
        );
        Assert.Equal(segment.End.ToUnixTimeMilliseconds(), (long)body["end"]!);
        Assert.Equal(40.0, (double)body["radiusM"]!);
    }

    [Theory]
    [InlineData("start")]
    [InlineData("end")]
    public async Task ADateStoredAsTextIsRefusedNamingTheDocument(string field)
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();
        StoredDocument stored = (
            await documents.ReadAsync(Vessels.Nasha, segment.Id, None)
        )!;
        JsonObject text = (JsonObject)stored.Body.DeepClone();
        text[field] = "2030-01-01T00:00:00Z";
        await documents.ReplaceAsync(Vessels.Nasha, text, stored.ETag, None);

        InvalidDataException refused =
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                new CosmosSegmentStore(documents).ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            );

        Assert.Contains(segment.Id, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingFieldIsRefusedNamingTheDocumentAndField()
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();
        StoredDocument stored = (
            await documents.ReadAsync(Vessels.Nasha, segment.Id, None)
        )!;
        JsonObject missing = (JsonObject)stored.Body.DeepClone();
        missing.Remove("startPosition");
        await documents.ReplaceAsync(Vessels.Nasha, missing, stored.ETag, None);

        InvalidDataException refused =
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                new CosmosSegmentStore(documents).ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            );

        Assert.Contains(
            "startPosition",
            refused.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(segment.Id, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADocumentWithoutTheFlagReadsAsVisibleAndASegmentWritesTheFlagAsABoolean()
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();
        StoredDocument stored = (
            await documents.ReadAsync(Vessels.Nasha, segment.Id, None)
        )!;
        JsonObject old = (JsonObject)stored.Body.DeepClone();
        Assert.True((bool)old["publicVisible"]!);
        old.Remove("publicVisible");
        await documents.ReplaceAsync(Vessels.Nasha, old, stored.ETag, None);

        Segment read = Assert.Single(
            (
                await new CosmosSegmentStore(documents).ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value
        );

        Assert.True(read.PublicVisible);
    }

    [Theory]
    [InlineData("\"false\"")]
    [InlineData("null")]
    [InlineData("0")]
    public async Task AFlagThatIsNotABooleanFailsClosedItIsListedAsHiddenAndTheSegmentReadRefusesIt(
        string raw
    )
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();
        StoredDocument stored = (
            await documents.ReadAsync(Vessels.Nasha, segment.Id, None)
        )!;
        JsonObject bad = (JsonObject)stored.Body.DeepClone();
        bad["publicVisible"] = JsonNode.Parse(raw);
        await documents.ReplaceAsync(Vessels.Nasha, bad, stored.ETag, None);
        CosmosSegmentStore store = new(documents);

        StoredLegVisibility listed = Assert.Single(
            (await store.ListVisibilityAsync(Vessels.Nasha, None)).Value
        );
        InvalidDataException refused =
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                store.ListAsync(Vessels.Nasha, new SegmentRange(), None)
            );

        Assert.False(listed.PublicVisible);
        Assert.Contains(
            "publicVisible",
            refused.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheVisibilityListStillReadsADocumentInAnOldShapeThatTheSegmentReadRefuses()
    {
        (FakeLogbookDocuments documents, Segment segment) =
            await StoredOneAsync();
        StoredDocument stored = (
            await documents.ReadAsync(Vessels.Nasha, segment.Id, None)
        )!;
        JsonObject old = (JsonObject)stored.Body.DeepClone();
        old.Remove("gpsFixes");
        old["publicVisible"] = false;
        await documents.ReplaceAsync(Vessels.Nasha, old, stored.ETag, None);

        Result<IReadOnlyList<StoredLegVisibility>> listed =
            await new CosmosSegmentStore(documents).ListVisibilityAsync(
                Vessels.Nasha,
                None
            );

        Assert.Equal(
            [
                (
                    segment.Id,
                    false,
                    (DateTimeOffset?)segment.Start,
                    (DateTimeOffset?)segment.End
                ),
            ],
            listed.Value.Select(item =>
                (item.Id, item.PublicVisible, item.Start, item.End)
            )
        );
    }

    [Fact]
    public void TheVerifyCommandKnowsTheDocumentType()
    {
        JsonObject document = new()
        {
            ["id"] = "segment:nasha:leg:1",
            ["type"] = Segment.DocumentType,
            ["vesselId"] = Vessels.Nasha,
        };

        VerifyReport report = VerifyRules.Verify(Vessels.Nasha, [document]);

        Assert.Equal(
            0,
            report.Checks.Single(check => check.Number == 2).Problems
        );
    }
}
