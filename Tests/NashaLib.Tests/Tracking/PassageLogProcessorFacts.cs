/*
 * Module Name
 *
 *      PassageLogProcessorFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      The segment processor, its verb and its options (D0, gps-fix-processing
 *      section 5.3): dry run, apply, rerun, reprocess, audit and validation.
 *      Positions are synthetic.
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
using NashaLib.Common;
using NashaLib.Settings;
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

    private PassageLogProcessor Processor(
        SegmentOptions? options = null,
        IAuditLog? audit = null
    ) =>
        new(
            _gpsFixes,
            _segments,
            new LegStaySplitter(FakeZones.Always("UTC")),
            NoPositionCountries.Instance,
            audit ?? _audit,
            TestRules.Source(options, "UTC"),
            new SettingsReader(
                new InMemorySettingsStore(),
                TimeProvider.System
            ),
            TimeProvider.System
        );

    private async Task SeedAsync()
    {
        // Two stays and the leg between them, over two UTC days, so the
        // windowed read crosses a day boundary.
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320);
        await _gpsFixes.WriteAsync(track.GpsFixes, None);
    }

    [Fact]
    public async Task ADryRunWorksOutThePlanAndWritesAndAuditsNothing()
    {
        await SeedAsync();

        SegmentsRun run = (
            await Processor()
                .RunAsync(new SegmentRunRequest(Vessels.Nasha), None)
        ).Value;

        Assert.False(run.Applied);
        Assert.Equal((1, 2), (run.Split.Legs, run.Split.Stays));
        Assert.Equal(new SegmentWriteCounts(3, 0, 0), run.Written);
        Assert.Empty(
            (
                await _segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value
        );
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ApplyStoresTheSegmentsAndAuditsFieldNamesOnly()
    {
        await SeedAsync();

        SegmentsRun run = (
            await Processor()
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha) { Apply = true },
                    None
                )
        ).Value;

        Assert.Equal(
            3,
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value
                .Count
        );
        Assert.Equal(new SegmentWriteCounts(3, 0, 0), run.Written);
        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal(
            (
                AuditActions.TrackingSegmentsCompute,
                "segments:nasha",
                Vessels.Nasha
            ),
            (entry.Action, entry.TargetId, entry.VesselId)
        );
        Assert.Equal(["created"], entry.ChangedFields);
    }

    [Fact]
    public async Task RunningTwiceChangesNothingAndTheSecondRunSaysThereIsNothingToProcess()
    {
        await SeedAsync();
        await Processor()
            .RunAsync(
                new SegmentRunRequest(Vessels.Nasha) { Apply = true },
                None
            );
        IReadOnlyList<Segment> before = (
            await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value;
        int auditBefore = _audit.Entries.Count;

        SegmentsRun second = (
            await Processor()
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha) { Apply = true },
                    None
                )
        ).Value;

        Assert.True(second.NothingToProcess);
        Assert.Equal(new SegmentWriteCounts(0, 0, 0), second.Written);
        Assert.Equal(
            before,
            (
                await _segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value
        );
        Assert.Equal(auditBefore, _audit.Entries.Count);
    }

    [Fact]
    public async Task ANewGpsFixExtendsTheOpenSegmentWithoutDuplicatingIt()
    {
        await SeedAsync();
        await Processor()
            .RunAsync(
                new SegmentRunRequest(Vessels.Nasha) { Apply = true },
                None
            );
        SyntheticTrack track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1560);
        await _gpsFixes.WriteAsync(track.GpsFixes, None);

        SegmentsRun run = (
            await Processor()
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha) { Apply = true },
                    None
                )
        ).Value;

        Assert.Equal(new SegmentWriteCounts(0, 1, 0), run.Written);
        Assert.Equal(
            3,
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value
                .Count
        );
    }

    [Fact]
    public async Task AChangedThresholdAppliesForwardOnlySoOnlyAReprocessReplacesTheOldOutput()
    {
        await SeedAsync();
        await Processor()
            .RunAsync(
                new SegmentRunRequest(Vessels.Nasha) { Apply = true },
                None
            );
        SegmentOptions changed = new() { MinLegGpsFixes = 30 };

        // A run processes only what is new: with nothing newer, the stored
        // segments are left as they were.
        Result<SegmentsRun> ordinary = await Processor(changed)
            .RunAsync(
                new SegmentRunRequest(Vessels.Nasha) { Apply = true },
                None
            );
        IReadOnlyList<Segment> stored = (
            await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value;

        Assert.True(ordinary.IsSuccess);
        Assert.Equal(3, stored.Count);

        SegmentsRun reprocessed = (
            await Processor(changed)
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha)
                    {
                        Apply = true,
                        Reprocess = true,
                    },
                    None
                )
        ).Value;

        Assert.Equal(
            reprocessed.Split.Segments.Count,
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value
                .Count
        );
    }

    [Fact]
    public async Task GpsFixesRemovedFromTheStoreChangeNothingAndAReprocessKeepsTheSegmentsOutsideTheNewRange()
    {
        await SeedAsync();
        await Processor()
            .RunAsync(
                new SegmentRunRequest(Vessels.Nasha) { Apply = true },
                None
            );
        await _gpsFixes.DeleteVesselAsync(Vessels.Nasha, None);
        await _gpsFixes.WriteAsync(
            new SyntheticTrack().Start().Stay(840).GpsFixes,
            None
        );

        SegmentsRun ordinary = (
            await Processor()
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha) { Apply = true },
                    None
                )
        ).Value;
        Assert.Equal(
            (true, 3),
            (
                ordinary.NothingToProcess,
                (
                    await _segments.ListAsync(
                        Vessels.Nasha,
                        new SegmentRange(),
                        None
                    )
                )
                    .Value
                    .Count
            )
        );

        SegmentsRun reprocessed = (
            await Processor()
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha)
                    {
                        Apply = true,
                        Reprocess = true,
                    },
                    None
                )
        ).Value;

        // The segments outside the range the Reprocess covered are never
        // deleted; the one still produced is rewritten in place.
        Assert.Equal(0, reprocessed.Removed);
        Assert.Equal(
            3,
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value
                .Count
        );
    }

    [Fact]
    public async Task AnEmptyStoreGivesNoSegments()
    {
        SegmentsRun run = (
            await Processor()
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha) { Apply = true },
                    None
                )
        ).Value;

        Assert.Empty(run.Split.Segments);
        Assert.Equal(0, run.Split.GpsFixesRead);
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFound()
    {
        Result<SegmentsRun> run = await Processor()
            .RunAsync(new SegmentRunRequest("nope"), None);

        Assert.Equal(ErrorKind.NotFound, run.Error!.Kind);
    }

    [Fact]
    public async Task AFailedAuditAppendFailsTheRunLoudly()
    {
        await SeedAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Processor(audit: new ThrowingAudit())
                .RunAsync(
                    new SegmentRunRequest(Vessels.Nasha) { Apply = true },
                    None
                )
        );
    }

    [Fact]
    public async Task TheVerbPrintsCountsDurationsAndTookButNeverAPosition()
    {
        await SeedAsync();
        ProcessCommand command = new(
            Processor(),
            new ProcessHarness().Runner,
            _console,
            HandRun.Guard(_console),
            HandRun.Local
        );

        Result result = await command.RunAsync(
            new SegmentRunRequest(Vessels.Nasha) { Apply = true },
            None
        );

        string output = _console.OutWriter.ToString();
        Assert.True(result.IsSuccess);
        Assert.Contains("GPS fixes read: ", output, StringComparison.Ordinal);
        Assert.Contains(
            "Legs: 1; Stays: 2; gaps: 0",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains("Longest segment: ", output, StringComparison.Ordinal);
        Assert.Contains("Took ", output, StringComparison.Ordinal);
        Assert.DoesNotContain("1.0", output, StringComparison.Ordinal);
    }

    private sealed class ThrowingAudit : IAuditLog
    {
        public Task AppendAsync(
            AuditEntry entry,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("audit store down");
    }
}

public sealed class SegmentOptionsFacts
{
    [Fact]
    public void TheDefaultsAreTheDecidedOnes()
    {
        SegmentOptions options = new();

        Assert.Equal(
            (400.0, 30, 0.5, 10, 1.0, 20.0),
            (
                options.StayDiameterM,
                options.StayMinMinutes,
                options.MovingSpeedKn,
                options.MovingMinutes,
                options.GapHours,
                options.MaxPlausibleSpeedKn
            )
        );
        Assert.True(
            new SegmentOptionsValidator().Validate(null, options).Succeeded
        );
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
    public void EachThresholdIsValidatedAtItsEdges(
        string field,
        double value,
        bool valid
    )
    {
        SegmentOptions options = new();
        typeof(SegmentOptions).GetProperty(field)!.SetValue(options, value);

        Assert.Equal(
            valid,
            new SegmentOptionsValidator().Validate(null, options).Succeeded
        );
    }

    [Theory]
    [InlineData("StayMinMinutes", 4, false)]
    [InlineData("StayMinMinutes", 720, true)]
    [InlineData("StayMinMinutes", 721, false)]
    [InlineData("MovingMinutes", 0, false)]
    [InlineData("MovingMinutes", 60, true)]
    public void TheMinuteThresholdsAreValidatedAtTheirEdges(
        string field,
        int value,
        bool valid
    )
    {
        SegmentOptions options = new();
        typeof(SegmentOptions).GetProperty(field)!.SetValue(options, value);

        Assert.Equal(
            valid,
            new SegmentOptionsValidator().Validate(null, options).Succeeded
        );
    }

    [Theory]
    [InlineData("MinLegGpsFixes", 1, false)]
    [InlineData("MinLegGpsFixes", 2, true)]
    [InlineData("MinLegGpsFixes", 20, true)]
    [InlineData("MinLegGpsFixes", 21, false)]
    [InlineData("LaidUpNights", 0, false)]
    [InlineData("LaidUpNights", 1, true)]
    [InlineData("LaidUpNights", 3650, true)]
    [InlineData("LaidUpNights", 3651, false)]
    [InlineData("ApiMaxRangeDays", 0, false)]
    [InlineData("ApiMaxRangeDays", 1, true)]
    [InlineData("ApiMaxSegments", 99, false)]
    [InlineData("ApiMaxSegments", 20000, true)]
    [InlineData("ApiMaxSegments", 20001, false)]
    public void TheCountAndRangeThresholdsAreValidatedAtTheirEdges(
        string field,
        int value,
        bool valid
    )
    {
        SegmentOptions options = new();
        typeof(SegmentOptions).GetProperty(field)!.SetValue(options, value);

        Assert.Equal(
            valid,
            new SegmentOptionsValidator().Validate(null, options).Succeeded
        );
    }

    [Fact]
    public void ConfigurationBindsAndABadValueStopsStartup()
    {
        IConfigurationRoot good = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Nasha:Tracking:Segments:GapHours"] = "1.5",
                }
            )
            .Build();
        Assert.Equal(
            1.5,
            new ServiceCollection()
                .AddNashaLib(good)
                .BuildServiceProvider()
                .GetRequiredService<IOptions<SegmentOptions>>()
                .Value.GapHours
        );

        IConfigurationRoot bad = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Nasha:Tracking:Segments:GapHours"] = "0",
                }
            )
            .Build();
        ServiceProvider provider = new ServiceCollection()
            .AddNashaLib(bad)
            .BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<SegmentOptions>>().Value
        );
    }
}
