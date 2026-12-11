/*
 * Module Name
 *
 *      LifetimeStatsProcessorFacts.cs
 *
 * Abstract
 *
 *      The processor and the "tracking stats" verb (L9, S3): the delay cutoff, dry run versus apply, running twice,
 *      the audit entry and the options. Positions are synthetic points along a line.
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
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class LifetimeStatsProcessorFacts
{
    private const double MetresPerDegree = 6_371_008.8 * Math.PI / 180;

    private static readonly DateTimeOffset _now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryFixStore _fixes = new();

    private readonly InMemoryLifetimeStatsStore _stats = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeTimeProvider _time = new(_now);

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private LifetimeStatsProcessor Processor(int delayHours = 24, DateTimeOffset? since = null) => new(
        _fixes,
        _stats,
        _audit,
        new TestOptionsMonitor<PublicTrackingOptions>(new PublicTrackingOptions { DelayHours = delayHours }),
        new TestOptionsMonitor<LifetimeStatsOptions>(new LifetimeStatsOptions { Since = since ?? LifetimeStatsOptions.DefaultSince }),
        _time);

    private static PositionFix Fix(string id, DateTimeOffset time, double metresNorth) =>
        new(Vessels.Nasha, "test", FixSourceKind.Import, id, time, metresNorth / MetresPerDegree, 0, true);

    // Two fixes ten minutes apart, 1 km apart, the first at start.
    private async Task SeedPairAsync(string id, DateTimeOffset start, double firstMetres = 0) =>
        await _fixes.WriteAsync([Fix($"{id}a", start, firstMetres), Fix($"{id}b", start.AddMinutes(10), firstMetres + 1000)], None);

    [Fact]
    public async Task ADryRunComputesButStoresAndAuditsNothing()
    {
        await SeedPairAsync("x", _now.AddDays(-10));

        var run = (await Processor().RunAsync(Vessels.Nasha, apply: false, None)).Value;

        Assert.Equal((0.5, false, "lifetime-stats:nasha"), (run.Stats.MilesSailedNm, run.Applied, run.RecordId));
        Assert.Null((await _stats.GetAsync(Vessels.Nasha, None)).Value);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ApplyStoresTheRecordAndWritesOneAuditEntryOfFieldNamesOnly()
    {
        await SeedPairAsync("x", _now.AddDays(-10));

        var run = (await Processor().RunAsync(Vessels.Nasha, apply: true, None)).Value;

        Assert.True(run.Applied);
        Assert.Equal(0.5, (await _stats.GetAsync(Vessels.Nasha, None)).Value!.MilesSailedNm);
        var entry = Assert.Single(_audit.Entries);
        Assert.Equal((AuditActions.StatsLifetimeCompute, "lifetime-stats:nasha", Vessels.Nasha), (entry.Action, entry.TargetId, entry.VesselId));
        Assert.Contains(LifetimeCounters.MilesSailed, entry.ChangedFields);
    }

    [Fact]
    public async Task RunningTwiceWithTheSameFixesChangesNothingButTheComputedTimes()
    {
        await SeedPairAsync("x", _now.AddDays(-10));
        var first = (await Processor().RunAsync(Vessels.Nasha, apply: true, None)).Value;

        _time.Advance(TimeSpan.FromMinutes(5));
        var second = (await Processor().RunAsync(Vessels.Nasha, apply: true, None)).Value;

        Assert.True(first.Changed);
        Assert.False(second.Changed);
        Assert.Equal(first.Stats.MilesSailedNm, second.Stats.MilesSailedNm);
        Assert.Equal(first.Stats.Sources, second.Stats.Sources);
        Assert.Equal(first.Stats.ComputedAt.AddMinutes(5), second.Stats.ComputedAt);
        Assert.Empty(_audit.Entries.Last().ChangedFields);
    }

    [Fact]
    public async Task OnlyFixesAtLeastTheDelayOldAreCounted()
    {
        // The first pair ends 24 h and 1 ms ago, the second pair's later fix is exactly 24 h old, the third's later fix is fresher.
        await _fixes.WriteAsync([Fix("a", _now.AddHours(-24).AddMinutes(-10), 0), Fix("b", _now.AddHours(-24), 1000)], None);
        await _fixes.WriteAsync([Fix("c", _now.AddHours(-24).AddMilliseconds(1), 2000)], None);

        var run = (await Processor(delayHours: 24).RunAsync(Vessels.Nasha, apply: false, None)).Value;

        // 0.5 nm is the one km between a and b; c is a millisecond too fresh and would add another.
        Assert.Equal((0.5, 2), (run.Stats.MilesSailedNm, run.FixesRead));
        Assert.Equal(_now.AddHours(-24), run.Stats.ComputedThrough);
    }

    [Fact]
    public async Task ASmallerDelayCountsNewerFixes()
    {
        await SeedPairAsync("x", _now.AddHours(-3));

        Assert.Equal(0, (await Processor(delayHours: 24).RunAsync(Vessels.Nasha, false, None)).Value.Stats.MilesSailedNm);
        Assert.Equal(0.5, (await Processor(delayHours: 0).RunAsync(Vessels.Nasha, false, None)).Value.Stats.MilesSailedNm);
    }

    [Fact]
    public async Task NothingBeforeTheConfiguredStartIsCounted()
    {
        var since = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await SeedPairAsync("old", since.AddMinutes(-20), 0);
        await SeedPairAsync("new", since.AddDays(5), 50_000);

        var run = (await Processor(since: since).RunAsync(Vessels.Nasha, false, None)).Value;

        Assert.Equal((0.5, since), (run.Stats.MilesSailedNm, run.Stats.Since));
    }

    [Fact]
    public async Task FixesSpreadOverSeveralReadWindowsAreAllCounted()
    {
        for (var legIdx = 0; legIdx < 8; legIdx++)
        {
            await SeedPairAsync($"w{legIdx}", _now.AddDays(-400 + 45 * legIdx), 1000.0 * legIdx * 10);
        }

        var run = (await Processor(since: _now.AddDays(-401)).RunAsync(Vessels.Nasha, false, None)).Value;

        Assert.Equal((16, 4.3), (run.FixesRead, run.Stats.MilesSailedNm));
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundAndNothingIsWritten()
    {
        var run = await Processor().RunAsync("atlantis", apply: true, None);

        Assert.Equal(ErrorKind.NotFound, run.Error!.Kind);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task AFailedAuditAppendFailsTheRunLoudly()
    {
        var processor = new LifetimeStatsProcessor(
            _fixes, _stats, new ThrowingAudit(), new TestOptionsMonitor<PublicTrackingOptions>(new PublicTrackingOptions()), new TestOptionsMonitor<LifetimeStatsOptions>(new LifetimeStatsOptions()), _time);

        await Assert.ThrowsAsync<InvalidOperationException>(() => processor.RunAsync(Vessels.Nasha, apply: true, None));
    }

    [Fact]
    public async Task TheVerbPrintsAggregatesTheCutoffAndTheRecordId()
    {
        await SeedPairAsync("x", _now.AddDays(-10));
        var command = new StatsCommand(Processor(), _console);

        var result = await command.RunAsync(Vessels.Nasha, apply: true, None);

        var output = _console.OutWriter.ToString();
        Assert.True(result.IsSuccess);
        Assert.Contains("Miles sailed: 0.5 nm (gap-legs-0)", output, StringComparison.Ordinal);
        Assert.Contains("Passages: 0 (pending)", output, StringComparison.Ordinal);
        Assert.Contains("Countries visited: 0 (pending)", output, StringComparison.Ordinal);
        Assert.Contains("through the cutoff 2026-12-09T12:00:00Z; 2 fix(es) read.", output, StringComparison.Ordinal);
        Assert.Contains("Record: lifetime-stats:nasha", output, StringComparison.Ordinal);
        Assert.Contains("the record was written with new numbers", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVerbDryRunSaysNothingWasWritten()
    {
        var command = new StatsCommand(Processor(), _console);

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
    [InlineData(0, false)]
    [InlineData(23, false)]
    [InlineData(24, true)]
    [InlineData(PublicTrackingOptions.MaxDelayHours, true)]
    [InlineData(-1, false)]
    [InlineData(PublicTrackingOptions.MaxDelayHours + 1, false)]
    public void TheDelayIsValidatedAtTheEdges(int hours, bool valid)
    {
        var result = new PublicTrackingOptionsValidator().Validate(null, new PublicTrackingOptions { DelayHours = hours });

        Assert.Equal(valid, result.Succeeded);
    }

    [Fact]
    public void TheDefaultsAre24HoursAndTheStartOf2025UtcAndAreBoundFromConfiguration()
    {
        Assert.Equal(24, new PublicTrackingOptions().DelayHours);
        Assert.Equal(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new LifetimeStatsOptions().Since);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Nasha:Public:DelayHours"] = "48", ["Nasha:Stats:Since"] = "2025-03-01T00:00:00Z" })
            .Build();
        var provider = new ServiceCollection().AddNashaLib(configuration).BuildServiceProvider();

        Assert.Equal(48, provider.GetRequiredService<IOptions<PublicTrackingOptions>>().Value.DelayHours);
        Assert.Equal(new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero), provider.GetRequiredService<IOptions<LifetimeStatsOptions>>().Value.Since);
    }

    [Fact]
    public void ABadDelayStopsStartup()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Nasha:Public:DelayHours"] = "-5" })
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
