/*
 * Module Name
 *
 *      LifetimeStatsProcessorFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *
 * Abstract
 *
 *      The processor and the "tracking stats" verb: the miles are those of the
 *      stored closed Legs whatever the public record says (or lacks), the delay
 *      cutoff, dry run versus apply, running twice, the audit entry, the
 *      options and the freshness lines. Positions are synthetic.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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

    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        10,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly InMemorySegmentStore _segments = new();

    private readonly InMemoryLifetimeStatsStore _stats = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeTimeProvider _time = new(_now);

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private LifetimeStatsProcessor Processor(DateTimeOffset? since = null) =>
        new(
            _gpsFixes,
            _segments,
            _stats,
            _audit,
            new TestOptionsMonitor<LifetimeStatsOptions>(
                new LifetimeStatsOptions
                {
                    Since = since ?? LifetimeStatsOptions.DefaultSince,
                }
            ),
            new SettingsReader(new InMemorySettingsStore(), _time),
            _time
        );

    private StatsCommand Command(
        NashaEnvironment environment = NashaEnvironment.Local,
        ProductionGuard? guard = null
    ) =>
        new(
            Processor(),
            new ProcessHarness().Runner,
            _console,
            guard
                ?? new ProductionGuard(
                    _console,
                    new FakeTokenCredential(null),
                    Options.Create(new ProductionGuardOptions())
                ),
            Options.Create(new NashaOptions { Environment = environment })
        );

    private static GpsFix MakeGpsFix(
        string id,
        DateTimeOffset time,
        double metresNorth
    ) =>
        new(
            Vessels.Nasha,
            "test",
            GpsFixSourceKind.Import,
            id,
            time,
            metresNorth / MetresPerDegree,
            0,
            true
        );

    // One stored segment of 1 km (0.5 nm) by default, ten minutes long,
    // starting at start.
    private async Task SeedPairAsync(
        string id,
        DateTimeOffset start,
        double distanceM = 1000,
        SegmentKind kind = SegmentKind.Leg,
        bool open = false
    )
    {
        Segment segment = LifetimeStatsCalculatorFacts.Seg(
            start,
            start.AddMinutes(10),
            distanceM,
            kind,
            open
        );
        Assert.True(
            (
                await _segments.UpsertAsync(Vessels.Nasha, [segment], None)
            ).IsSuccess
        );
        Assert.NotEmpty(id);
    }

    private async Task<double> MilesAsync(DateTimeOffset? since = null) =>
        (
            await Processor(since)
                .RunAsync(Vessels.Nasha, apply: false, "tester", None)
        )
            .Value
            .Stats
            .MilesSailedNm;

    [Fact]
    public async Task ADryRunComputesButStoresAndAuditsNothing()
    {
        await SeedPairAsync("x", _now.AddDays(-10));

        LifetimeStatsRun run = (
            await Processor()
                .RunAsync(Vessels.Nasha, apply: false, "tester", None)
        ).Value;

        Assert.Equal(
            (0.5, false, "lifetime-stats:nasha"),
            (run.Stats.MilesSailedNm, run.Applied, run.RecordId)
        );
        Assert.Null((await _stats.GetAsync(Vessels.Nasha, None)).Value);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ApplyStoresTheRecordAndWritesOneAuditEntryOfFieldNamesOnly()
    {
        await SeedPairAsync("x", _now.AddDays(-10));

        LifetimeStatsRun run = (
            await Processor()
                .RunAsync(Vessels.Nasha, apply: true, "tester", None)
        ).Value;

        Assert.True(run.Applied);
        Assert.Equal(
            0.5,
            (await _stats.GetAsync(Vessels.Nasha, None)).Value!.MilesSailedNm
        );
        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal(
            (
                AuditActions.StatsLifetimeCompute,
                "lifetime-stats:nasha",
                Vessels.Nasha
            ),
            (entry.Action, entry.TargetId, entry.VesselId)
        );
        Assert.Contains(LifetimeCounters.MilesSailed, entry.ChangedFields);
    }

    [Fact]
    public async Task RunningTwiceWithTheSameGpsFixesChangesNothingButTheComputedTimes()
    {
        await SeedPairAsync("x", _now.AddDays(-10));
        LifetimeStatsRun first = (
            await Processor()
                .RunAsync(Vessels.Nasha, apply: true, "tester", None)
        ).Value;

        _time.Advance(TimeSpan.FromMinutes(5));
        LifetimeStatsRun second = (
            await Processor()
                .RunAsync(Vessels.Nasha, apply: true, "tester", None)
        ).Value;

        Assert.True(first.Changed);
        Assert.False(second.Changed);
        Assert.Equal(first.Stats.MilesSailedNm, second.Stats.MilesSailedNm);
        Assert.Equal(
            first.Stats.ComputedAt.AddMinutes(5),
            second.Stats.ComputedAt
        );
        Assert.Empty(_audit.Entries.Last().ChangedFields);
    }

    [Fact]
    public async Task TheMilesAreLiveWhateverTheDelayAndTheOpenLegCounts()
    {
        // A leg that ended a minute ago and the open one both count at once;
        // the public delay plays no part.
        await SeedPairAsync("justEnded", _now.AddMinutes(-11));
        await SeedPairAsync(
            "open",
            _now.AddMinutes(-5),
            distanceM: 5000,
            open: true
        );

        LifetimeStatsRun run = (
            await Processor()
                .RunAsync(Vessels.Nasha, apply: false, "tester", None)
        ).Value;

        Assert.Equal(
            Math.Round((1000 + 5000) / 1852.0, 1),
            run.Stats.MilesSailedNm
        );
    }

    [Fact]
    public async Task StaysAndGpsFixesAreNotCountedOnlyStoredLegs()
    {
        await SeedPairAsync(
            "stay",
            _now.AddDays(-12),
            distanceM: 9000,
            kind: SegmentKind.Stay
        );
        await SeedPairAsync("leg", _now.AddDays(-10));
        await _gpsFixes.WriteAsync(
            [
                MakeGpsFix("a", _now.AddDays(-11), 0),
                MakeGpsFix("b", _now.AddDays(-11).AddMinutes(10), 500_000),
            ],
            None
        );

        LifetimeStatsRun run = (
            await Processor()
                .RunAsync(Vessels.Nasha, apply: false, "tester", None)
        ).Value;

        Assert.Equal(0.5, run.Stats.MilesSailedNm);
    }

    [Fact]
    public async Task ALegInsideAZoneOrWithheldByTheHoldBackStillCountsWithNoPublicRecordAtAll()
    {
        // The stats never apply zones or the hold-back: the whole stored leg
        // counts, and there is no public record in the tree.
        await SeedPairAsync("zoneish", _now.AddDays(-10), distanceM: 10_000);
        await SeedPairAsync("newest", _now.AddDays(-5), distanceM: 1852);

        Assert.Equal(6.4, await MilesAsync());
    }

    [Fact]
    public void NeitherTheProcessorNorTheCalculatorTakesAnythingFromThePublicPassages()
    {
        // The stats are true miles from the segments; a public-record input
        // must not creep back in.
        foreach (
            Type type in new[]
            {
                typeof(LifetimeStatsProcessor),
                typeof(LifetimeStatsCalculator),
                typeof(LifetimeStatsRequest),
            }
        )
        {
            IEnumerable<Type> members = type.GetConstructors()
                .SelectMany(ctor =>
                    ctor.GetParameters()
                        .Select(parameter => parameter.ParameterType)
                )
                .Concat(
                    type.GetFields(
                            BindingFlags.Instance
                                | BindingFlags.Static
                                | BindingFlags.Public
                                | BindingFlags.NonPublic
                        )
                        .Select(field => field.FieldType)
                )
                .Concat(
                    type.GetProperties(
                            BindingFlags.Instance
                                | BindingFlags.Static
                                | BindingFlags.Public
                                | BindingFlags.NonPublic
                        )
                        .Select(property => property.PropertyType)
                )
                .Concat(
                    type.GetMethods(
                            BindingFlags.Instance
                                | BindingFlags.Static
                                | BindingFlags.Public
                                | BindingFlags.NonPublic
                                | BindingFlags.DeclaredOnly
                        )
                        .SelectMany(method =>
                            method
                                .GetParameters()
                                .Select(parameter => parameter.ParameterType)
                        )
                );
            Assert.DoesNotContain(members, member =>
                member
                    .ToString()!
                    .Contains("PublicPassage", StringComparison.Ordinal)
                || member
                    .ToString()!
                    .Contains("PublicPoint", StringComparison.Ordinal)
            );
        }
    }

    [Fact]
    public async Task ARecountOfJustTheStoredSegmentsReadsNoGpsFix()
    {
        await SeedPairAsync("a", _now.AddDays(-10));
        await _gpsFixes.WriteAsync(
            [
                new GpsFix(
                    Vessels.Nasha,
                    "t",
                    GpsFixSourceKind.Import,
                    "1",
                    _now.AddDays(-1),
                    1,
                    2,
                    true
                ),
            ],
            None
        );
        CountingGpsFixStore counting = new(_gpsFixes);
        LifetimeStatsProcessor processor = new(
            counting,
            _segments,
            _stats,
            _audit,
            new TestOptionsMonitor<LifetimeStatsOptions>(
                new LifetimeStatsOptions()
            ),
            new SettingsReader(new InMemorySettingsStore(), _time),
            _time
        );

        Result<LifetimeStatsRun> run = await processor.RunAsync(
            new LifetimeStatsRunRequest(Vessels.Nasha, "system")
            {
                Apply = true,
                WithFreshness = false,
            },
            None
        );

        Assert.True(run.IsSuccess);
        Assert.Equal((0, 0), (counting.Queries, counting.GpsFixesRead));
    }

    [Fact]
    public async Task ApplyWritesTheCallersActorIntoTheAuditEntry()
    {
        await Processor()
            .RunAsync(Vessels.Nasha, apply: true, "owner:abc", None);

        Assert.Equal("owner:abc", Assert.Single(_audit.Entries).Actor);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task ApplyWithoutAnActorIsRefusedAndWritesNothing(string actor)
    {
        Result<LifetimeStatsRun> run = await Processor()
            .RunAsync(Vessels.Nasha, apply: true, actor, None);

        Assert.Equal(ErrorKind.Validation, run.Error!.Kind);
        Assert.Empty(_audit.Entries);
        Assert.Null((await _stats.GetAsync(Vessels.Nasha, None)).Value);
    }

    [Fact]
    public async Task TheVerbAuditsTheLocalUserLocally()
    {
        await Command().RunAsync(Vessels.Nasha, apply: true, None);

        Assert.Equal(
            $"local:{Environment.UserName}",
            Assert.Single(_audit.Entries).Actor
        );
    }

    [Fact]
    public async Task TheVerbAuditsTheVerifiedOwnerOnProd()
    {
        ProductionGuard guard = await VerifiedGuardAsync(
            "11111111-2222-3333-4444-555555555555"
        );

        await Command(NashaEnvironment.Prod, guard)
            .RunAsync(Vessels.Nasha, apply: true, None);

        Assert.Equal(
            "owner:11111111-2222-3333-4444-555555555555",
            Assert.Single(_audit.Entries).Actor
        );
    }

    [Fact]
    public async Task OnProdWithoutAVerifiedSignInNothingIsWritten()
    {
        Result result = await Command(NashaEnvironment.Prod)
            .RunAsync(Vessels.Nasha, apply: true, None);

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Empty(_audit.Entries);
        Assert.Null((await _stats.GetAsync(Vessels.Nasha, None)).Value);
    }

    private async Task<ProductionGuard> VerifiedGuardAsync(string objectId)
    {
        FakeConsole console = new(
            isInputInteractive: true,
            ProductionGuard.ConfirmationWord
        );
        ProductionGuard guard = new(
            console,
            new FakeTokenCredential(objectId),
            Options.Create(
                new ProductionGuardOptions { OwnerObjectId = objectId }
            )
        );
        Assert.True(
            (
                await guard.ConfirmAsync(
                    NashaEnvironment.Prod,
                    writes: true,
                    None
                )
            ).IsSuccess
        );
        return guard;
    }

    [Fact]
    public async Task NothingBeforeTheConfiguredStartIsCounted()
    {
        DateTimeOffset since = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await SeedPairAsync("old", since.AddMinutes(-20));
        await SeedPairAsync("new", since.AddDays(5));
        await SeedPairAsync("startsOnSince", since, distanceM: 1852);

        LifetimeStatsRun run = (
            await Processor(since: since)
                .RunAsync(Vessels.Nasha, false, "tester", None)
        ).Value;

        Assert.Equal((1.5, since), (run.Stats.MilesSailedNm, run.Stats.Since));
    }

    [Fact]
    public async Task LegsSpreadOverYearsAreAllCounted()
    {
        for (int legIdx = 0; legIdx < 8; legIdx++)
        {
            await SeedPairAsync($"w{legIdx}", _now.AddDays(-400 + 45 * legIdx));
        }

        LifetimeStatsRun run = (
            await Processor(since: _now.AddDays(-401))
                .RunAsync(Vessels.Nasha, false, "tester", None)
        ).Value;

        Assert.Equal((8, 4.3), (run.LegsRead, run.Stats.MilesSailedNm));
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundAndNothingIsWritten()
    {
        Result<LifetimeStatsRun> run = await Processor()
            .RunAsync("atlantis", apply: true, "tester", None);

        Assert.Equal(ErrorKind.NotFound, run.Error!.Kind);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task AFailedAuditAppendFailsTheRunLoudly()
    {
        LifetimeStatsProcessor processor = new(
            _gpsFixes,
            _segments,
            _stats,
            new ThrowingAudit(),
            new TestOptionsMonitor<LifetimeStatsOptions>(
                new LifetimeStatsOptions()
            ),
            new SettingsReader(new InMemorySettingsStore(), _time),
            _time
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            processor.RunAsync(Vessels.Nasha, apply: true, "tester", None)
        );
    }

    [Fact]
    public async Task TheVerbPrintsAggregatesTheLiveNoteAndTheRecordId()
    {
        await SeedPairAsync("x", _now.AddDays(-10));
        StatsCommand command = Command();

        Result result = await command.RunAsync(
            Vessels.Nasha,
            apply: true,
            None
        );

        string output = _console.OutWriter.ToString();
        Assert.True(result.IsSuccess);
        Assert.Contains(
            "Miles sailed: 0.5 nm",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains("Passages: 1", output, StringComparison.Ordinal);
        Assert.Contains(
            "Nights at anchor: 0",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Countries visited: 0",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "(live, no delay); 1 stored leg(s) read.",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Record: lifetime-stats:nasha",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "the record was written with new numbers",
            output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheVerbSaysWhenTheSegmentsWereBuiltThroughAndWarnsWhenTheyAreOlderThanTheNewestGpsFix()
    {
        await SeedPairAsync("x", _now.AddDays(-10));
        await _gpsFixes.WriteAsync(
            [MakeGpsFix("late", _now.AddDays(-2), 0)],
            None
        );

        await Command().RunAsync(Vessels.Nasha, apply: false, None);

        string output = _console.OutWriter.ToString();
        Assert.Contains(
            "Segments last built through 2026-11-30 12:10 UTC.",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Warning: the segments are older than the newest GPS fix. Run NashaApp tracking process first",
            output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheVerbDoesNotWarnWhenTheSegmentsReachTheNewestGpsFix()
    {
        await SeedPairAsync("x", _now.AddDays(-10));
        await _gpsFixes.WriteAsync(
            [MakeGpsFix("end", _now.AddDays(-10).AddMinutes(10), 0)],
            None
        );

        await Command().RunAsync(Vessels.Nasha, apply: false, None);

        Assert.DoesNotContain(
            "Warning",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheVerbDryRunSaysNothingWasWritten()
    {
        StatsCommand command = Command();

        await command.RunAsync(Vessels.Nasha, apply: false, None);

        Assert.Contains(
            "Dry run: nothing was written",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Null((await _stats.GetAsync(Vessels.Nasha, None)).Value);
    }

    private sealed class ThrowingAudit : IAuditLog
    {
        public Task AppendAsync(
            AuditEntry entry,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("audit store down");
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
        ValidateOptionsResult result =
            new PublicTrackingOptionsValidator().Validate(
                null,
                new PublicTrackingOptions { DelayMinutes = hours }
            );

        Assert.Equal(valid, result.Succeeded);
    }

    [Fact]
    public void TheDefaultsAre24HoursAndTheStartOf2025UtcAndAreBoundFromConfiguration()
    {
        Assert.Equal(1440, new PublicTrackingOptions().DelayMinutes);
        Assert.Equal(
            new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new LifetimeStatsOptions().Since
        );
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Nasha:Public:DelayMinutes"] = "2880",
                    ["Nasha:Stats:Since"] = "2025-03-01T00:00:00Z",
                }
            )
            .Build();
        ServiceProvider provider = new ServiceCollection()
            .AddNashaLib(configuration)
            .BuildServiceProvider();

        Assert.Equal(
            2880,
            provider
                .GetRequiredService<IOptions<PublicTrackingOptions>>()
                .Value.DelayMinutes
        );
        Assert.Equal(
            new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero),
            provider
                .GetRequiredService<IOptions<LifetimeStatsOptions>>()
                .Value.Since
        );
    }

    [Fact]
    public void ABadDelayStopsStartup()
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Nasha:Public:DelayMinutes"] = "-5",
                }
            )
            .Build();
        ServiceProvider provider = new ServiceCollection()
            .AddNashaLib(configuration)
            .BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<PublicTrackingOptions>>().Value
        );
    }

    [Fact]
    public void ASinceWithALocalOffsetOrBefore1970IsRefused()
    {
        LifetimeStatsOptionsValidator validator = new();

        Assert.True(
            validator.Validate(null, new LifetimeStatsOptions()).Succeeded
        );
        Assert.False(
            validator
                .Validate(
                    null,
                    new LifetimeStatsOptions
                    {
                        Since = new DateTimeOffset(
                            2025,
                            1,
                            1,
                            0,
                            0,
                            0,
                            TimeSpan.FromHours(2)
                        ),
                    }
                )
                .Succeeded
        );
        Assert.False(
            validator
                .Validate(
                    null,
                    new LifetimeStatsOptions
                    {
                        Since = new DateTimeOffset(
                            1969,
                            1,
                            1,
                            0,
                            0,
                            0,
                            TimeSpan.Zero
                        ),
                    }
                )
                .Succeeded
        );
    }
}
