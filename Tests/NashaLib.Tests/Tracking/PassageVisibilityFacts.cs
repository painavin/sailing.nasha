/*
 * Module Name
 *
 *      PassageVisibilityFacts.cs
 *
 * Abstract
 *
 *      The Owner hides a passage from the public (S5): the hidden-set rules, the store contract (memory, Cosmos over the document
 *      fake, Sqlite), the builder's exclusion and overlap rule, the toggle API and the segments flag. Made-up open-ocean positions.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class HiddenPassagesFacts
{
    private static readonly DateTimeOffset _t0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    internal static HiddenPassage Span(string id, int fromHour, int toHour) => new(id, _t0.AddHours(fromHour), _t0.AddHours(toHour));

    [Fact]
    public void HidingTwiceChangesNothingTheSecondTime()
    {
        IReadOnlyList<HiddenPassage> once = HiddenPassages.Apply([], new PassageVisibilityChange(Span("a", 0, 4), false))!;

        Assert.Single(once);
        Assert.Null(HiddenPassages.Apply(once, new PassageVisibilityChange(Span("a", 0, 4), false)));
    }

    [Fact]
    public void ShowingWhatIsNotHiddenChangesNothing()
    {
        Assert.Null(HiddenPassages.Apply([Span("a", 0, 4)], new PassageVisibilityChange(Span("b", 10, 14), true)));
    }

    [Fact]
    public void ShowingALegRemovesEveryEntryThatOverlapsItEvenWithAnotherId()
    {
        List<HiddenPassage> hidden = [Span("old-1", 0, 2), Span("old-2", 3, 4), Span("far", 100, 104)];

        IReadOnlyList<HiddenPassage> next = HiddenPassages.Apply(hidden, new PassageVisibilityChange(Span("merged", 0, 4), true))!;

        Assert.Equal(["far"], next.Select(entry => entry.SegmentId));
    }

    [Fact]
    public void ALegThatTouchesAHiddenSpanByOneInstantIsHiddenAndOneMillisecondApartIsNot()
    {
        HiddenPassage hidden = Span("a", 4, 8);

        Assert.True(HiddenPassages.Overlaps(_t0, _t0.AddHours(4), hidden));
        Assert.True(HiddenPassages.Overlaps(_t0.AddHours(8), _t0.AddHours(9), hidden));
        Assert.False(HiddenPassages.Overlaps(_t0, _t0.AddHours(4).AddMilliseconds(-1), hidden));
        Assert.False(HiddenPassages.Overlaps(_t0.AddHours(8).AddMilliseconds(1), _t0.AddHours(9), hidden));
    }

    [Fact]
    public void TheFingerprintFollowsTheSpansOnlyNotTheIdsOrTheOrder()
    {
        string one = HiddenPassages.Fingerprint([Span("a", 0, 4), Span("b", 10, 14)]);

        Assert.Equal(one, HiddenPassages.Fingerprint([Span("renamed-b", 10, 14), Span("renamed-a", 0, 4)]));
        Assert.NotEqual(one, HiddenPassages.Fingerprint([Span("a", 0, 4)]));
        Assert.NotEqual(one, HiddenPassages.Fingerprint([Span("a", 0, 4), Span("b", 10, 15)]));
        Assert.NotEqual(HiddenPassages.Fingerprint([]), one);
    }

    [Fact]
    public void ASpanThatOverlapsNoLegIsCounted()
    {
        List<HiddenPassage> hidden = [Span("a", 0, 4), Span("gone", 50, 54)];

        int unmatched = HiddenPassages.CountUnmatched(hidden, [(_t0.AddHours(1), _t0.AddHours(3))]);

        Assert.Equal(1, unmatched);
    }
}

public abstract class PassageVisibilityStoreContract
{
    private static CancellationToken None => CancellationToken.None;

    private IPassageVisibilityStore? _store;

    protected IPassageVisibilityStore Store => _store ??= CreateStore();

    internal abstract IPassageVisibilityStore CreateStore();

    private static PassageVisibilityChange Hide(string id, int fromHour, int toHour) => new(HiddenPassagesFacts.Span(id, fromHour, toHour), false);

    private static PassageVisibilityChange Show(string id, int fromHour, int toHour) => new(HiddenPassagesFacts.Span(id, fromHour, toHour), true);

    [Fact]
    public async Task NothingHiddenListsEmptyAndEverythingIsVisibleByDefault()
    {
        Result<IReadOnlyList<HiddenPassage>> read = await Store.ListAsync(Vessels.Nasha, None);

        Assert.True(read.IsSuccess);
        Assert.Empty(read.Value);
    }

    [Fact]
    public async Task AHiddenPassageReadsBackWithItsSpanAndId()
    {
        Assert.True((await Store.ApplyAsync(Vessels.Nasha, Hide("a", 0, 4), None)).Value);

        HiddenPassage read = Assert.Single((await Store.ListAsync(Vessels.Nasha, None)).Value);

        Assert.Equal(HiddenPassagesFacts.Span("a", 0, 4), read);
    }

    [Fact]
    public async Task HidingAgainIsIdempotentAndReportsNoChange()
    {
        await Store.ApplyAsync(Vessels.Nasha, Hide("a", 0, 4), None);

        Assert.False((await Store.ApplyAsync(Vessels.Nasha, Hide("a", 0, 4), None)).Value);
        Assert.Single((await Store.ListAsync(Vessels.Nasha, None)).Value);
    }

    [Fact]
    public async Task ShowingRemovesItAndShowingAgainReportsNoChange()
    {
        await Store.ApplyAsync(Vessels.Nasha, Hide("a", 0, 4), None);

        Assert.True((await Store.ApplyAsync(Vessels.Nasha, Show("a", 0, 4), None)).Value);
        Assert.False((await Store.ApplyAsync(Vessels.Nasha, Show("a", 0, 4), None)).Value);
        Assert.Empty((await Store.ListAsync(Vessels.Nasha, None)).Value);
    }

    [Fact]
    public async Task ASplitLegIsAlreadyCoveredByTheHiddenSpanAndShowingItRemovesTheOldEntry()
    {
        await Store.ApplyAsync(Vessels.Nasha, Hide("old", 0, 8), None);

        Assert.False((await Store.ApplyAsync(Vessels.Nasha, Hide("new-half", 0, 4), None)).Value);
        Assert.True((await Store.ApplyAsync(Vessels.Nasha, Show("new-half", 0, 4), None)).Value);
        Assert.Empty((await Store.ListAsync(Vessels.Nasha, None)).Value);
    }

    [Fact]
    public async Task VesselsAreKeptApartAndAnUnknownVesselIsNotFound()
    {
        await Store.ApplyAsync(Vessels.Nasha, Hide("a", 0, 4), None);

        Assert.Empty((await Store.ListAsync(Vessels.Sim, None)).Value);
        Assert.Equal(ErrorKind.NotFound, (await Store.ListAsync("atlantis", None)).Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, (await Store.ApplyAsync("atlantis", Hide("a", 0, 4), None)).Error!.Kind);
    }

    [Fact]
    public async Task SubMillisecondTicksAreDroppedLikeEveryOtherStoredDate()
    {
        HiddenPassage tick = new("a", _tick, _tick.AddHours(1));

        await Store.ApplyAsync(Vessels.Nasha, new PassageVisibilityChange(tick, false), None);

        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), (await Store.ListAsync(Vessels.Nasha, None)).Value[0].Start);
    }

    private static readonly DateTimeOffset _tick = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(1234);

    [Fact]
    public async Task TheCapRefusesAHideBeyondItAndStillAllowsShowing()
    {
        for (int passageIdx = 0; passageIdx < HiddenPassages.MaxHidden; passageIdx++)
        {
            Assert.True((await Store.ApplyAsync(Vessels.Nasha, Hide($"p{passageIdx}", passageIdx * 10, passageIdx * 10 + 1), None)).Value);
        }

        Result<bool> over = await Store.ApplyAsync(Vessels.Nasha, Hide("one-too-many", 100_000, 100_001), None);
        Result<bool> again = await Store.ApplyAsync(Vessels.Nasha, Hide("p0", 0, 1), None);
        Result<bool> shown = await Store.ApplyAsync(Vessels.Nasha, Show("p0", 0, 1), None);

        Assert.Equal(ErrorKind.Validation, over.Error!.Kind);
        Assert.False(again.Value);
        Assert.True(shown.Value);
        Assert.Equal(HiddenPassages.MaxHidden - 1, (await Store.ListAsync(Vessels.Nasha, None)).Value.Count);
    }
}

public sealed class InMemoryPassageVisibilityStoreContractFacts : PassageVisibilityStoreContract
{
    internal override IPassageVisibilityStore CreateStore() => new InMemoryPassageVisibilityStore();
}

public sealed class CosmosPassageVisibilityStoreContractFacts : PassageVisibilityStoreContract
{
    internal override IPassageVisibilityStore CreateStore() => new CosmosPassageVisibilityStore(new FakeLogbookDocuments());
}

public sealed class SqlitePassageVisibilityStoreContractFacts : PassageVisibilityStoreContract, IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override IPassageVisibilityStore CreateStore() => new CosmosPassageVisibilityStore(new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System));

    public void Dispose() => _file.Dispose();
}

public sealed class PassageVisibilityDocumentFacts
{
    private static CancellationToken None => CancellationToken.None;

    [Fact]
    public async Task TheDocumentIsOneRecordInTheVesselPartitionWithEpochMillisecondDates()
    {
        FakeLogbookDocuments documents = new();
        await new CosmosPassageVisibilityStore(documents).ApplyAsync(Vessels.Nasha, new PassageVisibilityChange(HiddenPassagesFacts.Span("a", 0, 4), false), None);

        JsonObject body = (await documents.ReadAsync(Vessels.Nasha, "passage-visibility:nasha", None))!.Body;

        Assert.Equal(("passage-visibility", Vessels.Nasha), ((string?)body["type"], (string?)body["vesselId"]));
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), (long)body["hidden"]![0]!["start"]!);
        Assert.Equal(1, documents.Count);
    }

    [Fact]
    public async Task ADateStoredAsIsoTextIsRefusedNamingTheDocument()
    {
        FakeLogbookDocuments documents = new();
        CosmosPassageVisibilityStore store = new(documents);
        await store.ApplyAsync(Vessels.Nasha, new PassageVisibilityChange(HiddenPassagesFacts.Span("a", 0, 4), false), None);
        StoredDocument stored = (await documents.ReadAsync(Vessels.Nasha, "passage-visibility:nasha", None))!;
        JsonObject text = (JsonObject)stored.Body.DeepClone();
        text["hidden"]![0]!["start"] = "2026-01-01T00:00:00.0000000Z";
        await documents.ReplaceAsync(Vessels.Nasha, text, stored.ETag, None);

        InvalidDataException refused = await Assert.ThrowsAsync<InvalidDataException>(() => store.ListAsync(Vessels.Nasha, None));

        Assert.Contains("passage-visibility:nasha", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAppliedRebuildDeletesEverySegmentButNotTheHiddenSet()
    {
        FakeLogbookDocuments documents = new();
        CosmosPassageVisibilityStore visibility = new(documents);
        CosmosSegmentStore segments = new(documents);
        Segment leg = LifetimeStatsCalculatorFacts.Seg(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 1, 1, 4, 0, 0, TimeSpan.Zero), 10_000);
        await segments.UpsertAsync(Vessels.Nasha, [leg], None);
        await visibility.ApplyAsync(Vessels.Nasha, new PassageVisibilityChange(new HiddenPassage(leg.Id, leg.Start, leg.End), false), None);

        Result<int> removed = await segments.DeleteAllAsync(Vessels.Nasha, None);

        Assert.Equal(1, removed.Value);
        Assert.Equal(leg.Id, Assert.Single((await visibility.ListAsync(Vessels.Nasha, None)).Value).SegmentId);
    }

    [Fact]
    public void TheVerifyCommandKnowsTheDocumentType()
    {
        JsonObject document = new() { ["id"] = "passage-visibility:nasha", ["type"] = PassageVisibility.DocumentType, ["vesselId"] = Vessels.Nasha };

        VerifyReport report = VerifyRules.Verify(Vessels.Nasha, [document]);

        Assert.Equal(0, report.Checks.Single(check => check.Number == 2).Problems);
    }
}

public sealed class PassageVisibilityBuilderFacts
{
    private static readonly DateTimeOffset _t0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _since = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _farFuture = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static int _id;

    private static GpsFix MakeGpsFix(DateTimeOffset time, double lat, double lon) =>
        new(Vessels.Nasha, "sample", GpsFixSourceKind.Import, $"v{++_id}", time, lat, lon, true);

    private static List<GpsFix> Leg(DateTimeOffset start, double lat, double lon, int count = 5) =>
        [.. Enumerable.Range(0, count).Select(stepIdx => MakeGpsFix(start.AddHours(stepIdx), lat + stepIdx * 0.05, lon))];

    // Legs a day apart, each about 120 nm from the last: the last is the latest and never public, the others are.
    private static List<GpsFix> Legs(int count) =>
        [.. Enumerable.Range(0, count).SelectMany(legIdx => Leg(_t0.AddDays(legIdx), 0, -30 + legIdx * 2))];

    private static PublicPassagesResult Build(IReadOnlyList<GpsFix> gpsFixes, IReadOnlyList<HiddenPassage> hidden, bool rulesOff = false) =>
        PublicPassagesBuilder.Build(PublicPassagesInput.Request(gpsFixes, _since, _farFuture, rulesOff: rulesOff, hidden: hidden));

    private static HiddenPassage FirstLeg(string id = "first") => new(id, _t0, _t0.AddHours(4));

    [Fact]
    public void NothingHiddenChangesNothing()
    {
        Assert.Equal(2, Build(Legs(3), []).Passages.Count);
    }

    [Fact]
    public void AHiddenLegIsLeftOutAndTheOthersStay()
    {
        PublicPassagesResult result = Build(Legs(3), [FirstLeg()]);

        PublicPassage kept = Assert.Single(result.Passages);
        Assert.Equal(_t0.AddDays(1), kept.StartedAt);
        Assert.Equal(1, result.HiddenByOwner);
    }

    [Fact]
    public void ALegSplitIntoTwoByAChangedSettingStaysHidden()
    {
        List<GpsFix> first = Leg(_t0, 0, -30);
        List<GpsFix> later = Leg(_t0.AddDays(1), 0, -28);
        List<GpsFix> latest = Leg(_t0.AddDays(2), 0, -26);
        // The first leg was split into two at its third GPS fix.
        List<PublicLeg> legs =
        [
            new(first[0].Time, first[2].Time, false, first[..3]),
            new(first[3].Time, first[4].Time, false, first[3..]),
            new(later[0].Time, later[^1].Time, false, later),
            new(latest[0].Time, latest[^1].Time, false, latest),
        ];
        PublicPassagesRequest request = new(legs, [.. first, .. later, .. latest], _since, _farFuture) { Hidden = [FirstLeg("the-old-id")] };

        PublicPassagesResult result = PublicPassagesBuilder.Build(request);

        Assert.Equal(_t0.AddDays(1), Assert.Single(result.Passages).StartedAt);
        Assert.Equal(2, result.HiddenByOwner);
    }

    [Fact]
    public void ALegThatOnlyTouchesTheHiddenSpanByOneInstantIsHiddenButOneMillisecondAwayIsPublic()
    {
        HiddenPassage touching = new("t", _t0.AddHours(4), _t0.AddHours(5));
        HiddenPassage apart = new("a", _t0.AddHours(4).AddMilliseconds(1), _t0.AddHours(5));

        Assert.Single(Build(Legs(3), [touching]).Passages);
        Assert.Equal(2, Build(Legs(3), [apart]).Passages.Count);
    }

    [Fact]
    public void HidingTheLatestLegDoesNotMakeANearbyLegPublic()
    {
        List<GpsFix> near = Leg(_t0, 0, -30);
        List<GpsFix> latest = Leg(_t0.AddDays(1), 0.3, -30);
        List<GpsFix> all = [.. near, .. latest];
        HiddenPassage latestSpan = new("latest", latest[0].Time, latest[^1].Time);

        PublicPassagesResult plain = Build(all, []);
        PublicPassagesResult hidden = Build(all, [latestSpan]);

        Assert.Empty(plain.Passages);
        Assert.Empty(hidden.Passages);
        Assert.Equal(plain.WithheldNearLatestGpsFix, hidden.WithheldNearLatestGpsFix);
        Assert.Equal(0, hidden.HiddenByOwner);
    }

    [Fact]
    public void HidingStillAppliesWithTheRulesOff()
    {
        PublicPassagesResult plain = Build(Legs(3), [], rulesOff: true);
        PublicPassagesResult hidden = Build(Legs(3), [FirstLeg()], rulesOff: true);

        Assert.Equal(3, plain.Passages.Count);
        Assert.Equal(2, hidden.Passages.Count);
        Assert.DoesNotContain(hidden.Passages, passage => passage.StartedAt == _t0);
        Assert.Equal(1, hidden.HiddenByOwner);
    }

    [Fact]
    public void TheRuleVersionWasBumpedForThisRule()
    {
        Assert.Equal("public-rules-5", PublicPassagesBuilder.RuleVersion);
    }

    [Fact]
    public void AHiddenSetOfADifferentSpanChangesTheStamp()
    {
        PublicTrackingOptions options = new();
        PublicPassagesStamp none = PublicPassagesStamp.Of(options, new PublicPassagesStampInputs("v", "s", HiddenPassages.Fingerprint([])));
        PublicPassagesStamp one = PublicPassagesStamp.Of(options, new PublicPassagesStampInputs("v", "s", HiddenPassages.Fingerprint([FirstLeg()])));

        Assert.NotEqual(none, one);
        Assert.Equal(one, PublicPassagesStamp.Of(options, new PublicPassagesStampInputs("v", "s", HiddenPassages.Fingerprint([FirstLeg("other-id")]))));
    }
}

public sealed class PassageVisibilityApiFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly DateTimeOffset _now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private sealed class CountingRequests : IProcessRequests
    {
        public int Calls { get; private set; }

        public Task RequestAsync(string vesselId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }

    private readonly InMemorySegmentStore _segments = new();

    private readonly InMemoryPassageVisibilityStore _store = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly CountingRequests _requests = new();

    private Segment _leg = null!;

    private Segment _stay = null!;

    private PassageVisibilityApi Api => new(_segments, _store, _requests, _audit, new RoleGuard(), new FixedTimeProvider(_now));

    private async Task SeedAsync()
    {
        _leg = LifetimeStatsCalculatorFacts.Seg(_now.AddDays(-10), _now.AddDays(-10).AddHours(4), 10_000);
        _stay = LifetimeStatsCalculatorFacts.Seg(_now.AddDays(-9), _now.AddDays(-8), 0, SegmentKind.Stay);
        await _segments.UpsertAsync(Vessels.Nasha, [_leg, _stay], None);
    }

    private static PassageVisibilityRequest Body(bool visible) => new(visible);

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    [InlineData(LogbookCaller.Editor)]
    public async Task OnlyTheOwnerMayChangeIt(LogbookCaller caller)
    {
        await SeedAsync();

        Result<PassageVisibilityResponse> result = await Api.SetAsync(LogbookApiFixture.As(caller), _leg.Id, Body(false), None);

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Empty((await _store.ListAsync(Vessels.Nasha, None)).Value);
        Assert.Empty(_audit.Entries);
        Assert.Equal(0, _requests.Calls);
    }

    [Fact]
    public async Task TheOwnerHidesAPassageAuditsItWithNoIdOrTimeAndAsksForARun()
    {
        await SeedAsync();

        Result<PassageVisibilityResponse> result = await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, Body(false), None);

        Assert.False(result.Value.Visible);
        Assert.Equal(_leg.Id, Assert.Single((await _store.ListAsync(Vessels.Nasha, None)).Value).SegmentId);
        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal((AuditActions.TrackingPassageVisibility, "passage-visibility:nasha"), (entry.Action, entry.TargetId));
        Assert.Equal(["hidden"], entry.ChangedFields);
        Assert.DoesNotContain(_leg.Id, JsonSerializer.Serialize(entry), StringComparison.Ordinal);
        Assert.Equal(1, _requests.Calls);
    }

    [Fact]
    public async Task RepeatingARequestChangesAndAuditsNothingMoreButStillAsksForTheRun()
    {
        await SeedAsync();
        await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, Body(false), None);

        Result<PassageVisibilityResponse> again = await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, Body(false), None);

        Assert.True(again.IsSuccess);
        Assert.Single(_audit.Entries);
        Assert.Single((await _store.ListAsync(Vessels.Nasha, None)).Value);
        Assert.Equal(2, _requests.Calls);
    }

    [Fact]
    public async Task ShowingItAgainEmptiesTheSetAndAuditsTheChange()
    {
        await SeedAsync();
        await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, Body(false), None);

        Result<PassageVisibilityResponse> shown = await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, Body(true), None);

        Assert.True(shown.Value.Visible);
        Assert.Empty((await _store.ListAsync(Vessels.Nasha, None)).Value);
        Assert.Equal(["hidden", "shown"], _audit.Entries.Select(entry => entry.ChangedFields.Single()));
    }

    [Fact]
    public async Task AnUnknownIdAndAStayAreNotFoundAndNothingIsWritten()
    {
        await SeedAsync();

        Result<PassageVisibilityResponse> unknown = await Api.SetAsync(LogbookApiFixture.Owner, "segment:nasha:leg:1", Body(false), None);
        Result<PassageVisibilityResponse> stay = await Api.SetAsync(LogbookApiFixture.Owner, _stay.Id, Body(false), None);
        Result<PassageVisibilityResponse> unknownShow = await Api.SetAsync(LogbookApiFixture.Owner, "segment:nasha:leg:1", Body(true), None);

        Assert.All([unknown, stay, unknownShow], result => Assert.Equal(ErrorKind.NotFound, result.Error!.Kind));
        Assert.Empty(_audit.Entries);
        Assert.Equal(0, _requests.Calls);
    }

    [Fact]
    public async Task AKeptEntryWhoseLegIsGoneCanStillBeShownById()
    {
        await SeedAsync();
        await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, Body(false), None);
        await _segments.DeleteAllAsync(Vessels.Nasha, None);

        Result<PassageVisibilityResponse> shown = await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, Body(true), None);

        Assert.True(shown.IsSuccess);
        Assert.Empty((await _store.ListAsync(Vessels.Nasha, None)).Value);
    }

    [Fact]
    public async Task ABodyWithoutVisibleOrNoBodyIsAValidationErrorNeverAHide()
    {
        await SeedAsync();

        Result<PassageVisibilityResponse> empty = await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, new PassageVisibilityRequest(null), None);
        Result<PassageVisibilityResponse> none = await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, null, None);

        Assert.Equal(ErrorKind.Validation, empty.Error!.Kind);
        Assert.Equal(ErrorKind.Validation, none.Error!.Kind);
        Assert.Empty((await _store.ListAsync(Vessels.Nasha, None)).Value);
    }

    [Fact]
    public async Task AFailedAuditAppendFailsLoudlyAndHidesNothing()
    {
        await SeedAsync();
        PassageVisibilityApi api = new(_segments, _store, _requests, new ThrowingAuditLog(), new RoleGuard(), new FixedTimeProvider(_now));

        await Assert.ThrowsAsync<InvalidOperationException>(() => api.SetAsync(LogbookApiFixture.Owner, _leg.Id, Body(false), None));

        Assert.Empty((await _store.ListAsync(Vessels.Nasha, None)).Value);
    }

    [Fact]
    public async Task TheCapIsAValidationErrorAndWritesNothing()
    {
        await SeedAsync();
        for (int passageIdx = 0; passageIdx < HiddenPassages.MaxHidden; passageIdx++)
        {
            await _store.ApplyAsync(Vessels.Nasha, new PassageVisibilityChange(HiddenPassagesFacts.Span($"p{passageIdx}", 100 + passageIdx * 10, 101 + passageIdx * 10), false), None);
        }

        Result<PassageVisibilityResponse> result = await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, Body(false), None);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task TheSegmentsAnswerCarriesTheFlagForTheOwnerOnLegsOnlyAndNobodyElse()
    {
        await SeedAsync();
        await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, Body(false), None);
        SegmentsApi segmentsApi = new(
            _segments, _store, new InMemoryGpsFixStore(), new TestOptionsMonitor<SegmentOptions>(new SegmentOptions()), new RoleGuard(), new FixedTimeProvider(_now), new FakeLogger<SegmentsApi>());
        SegmentsQuery query = new() { From = _now.AddDays(-20).ToString("o"), Until = _now.ToString("o") };

        SegmentListResponse owner = (await segmentsApi.GetSegmentsAsync(LogbookApiFixture.Owner, query, None)).Value;

        Assert.False(owner.Segments.Single(segment => segment.Kind == "Leg").PublicVisible);
        Assert.Null(owner.Segments.Single(segment => segment.Kind == "Stay").PublicVisible);
        foreach (LogbookCaller caller in new[] { LogbookCaller.Crew, LogbookCaller.Lookout, LogbookCaller.Editor })
        {
            SegmentListResponse other = (await segmentsApi.GetSegmentsAsync(LogbookApiFixture.As(caller), query, None)).Value;
            Assert.All(other.Segments, segment => Assert.Null(segment.PublicVisible));
        }
    }

    [Fact]
    public async Task ALegIsVisibleUntilTheOwnerHidesItAndAShownLegReadsTrueAgain()
    {
        await SeedAsync();
        SegmentsApi segmentsApi = new(
            _segments, _store, new InMemoryGpsFixStore(), new TestOptionsMonitor<SegmentOptions>(new SegmentOptions()), new RoleGuard(), new FixedTimeProvider(_now), new FakeLogger<SegmentsApi>());
        SegmentsQuery query = new() { From = _now.AddDays(-20).ToString("o"), Until = _now.ToString("o") };

        bool? before = (await segmentsApi.GetSegmentsAsync(LogbookApiFixture.Owner, query, None)).Value.Segments.Single(segment => segment.Kind == "Leg").PublicVisible;
        await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, Body(false), None);
        await Api.SetAsync(LogbookApiFixture.Owner, _leg.Id, Body(true), None);
        bool? after = (await segmentsApi.GetSegmentsAsync(LogbookApiFixture.Owner, query, None)).Value.Segments.Single(segment => segment.Kind == "Leg").PublicVisible;

        Assert.True(before);
        Assert.True(after);
    }
}
