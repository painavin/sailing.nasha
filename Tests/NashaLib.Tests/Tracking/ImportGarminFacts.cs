/*
 * Module Name
 *
 *      ImportGarminFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 1
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      "tracking import-garmin": the dry run writes nothing, --apply writes and
 *      a rerun is a no-op, --since, the missing and bad file, a missing
 *      telemetry container, the production guard, and an output that holds
 *      counts only (no position, device id or message text). All data is
 *      synthetic.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;
using M = NashaLib.Tests.GarminKmlFixtures.Mark;

namespace NashaLib.Tests;

public sealed class ImportGarminFacts : IDisposable
{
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

    private readonly string _folder = Path.Combine(
        Path.GetTempPath(),
        $"nasha-garmin-{Guid.NewGuid():N}"
    );

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private readonly InMemoryGpsFixStore _store = new();

    private readonly InMemoryAuditLog _audit = new();

    public ImportGarminFacts()
    {
        System.IO.Directory.CreateDirectory(_folder);
    }

    public void Dispose() =>
        System.IO.Directory.Delete(_folder, recursive: true);

    private readonly InMemoryRawPayloadStore _raw = new();

    private ImportGarminCommand Command(IGpsFixStore? store = null) =>
        new(
            new GpsFixIngest(
                store ?? _store,
                _raw,
                _audit,
                new FakeTimeProvider(_now)
            ),
            _console
        );

    private string WriteKml(params M[] marks) =>
        WriteText(
            GarminKmlFixtures.Kml(
                marks
                    .Select(GarminKmlFixtures.Placemark)
                    .Append(GarminKmlFixtures.TrackLine)
            )
        );

    private string WriteText(string text)
    {
        string path = Path.Combine(_folder, $"{Guid.NewGuid():N}.kml");
        File.WriteAllText(path, text);
        return path;
    }

    private static M Mark(int number, string when) =>
        new() { Id = number.ToString(), When = when };

    private string ThreeGpsFixes() =>
        WriteKml(
            Mark(1, "2024-12-31T23:59:59Z"),
            Mark(2, "2025-01-01T00:00:00Z"),
            Mark(3, "2025-06-15T22:08:45Z"),
            new M
            {
                Id = "4",
                When = "2025-06-16T01:00:00Z",
                ValidGpsFix = "False",
            }
        );

    private async Task<int> StoredAsync() =>
        (
            await _store.ReadAsync(
                new GpsFixRangeQuery(
                    Vessels.Nasha,
                    DateTimeOffset.UnixEpoch,
                    _now.AddYears(1)
                ),
                None
            )
        )
            .Value
            .Count;

    private string Output => _console.OutWriter.ToString();

    [Fact]
    public async Task ADryRunWritesNothingAndReportsTheCounts()
    {
        Result result = await Command()
            .RunAsync(new ImportGarminOptions(ThreeGpsFixes()), None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, await StoredAsync());
        Assert.Empty(_audit.Entries);
        Assert.Contains("Dry run summary", Output, StringComparison.Ordinal);
        Assert.Contains("Placemarks read: 5", Output, StringComparison.Ordinal);
        Assert.Contains("InvalidGpsFix: 1", Output, StringComparison.Ordinal);
        Assert.Contains("TrackLine: 1", Output, StringComparison.Ordinal);
        Assert.Contains("Valid GPS fixes: 3", Output, StringComparison.Ordinal);
        Assert.Contains(
            "GPS fixes in range: 3",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains("TrackingMessage: 4", Output, StringComparison.Ordinal);
        Assert.Contains(
            "Already in the store: 0",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains("Would write: 3", Output, StringComparison.Ordinal);
        Assert.Contains(
            "First GPS fix: 2024-12-31T23:59:59Z, last GPS fix: 2025-06-15T22:08:45Z",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "nothing was written",
            Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ApplyWritesTheGpsFixesAsImportsWithOneAuditEntry()
    {
        Result result = await Command()
            .RunAsync(
                new ImportGarminOptions(ThreeGpsFixes()) { Apply = true },
                None
            );

        Assert.True(result.IsSuccess);
        IReadOnlyList<GpsFix> stored = (
            await _store.ReadAsync(
                new GpsFixRangeQuery(
                    Vessels.Nasha,
                    DateTimeOffset.UnixEpoch,
                    _now
                ),
                None
            )
        ).Value;
        Assert.Equal(
            ["inreach-1:1", "inreach-1:2", "inreach-1:3"],
            stored.Select(gpsFix => gpsFix.Id)
        );
        Assert.All(stored, gpsFix =>
            Assert.Equal(GpsFixSourceKind.Import, gpsFix.SourceKind)
        );
        Assert.Contains(
            "Applied: 3 GPS fix(es) written, 0 already stored",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains("Write time: ", Output, StringComparison.Ordinal);
        Assert.Contains(
            "for 3 GPS fix(es) sent",
            Output,
            StringComparison.Ordinal
        );
        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal(
            (AuditActions.TelemetryImport, "inreach-1", "written:3"),
            (entry.Action, entry.TargetId, entry.ChangedFields.Single())
        );
    }

    [Fact]
    public async Task ASecondApplyWritesNothingNewAndAddsNoAuditEntry()
    {
        string path = ThreeGpsFixes();
        await Command()
            .RunAsync(new ImportGarminOptions(path) { Apply = true }, None);

        Result again = await Command()
            .RunAsync(new ImportGarminOptions(path) { Apply = true }, None);

        Assert.True(again.IsSuccess);
        Assert.Equal(3, await StoredAsync());
        Assert.Contains(
            "Applied: 0 GPS fix(es) written, 3 already stored",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "for 0 GPS fix(es) sent",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Already in the store: 3",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains("To write: 0", Output, StringComparison.Ordinal);
        Assert.Single(_audit.Entries);
    }

    [Fact]
    public async Task ApplyKeepsTheKmlOnceAsAHashNamedRawFileAndPrintsItsNameAndSizeButNoContent()
    {
        string path = ThreeGpsFixes();

        await Command()
            .RunAsync(new ImportGarminOptions(path) { Apply = true }, None);
        await Command()
            .RunAsync(new ImportGarminOptions(path) { Apply = true }, None);

        Assert.Equal(1, _raw.Count);
        Assert.Matches(
            @"Raw file kept: raw/inreach-1/2024/12/[0-9a-f]{16}\.kml\.gz \(\d+ bytes\)\.",
            Output
        );
        Assert.Contains(", already stored)", Output, StringComparison.Ordinal);
        IReadOnlyList<GpsFix> stored = (
            await _store.ReadAsync(
                new GpsFixRangeQuery(
                    Vessels.Nasha,
                    DateTimeOffset.UnixEpoch,
                    _now
                ),
                None
            )
        ).Value;
        Assert.All(stored, gpsFix =>
            Assert.StartsWith(
                "raw/inreach-1/2024/12/",
                gpsFix.RawRef,
                StringComparison.Ordinal
            )
        );
        Assert.DoesNotContain(
            GarminKmlFixtures.FakeImei,
            Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ADryRunKeepsNoRawFileAndOnlySaysHowBigItWouldBe()
    {
        await Command()
            .RunAsync(new ImportGarminOptions(ThreeGpsFixes()), None);

        Assert.Equal(0, _raw.Count);
        Assert.Matches(@"Raw file: \d+ bytes would be kept\.", Output);
    }

    [Fact]
    public async Task SinceKeepsOnlyGpsFixesAtOrAfterItAndReportsTheRest()
    {
        DateTimeOffset since = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

        await Command()
            .RunAsync(
                new ImportGarminOptions(ThreeGpsFixes())
                {
                    Apply = true,
                    Since = since,
                },
                None
            );

        Assert.Equal(2, await StoredAsync());
        Assert.Contains("Before --since: 1", Output, StringComparison.Ordinal);
        Assert.Contains(
            "GPS fixes in range: 2",
            Output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "First GPS fix: 2025-01-01T00:00:00Z",
            Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AGpsFixMoreThan15MinutesAheadIsLeftOutAndCounted()
    {
        string path = WriteKml(
            Mark(1, "2025-06-15T22:08:45Z"),
            Mark(2, "2026-12-10T12:15:01Z")
        );

        await Command()
            .RunAsync(new ImportGarminOptions(path) { Apply = true }, None);

        Assert.Equal(1, await StoredAsync());
        Assert.Contains(
            "More than 15 minutes in the future: 1",
            Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AGpsFixExactly15MinutesAheadIsKept()
    {
        string path = WriteKml(
            Mark(1, "2025-06-15T22:08:45Z"),
            Mark(2, "2026-12-10T12:15:00Z")
        );

        await Command()
            .RunAsync(new ImportGarminOptions(path) { Apply = true }, None);

        Assert.Equal(2, await StoredAsync());
        Assert.Contains(
            "More than 15 minutes in the future: 0",
            Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheSourceAndVesselOptionsAreUsed()
    {
        await Command()
            .RunAsync(
                new ImportGarminOptions(ThreeGpsFixes())
                {
                    Apply = true,
                    Source = "inreach-9",
                    VesselId = Vessels.Sim,
                },
                None
            );

        IReadOnlyList<GpsFixCount> stored = (
            await _store.CountAsync(Vessels.Sim, null, None)
        ).Value;
        Assert.All(stored, count => Assert.Equal("inreach-9", count.Source));
        Assert.Equal(3, stored.Sum(count => count.Count));
        Assert.Equal(0, await StoredAsync());
    }

    [Fact]
    public async Task AMissingFileIsNotFound()
    {
        Result result = await Command()
            .RunAsync(
                new ImportGarminOptions(Path.Combine(_folder, "nope.kml")),
                None
            );

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }

    [Theory]
    [InlineData("not xml at all")]
    [InlineData("<html/>")]
    public async Task ABadFileIsAValidationErrorAndNothingIsWritten(string text)
    {
        Result result = await Command()
            .RunAsync(
                new ImportGarminOptions(WriteText(text)) { Apply = true },
                None
            );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal(0, await StoredAsync());
    }

    [Fact]
    public async Task AnUnknownVesselAndABadSourceAreRefusedBeforeAnythingIsWritten()
    {
        string path = ThreeGpsFixes();

        Assert.Equal(
            ErrorKind.NotFound,
            (
                await Command()
                    .RunAsync(
                        new ImportGarminOptions(path) { VesselId = "pirate" },
                        None
                    )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await Command()
                    .RunAsync(
                        new ImportGarminOptions(path)
                        {
                            Apply = true,
                            Source = "Bad Source",
                        },
                        None
                    )
            )
                .Error!
                .Kind
        );
        Assert.Equal(0, await StoredAsync());
        Assert.Equal(0, _raw.Count);
    }

    private sealed class MissingContainerStore : IGpsFixStore
    {
        public int Writes { get; private set; }

        public Task<Result> CheckReadyAsync(
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<Result>(
                Error.NotFound(
                    "The Cosmos 'telemetry' container doesn't exist in this account. Nothing was created."
                )
            );

        public Task<Result<GpsFixWriteCounts>> WriteAsync(
            IReadOnlyList<GpsFix> gpsFixes,
            CancellationToken cancellationToken
        )
        {
            Writes++;
            return Task.FromResult<Result<GpsFixWriteCounts>>(
                new GpsFixWriteCounts(gpsFixes.Count, 0)
            );
        }

        public Task<Result<IReadOnlyList<GpsFix>>> ReadAsync(
            GpsFixRangeQuery query,
            CancellationToken cancellationToken
        ) =>
            throw new InvalidOperationException(
                "Should not read when the container is missing."
            );

        public Task<Result<GpsFixTimeBounds?>> TimeBoundsAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("reached the store");

        public Task<Result<int>> CountUpToAsync(
            string vesselId,
            DateTimeOffset end,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("reached the store");

        public Task<Result<IReadOnlyList<GpsFixCount>>> CountAsync(
            string vesselId,
            string? source,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException();

        public Task<Result<int>> DeleteVesselAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException();
    }

    [Fact]
    public async Task AMissingTelemetryContainerStopsTheRunEvenForADryRun()
    {
        MissingContainerStore store = new();

        Result result = await Command(store)
            .RunAsync(
                new ImportGarminOptions(ThreeGpsFixes()) { Apply = true },
                None
            );

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
        Assert.Contains(
            "Nothing was created",
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(0, store.Writes);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task TheOutputHoldsNoPositionDeviceIdOrMessageText()
    {
        string path = ThreeGpsFixes();
        await Command().RunAsync(new ImportGarminOptions(path), None);
        await Command()
            .RunAsync(new ImportGarminOptions(path) { Apply = true }, None);
        await Command()
            .RunAsync(new ImportGarminOptions(path) { Apply = true }, None);

        string everything = Output + _console.ErrorWriter;
        foreach (
            string secret in new[]
            {
                GarminKmlFixtures.FakeImei,
                GarminKmlFixtures.FakeText,
                "41.2345",
                "83.7654",
                "-41.",
                "Synthetic Name",
            }
        )
        {
            Assert.DoesNotContain(secret, everything, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(_audit.Entries, entry =>
            entry
                .ChangedFields.Concat([entry.TargetId, entry.TargetType])
                .Any(text => text.Contains("41.", StringComparison.Ordinal))
        );
    }

    // The whole command tree, so the guard in NashaCli.SetVerbAction is what is
    // tested.
    private sealed class CliHarness
    {
        public CliHarness(bool interactive, params string?[] input)
        {
            Console = new FakeConsole(interactive, input);
            Cli = new NashaCli(environment => BuildServices(environment));
        }

        public FakeConsole Console { get; }

        public NashaCli Cli { get; }

        public InMemoryGpsFixStore Store { get; } = new();

        public InMemorySegmentStore Segments { get; } = new();

        public InMemoryAuditLog Audit { get; } = new();

        public InMemoryRawPayloadStore Raw { get; } = new();

        public Task<int> RunAsync(params string[] args) =>
            Cli.InvokeAsync(
                args,
                new InvocationConfiguration
                {
                    Output = new StringWriter(),
                    Error = new StringWriter(),
                    ProcessTerminationTimeout = null,
                },
                None
            );

        private ServiceProvider BuildServices(NashaEnvironment environment)
        {
            IConfigurationRoot configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        [NashaOptions.EnvironmentKey] = environment.ToString(),
                        [
                            $"{StorageOptions.SectionName}:{nameof(StorageOptions.CosmosEndpoint)}"
                        ] = "https://nashatest-cosmos.documents.azure.com/",
                        [
                            $"{SecretStoreOptions.SectionName}:{nameof(SecretStoreOptions.VaultName)}"
                        ] = "svnasha-kv",
                        [
                            $"{StorageOptions.SectionName}:{nameof(StorageOptions.BlobEndpoint)}"
                        ] = "https://nashateststorage.blob.core.windows.net/",
                        [ProductionGuardOptions.OwnerObjectIdKey] =
                            "11111111-1111-1111-1111-111111111111",
                    }
                )
                .Build();

            return new ServiceCollection()
                .AddSingleton<INashaConsole>(Console)
                .AddNashaLib(configuration)
                .AddSingleton<TokenCredential>(
                    new FakeTokenCredential(
                        "11111111-1111-1111-1111-111111111111"
                    )
                )
                .AddSingleton<IGpsFixStore>(Store)
                .AddSingleton<ISegmentStore>(Segments)
                .AddSingleton<IAuditLog>(Audit)
                .AddSingleton<IRawPayloadStore>(Raw)
                .AddNashaStorage(configuration)
                .AddNashaCommands()
                .Configure<ProductionGuardOptions>(options =>
                    options.OwnerObjectId = configuration[
                        ProductionGuardOptions.OwnerObjectIdKey
                    ]
                )
                .AddSingleton(new ServiceIdentity("NashaApp", "1"))
                .BuildServiceProvider(
                    new ServiceProviderOptions
                    {
                        ValidateOnBuild = true,
                        ValidateScopes = true,
                    }
                );
        }
    }

    [Fact]
    public async Task TheVerbIsReachableAsTrackingImportGarminAndAppliesLocally()
    {
        CliHarness harness = new(interactive: false);

        int exitCode = await harness.RunAsync(
            "tracking",
            "import-garmin",
            "--file",
            ThreeGpsFixes(),
            "--source",
            "inreach-1",
            "--vessel",
            "nasha",
            "--since",
            "2025-01-01T00:00:00Z",
            "--apply"
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(
            2,
            (
                await harness.Store.CountAsync(Vessels.Nasha, null, None)
            ).Value.Sum(count => count.Count)
        );
    }

    [Theory]
    [InlineData("2025-01-01")]
    [InlineData("2025-01-01T00:00:00+02:00")]
    [InlineData("soon")]
    public async Task ASinceThatIsNotAUtcTimeIsAUsageError(string since)
    {
        CliHarness harness = new(interactive: false);

        int exitCode = await harness.RunAsync(
            "tracking",
            "import-garmin",
            "--file",
            ThreeGpsFixes(),
            "--since",
            since,
            "--apply"
        );

        Assert.Equal(ExitCodes.Usage, exitCode);
        Assert.Empty(
            (await harness.Store.CountAsync(Vessels.Nasha, null, None)).Value
        );
    }

    [Fact]
    public async Task ProductionRefusesAnApplyWithoutTheTypedConfirmation()
    {
        CliHarness wrong = new(interactive: true, "yes");
        CliHarness redirected = new(interactive: false, "prod");

        Assert.Equal(
            ExitCodes.Failed,
            await wrong.RunAsync(
                "--env",
                "prod",
                "tracking",
                "import-garmin",
                "--file",
                ThreeGpsFixes(),
                "--apply"
            )
        );
        Assert.Equal(
            ExitCodes.Failed,
            await redirected.RunAsync(
                "--env",
                "prod",
                "tracking",
                "import-garmin",
                "--file",
                ThreeGpsFixes(),
                "--apply"
            )
        );
        Assert.Empty(
            (await wrong.Store.CountAsync(Vessels.Nasha, null, None)).Value
        );
        Assert.Empty(
            (await redirected.Store.CountAsync(Vessels.Nasha, null, None)).Value
        );
        Assert.Equal(0, redirected.Console.LinesRead);
    }

    [Fact]
    public async Task ProductionAppliesOnlyAfterTheConfirmationAndTheOwnerCheck()
    {
        CliHarness harness = new(interactive: true, "prod");

        int exitCode = await harness.RunAsync(
            "--env",
            "prod",
            "tracking",
            "import-garmin",
            "--file",
            ThreeGpsFixes(),
            "--apply"
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(1, harness.Console.LinesRead);
        Assert.Contains(
            "PRODUCTION",
            harness.Console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Equal(
            3,
            (
                await harness.Store.CountAsync(Vessels.Nasha, null, None)
            ).Value.Sum(count => count.Count)
        );
    }

    [Fact]
    public async Task TheImportSaysHowManyGpsFixesAreOlderThanTheNewestSegmentAndThatAReprocessTakesThemIn()
    {
        CliHarness harness = new(interactive: false);
        await harness.Segments.UpsertAsync(
            Vessels.Nasha,
            [
                SegmentStoreContract.Make(0) with
                {
                    Start = new DateTimeOffset(
                        2024,
                        12,
                        31,
                        0,
                        0,
                        0,
                        TimeSpan.Zero
                    ),
                    End = new DateTimeOffset(
                        2026,
                        12,
                        10,
                        0,
                        0,
                        0,
                        TimeSpan.Zero
                    ),
                },
            ],
            None
        );

        int exitCode = await harness.RunAsync(
            "tracking",
            "import-garmin",
            "--file",
            ThreeGpsFixes(),
            "--source",
            "inreach-1",
            "--vessel",
            "nasha",
            "--since",
            "2025-01-01T00:00:00Z",
            "--apply"
        );

        string output = harness.Console.OutWriter.ToString()!;
        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains(
            "GPS fix(es) are older than the newest segment",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "tracking process --reprocess",
            output,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "Run tracking process (it also",
            output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ADryRunOnProductionWritesNothing()
    {
        CliHarness harness = new(interactive: true, "prod");

        int exitCode = await harness.RunAsync(
            "--env",
            "prod",
            "tracking",
            "import-garmin",
            "--file",
            ThreeGpsFixes()
        );

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(
            (await harness.Store.CountAsync(Vessels.Nasha, null, None)).Value
        );
    }
}
