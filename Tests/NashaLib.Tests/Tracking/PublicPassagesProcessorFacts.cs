/*
 * Module Name
 *
 *      PublicPassagesProcessorFacts.cs
 *
 * Abstract
 *
 *      The processor and the verb (S3, S4, S9): a dry run writes nothing, an apply stores one record and audits field names
 *      only, the newest fix (not the clock) is the reference, the verb prints counts and no position or zone name, and the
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

    private readonly InMemoryFixStore _fixes = new();

    private readonly InMemoryPublicPassagesStore _store = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeTimeProvider _time = new(_now);

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private PublicPassagesProcessor Processor(PublicTrackingOptions? options = null) => new(
        _fixes,
        _store,
        _audit,
        new TestOptionsMonitor<PublicTrackingOptions>(options ?? new PublicTrackingOptions()),
        new TestOptionsMonitor<LifetimeStatsOptions>(new LifetimeStatsOptions { Since = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) }),
        new SettingsReader(new InMemorySettingsStore(), _time),
        _time);

    private static PositionFix Fix(string id, DateTimeOffset time, double lat, double lon) =>
        new(Vessels.Nasha, "test", FixSourceKind.Import, id, time, lat, lon, true);

    // Three legs a few days apart in the open ocean: the latest is the third.
    private async Task SeedAsync()
    {
        var fixes = new List<PositionFix>();
        for (var legIdx = 0; legIdx < 3; legIdx++)
        {
            for (var stepIdx = 0; stepIdx < 4; stepIdx++)
            {
                fixes.Add(Fix($"l{legIdx}s{stepIdx}", _now.AddDays(-20 + legIdx * 3).AddHours(stepIdx), stepIdx * 0.05, -30 + legIdx * 3));
            }
        }

        await _fixes.WriteAsync(fixes, None);
    }

    [Fact]
    public async Task ADryRunComputesButStoresAndAuditsNothing()
    {
        await SeedAsync();

        var run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal((2, false, "public-passages:nasha"), (run.Record.Passages.Count, run.Applied, run.RecordId));
        Assert.Null((await _store.GetAsync(Vessels.Nasha, None)).Value);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ApplyStoresTheRecordAndWritesOneAuditEntryWithNoCountsOrPositions()
    {
        await SeedAsync();

        var run = (await Processor().RunAsync(Vessels.Nasha, _apply, None)).Value;

        Assert.Equal(2, (await _store.GetAsync(Vessels.Nasha, None)).Value!.Passages.Count);
        var entry = Assert.Single(_audit.Entries);
        Assert.Equal((AuditActions.PublicPassagesCompute, "public-passages:nasha", Vessels.Nasha), (entry.Action, entry.TargetId, entry.VesselId));
        Assert.Equal(["passages"], entry.ChangedFields);
        Assert.True(run.Changed);
    }

    [Fact]
    public async Task RunningTwiceWithTheSameFixesChangesNothingButTheComputedTimes()
    {
        await SeedAsync();
        await Processor().RunAsync(Vessels.Nasha, _apply, None);

        _time.Advance(TimeSpan.FromMinutes(5));
        var second = (await Processor().RunAsync(Vessels.Nasha, _apply, None)).Value;

        Assert.False(second.Changed);
        Assert.Empty(_audit.Entries.Last().ChangedFields);
    }

    [Fact]
    public async Task TheNewestFixNotTheClockIsTheReferenceForTheHoldBack()
    {
        await SeedAsync();
        // The feed went quiet 17 months ago: the clock is far ahead, the newest fix is still the reference.
        _time.Advance(TimeSpan.FromDays(500));

        var run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        Assert.Equal(2, run.Record.Passages.Count);
        Assert.Equal(1, run.Counts.WithheldLatest);
    }

    [Fact]
    public async Task APrivacyZoneFromConfigurationTrimsTheStoredPassages()
    {
        await SeedAsync();
        var zoned = new PublicTrackingOptions { PrivacyZones = [new PrivacyZoneOptions { Name = "Sample zone", Lat = 0.0, Lon = -30, RadiusNm = 100 }] };

        var run = (await Processor(zoned).RunAsync(Vessels.Nasha, _apply, None)).Value;

        Assert.Single(run.Record.Passages);
        Assert.True(run.Counts.ZoneFixesRemoved > 0);
    }

    private static PublicTrackingOptions OneZone() =>
        new() { PrivacyZones = [new PrivacyZoneOptions { Name = "Sample zone", Lat = 40, Lon = 40, RadiusNm = 5 }] };

    [Fact]
    public async Task ApplyIsRefusedWithNoZonesAndNothingIsWritten()
    {
        await SeedAsync();

        var run = await Processor().RunAsync(Vessels.Nasha, new PublicPassagesRunOptions { Apply = true }, None);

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

        var withZone = await Processor(OneZone()).RunAsync(Vessels.Nasha, new PublicPassagesRunOptions { Apply = true }, None);
        var withFlag = await Processor().RunAsync(Vessels.Nasha, new PublicPassagesRunOptions { Apply = true, AllowNoZones = true }, None);

        Assert.True(withZone.IsSuccess);
        Assert.True(withFlag.IsSuccess);
        Assert.Equal(2, _audit.Entries.Count);
    }

    [Fact]
    public async Task ADryRunWorksWithNoZonesAndTheVerbWarnsInCountsOnly()
    {
        await SeedAsync();
        var command = new PublicCommand(Processor(), _console);

        var result = await command.RunAsync(Vessels.Nasha, _dry, None);

        var output = _console.OutWriter.ToString();
        Assert.True(result.IsSuccess);
        Assert.Contains("Warning: no privacy zones are configured", output, StringComparison.Ordinal);
        Assert.DoesNotContain("2026-", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVerbRefusesAnApplyWithNoZonesWithoutTheFlagAndNeverWarnsWhenAZoneIsSet()
    {
        await SeedAsync();

        var refused = await new PublicCommand(Processor(), _console).RunAsync(Vessels.Nasha, new PublicPassagesRunOptions { Apply = true }, None);
        var quiet = new FakeConsole(isInputInteractive: false);
        await new PublicCommand(Processor(OneZone()), quiet).RunAsync(Vessels.Nasha, _dry, None);

        Assert.True(refused.IsFailure);
        Assert.DoesNotContain("Warning", quiet.OutWriter.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheProcessorPassesTheClockSoAFutureDatedFixIsIgnoredAsTimeAndStillHoldsLegsBack()
    {
        await SeedAsync();
        // 20 hours ahead of the clock, at the spot where the first seeded leg ended: a fast tracker clock.
        await _fixes.WriteAsync([Fix("future", _now.AddHours(20), 0.15, -30)], None);

        var run = (await Processor().RunAsync(Vessels.Nasha, _dry, None)).Value;

        // Without Now in the request the builder would count it as the newest fix and as a leg point instead.
        Assert.Equal(1, run.Counts.IgnoredFutureFixes);
        Assert.Single(run.Record.Passages);
        Assert.Equal(2, run.Counts.WithheldLatest + run.Counts.WithheldNearLatestFix);
    }

    [Fact]
    public async Task TheStoredRecordCarriesTheStampOfTheOptionsItWasBuiltWith()
    {
        await SeedAsync();
        var options = OneZone();
        options.HoldBackNm = 40;

        await Processor(options).RunAsync(Vessels.Nasha, _apply, None);

        var stored = (await _store.GetAsync(Vessels.Nasha, None)).Value!;
        Assert.Equal(PublicPassagesStamp.Of(options), stored.Stamp);
        Assert.Equal((24, 40), (stored.Stamp!.DelayHours, stored.Stamp.HoldBackNm));
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundAndNothingIsWritten()
    {
        var run = await Processor().RunAsync("atlantis", _apply, None);

        Assert.Equal(ErrorKind.NotFound, run.Error!.Kind);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task AFailedAuditAppendFailsTheRunLoudly()
    {
        var processor = new PublicPassagesProcessor(
            _fixes, _store, new ThrowingAudit(), new TestOptionsMonitor<PublicTrackingOptions>(new PublicTrackingOptions()), new TestOptionsMonitor<LifetimeStatsOptions>(new LifetimeStatsOptions()), new SettingsReader(new InMemorySettingsStore(), _time), _time);

        await Assert.ThrowsAsync<InvalidOperationException>(() => processor.RunAsync(Vessels.Nasha, _apply, None));
    }

    [Fact]
    public async Task TheVerbPrintsCountsOnlyNoPositionNoTimeAndNoZoneName()
    {
        await SeedAsync();
        var zoned = new PublicTrackingOptions { PrivacyZones = [new PrivacyZoneOptions { Name = "Secret place", Lat = 0.0, Lon = -30, RadiusNm = 100 }] };
        var command = new PublicCommand(Processor(zoned), _console);

        var result = await command.RunAsync(Vessels.Nasha, _apply, None);

        var output = _console.OutWriter.ToString();
        Assert.True(result.IsSuccess);
        Assert.Contains("Public passages: 1", output, StringComparison.Ordinal);
        Assert.Contains("Withheld: 1 latest leg", output, StringComparison.Ordinal);
        Assert.Contains("Privacy zones:", output, StringComparison.Ordinal);
        Assert.Contains("Record: public-passages:nasha", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", output, StringComparison.Ordinal);
        Assert.DoesNotContain("2026-", output, StringComparison.Ordinal);
        Assert.DoesNotContain("-30", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVerbDryRunSaysNothingWasWritten()
    {
        var command = new PublicCommand(Processor(), _console);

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
    [InlineData(0, false)]
    [InlineData(23, false)]
    [InlineData(24, true)]
    [InlineData(PublicTrackingOptions.MaxDelayHours, true)]
    [InlineData(PublicTrackingOptions.MaxDelayHours + 1, false)]
    public void TheDelayFloorIs24Hours(int hours, bool valid)
    {
        Assert.Equal(valid, Valid(new PublicTrackingOptions { DelayHours = hours }));
    }

    [Fact]
    public void TheDefaultsAre25NmAndNoZones()
    {
        var options = new PublicTrackingOptions();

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
        var many = Enumerable.Range(0, PublicTrackingOptions.MaxPrivacyZones + 1).Select(zoneIdx => Zone($"z{zoneIdx}")).ToList();
        Assert.False(Valid(new PublicTrackingOptions { PrivacyZones = many }));
        Assert.True(Valid(new PublicTrackingOptions { PrivacyZones = [.. many.Take(PublicTrackingOptions.MaxPrivacyZones)] }));
    }

    [Fact]
    public void ValidationMessagesNameTheIndexNeverTheZoneNameOrPosition()
    {
        var result = new PublicTrackingOptionsValidator().Validate(null, new PublicTrackingOptions { PrivacyZones = [Zone("Secret place", lat: 95)] });

        var message = string.Join(' ', result.Failures!);
        Assert.Contains("PrivacyZones:0:Lat", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", message, StringComparison.Ordinal);
        Assert.DoesNotContain("95", message, StringComparison.Ordinal);
    }

    [Fact]
    public void ZonesAndTheHoldBackAreBoundFromConfigurationAndABadOneStopsStartup()
    {
        var good = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Nasha:Public:HoldBackNm"] = "40",
            ["Nasha:Public:PrivacyZones:0:Name"] = "Sample zone",
            ["Nasha:Public:PrivacyZones:0:Lat"] = "1.5",
            ["Nasha:Public:PrivacyZones:0:Lon"] = "-2.5",
        }).Build();
        var bad = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Nasha:Public:HoldBackNm"] = "900" }).Build();

        var options = new ServiceCollection().AddNashaLib(good).BuildServiceProvider().GetRequiredService<IOptions<PublicTrackingOptions>>().Value;

        Assert.Equal(40, options.HoldBackNm);
        var zone = Assert.Single(options.PrivacyZones);
        Assert.Equal((1.5, -2.5, 25), (zone.Lat, zone.Lon, zone.RadiusNm));
        Assert.Throws<OptionsValidationException>(() => new ServiceCollection().AddNashaLib(bad).BuildServiceProvider().GetRequiredService<IOptions<PublicTrackingOptions>>().Value);
    }
}
