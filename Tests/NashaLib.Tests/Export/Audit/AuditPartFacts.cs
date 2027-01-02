/*
 * Module Name
 *
 *      AuditPartFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 9
 *
 * Abstract
 *
 *      The audit part over fake archive files: the export writes the vessel's
 *      own entries once each and never sim or imported ones; the import
 *      writes blob then search copy with the same id and the mark, skips what
 *      is there, lists search copy failures and ends in a failure status,
 *      throws on a blob failure, and does nothing as another vessel. Fakes
 *      only: no SQLite archive file and no Azure.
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
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public class AuditPartFacts
{
    private static readonly DateTimeOffset _now = new(
        2027,
        1,
        5,
        10,
        0,
        0,
        TimeSpan.Zero
    );

    private static AuditRecord Own(int idx, string vessel = Vessels.Nasha) =>
        AuditImportTargetFacts.Record(idx, vessel: vessel) with
        {
            Imported = null,
        };

    private static ArchiveFileManifest Manifest(
        string vessel = Vessels.Nasha,
        bool withAudit = true
    ) =>
        new()
        {
            Format = ArchiveFileFormat.Format,
            Version = ArchiveFileFormat.Version,
            VesselId = vessel,
            ExportedFrom = "prod",
            ArchiveId = "archive-1",
            StartedAt = _now,
            FinishedAt = _now,
            Parts = new ArchiveManifestParts
            {
                Audit = withAudit ? new ArchiveAuditCount(0, null, null) : null,
            },
        };

    // ---- export

    [Fact]
    public async Task TheExportWritesEachOwnEntryOnceInBlocks()
    {
        FakeWriter writer = new();
        AuditRecord[] records =
        [
            .. Enumerable.Range(0, 2500).Select(idx => Own(idx)),
            Own(3),
        ];

        Result<ArchiveAuditCount> result = await new AuditExporter(
            new FakeSource(records)
        ).ExportAsync(writer, Vessels.Nasha, CancellationToken.None);

        Assert.Equal(2500, result.Value.Count);
        Assert.Equal(records[0].Entry.At, result.Value.First);
        Assert.Equal(records[2499].Entry.At, result.Value.Last);
        Assert.Equal(
            [
                ArchiveFileFormat.AuditBlockLines,
                ArchiveFileFormat.AuditBlockLines,
                500,
            ],
            writer.Batches.Select(batch => batch.Count)
        );
        Assert.Equal(
            2500,
            writer
                .Batches.SelectMany(batch => batch)
                .Select(r => r.EntryId)
                .Distinct()
                .Count()
        );
    }

    [Fact]
    public async Task TheExportNeverTakesTheSimVesselAndNeverReadsIt()
    {
        FakeWriter writer = new();
        FakeSource source = new([Own(1, Vessels.Sim)]);

        Result<ArchiveAuditCount> result = await new AuditExporter(
            source
        ).ExportAsync(writer, Vessels.Sim, CancellationToken.None);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.False(AuditExporter.IsExportable(Vessels.Sim));
        Assert.True(AuditExporter.IsExportable(Vessels.Nasha));
        Assert.Equal(0, source.Reads);
        Assert.Empty(writer.Batches);
    }

    [Fact]
    public async Task TheExportLeavesOutEntriesThisSiteImported()
    {
        FakeWriter writer = new();
        AuditRecord imported = AuditImportTargetFacts.Record(2);

        Result<ArchiveAuditCount> result = await new AuditExporter(
            new FakeSource([Own(1), imported])
        ).ExportAsync(writer, Vessels.Nasha, CancellationToken.None);

        Assert.Equal(1, result.Value.Count);
        Assert.Equal(
            [$"{1:x32}"],
            writer.Batches.SelectMany(batch => batch).Select(r => r.EntryId)
        );
    }

    [Fact]
    public async Task TheExportStopsOnAnEntryOfAnotherVessel()
    {
        Result<ArchiveAuditCount> result = await new AuditExporter(
            new FakeSource([Own(1), Own(2, Vessels.Sim)])
        ).ExportAsync(new FakeWriter(), Vessels.Nasha, CancellationToken.None);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains($"{2:x32}", result.Error!.Message);
    }

    [Fact]
    public async Task AnEmptyAuditExportsAZeroCountWithNoTimes()
    {
        Result<ArchiveAuditCount> result = await new AuditExporter(
            new FakeSource([])
        ).ExportAsync(new FakeWriter(), Vessels.Nasha, CancellationToken.None);

        Assert.Equal(new ArchiveAuditCount(0, null, null), result.Value);
    }

    [Fact]
    public async Task TheLocalSourceGivesOwnRowsOnlyAndExportsThem()
    {
        using TempSqliteFile file = new();
        SqliteDatabase database = file.NewDatabase();
        SqliteAuditLog log = new(database);
        await log.AppendAsync(Own(1).Entry, CancellationToken.None);
        await new SqliteAuditImportTarget(database).AppendBatchAsync(
            "prod-nasha",
            [AuditImportTargetFacts.Record(2)],
            CancellationToken.None
        );
        FakeWriter writer = new();

        Result<ArchiveAuditCount> result = await new AuditExporter(
            new SqliteAuditSource(database)
        ).ExportAsync(writer, Vessels.Nasha, CancellationToken.None);

        Assert.Equal(1, result.Value.Count);
        Assert.Null(Assert.Single(writer.Batches.Single()).Imported);
    }

    // ---- import

    private static AuditImportOptions Options(
        bool apply = true,
        string vessel = Vessels.Nasha,
        string source = "prod-nasha",
        Func<double, CancellationToken, Task>? pace = null
    ) =>
        new()
        {
            Source = source,
            TargetVesselId = vessel,
            Apply = apply,
            Pace = pace,
        };

    private static AuditImporter Importer(
        FakeTarget target,
        ILogger? logger = null
    ) => new(target, new FakeTimeProvider(_now), logger);

    [Fact]
    public async Task TheImportWritesTheBlobThenTheSearchCopyWithTheSameIdAndMark()
    {
        FakeTarget target = new();
        FakeReader reader = new(Manifest(), [Own(1), Own(2)]);

        Result<AuditImportReport> result = await Importer(target)
            .ImportAsync(reader, Options(), CancellationToken.None);

        AuditImportReport report = result.Value;
        Assert.Equal(2, report.Written);
        Assert.Equal(0, report.Skipped);
        Assert.True(report.Status.IsSuccess);
        Assert.Equal("imported/prod-nasha/nasha/", report.Prefix);
        Assert.Equal(
            ["append:2", "index:" + $"{1:x32}", "index:" + $"{2:x32}"],
            target.Events
        );
        ImportMark mark = Assert.Single(
            target.Appended.Select(record => record.Imported).Distinct()
        )!;
        Assert.Equal(new ImportMark("prod-nasha", "archive-1", _now), mark);
        Assert.Equal(target.Appended, target.Indexed);
        Assert.Equal(Own(1).Entry.Actor, target.Appended[0].Entry.Actor);
    }

    [Fact]
    public async Task AReRunWritesOnlyWhatIsMissing()
    {
        FakeTarget target = new() { Existing = [$"{1:x32}"] };
        FakeReader reader = new(Manifest(), [Own(1), Own(2), Own(2)]);

        AuditImportReport report = (
            await Importer(target)
                .ImportAsync(reader, Options(), CancellationToken.None)
        ).Value;

        Assert.Equal(3, report.Read);
        Assert.Equal(1, report.Written);
        Assert.Equal(2, report.Skipped);
        Assert.Equal([$"{2:x32}"], target.Appended.Select(r => r.EntryId));
    }

    [Fact]
    public async Task ADryRunCountsAndWritesNothing()
    {
        FakeTarget target = new() { Existing = [$"{1:x32}"] };

        AuditImportReport report = (
            await Importer(target)
                .ImportAsync(
                    new FakeReader(Manifest(), [Own(1), Own(2), Own(3)]),
                    Options(apply: false),
                    CancellationToken.None
                )
        ).Value;

        Assert.Equal(2, report.Written);
        Assert.Equal(1, report.Skipped);
        Assert.Equal(Own(1).Entry.At, report.First);
        Assert.Equal(Own(3).Entry.At, report.Last);
        Assert.Empty(target.Events);
    }

    [Fact]
    public async Task AsAnotherVesselThePartIsSkippedWithAReasonAndNothingIsRead()
    {
        FakeTarget target = new();
        FakeReader reader = new(Manifest(), [Own(1)]);

        AuditImportReport report = (
            await Importer(target)
                .ImportAsync(
                    reader,
                    Options(vessel: Vessels.Sim),
                    CancellationToken.None
                )
        ).Value;

        Assert.NotNull(report.SkippedBecause);
        Assert.Equal(0, report.Written);
        Assert.Empty(target.Events);
        Assert.Equal(0, target.ExistingReads);
        Assert.Equal(0, reader.EntryReads);
    }

    [Fact]
    public async Task AnArchiveWithoutTheAuditPartIsSkipped()
    {
        FakeTarget target = new();

        AuditImportReport report = (
            await Importer(target)
                .ImportAsync(
                    new FakeReader(Manifest(withAudit: false), []),
                    Options(),
                    CancellationToken.None
                )
        ).Value;

        Assert.NotNull(report.SkippedBecause);
        Assert.Empty(target.Events);
    }

    [Fact]
    public async Task ASearchCopyFailureIsListedLoggedAndEndsInAFailureStatus()
    {
        FakeTarget target = new() { IndexFails = true };
        FakeLogger logger = new();
        AuditRecord[] records =
        [
            .. Enumerable
                .Range(0, ExportOptions.MaxListedDifferences + 10)
                .Select(idx => Own(idx)),
        ];

        AuditImportReport report = (
            await Importer(target, logger)
                .ImportAsync(
                    new FakeReader(Manifest(), records),
                    Options(),
                    CancellationToken.None
                )
        ).Value;

        Assert.Equal(records.Length, report.Written);
        Assert.Equal(records.Length, report.IndexMissing);
        Assert.Equal(
            ExportOptions.MaxListedDifferences,
            report.IndexMissingIds.Count
        );
        Assert.True(report.Status.IsFailure);
        Assert.Contains("audit reindex --apply", report.Status.Error.Message);
        Assert.Contains(
            $"{records.Length} search copies were not written",
            report.Status.Error.Message
        );
        Assert.Equal(
            records.Length,
            logger
                .Collector.GetSnapshot()
                .Count(record => record.Level == LogLevel.Error)
        );
        Assert.Equal(records.Length, report.Counts["audit.indexMissing"]);
    }

    [Fact]
    public async Task ABlobFailureThrowsAndNoSearchCopyIsWrittenForThatBatch()
    {
        FakeTarget target = new() { AppendFails = true };

        await Assert.ThrowsAsync<IOException>(() =>
            Importer(target)
                .ImportAsync(
                    new FakeReader(Manifest(), [Own(1)]),
                    Options(),
                    CancellationToken.None
                )
        );

        Assert.Empty(target.Indexed);
    }

    [Fact]
    public async Task BatchesAreAtMostOneBlockOfLines()
    {
        FakeTarget target = new();

        await Importer(target)
            .ImportAsync(
                new FakeReader(
                    Manifest(),
                    [.. Enumerable.Range(0, 2500).Select(idx => Own(idx))]
                ),
                Options(),
                CancellationToken.None
            );

        Assert.Equal([1000, 1000, 500], target.BatchSizes);
    }

    [Fact]
    public async Task TheSearchCopyWritesArePaced()
    {
        int paced = 0;

        await Importer(new FakeTarget())
            .ImportAsync(
                new FakeReader(Manifest(), [Own(1), Own(2), Own(3)]),
                Options(
                    pace: (units, _) =>
                    {
                        Assert.Equal(AuditImporter.UpsertRequestUnits, units);
                        paced++;
                        return Task.CompletedTask;
                    }
                ),
                CancellationToken.None
            );

        Assert.Equal(3, paced);
    }

    [Fact]
    public async Task AnArchiveEntryThatAlreadyCarriesAMarkIsRefused()
    {
        FakeTarget target = new();

        Result<AuditImportReport> result = await Importer(target)
            .ImportAsync(
                new FakeReader(Manifest(), [AuditImportTargetFacts.Record(1)]),
                Options(),
                CancellationToken.None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Empty(target.Appended);
    }

    [Fact]
    public async Task AnArchiveEntryOfAnotherVesselIsRefused()
    {
        Result<AuditImportReport> result = await Importer(new FakeTarget())
            .ImportAsync(
                new FakeReader(Manifest(), [Own(1, Vessels.Sim)]),
                Options(),
                CancellationToken.None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("")]
    public async Task ASourceNameThatCannotBeAPathIsRefused(string source)
    {
        FakeTarget target = new();

        Result<AuditImportReport> result = await Importer(target)
            .ImportAsync(
                new FakeReader(Manifest(), [Own(1)]),
                Options(source: source),
                CancellationToken.None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Empty(target.Events);
    }

    [Fact]
    public async Task AnArchiveWithNoManifestIsRefused()
    {
        Result<AuditImportReport> result = await Importer(new FakeTarget())
            .ImportAsync(
                new FakeReader(null, []),
                Options(),
                CancellationToken.None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
    }

    [Fact]
    public async Task TheCountsCarryNumbersOnly()
    {
        AuditImportReport report = (
            await Importer(new FakeTarget())
                .ImportAsync(
                    new FakeReader(Manifest(), [Own(1)]),
                    Options(),
                    CancellationToken.None
                )
        ).Value;

        Assert.Equal(
            [
                "audit.indexMissing",
                "audit.read",
                "audit.skipped",
                "audit.written",
            ],
            report.Counts.Keys.Order(StringComparer.Ordinal)
        );
    }

    // ---- fakes

    private sealed class FakeSource(AuditRecord[] records) : IAuditRecordSource
    {
        public int Reads { get; private set; }

        public async IAsyncEnumerable<AuditRecord> ReadAllAsync(
            string vesselId,
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            Reads++;
            foreach (AuditRecord record in records)
            {
                yield return record;
            }

            await Task.CompletedTask;
        }
    }

    private sealed class FakeWriter : IArchiveWriter
    {
        public List<List<AuditRecord>> Batches { get; } = [];

        public string Path => "fake";

        public Task AddAuditEntriesAsync(
            IReadOnlyList<AuditRecord> records,
            CancellationToken cancellationToken
        )
        {
            Batches.Add([.. records]);
            return Task.CompletedTask;
        }

        public Task AddDocumentsAsync(
            IReadOnlyList<ArchiveDocument> documents,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task<ArchiveFileInfo> AddFileAsync(
            string container,
            string name,
            string? contentType,
            IReadOnlyDictionary<string, string> metadata,
            Stream content,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task AddSettingsAsync(
            IReadOnlyList<ArchiveSettingRow> settings,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task<Result<string>> SealAsync(
            ArchiveFileManifest manifest,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeReader(
        ArchiveFileManifest? manifest,
        AuditRecord[] records
    ) : IArchiveReader
    {
        public int EntryReads { get; private set; }

        public string Path => "fake";

        public Task<ArchiveFileManifest?> ReadManifestAsync(
            CancellationToken cancellationToken
        ) => Task.FromResult(manifest);

        public async IAsyncEnumerable<AuditRecord> ReadAuditEntriesAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            EntryReads++;
            foreach (AuditRecord record in records)
            {
                yield return record;
            }

            await Task.CompletedTask;
        }

        public IAsyncEnumerable<ArchiveDocument> ReadDocumentsAsync(
            string? container,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public IAsyncEnumerable<ArchiveFileInfo> ReadFileIndexAsync(
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task<Stream> OpenFileAsync(
            string container,
            string name,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public IAsyncEnumerable<ArchiveSettingRow> ReadSettingsAsync(
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task<ArchiveCounts> CountAsync(
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task<string> IntegrityCheckAsync(
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeTarget : IAuditImportTarget
    {
        public HashSet<string> Existing { get; init; } = [];

        public bool IndexFails { get; init; }

        public bool AppendFails { get; init; }

        public int ExistingReads { get; private set; }

        public List<string> Events { get; } = [];

        public List<AuditRecord> Appended { get; } = [];

        public List<AuditRecord> Indexed { get; } = [];

        public List<int> BatchSizes { get; } = [];

        public Task<IReadOnlySet<string>> ExistingEntryIdsAsync(
            string source,
            string vesselId,
            CancellationToken cancellationToken
        )
        {
            ExistingReads++;
            return Task.FromResult<IReadOnlySet<string>>(Existing);
        }

        public Task AppendBatchAsync(
            string source,
            IReadOnlyList<AuditRecord> records,
            CancellationToken cancellationToken
        )
        {
            if (AppendFails)
            {
                throw new IOException("the blob is down");
            }

            Events.Add($"append:{records.Count}");
            BatchSizes.Add(records.Count);
            Appended.AddRange(records);
            return Task.CompletedTask;
        }

        public Task<Result> IndexAsync(
            AuditRecord record,
            CancellationToken cancellationToken
        )
        {
            Events.Add($"index:{record.EntryId}");
            Indexed.Add(record);
            return Task.FromResult(
                IndexFails
                    ? Result.Failure(Error.Busy("down"))
                    : Result.Success()
            );
        }
    }
}
