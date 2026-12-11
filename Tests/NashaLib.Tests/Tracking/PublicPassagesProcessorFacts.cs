/*
 * Module Name
 *
 *      PublicPassagesProcessorFacts.cs
 *
 * Abstract
 *
 *      The processor and the verb (S3, S4, S9): a dry run writes nothing, an apply stores one record and audits field names
 *      only, the newest GPS fix (not the clock) is the reference, the verb prints counts and no position or zone name, and the
 *      options (hold-back, privacy zones) are validated at startup. Made-up open-ocean positions only.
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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class PublicPassagesProcessorFacts
{
    private static readonly DateTimeOffset _now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken None => CancellationToken.None;

    private static readonly PublicPassagesRunOptions _dry = new();

    private static readonly PublicPassagesRunOptions _apply = new() { Apply = true, AllowNoZones = true };

    private static readonly string _version = TestRules.DefaultVersion;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly InMemorySegmentStore _segments = new();

    private readonly InMemoryPublicPassagesStore _store = new();

    private readonly InMemoryPassageVisibilityStore _visibility = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeTimeProvider _time = new(_now);

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private PublicPassagesProcessor Processor(PublicTrackingOptions? options = null) => new(
        _gpsFixes,
        _segments,
        _store,
        _visibility,
        _audit,
        new TestOptionsMonitor<PublicTrackingOptions>(options ?? new PublicTrackingOptions()),
        new TestOptionsMonitor<LifetimeStatsOptions>(new LifetimeStatsOptions { Since = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) }),
        TestRules.Source(),
        new SettingsReader(new InMemorySettingsStore(), _time),
        _time);

    private static GpsFix MakeGpsFix(string id, DateTimeOffset time, double lat, double lon) =>
        new(Vessels.Nasha, "test", GpsFixSourceKind.Import, id, time, lat, lon, true);

    // Four GPS fixes an hour apart drifting north by 0.05 degrees, and the segment that covers them.
    private async Task SeedLegAsync(string id, DateTimeOffset start, double lat, double lon, bool open = false, string? version = null, SegmentKind kind = SegmentKind.Leg)
    {
        List<GpsFix> gpsFixes = Enumerable.Range(0, 4).Select(stepIdx => MakeGpsFix($"{id}{stepIdx}", start.AddHours(stepIdx), lat + stepIdx * 0.05, lon)).ToList();
        Assert.True((await _gpsFixes.WriteAsync(gpsFixes, None)).IsSuccess);
        Segment segment = LifetimeStatsCalculatorFacts.Seg(start, start.AddHours(3), 10_000, kind, open) with { SplitterVersion = version ?? _version };
        Assert.True((await _segments.UpsertAsync(Vessels.Nasha, [segment], None)).IsSuccess);
    }

    // Three legs a few days apart in the open ocean: the latest is the third.
    private async Task SeedAsync()
    {
        for (int legIdx = 0; legIdx < 3; legIdx++)
        {
            await SeedLegAsync($"l{legIdx}s", _now.AddDays(-20 + legIdx * 3), 0, -30 + legIdx * 3);
        }
    }

    [Fact]
    public async Task ADryRunComputesButStoresAndAuditsNothing()
    {
        await SeedAsync();

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal((2, false, "public-passages:nasha"), (run.Record.Passages.Count, run.Applied, run.RecordId));
        Assert.Null((await _store.GetAsync(Vessels.Nasha, None)).Value);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ApplyStoresTheRecordAndWritesOneAuditEntryWithNoCountsOrPositions()
    {
        await SeedAsync();

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _apply, None)).Value;

        Assert.Equal(2, (await _store.GetAsync(Vessels.Nasha, None)).Value!.Passages.Count);
        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal((AuditActions.PublicPassagesCompute, "public-passages:nasha", Vessels.Nasha), (entry.Action, entry.TargetId, entry.VesselId));
        Assert.Equal(["passages"], entry.ChangedFields);
        Assert.True(run.Changed);
    }

    [Fact]
    public async Task RunningTwiceWithTheSameSegmentsChangesNothingButTheComputedTimes()
    {
        await SeedAsync();
        await Processor().RunAsync(Vessels.Nasha, _apply, None);

        _time.Advance(TimeSpan.FromMinutes(5));
        PublicPassagesRun second = (await Processor().RunAsync(Vessels.Nasha, _apply, None)).Value;

        Assert.False(second.Changed);
        Assert.Empty(_audit.Entries.Last().ChangedFields);
    }

    [Fact]
    public async Task TheNewestGpsFixNotTheClockIsTheReferenceForTheHoldBack()
    {
        await SeedAsync();
        // The feed went quiet 17 months ago: the clock is far ahead, the newest GPS fix is still the reference.
        _time.Advance(TimeSpan.FromDays(500));

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal(2, run.Record.Passages.Count);
        Assert.Equal(1, run.Counts.WithheldLatest);
    }

    [Fact]
    public async Task StaleSegmentsAreSafeBecauseTheNewestGpsFixIsReadSeparatelyAsTheReference()
    {
        // The segments end days ago, but the boat has since come back to where the first leg ended: a GPS fix newer than every
        // segment, near that leg's end. Nothing in the segments says so; the newest GPS fix does.
        await SeedAsync();
        await _gpsFixes.WriteAsync([MakeGpsFix("now1", _now.AddHours(-30), 0.16, -30), MakeGpsFix("now2", _now.AddHours(-29), 0.16, -29.99)], None);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal(1, run.Counts.WithheldNearLatestGpsFix);
        Assert.Single(run.Record.Passages);
        Assert.DoesNotContain(run.Record.Passages.SelectMany(passage => passage.Points), point => point.Longitude == -30);
        Assert.True(run.Freshness.Behind);
    }

    [Fact]
    public async Task AGpsFixNewerThanTheCutoffOnAnEarlierDayThanTheNewestGpsFixStillHoldsALegBack()
    {
        // Old leg A, a later leg B far away (the latest). A GPS fix 20 h ago sits next to A's end; the newest GPS fix, an hour ago, is far
        // from everything. Only the cutoff given to the reads brings the 20 h GPS fix in.
        await SeedLegAsync("a", _now.AddDays(-20), 0, -30);
        await SeedLegAsync("b", _now.AddDays(-17), 0, -10);
        await _gpsFixes.WriteAsync([MakeGpsFix("near", _now.AddHours(-20), 0.16, -30), MakeGpsFix("newest", _now.AddHours(-1), 30, 40)], None);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal(1, run.Counts.WithheldNearLatestGpsFix);
        Assert.Empty(run.Record.Passages);
    }

    [Fact]
    public async Task AGpsFixDatedAheadOfTheClockCannotHideTheRealNewestGpsFixOfAStaleFeed()
    {
        // The feed went quiet 60 days ago next to old leg A; one glitch is dated 20 h ahead, far away. The glitch is the newest
        // day in the store, but the real newest GPS fix is the reference, so A stays withheld.
        await SeedLegAsync("a", _now.AddDays(-70), 0, -30);
        await SeedLegAsync("b", _now.AddDays(-68), 0, -10);
        await _gpsFixes.WriteAsync([MakeGpsFix("real", _now.AddDays(-60), 0.16, -30), MakeGpsFix("glitch", _now.AddHours(20), 30, 40)], None);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal(1, run.Counts.WithheldNearLatestGpsFix);
        Assert.Empty(run.Record.Passages);
        Assert.Equal(1, run.Counts.IgnoredFutureGpsFixes);
    }

    [Fact]
    public async Task AGpsFixDatedLaterTheSameUtcDayCannotHideTheRealNewestGpsFixOfAStaleFeed()
    {
        // 01:00 UTC; the feed went quiet 60 days ago next to old leg A (0.6 nm from its end); one glitch is dated 10 h ahead, the same
        // UTC day, far away. The real newest GPS fix must still be a reference, so A stays withheld.
        DateTimeOffset earlyToday = new(2026, 12, 11, 1, 0, 0, TimeSpan.Zero);
        _time.SetUtcNow(earlyToday);
        await SeedLegAsync("a", earlyToday.AddDays(-70), 10, 20);
        await SeedLegAsync("b", earlyToday.AddDays(-68), 10, 40);
        await _gpsFixes.WriteAsync([MakeGpsFix("real", earlyToday.AddDays(-60), 10.16, 20), MakeGpsFix("glitch", earlyToday.AddHours(10), 30, 40)], None);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal(1, run.Counts.WithheldNearLatestGpsFix);
        Assert.Empty(run.Record.Passages);
    }

    // Old leg A ends at (10.15, 20); leg B is far away and the latest leg. The raw feed's newest GPS fix is a glitch far from everything,
    // dated a plausible hour ago. A newest segment of the given kind ends 0.6 nm from A's end, where the boat really is.
    private async Task SeedGlitchAsync(SegmentKind? newest, bool open = false, double lat = 10.1612345)
    {
        await SeedLegAsync("a", _now.AddDays(-20), 10, 20);
        await SeedLegAsync("b", _now.AddDays(-17), 10, 40);
        await _gpsFixes.WriteAsync([MakeGpsFix("glitch", _now.AddHours(-1), 30, 60)], None);
        if (newest is { } kind)
        {
            Segment segment = LifetimeStatsCalculatorFacts.Seg(_now.AddDays(-10), _now.AddDays(-9), 0, kind, open) with { SplitterVersion = _version, EndPosition = new GeoPoint(lat, 20) };
            Assert.True((await _segments.UpsertAsync(Vessels.Nasha, [segment], None)).IsSuccess);
        }
    }

    [Fact]
    public async Task WithNoNewestSegmentReferenceAGlitchAsTheNewestGpsFixLetsTheOldLegThrough()
    {
        await SeedGlitchAsync(null);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal(0, run.Counts.WithheldNearLatestGpsFix);
        Assert.Single(run.Record.Passages);
    }

    [Theory]
    [InlineData(SegmentKind.Stay, false)]
    [InlineData(SegmentKind.Leg, true)]
    [InlineData(SegmentKind.Leg, false)]
    public async Task TheEndOfTheNewestSegmentOfAnyKindOpenOrClosedHoldsAnOldLegBackWhateverTheNewestGpsFixSays(SegmentKind kind, bool open)
    {
        await SeedGlitchAsync(kind, open);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal(1, run.Counts.WithheldNearLatestGpsFix);
        Assert.Empty(run.Record.Passages);
    }

    [Fact]
    public async Task ANewestSegmentEndBeyondTheHoldBackLeavesTheOldLegPublic()
    {
        await SeedGlitchAsync(SegmentKind.Stay, lat: 12);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal(0, run.Counts.WithheldNearLatestGpsFix);
        Assert.Single(run.Record.Passages);
    }

    [Fact]
    public async Task TheNewestSegmentEndNeverAppearsInThePublicRecordTheCountsOrTheRunText()
    {
        await SeedGlitchAsync(SegmentKind.Stay);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _apply, None)).Value;

        string text = JsonSerializer.Serialize(new object[] { run.Record, run.Counts })
            + string.Join('\n', run.Freshness.Lines())
            + JsonSerializer.Serialize(_audit.Entries);
        Assert.DoesNotContain("10.1612", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1612345", text, StringComparison.Ordinal);
    }

    // The slider's first steps (00:05 to 00:55) and every delay up to 24:00 keep every rule on; only 0 switches them off.
    [Theory]
    [InlineData(1, true)]
    [InlineData(5, true)]
    [InlineData(55, true)]
    [InlineData(59, true)]
    [InlineData(60, true)]
    [InlineData(1440, true)]
    [InlineData(0, false)]
    public async Task OnlyADelayOfZeroSwitchesTheRulesOffAndAnyOtherDelayKeepsThemAll(int delayMinutes, bool rulesOn)
    {
        // Three legs, the third the latest; a GPS fix near the end of the first; a zone across the second.
        await SeedAsync();
        await _gpsFixes.WriteAsync([MakeGpsFix("near", _now.AddHours(-30), 0.16, -30)], None);
        PublicTrackingOptions options = new()
        {
            DelayMinutes = delayMinutes,
            PrivacyZones = [new PrivacyZoneOptions { Name = "Sample zone", Lat = 0.075, Lon = -27, RadiusNm = 1 }],
        };

        PublicPassagesRun run = (await Processor(options).RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal(rulesOn, !options.RulesOff);
        Assert.Equal(rulesOn, run.Counts.WithheldLatest == 1);
        Assert.Equal(rulesOn, run.Counts.WithheldNearLatestGpsFix == 1);
        Assert.Equal(rulesOn, run.Counts.ZoneSegmentSplits + run.Counts.ZoneGpsFixesRemoved > 0);
        Assert.Equal(delayMinutes, run.Record.Stamp!.DelayMinutes);
    }

    [Fact]
    public async Task WithTheRulesOffAGpsFixDatedWellAheadOfTheClockIsNotPublishedThroughTheRealInputPath()
    {
        // The leg's last GPS fix is an hour ahead of the clock (past the 15 minute tolerance), read from the store like any other.
        await SeedLegAsync("a", _now.AddHours(-2), 10, 20);

        PublicPassagesRun run = (await Processor(new PublicTrackingOptions { DelayMinutes = 0 }).RunAsync(Vessels.Nasha, _dry, None)).Value;

        PublicPassage piece = Assert.Single(run.Record.Passages);
        Assert.Equal(_now, piece.EndedAt);
        Assert.DoesNotContain(piece.Points, point => point.Time > _now);
        Assert.Contains(piece.Points, point => point.Time == _now);
    }

    [Fact]
    public async Task OnlyLegsArePublishedNeverAStayNorTheOpenSegment()
    {
        await SeedLegAsync("a", _now.AddDays(-20), 0, -30);
        await SeedLegAsync("stay", _now.AddDays(-17), 0, -25, kind: SegmentKind.Stay);
        await SeedLegAsync("b", _now.AddDays(-14), 0, -20);
        await SeedLegAsync("open", _now.AddDays(-11), 0, -15, open: true);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal(1, run.Counts.WithheldLatest);
        Assert.Equal(2, run.Record.Passages.Count);
        List<double> longitudes = run.Record.Passages.SelectMany(passage => passage.Points).Select(point => point.Longitude).Distinct().Order().ToList();
        Assert.Equal([-30.0, -20.0], longitudes);
    }

    [Fact]
    public async Task ALegIsDrawnFromItsOwnGpsFixesOnlyNotFromTheGpsFixesOfAStayBetweenLegs()
    {
        await SeedLegAsync("a", _now.AddDays(-20), 0, -30);
        await _gpsFixes.WriteAsync([MakeGpsFix("stayfix", _now.AddDays(-19), 5, -5)], None);
        await SeedLegAsync("b", _now.AddDays(-18), 0, -20);
        await SeedLegAsync("c", _now.AddDays(-5), 0, -10);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.DoesNotContain(run.Record.Passages.SelectMany(passage => passage.Points), point => point.Latitude == 5);
        Assert.Equal(2, run.Record.Passages.Count);
    }

    [Fact]
    public async Task WithNoSegmentsTheRecordIsEmptyAndStillStamped()
    {
        await _gpsFixes.WriteAsync([MakeGpsFix("a", _now.AddDays(-20), 0, -30), MakeGpsFix("b", _now.AddDays(-20).AddHours(1), 0.05, -30)], None);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _apply, None)).Value;

        Assert.Empty(run.Record.Passages);
        Assert.NotNull((await _store.GetAsync(Vessels.Nasha, None)).Value!.Stamp);
        Assert.Contains("No segments are stored.", string.Join('\n', run.Freshness.Lines()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SegmentsOfAnotherSplitterVersionAreRefusedAndNothingIsWritten()
    {
        await SeedAsync();
        await SeedLegAsync("old", _now.AddDays(-30), 0, -40, version: "0;old");

        Result<PublicPassagesRun> run = await Processor().RunAsync(Vessels.Nasha, _apply, None);

        Assert.Equal(ErrorKind.Conflict, run.Error!.Kind);
        Assert.Null((await _store.GetAsync(Vessels.Nasha, None)).Value);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task APrivacyZoneFromConfigurationTrimsTheStoredPassages()
    {
        await SeedAsync();
        PublicTrackingOptions zoned = new() { PrivacyZones = [new PrivacyZoneOptions { Name = "Sample zone", Lat = 0.0, Lon = -30, RadiusNm = 100 }] };

        PublicPassagesRun run = (await Processor(zoned).RunAsync(Vessels.Nasha, _apply, None)).Value;

        Assert.Single(run.Record.Passages);
        Assert.True(run.Counts.ZoneGpsFixesRemoved > 0);
    }

    private static PublicTrackingOptions OneZone() =>
        new() { PrivacyZones = [new PrivacyZoneOptions { Name = "Sample zone", Lat = 40, Lon = 40, RadiusNm = 5 }] };

    [Fact]
    public async Task ApplyIsRefusedWithNoZonesAndNothingIsWritten()
    {
        await SeedAsync();

        Result<PublicPassagesRun> run = await Processor().RunAsync(Vessels.Nasha, new PublicPassagesRunOptions { Apply = true }, None);

        Assert.Equal(ErrorKind.Validation, run.Error!.Kind);
        Assert.Contains("--allow-no-zones", run.Error.Message, StringComparison.Ordinal);
        Assert.Contains("home berth", run.Error.Message, StringComparison.Ordinal);
        Assert.Null((await _store.GetAsync(Vessels.Nasha, None)).Value);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ApplyIsAllowedWithAZoneAndWithTheFlag()
    {
        await SeedAsync();

        Result<PublicPassagesRun> withZone = await Processor(OneZone()).RunAsync(Vessels.Nasha, new PublicPassagesRunOptions { Apply = true }, None);
        Result<PublicPassagesRun> withFlag = await Processor().RunAsync(Vessels.Nasha, new PublicPassagesRunOptions { Apply = true, AllowNoZones = true }, None);

        Assert.True(withZone.IsSuccess);
        Assert.True(withFlag.IsSuccess);
        Assert.Equal(2, _audit.Entries.Count);
    }

    [Fact]
    public async Task ADryRunWorksWithNoZonesAndTheVerbWarnsInCountsOnly()
    {
        await SeedAsync();
        PublicCommand command = new(Processor(), new ProcessHarness().Runner, _console, HandRun.Guard(_console), HandRun.Local);

        Result result = await command.RunAsync(Vessels.Nasha, _dry, None);

        string output = _console.OutWriter.ToString();
        Assert.True(result.IsSuccess);
        Assert.Contains("Warning: no privacy zones are configured", output, StringComparison.Ordinal);
        Assert.DoesNotContain("2026-12-10", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVerbRefusesAnApplyWithNoZonesWithoutTheFlagAndNeverWarnsWhenAZoneIsSet()
    {
        await SeedAsync();

        Result refused = await new PublicCommand(Processor(), new ProcessHarness().Runner, _console, HandRun.Guard(_console), HandRun.Local).RunAsync(Vessels.Nasha, new PublicPassagesRunOptions { Apply = true }, None);
        FakeConsole quiet = new(isInputInteractive: false);
        await new PublicCommand(Processor(OneZone()), new ProcessHarness().Runner, quiet, HandRun.Guard(quiet), HandRun.Local).RunAsync(Vessels.Nasha, _dry, None);

        Assert.True(refused.IsFailure);
        Assert.DoesNotContain("Warning: no privacy", quiet.OutWriter.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheProcessorPassesTheClockSoAFutureDatedGpsFixIsIgnoredAsTimeAndStillHoldsLegsBack()
    {
        await SeedAsync();
        // 20 hours ahead of the clock, at the spot where the first seeded leg ended: a fast tracker clock.
        await _gpsFixes.WriteAsync([MakeGpsFix("future", _now.AddHours(20), 0.15, -30)], None);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        // Without Now in the request the builder would count it as the newest GPS fix instead.
        Assert.Equal(1, run.Counts.IgnoredFutureGpsFixes);
        Assert.Single(run.Record.Passages);
        Assert.Equal(2, run.Counts.WithheldLatest + run.Counts.WithheldNearLatestGpsFix);
    }

    [Fact]
    public async Task TheStoredRecordCarriesTheStampOfTheSettingsAndTheSegmentsItWasBuiltWith()
    {
        await SeedAsync();
        PublicTrackingOptions options = OneZone();
        options.HoldBackNm = 40;

        await Processor(options).RunAsync(Vessels.Nasha, _apply, None);

        PublicPassagesRecord stored = (await _store.GetAsync(Vessels.Nasha, None)).Value!;
        IReadOnlyList<Segment> legs = (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value;
        Assert.Equal(PublicPassagesStamp.Of(options, new PublicPassagesStampInputs(_version, SegmentSetFingerprint.Of(legs), HiddenPassages.Fingerprint([]))), stored.Stamp);
        Assert.Equal((1440, 40, _version), (stored.Stamp!.DelayMinutes, stored.Stamp.HoldBackNm, stored.Stamp.SplitterVersion));
    }

    [Fact]
    public async Task ARebuiltLogChangesTheSegmentHashAndTheStampButAGrowingOpenSegmentDoesNot()
    {
        await SeedAsync();
        await SeedLegAsync("open", _now.AddDays(-5), 0, -10, open: true);
        await Processor().RunAsync(Vessels.Nasha, _apply, None);
        PublicPassagesStamp before = (await _store.GetAsync(Vessels.Nasha, None)).Value!.Stamp!;

        // The open segment's end moves with every GPS fix: not a change. A closed leg whose end moved is a rebuilt log.
        IReadOnlyList<Segment> all = (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value;
        Segment open = all.Single(segment => segment.Open);
        await _segments.UpsertAsync(Vessels.Nasha, [open with { End = open.End.AddMinutes(30) }], None);
        await Processor().RunAsync(Vessels.Nasha, _apply, None);
        PublicPassagesStamp growing = (await _store.GetAsync(Vessels.Nasha, None)).Value!.Stamp!;
        Segment closed = all.First(segment => !segment.Open);
        await _segments.UpsertAsync(Vessels.Nasha, [closed with { End = closed.End.AddMinutes(30) }], None);
        await Processor().RunAsync(Vessels.Nasha, _apply, None);
        PublicPassagesStamp rebuilt = (await _store.GetAsync(Vessels.Nasha, None)).Value!.Stamp!;

        Assert.Equal(before, growing);
        Assert.NotEqual(before.SegmentsHash, rebuilt.SegmentsHash);
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundAndNothingIsWritten()
    {
        Result<PublicPassagesRun> run = await Processor().RunAsync("atlantis", _apply, None);

        Assert.Equal(ErrorKind.NotFound, run.Error!.Kind);
        Assert.Empty(_audit.Entries);
    }

    private static string FirstLegId => Segment.IdOf(Vessels.Nasha, SegmentKind.Leg, _now.AddDays(-20));

    private Task HideAsync(string id, DateTimeOffset start, DateTimeOffset end) =>
        _visibility.ApplyAsync(Vessels.Nasha, new PassageVisibilityChange(new HiddenPassage(id, start, end), false), None);

    [Fact]
    public async Task AHiddenLegIsLeftOutOfTheStoredRecordAndTheStampCarriesTheHiddenSet()
    {
        await SeedAsync();
        HiddenPassage hidden = new(FirstLegId, _now.AddDays(-20), _now.AddDays(-20).AddHours(3));
        await HideAsync(hidden.SegmentId, hidden.Start, hidden.End);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _apply, None)).Value;

        PublicPassage kept = Assert.Single((await _store.GetAsync(Vessels.Nasha, None)).Value!.Passages);
        Assert.True(kept.StartedAt >= _now.AddDays(-17));
        Assert.Equal((1, 1, 0), (run.Counts.HiddenByOwner, run.HiddenTotal, run.HiddenUnmatched));
        Assert.Equal(HiddenPassages.Fingerprint([hidden]), run.Record.Stamp!.HiddenHash);
    }

    [Fact]
    public async Task AnAppliedRebuildOfTheSegmentsKeepsTheLegHiddenEvenWhenItIsSplitDifferently()
    {
        await SeedAsync();
        await HideAsync(FirstLegId, _now.AddDays(-20), _now.AddDays(-20).AddHours(3));
        // The rebuild deleted every segment; a changed setting now makes the same stretch two legs with new ids.
        await _segments.DeleteAllAsync(Vessels.Nasha, None);
        await SeedLegAsync("r0", _now.AddDays(-20).AddHours(-1), 0, -30);
        await SeedLegAsync("r1", _now.AddDays(-17), 0, -27);
        await SeedLegAsync("r2", _now.AddDays(-14), 0, -24);

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _apply, None)).Value;

        Assert.Single(run.Record.Passages);
        Assert.Equal((1, 0), (run.Counts.HiddenByOwner, run.HiddenUnmatched));
    }

    [Fact]
    public async Task AHiddenSpanThatOverlapsNoLegIsKeptAndCountedAndHidesNothingElse()
    {
        await SeedAsync();
        await HideAsync("segment:nasha:leg:1", _now.AddDays(-200), _now.AddDays(-199));

        PublicPassagesRun run = (await Processor().RunAsync(Vessels.Nasha, _apply, None)).Value;

        Assert.Equal(2, run.Record.Passages.Count);
        Assert.Equal((0, 1, 1), (run.Counts.HiddenByOwner, run.HiddenTotal, run.HiddenUnmatched));
        Assert.Single((await _visibility.ListAsync(Vessels.Nasha, None)).Value);
    }

    [Fact]
    public async Task AHiddenLegStaysHiddenWithTheRulesOffAndTheCommandPrintsCountsOnly()
    {
        await SeedAsync();
        await HideAsync(FirstLegId, _now.AddDays(-20), _now.AddDays(-20).AddHours(3));
        PublicTrackingOptions off = new() { DelayMinutes = 0 };

        PublicPassagesRun run = (await Processor(off).RunAsync(Vessels.Nasha, _dry, None)).Value;
        await new PublicCommand(Processor(off), new ProcessHarness().Runner, _console, HandRun.Guard(_console), HandRun.Local).RunAsync(Vessels.Nasha, _dry, None);

        Assert.Equal(2, run.Record.Passages.Count);
        Assert.Contains("Hidden by the Owner: 1 leg(s) removed; 1 hidden in all, 0 matching no stored leg.", _console.OutWriter.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChangingTheHiddenSetChangesTheStoredStampSoAnOlderRecordIsNoLongerTheCurrentOne()
    {
        await SeedAsync();
        PublicPassagesRun before = (await Processor().RunAsync(Vessels.Nasha, _apply, None)).Value;
        await HideAsync(FirstLegId, _now.AddDays(-20), _now.AddDays(-20).AddHours(3));

        PublicPassagesRun after = (await Processor().RunAsync(Vessels.Nasha, _apply, None)).Value;

        Assert.NotEqual(before.Record.Stamp, after.Record.Stamp);
        Assert.True(after.Changed);
    }

    [Fact]
    public async Task AFailedAuditAppendFailsTheRunLoudly()
    {
        PublicPassagesProcessor processor = new(
            _gpsFixes, _segments, _store, _visibility, new ThrowingAudit(), new TestOptionsMonitor<PublicTrackingOptions>(new PublicTrackingOptions()), new TestOptionsMonitor<LifetimeStatsOptions>(new LifetimeStatsOptions()), TestRules.Source(), new SettingsReader(new InMemorySettingsStore(), _time), _time);

        await Assert.ThrowsAsync<InvalidOperationException>(() => processor.RunAsync(Vessels.Nasha, _apply, None));
    }

    [Fact]
    public async Task TheVerbPrintsCountsOnlyNoPositionNoTimeAndNoZoneName()
    {
        await SeedAsync();
        PublicTrackingOptions zoned = new() { PrivacyZones = [new PrivacyZoneOptions { Name = "Secret place", Lat = 0.0, Lon = -30, RadiusNm = 100 }] };
        PublicCommand command = new(Processor(zoned), new ProcessHarness().Runner, _console, HandRun.Guard(_console), HandRun.Local);

        Result result = await command.RunAsync(Vessels.Nasha, _apply, None);

        string output = _console.OutWriter.ToString();
        Assert.True(result.IsSuccess);
        Assert.Contains("Public passages: 1", output, StringComparison.Ordinal);
        Assert.Contains("Withheld: 1 latest leg", output, StringComparison.Ordinal);
        Assert.Contains("Privacy zones:", output, StringComparison.Ordinal);
        Assert.Contains("Record: public-passages:nasha", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", output, StringComparison.Ordinal);
        Assert.DoesNotContain("-30", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVerbSaysWhenTheSegmentsWereBuiltThroughAndWarnsWhenTheyAreOlderThanTheNewestGpsFix()
    {
        await SeedAsync();
        await _gpsFixes.WriteAsync([MakeGpsFix("late", _now.AddDays(-1), 9, 9)], None);
        PublicCommand command = new(Processor(), new ProcessHarness().Runner, _console, HandRun.Guard(_console), HandRun.Local);

        await command.RunAsync(Vessels.Nasha, _dry, None);

        string output = _console.OutWriter.ToString();
        Assert.Contains("Segments last built through 2026-11-26 15:00 UTC.", output, StringComparison.Ordinal);
        Assert.Contains("Warning: the segments are older than the newest GPS fix. Run NashaApp tracking process first", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVerbDoesNotWarnWhenTheSegmentsReachTheNewestGpsFix()
    {
        await SeedAsync();
        PublicCommand command = new(Processor(), new ProcessHarness().Runner, _console, HandRun.Guard(_console), HandRun.Local);

        await command.RunAsync(Vessels.Nasha, _dry, None);

        Assert.Contains("Segments last built through", _console.OutWriter.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("older than the newest GPS fix", _console.OutWriter.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVerbDryRunSaysNothingWasWritten()
    {
        PublicCommand command = new(Processor(), new ProcessHarness().Runner, _console, HandRun.Guard(_console), HandRun.Local);

        await command.RunAsync(Vessels.Nasha, _dry, None);

        Assert.Contains("Dry run: nothing was written", _console.OutWriter.ToString(), StringComparison.Ordinal);
        Assert.Null((await _store.GetAsync(Vessels.Nasha, None)).Value);
    }

    private sealed class ThrowingAudit : IAuditLog
    {
        public Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken) => throw new InvalidOperationException("audit store down");
    }
}

public sealed class PublicPassagesOptionsFacts
{
    private static bool Valid(PublicTrackingOptions options) => new PublicTrackingOptionsValidator().Validate(null, options).Succeeded;

    private static PrivacyZoneOptions Zone(string name = "A", double lat = 1, double lon = 2, double radius = 25) =>
        new() { Name = name, Lat = lat, Lon = lon, RadiusNm = radius };

    [Theory]
    [InlineData(0, true)]
    [InlineData(25, true)]
    [InlineData(500, true)]
    [InlineData(-0.1, false)]
    [InlineData(500.1, false)]
    [InlineData(double.NaN, false)]
    public void TheHoldBackIsValidatedAtTheEdges(double nm, bool valid)
    {
        Assert.Equal(valid, Valid(new PublicTrackingOptions { HoldBackNm = nm }));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(1439, true)]
    [InlineData(1440, true)]
    [InlineData(PublicTrackingOptions.MaxDelayMinutes, true)]
    [InlineData(PublicTrackingOptions.MaxDelayMinutes + 1, false)]
    public void TheDelayIsAnyWholeMinuteFromZeroTo72Hours(int hours, bool valid)
    {
        Assert.Equal(valid, Valid(new PublicTrackingOptions { DelayMinutes = hours }));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(59, false)]
    [InlineData(60, false)]
    [InlineData(PublicTrackingOptions.MaxDelayMinutes, false)]
    public void OnlyAnExactZeroDelayIsRulesOffAndNotEvenAnInvalidNegativeOneIs(int delayMinutes, bool rulesOff)
    {
        Assert.Equal(rulesOff, new PublicTrackingOptions { DelayMinutes = delayMinutes }.RulesOff);
    }

    [Fact]
    public void TheStampDiffersWhenTheDelayGoesToOrFromZeroSoTheRecordIsEmptiedUntilRebuilt()
    {
        PublicPassagesStamp on = PublicPassagesStamp.Of(new PublicTrackingOptions(), new PublicPassagesStampInputs(TestRules.DefaultVersion, "hash", "hidden"));
        PublicPassagesStamp off = PublicPassagesStamp.Of(new PublicTrackingOptions { DelayMinutes = 0 }, new PublicPassagesStampInputs(TestRules.DefaultVersion, "hash", "hidden"));
        PublicPassagesStamp oneMinute = PublicPassagesStamp.Of(new PublicTrackingOptions { DelayMinutes = 1 }, new PublicPassagesStampInputs(TestRules.DefaultVersion, "hash", "hidden"));

        Assert.NotEqual(on, off);
        Assert.NotEqual(off, oneMinute);
        Assert.Equal(0, off.DelayMinutes);
    }

    [Fact]
    public void TheDefaultsAre25NmAndNoZones()
    {
        PublicTrackingOptions options = new();

        Assert.Equal((25, 0), (options.HoldBackNm, options.PrivacyZones.Count));
        Assert.Equal(25, new PrivacyZoneOptions().RadiusNm);
        Assert.True(Valid(options));
    }

    [Theory]
    [InlineData(-90, 180, 0.1, true)]
    [InlineData(90, -180, 500, true)]
    [InlineData(90.1, 0, 25, false)]
    [InlineData(-90.1, 0, 25, false)]
    [InlineData(0, 180.1, 25, false)]
    [InlineData(0, -180.1, 25, false)]
    [InlineData(0, 0, 0.09, false)]
    [InlineData(0, 0, 500.1, false)]
    [InlineData(double.NaN, 0, 25, false)]
    [InlineData(0, 0, double.NaN, false)]
    public void AZoneIsValidatedAtTheEdges(double lat, double lon, double radius, bool valid)
    {
        Assert.Equal(valid, Valid(new PublicTrackingOptions { PrivacyZones = [Zone(lat: lat, lon: lon, radius: radius)] }));
    }

    [Fact]
    public void NamesMustBeNonEmptyAndUniqueAndTheListIsCapped()
    {
        Assert.False(Valid(new PublicTrackingOptions { PrivacyZones = [Zone(" ")] }));
        Assert.False(Valid(new PublicTrackingOptions { PrivacyZones = [Zone("A"), Zone("a ")] }));
        Assert.True(Valid(new PublicTrackingOptions { PrivacyZones = [Zone("A"), Zone("B")] }));
        List<PrivacyZoneOptions> many = Enumerable.Range(0, PublicTrackingOptions.MaxPrivacyZones + 1).Select(zoneIdx => Zone($"z{zoneIdx}")).ToList();
        Assert.False(Valid(new PublicTrackingOptions { PrivacyZones = many }));
        Assert.True(Valid(new PublicTrackingOptions { PrivacyZones = [.. many.Take(PublicTrackingOptions.MaxPrivacyZones)] }));
    }

    [Fact]
    public void ValidationMessagesNameTheIndexNeverTheZoneNameOrPosition()
    {
        ValidateOptionsResult result = new PublicTrackingOptionsValidator().Validate(null, new PublicTrackingOptions { PrivacyZones = [Zone("Secret place", lat: 95)] });

        string message = string.Join(' ', result.Failures!);
        Assert.Contains("PrivacyZones:0:Lat", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", message, StringComparison.Ordinal);
        Assert.DoesNotContain("95", message, StringComparison.Ordinal);
    }

    [Fact]
    public void ZonesAndTheHoldBackAreBoundFromConfigurationAndABadOneStopsStartup()
    {
        IConfigurationRoot good = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Nasha:Public:HoldBackNm"] = "40",
            ["Nasha:Public:PrivacyZones:0:Name"] = "Sample zone",
            ["Nasha:Public:PrivacyZones:0:Lat"] = "1.5",
            ["Nasha:Public:PrivacyZones:0:Lon"] = "-2.5",
        }).Build();
        IConfigurationRoot bad = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Nasha:Public:HoldBackNm"] = "900" }).Build();

        PublicTrackingOptions options = new ServiceCollection().AddNashaLib(good).BuildServiceProvider().GetRequiredService<IOptions<PublicTrackingOptions>>().Value;

        Assert.Equal(40, options.HoldBackNm);
        PrivacyZoneOptions zone = Assert.Single(options.PrivacyZones);
        Assert.Equal((1.5, -2.5, 25), (zone.Lat, zone.Lon, zone.RadiusNm));
        Assert.Throws<OptionsValidationException>(() => new ServiceCollection().AddNashaLib(bad).BuildServiceProvider().GetRequiredService<IOptions<PublicTrackingOptions>>().Value);
    }
}
