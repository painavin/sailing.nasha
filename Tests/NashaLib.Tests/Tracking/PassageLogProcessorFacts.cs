// The segment processor, its verb and its options (D0, D1): dry run, apply, rerun, rebuild, audit and validation. Positions are synthetic.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using NashaLib.Common;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

public sealed class PassageLogProcessorFacts
{
    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly InMemorySegmentStore _segments = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private PassageLogProcessor Processor(SegmentOptions? options = null, IAuditLog? audit = null) => new(
        _gpsFixes,
        _segments,
        new LegStaySplitter(),
        audit ?? _audit,
        new TestOptionsMonitor<SegmentOptions>(options ?? new SegmentOptions { BoatTimeZone = "UTC" }),
        TimeProvider.System);

    private async Task SeedAsync()
    {
        // Two stays and the leg between them, over two UTC days, so the windowed read crosses a day boundary.
        var track = new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320);
        await _gpsFixes.WriteAsync(track.GpsFixes, None);
    }

    [Fact]
    public async Task ADryRunWorksOutThePlanAndWritesAndAuditsNothing()
    {
        await SeedAsync();

        var run = (await Processor().RunAsync(new SegmentRunRequest(Vessels.Nasha), None)).Value;

        Assert.False(run.Applied);
        Assert.Equal((1, 2), (run.Split.Legs, run.Split.Stays));
        Assert.Equal(new SegmentWriteCounts(3, 0, 0), run.Written);
        Assert.Empty((await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ApplyStoresTheSegmentsAndAuditsFieldNamesOnly()
    {
        await SeedAsync();

        var run = (await Processor().RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None)).Value;

        Assert.Equal(3, (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value.Count);
        Assert.Equal(new SegmentWriteCounts(3, 0, 0), run.Written);
        var entry = Assert.Single(_audit.Entries);
        Assert.Equal((AuditActions.TrackingSegmentsCompute, "segments:nasha", Vessels.Nasha), (entry.Action, entry.TargetId, entry.VesselId));
        Assert.Equal(["created"], entry.ChangedFields);
    }

    [Fact]
    public async Task RunningTwiceChangesNothing()
    {
        await SeedAsync();
        await Processor().RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None);
        var before = (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value;

        var second = (await Processor().RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None)).Value;

        Assert.Equal(new SegmentWriteCounts(0, 0, 3), second.Written);
        Assert.Equal(0, second.Removed);
        Assert.Equal(before, (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
        Assert.Empty(_audit.Entries.Last().ChangedFields);
    }

    [Fact]
    public async Task ANewGpsFixExtendsTheOpenSegmentWithoutDuplicatingIt()
    {
        await SeedAsync();
        await Processor().RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None);
        var track = new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1560);
        await _gpsFixes.WriteAsync(track.GpsFixes, None);

        var run = (await Processor().RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None)).Value;

        Assert.Equal(new SegmentWriteCounts(0, 1, 2), run.Written);
        Assert.Equal(3, (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value.Count);
    }

    [Fact]
    public async Task ANewSplitterVersionNeedsRebuildAndThenReplacesTheOldOutputCleanly()
    {
        await SeedAsync();
        await Processor().RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None);
        var changed = new SegmentOptions { BoatTimeZone = "UTC", MinLegGpsFixes = 30 };

        var dry = (await Processor(changed).RunAsync(new SegmentRunRequest(Vessels.Nasha), None)).Value;
        var refused = await Processor(changed).RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None);

        Assert.Equal(0, dry.Removed);
        Assert.Equal(ErrorKind.Conflict, refused.Error!.Kind);

        // Same starts keep their ids (overwritten); any other old segment is removed.
        var rebuilt = (await Processor(changed).RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true, Rebuild = true }, None)).Value;
        var stored = (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value;

        Assert.Equal(rebuilt.Split.Segments.Count, stored.Count);
        Assert.All(stored, segment => Assert.Equal(changed.SplitterVersion, segment.SplitterVersion));
    }

    [Fact]
    public async Task GpsFixesRemovedFromTheStoreRemoveTheirSameVersionSegments()
    {
        await SeedAsync();
        await Processor().RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None);
        await _gpsFixes.DeleteVesselAsync(Vessels.Nasha, None);
        await _gpsFixes.WriteAsync(new SyntheticTrack().Start().Stay(840).GpsFixes, None);

        var run = (await Processor().RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None)).Value;

        Assert.Equal(2, run.Removed);
        Assert.Single((await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
    }

    [Fact]
    public async Task AnEmptyStoreGivesNoSegments()
    {
        var run = (await Processor().RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None)).Value;

        Assert.Empty(run.Split.Segments);
        Assert.Equal(0, run.Split.GpsFixesRead);
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFound()
    {
        var run = await Processor().RunAsync(new SegmentRunRequest("nope"), None);

        Assert.Equal(ErrorKind.NotFound, run.Error!.Kind);
    }

    [Fact]
    public async Task AFailedAuditAppendFailsTheRunLoudly()
    {
        await SeedAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Processor(audit: new ThrowingAudit()).RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None));
    }

    [Fact]
    public async Task TheVerbPrintsCountsDurationsAndTookButNeverAPosition()
    {
        await SeedAsync();
        var command = new ProcessCommand(Processor(), _console);

        var result = await command.RunAsync(new SegmentRunRequest(Vessels.Nasha) { Apply = true }, None);

        var output = _console.OutWriter.ToString();
        Assert.True(result.IsSuccess);
        Assert.Contains("GPS fixes read: ", output, StringComparison.Ordinal);
        Assert.Contains("Legs: 1; Stays: 2; gaps: 0", output, StringComparison.Ordinal);
        Assert.Contains("Longest segment: ", output, StringComparison.Ordinal);
        Assert.Contains("Took ", output, StringComparison.Ordinal);
        Assert.DoesNotContain("1.0", output, StringComparison.Ordinal);
    }

    private sealed class ThrowingAudit : IAuditLog
    {
        public Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken) => throw new InvalidOperationException("audit store down");
    }
}

public sealed class SegmentOptionsFacts
{
    [Fact]
    public void TheDefaultsAreTheDecidedOnes()
    {
        var options = new SegmentOptions();

        Assert.Equal((400.0, 30, 0.5, 10, 1.0, 20.0), (options.StayDiameterM, options.StayMinMinutes, options.MovingSpeedKn, options.MovingMinutes, options.GapHours, options.MaxPlausibleSpeedKn));
        Assert.True(new SegmentOptionsValidator().Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("StayDiameterM", 49.9, false)]
    [InlineData("StayDiameterM", 50, true)]
    [InlineData("StayDiameterM", 2000, true)]
    [InlineData("StayDiameterM", 2000.1, false)]
    [InlineData("GapHours", 0.25, true)]
    [InlineData("GapHours", 0.24, false)]
    [InlineData("GapHours", 72.1, false)]
    [InlineData("MovingSpeedKn", 0, false)]
    [InlineData("MovingSpeedKn", double.NaN, false)]
    [InlineData("MaxPlausibleSpeedKn", 4.9, false)]
    [InlineData("MaxPlausibleSpeedKn", 100, true)]
    public void EachThresholdIsValidatedAtItsEdges(string field, double value, bool valid)
    {
        var options = new SegmentOptions();
        typeof(SegmentOptions).GetProperty(field)!.SetValue(options, value);

        Assert.Equal(valid, new SegmentOptionsValidator().Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("StayMinMinutes", 4, false)]
    [InlineData("StayMinMinutes", 720, true)]
    [InlineData("StayMinMinutes", 721, false)]
    [InlineData("MovingMinutes", 0, false)]
    [InlineData("MovingMinutes", 60, true)]
    public void TheMinuteThresholdsAreValidatedAtTheirEdges(string field, int value, bool valid)
    {
        var options = new SegmentOptions();
        typeof(SegmentOptions).GetProperty(field)!.SetValue(options, value);

        Assert.Equal(valid, new SegmentOptionsValidator().Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("MinLegGpsFixes", 1, false)]
    [InlineData("MinLegGpsFixes", 2, true)]
    [InlineData("MinLegGpsFixes", 20, true)]
    [InlineData("MinLegGpsFixes", 21, false)]
    [InlineData("ApiRangeDays", 0, false)]
    [InlineData("ApiRangeDays", 31, true)]
    [InlineData("ApiMaxRangeDays", 29, false)]
    [InlineData("ApiMaxSegments", 99, false)]
    [InlineData("ApiMaxSegments", 20000, true)]
    [InlineData("ApiMaxSegments", 20001, false)]
    public void TheCountAndRangeThresholdsAreValidatedAtTheirEdges(string field, int value, bool valid)
    {
        var options = new SegmentOptions();
        typeof(SegmentOptions).GetProperty(field)!.SetValue(options, value);

        Assert.Equal(valid, new SegmentOptionsValidator().Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("America/New_York", true)]
    [InlineData("UTC", true)]
    [InlineData("Mars/Olympus", false)]
    [InlineData("", false)]
    public void TheBoatTimeZoneMustBeARealZone(string zone, bool valid) =>
        Assert.Equal(valid, new SegmentOptionsValidator().Validate(null, new SegmentOptions { BoatTimeZone = zone }).Succeeded);

    [Fact]
    public void ConfigurationBindsAndABadValueStopsStartup()
    {
        var good = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Nasha:Tracking:Segments:GapHours"] = "1.5" }).Build();
        Assert.Equal(1.5, new ServiceCollection().AddNashaLib(good).BuildServiceProvider().GetRequiredService<IOptions<SegmentOptions>>().Value.GapHours);

        var bad = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Nasha:Tracking:Segments:GapHours"] = "0" }).Build();
        var provider = new ServiceCollection().AddNashaLib(bad).BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<SegmentOptions>>().Value);
    }
}
