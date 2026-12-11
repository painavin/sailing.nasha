/*
 * Module Name
 *
 *      LifetimeStatsProcessorFacts.cs
 *
 * Abstract
 *
 *      The processor and the "tracking stats" verb (L9, S3): the miles are those of the stored public passages (only while their stamp matches), the delay cutoff, dry
 *      run versus apply, running twice, the audit entry, the options and the freshness lines. Positions are synthetic.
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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class LifetimeStatsProcessorFacts
{
    private const double MetresPerDegree = 6_371_008.8 * Math.PI / 180;

    private static readonly DateTimeOffset _now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly InMemorySegmentStore _segments = new();

    private readonly InMemoryLifetimeStatsStore _stats = new();

    private readonly InMemoryPublicPassagesStore _published = new();

    private readonly List<PublicPassage> _passages = [];

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeTimeProvider _time = new(_now);

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private LifetimeStatsProcessor Processor(int delayHours = 24, DateTimeOffset? since = null) => new(
        _gpsFixes,
        _segments,
        _stats,
        _published,
        _audit,
        new TestOptionsMonitor<PublicTrackingOptions>(new PublicTrackingOptions { DelayMinutes = delayHours * 60 }),
        new TestOptionsMonitor<LifetimeStatsOptions>(new LifetimeStatsOptions { Since = since ?? LifetimeStatsOptions.DefaultSince }),
        new TestOptionsMonitor<SegmentOptions>(new SegmentOptions()),
        new SettingsReader(new InMemorySettingsStore(), _time),
        _time);

    private StatsCommand Command(NashaEnvironment environment = NashaEnvironment.Local, ProductionGuard? guard = null) => new(
        Processor(),
        _console,
        guard ?? new ProductionGuard(_console, new FakeTokenCredential(null), Options.Create(new ProductionGuardOptions())),
        Options.Create(new NashaOptions { Environment = environment }));

    private static GpsFix MakeGpsFix(string id, DateTimeOffset time, double metresNorth) =>
        new(Vessels.Nasha, "test", GpsFixSourceKind.Import, id, time, metresNorth / MetresPerDegree, 0, true);

    // One stored Leg of 1 km (0.5 nm) ten minutes long, starting at start, and (for a Leg) a published passage of the same length.
    private async Task SeedPairAsync(string id, DateTimeOffset start, double distanceM = 1000, SegmentKind kind = SegmentKind.Leg, string? version = null, double? publishedM = null)
    {
        var segment = LifetimeStatsCalculatorFacts.Seg(start, start.AddMinutes(10), distanceM, kind) with { SplitterVersion = version ?? new SegmentOptions().SplitterVersion };
        Assert.True((await _segments.UpsertAsync(Vessels.Nasha, [segment], None)).IsSuccess);
        Assert.NotEmpty(id);
        if (kind == SegmentKind.Leg)
        {
            _passages.Add(LifetimeStatsCalculatorFacts.Pass(start, start.AddMinutes(10), publishedM ?? distanceM));
            await StoreRecordAsync();
        }
    }

    // The record the public step would have stored for the legs seeded so far, stamped with the given delay.
    private async Task StoreRecordAsync(int delayHours = 24, double droppedOldestM = 0)
    {
        var legs = (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value.Where(segment => segment.Kind == SegmentKind.Leg).ToList();
        var stamp = PublicPassagesStamp.Of(new PublicTrackingOptions { DelayMinutes = delayHours * 60 }, new SegmentOptions().SplitterVersion, SegmentSetFingerprint.Of(legs));
        var record = new PublicPassagesRecord([.. _passages], LifetimeStatsOptions.DefaultSince, _now, _now) { Stamp = stamp, DroppedOldestDistanceM = droppedOldestM };
        Assert.True((await _published.UpsertAsync(Vessels.Nasha, record, None)).IsSuccess);
    }

    [Fact]
    public async Task ADryRunComputesButStoresAndAuditsNothing()
    {
        await SeedPairAsync("x", _now.AddDays(-10));

        var run = (await Processor().RunAsync(Vessels.Nasha, apply: false, "tester", None)).Value;

        Assert.Equal((0.5, false, "lifetime-stats:nasha"), (run.Stats.MilesSailedNm, run.Applied, run.RecordId));
        Assert.Null((await _stats.GetAsync(Vessels.Nasha, None)).Value);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ApplyStoresTheRecordAndWritesOneAuditEntryOfFieldNamesOnly()
    {
        await SeedPairAsync("x", _now.AddDays(-10));

        var run = (await Processor().RunAsync(Vessels.Nasha, apply: true, "tester", None)).Value;

        Assert.True(run.Applied);
        Assert.Equal(0.5, (await _stats.GetAsync(Vessels.Nasha, None)).Value!.MilesSailedNm);
        var entry = Assert.Single(_audit.Entries);
        Assert.Equal((AuditActions.StatsLifetimeCompute, "lifetime-stats:nasha", Vessels.Nasha), (entry.Action, entry.TargetId, entry.VesselId));
        Assert.Contains(LifetimeCounters.MilesSailed, entry.ChangedFields);
    }

    [Fact]
    public async Task RunningTwiceWithTheSameGpsFixesChangesNothingButTheComputedTimes()
    {
        await SeedPairAsync("x", _now.AddDays(-10));
        var first = (await Processor().RunAsync(Vessels.Nasha, apply: true, "tester", None)).Value;

        _time.Advance(TimeSpan.FromMinutes(5));
        var second = (await Processor().RunAsync(Vessels.Nasha, apply: true, "tester", None)).Value;

        Assert.True(first.Changed);
        Assert.False(second.Changed);
        Assert.Equal(first.Stats.MilesSailedNm, second.Stats.MilesSailedNm);
        Assert.Equal(first.Stats.Sources, second.Stats.Sources);
        Assert.Equal(first.Stats.ComputedAt.AddMinutes(5), second.Stats.ComputedAt);
        Assert.Empty(_audit.Entries.Last().ChangedFields);
    }

    [Fact]
    public async Task OnlyLegsEndedByTheDayCutoffAtOrBeforeNowMinusTheDelayAreCounted()
    {
        // now is 12-10 12:00, so the 24 h cutoff rounds down to 12-09 00:00 UTC: the leg ending on it counts, one ending a millisecond later does not.
        var cutoff = new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);
        await SeedPairAsync("a", cutoff.AddMinutes(-10));
        await SeedPairAsync("b", cutoff.AddMilliseconds(1).AddMinutes(-10), distanceM: 5000);

        var run = (await Processor(delayHours: 24).RunAsync(Vessels.Nasha, apply: false, "tester", None)).Value;

        Assert.Equal((0.5, 2), (run.Stats.MilesSailedNm, run.LegsRead));
        Assert.Equal(cutoff, run.Stats.ComputedThrough);
    }

    [Fact]
    public async Task StaysAndGpsFixesAreNotCountedOnlyStoredLegs()
    {
        await SeedPairAsync("stay", _now.AddDays(-12), distanceM: 9000, kind: SegmentKind.Stay);
        await SeedPairAsync("leg", _now.AddDays(-10));
        await _gpsFixes.WriteAsync([MakeGpsFix("a", _now.AddDays(-11), 0), MakeGpsFix("b", _now.AddDays(-11).AddMinutes(10), 500_000)], None);

        var run = (await Processor().RunAsync(Vessels.Nasha, apply: false, "tester", None)).Value;

        Assert.Equal(0.5, run.Stats.MilesSailedNm);
    }

    [Fact]
    public async Task OnlyThePublishedMilesCountNotTheWholeStoredLeg()
    {
        // A stored leg of 10 km of which the public sees 1 km (the rest is inside a zone or cut): the stats follow the public.
        await SeedPairAsync("x", _now.AddDays(-10), distanceM: 10_000, publishedM: 1000);

        var run = (await Processor().RunAsync(Vessels.Nasha, apply: false, "tester", None)).Value;

        Assert.Equal(0.5, run.Stats.MilesSailedNm);
    }

    [Fact]
    public async Task AWithheldLegCountsNothingBecauseThePublicStepNeverPublishedIt()
    {
        await SeedPairAsync("shown", _now.AddDays(-10));
        await SeedPairAsync("withheld", _now.AddDays(-9), distanceM: 5000);
        _passages.RemoveAt(1);
        await StoreRecordAsync();

        var run = (await Processor().RunAsync(Vessels.Nasha, apply: false, "tester", None)).Value;

        Assert.Equal(0.5, run.Stats.MilesSailedNm);
    }

    [Fact]
    public async Task ARecordTheSettingsOrSegmentsHaveMovedOnFromCountsNothingJustLikeThePublicPage()
    {
        await SeedPairAsync("x", _now.AddDays(-10));
        await StoreRecordAsync(delayHours: 48);

        var run = (await Processor(delayHours: 24).RunAsync(Vessels.Nasha, apply: false, "tester", None)).Value;

        Assert.Equal(0, run.Stats.MilesSailedNm);
    }

    [Fact]
    public async Task NoPublicRecordCountsNothing()
    {
        await _segments.UpsertAsync(Vessels.Nasha, [LifetimeStatsCalculatorFacts.Seg(_now.AddDays(-10), _now.AddDays(-10).AddMinutes(10), 1000) with { SplitterVersion = new SegmentOptions().SplitterVersion }], None);

        var run = (await Processor().RunAsync(Vessels.Nasha, apply: false, "tester", None)).Value;

        Assert.Equal(0, run.Stats.MilesSailedNm);
    }

    [Fact]
    public async Task TheMilesOfPassagesTheRecordCapDroppedStillCount()
    {
        await SeedPairAsync("x", _now.AddDays(-10));
        await StoreRecordAsync(droppedOldestM: 1852 * 3);

        var run = (await Processor().RunAsync(Vessels.Nasha, apply: false, "tester", None)).Value;

        Assert.Equal(3.5, run.Stats.MilesSailedNm);
    }

    [Fact]
    public async Task SegmentsOfAnotherSplitterVersionAreRefusedAndNothingIsWritten()
    {
        await SeedPairAsync("old", _now.AddDays(-10), version: "0;old");

        var run = await Processor().RunAsync(Vessels.Nasha, apply: true, "tester", None);

        Assert.Equal(ErrorKind.Conflict, run.Error!.Kind);
        Assert.Empty(_audit.Entries);
        Assert.Null((await _stats.GetAsync(Vessels.Nasha, None)).Value);
    }

    // Delay above 0: the start of the UTC day of (now minus the delay). Delay 0 (rules off): no cutoff, so now itself.
    [Theory]
    [InlineData(1, 12, 10)]
    [InlineData(1440, 12, 9)]
    [InlineData(1440, 0, 9)]
    [InlineData(2220, 12, 8)]
    [InlineData(4320, 12, 7)]
    [InlineData(4320, 0, 7)]
    public void ThePublicCutoffIsAlwaysAWholeUtcDayAtOrBeforeNowMinusTheDelay(int delayMinutes, int hour, int day)
    {
        var now = new DateTimeOffset(2026, 12, 10, hour, 34, 56, 789, TimeSpan.Zero);

        var cutoff = LifetimeStatsCalculator.PublicCutoff(now, TimeSpan.FromMinutes(delayMinutes));

        Assert.Equal(new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero), cutoff);
        Assert.True(cutoff <= now - TimeSpan.FromMinutes(delayMinutes));
    }

    [Fact]
    public void ADelayOfZeroHasNoCutoffSoEverythingPublishedUpToNowCounts()
    {
        var now = new DateTimeOffset(2026, 12, 10, 12, 34, 56, 789, TimeSpan.Zero);

        Assert.Equal(now, LifetimeStatsCalculator.PublicCutoff(now, TimeSpan.Zero));
    }

    [Fact]
    public async Task TheStoredRecordCarriesNoTimeFinerThanADay()
    {
        await SeedPairAsync("x", _now.AddDays(-10));

        await Processor().RunAsync(Vessels.Nasha, apply: true, "tester", None);

        var stored = (await _stats.GetAsync(Vessels.Nasha, None)).Value!;
        Assert.Equal(TimeSpan.Zero, stored.ComputedThrough.TimeOfDay);
        Assert.Equal(TimeSpan.Zero, stored.ComputedThrough.Offset);
    }

    [Fact]
    public async Task ASmallerDelayCountsNewerGpsFixes()
    {
        // 20:00 the evening before now: past the 24 h day cutoff, inside the 0 h one.
        await SeedPairAsync("x", _now.AddHours(-16));

        await StoreRecordAsync(delayHours: 24);
        Assert.Equal(0, (await Processor(delayHours: 24).RunAsync(Vessels.Nasha, false, "tester", None)).Value.Stats.MilesSailedNm);
        await StoreRecordAsync(delayHours: 0);
        Assert.Equal(0.5, (await Processor(delayHours: 0).RunAsync(Vessels.Nasha, false, "tester", None)).Value.Stats.MilesSailedNm);
    }

    [Fact]
    public async Task ApplyWritesTheCallersActorIntoTheAuditEntry()
    {
        await Processor().RunAsync(Vessels.Nasha, apply: true, "owner:abc", None);

        Assert.Equal("owner:abc", Assert.Single(_audit.Entries).Actor);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task ApplyWithoutAnActorIsRefusedAndWritesNothing(string actor)
    {
        var run = await Processor().RunAsync(Vessels.Nasha, apply: true, actor, None);

        Assert.Equal(ErrorKind.Validation, run.Error!.Kind);
        Assert.Empty(_audit.Entries);
        Assert.Null((await _stats.GetAsync(Vessels.Nasha, None)).Value);
    }

    [Fact]
    public async Task TheVerbAuditsTheLocalUserLocally()
    {
        await Command().RunAsync(Vessels.Nasha, apply: true, None);

        Assert.Equal($"local:{Environment.UserName}", Assert.Single(_audit.Entries).Actor);
    }

    [Fact]
    public async Task TheVerbAuditsTheVerifiedOwnerOnProd()
    {
        var guard = await VerifiedGuardAsync("11111111-2222-3333-4444-555555555555");

        await Command(NashaEnvironment.Prod, guard).RunAsync(Vessels.Nasha, apply: true, None);

        Assert.Equal("owner:11111111-2222-3333-4444-555555555555", Assert.Single(_audit.Entries).Actor);
    }

    [Fact]
    public async Task OnProdWithoutAVerifiedSignInNothingIsWritten()
    {
        var result = await Command(NashaEnvironment.Prod).RunAsync(Vessels.Nasha, apply: true, None);

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Empty(_audit.Entries);
        Assert.Null((await _stats.GetAsync(Vessels.Nasha, None)).Value);
    }

    private async Task<ProductionGuard> VerifiedGuardAsync(string objectId)
    {
        var console = new FakeConsole(isInputInteractive: true, ProductionGuard.ConfirmationWord);
        var guard = new ProductionGuard(console, new FakeTokenCredential(objectId), Options.Create(new ProductionGuardOptions { OwnerObjectId = objectId }));
        Assert.True((await guard.ConfirmAsync(NashaEnvironment.Prod, writes: true, None)).IsSuccess);
        return guard;
    }

    [Fact]
    public async Task NothingBeforeTheConfiguredStartIsCounted()
    {
        var since = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await SeedPairAsync("old", since.AddMinutes(-20));
        await SeedPairAsync("new", since.AddDays(5));
        _passages.RemoveAt(0);
        await StoreRecordAsync();

        var run = (await Processor(since: since).RunAsync(Vessels.Nasha, false, "tester", None)).Value;

        Assert.Equal((0.5, since), (run.Stats.MilesSailedNm, run.Stats.Since));
    }

    [Fact]
    public async Task LegsSpreadOverYearsAreAllCounted()
    {
        for (var legIdx = 0; legIdx < 8; legIdx++)
        {
            await SeedPairAsync($"w{legIdx}", _now.AddDays(-400 + 45 * legIdx));
        }

        var run = (await Processor(since: _now.AddDays(-401)).RunAsync(Vessels.Nasha, false, "tester", None)).Value;

        Assert.Equal((8, 4.3), (run.LegsRead, run.Stats.MilesSailedNm));
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundAndNothingIsWritten()
    {
        var run = await Processor().RunAsync("atlantis", apply: true, "tester", None);

        Assert.Equal(ErrorKind.NotFound, run.Error!.Kind);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task AFailedAuditAppendFailsTheRunLoudly()
    {
        var processor = new LifetimeStatsProcessor(
            _gpsFixes, _segments, _stats, _published, new ThrowingAudit(), new TestOptionsMonitor<PublicTrackingOptions>(new PublicTrackingOptions()), new TestOptionsMonitor<LifetimeStatsOptions>(new LifetimeStatsOptions()), new TestOptionsMonitor<SegmentOptions>(new SegmentOptions()), new SettingsReader(new InMemorySettingsStore(), _time), _time);

        await Assert.ThrowsAsync<InvalidOperationException>(() => processor.RunAsync(Vessels.Nasha, apply: true, "tester", None));
    }

    [Fact]
    public async Task TheVerbPrintsAggregatesTheCutoffAndTheRecordId()
    {
        await SeedPairAsync("x", _now.AddDays(-10));
        var command = Command();

        var result = await command.RunAsync(Vessels.Nasha, apply: true, None);

        var output = _console.OutWriter.ToString();
        Assert.True(result.IsSuccess);
        Assert.Contains("Miles sailed: 0.5 nm (published-passages-1)", output, StringComparison.Ordinal);
        Assert.Contains("Passages: 0 (pending)", output, StringComparison.Ordinal);
        Assert.Contains("Countries visited: 0 (pending)", output, StringComparison.Ordinal);
        Assert.Contains("through the cutoff 2026-12-09T00:00:00Z; 1 stored leg(s) read.", output, StringComparison.Ordinal);
        Assert.Contains("Record: lifetime-stats:nasha", output, StringComparison.Ordinal);
        Assert.Contains("the record was written with new numbers", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVerbSaysWhenTheSegmentsWereBuiltThroughAndWarnsWhenTheyAreOlderThanTheNewestGpsFix()
    {
        await SeedPairAsync("x", _now.AddDays(-10));
        await _gpsFixes.WriteAsync([MakeGpsFix("late", _now.AddDays(-2), 0)], None);

        await Command().RunAsync(Vessels.Nasha, apply: false, None);

        var output = _console.OutWriter.ToString();
        Assert.Contains("Segments last built through 2026-11-30 12:10 UTC.", output, StringComparison.Ordinal);
        Assert.Contains("Warning: the segments are older than the newest GPS fix. Run NashaApp tracking process first", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVerbDoesNotWarnWhenTheSegmentsReachTheNewestGpsFix()
    {
        await SeedPairAsync("x", _now.AddDays(-10));
        await _gpsFixes.WriteAsync([MakeGpsFix("end", _now.AddDays(-10).AddMinutes(10), 0)], None);

        await Command().RunAsync(Vessels.Nasha, apply: false, None);

        Assert.DoesNotContain("Warning", _console.OutWriter.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVerbDryRunSaysNothingWasWritten()
    {
        var command = Command();

        await command.RunAsync(Vessels.Nasha, apply: false, None);

        Assert.Contains("Dry run: nothing was written", _console.OutWriter.ToString(), StringComparison.Ordinal);
        Assert.Null((await _stats.GetAsync(Vessels.Nasha, None)).Value);
    }

    private sealed class ThrowingAudit : IAuditLog
    {
        public Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken) => throw new InvalidOperationException("audit store down");
    }
}

public sealed class PublicOptionsFacts
{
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
        var result = new PublicTrackingOptionsValidator().Validate(null, new PublicTrackingOptions { DelayMinutes = hours });

        Assert.Equal(valid, result.Succeeded);
    }

    [Fact]
    public void TheDefaultsAre24HoursAndTheStartOf2025UtcAndAreBoundFromConfiguration()
    {
        Assert.Equal(1440, new PublicTrackingOptions().DelayMinutes);
        Assert.Equal(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new LifetimeStatsOptions().Since);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Nasha:Public:DelayMinutes"] = "2880", ["Nasha:Stats:Since"] = "2025-03-01T00:00:00Z" })
            .Build();
        var provider = new ServiceCollection().AddNashaLib(configuration).BuildServiceProvider();

        Assert.Equal(2880, provider.GetRequiredService<IOptions<PublicTrackingOptions>>().Value.DelayMinutes);
        Assert.Equal(new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero), provider.GetRequiredService<IOptions<LifetimeStatsOptions>>().Value.Since);
    }

    [Fact]
    public void ABadDelayStopsStartup()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Nasha:Public:DelayMinutes"] = "-5" })
            .Build();
        var provider = new ServiceCollection().AddNashaLib(configuration).BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<PublicTrackingOptions>>().Value);
    }

    [Fact]
    public void ASinceWithALocalOffsetOrBefore1970IsRefused()
    {
        var validator = new LifetimeStatsOptionsValidator();

        Assert.True(validator.Validate(null, new LifetimeStatsOptions()).Succeeded);
        Assert.False(validator.Validate(null, new LifetimeStatsOptions { Since = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.FromHours(2)) }).Succeeded);
        Assert.False(validator.Validate(null, new LifetimeStatsOptions { Since = new DateTimeOffset(1969, 1, 1, 0, 0, 0, TimeSpan.Zero) }).Succeeded);
    }
}
