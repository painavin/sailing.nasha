/*
 * Module Name
 *
 *      AuditImportTargetFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 9.2
 *      docs/architecture/export/sqlite-archive.md section 9.3
 *      docs/architecture/export/sqlite-archive.md section 9.4
 *
 * Abstract
 *
 *      Imported audit entries in the blob, SQLite and in-memory stores: the
 *      imported/ path and its blocks, the mark beside entryId, the entries
 *      never reaching a day blob of the site's own log, a blob failure
 *      thrown and an index failure returned, the mark in the search copy,
 *      and the reindex reading imported/. Azure's own behaviour under the
 *      immutability policy is not exercised here (fakes only).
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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public class AuditImportTargetFacts
{
    private static readonly DateTimeOffset _day = new(
        2026,
        12,
        8,
        14,
        30,
        0,
        TimeSpan.Zero
    );

    private static readonly ImportMark _mark = new(
        "prod-nasha",
        "archive-1",
        new DateTimeOffset(2027, 1, 5, 10, 0, 0, TimeSpan.Zero)
    );

    private readonly FakeAuditBlobContainer _container = new();

    internal static AuditRecord Record(
        int idx,
        DateTimeOffset? at = null,
        string vessel = Vessels.Nasha,
        ImportMark? mark = null,
        string[]? fields = null
    ) =>
        new(
            $"{idx:x32}",
            new AuditEntry(
                at ?? _day.AddSeconds(idx),
                "aaaaaaaa-0000-4000-8000-000000000001",
                vessel,
                AuditActions.NoteCreate,
                "note",
                $"n{idx}",
                fields ?? ["text"]
            )
        )
        {
            Imported = mark ?? _mark,
        };

    private BlobAuditImportTarget Target(IAuditIndex? index = null) =>
        new(_container, index);

    [Fact]
    public async Task EntriesGoUnderImportedWithTheMarkBesideTheEntryId()
    {
        await Target()
            .AppendBatchAsync(
                "prod-nasha",
                [Record(1)],
                CancellationToken.None
            );

        string name = Assert.Single(_container.Blobs.Keys);
        Assert.Equal("imported/prod-nasha/nasha/2026/12/08.jsonl", name);
        JsonObject line = JsonNode
            .Parse(Assert.Single(_container.Blobs[name].Lines))!
            .AsObject();
        Assert.Equal("entryId", line.First().Key);
        Assert.Equal($"{1:x32}", (string?)line["entryId"]);
        Assert.Equal("prod-nasha", (string?)line["imported"]!["source"]);
        Assert.Equal("archive-1", (string?)line["imported"]!["archive"]);
        Assert.Equal("nasha", (string?)line["vesselId"]);
        Assert.Equal(
            "aaaaaaaa-0000-4000-8000-000000000001",
            (string?)line["actor"]
        );
        AuditRecord back = Assert.Single(
            BlobAuditSource.ParseLines(_container.Blobs[name].Lines[0], name)
        );
        Assert.Equal(_mark, back.Imported);
        Assert.Equal(Record(1).Entry.At, back.Entry.At);
        Assert.Equal(Record(1).Entry.TargetId, back.Entry.TargetId);
        Assert.Equal(["text"], back.Entry.ChangedFields);
    }

    [Fact]
    public async Task ANormalEntryCarriesNoMarkAndNeverLandsUnderImported()
    {
        BlobAuditLog log = new(_container);
        AuditEntry entry = Record(1).Entry;

        await log.AppendAsync(entry, CancellationToken.None);

        string name = Assert.Single(_container.Blobs.Keys);
        Assert.Equal("nasha/2026/12/08.jsonl", name);
        Assert.DoesNotContain("imported", _container.Blobs[name].Lines[0]);
        Assert.Null(
            Assert
                .Single(
                    BlobAuditSource.ParseLines(
                        _container.Blobs[name].Lines[0],
                        name
                    )
                )
                .Imported
        );
    }

    [Fact]
    public async Task ADayIsAppendedInBlocksOfAtMostTheBlockLines()
    {
        AuditRecord[] records =
        [
            .. Enumerable.Range(0, 2500).Select(idx => Record(idx)),
        ];

        await Target()
            .AppendBatchAsync("prod-nasha", records, CancellationToken.None);

        List<string> blocks = Assert.Single(_container.Blobs.Values).Lines;
        Assert.Equal(
            [
                ArchiveFileFormat.AuditBlockLines,
                ArchiveFileFormat.AuditBlockLines,
                2500 - (2 * ArchiveFileFormat.AuditBlockLines),
            ],
            blocks.Select(block => block.Count(ch => ch == '\n'))
        );
    }

    [Fact]
    public async Task ABlockIsCutBeforeItPassesTheAppendBlockSize()
    {
        string[] fields =
        [
            .. Enumerable
                .Range(0, AuditLimits.MaxChangedFields)
                .Select(idx =>
                    $"{idx:D3}".PadRight(AuditLimits.MaxFieldNameLength, 'x')
                ),
        ];
        AuditRecord[] records =
        [
            .. Enumerable
                .Range(0, ArchiveFileFormat.AuditBlockLines)
                .Select(idx => Record(idx, fields: fields)),
        ];

        await Target()
            .AppendBatchAsync("prod-nasha", records, CancellationToken.None);

        List<string> blocks = Assert.Single(_container.Blobs.Values).Lines;
        Assert.True(blocks.Count > 1);
        Assert.All(blocks, block =>
            Assert.True(
                System.Text.Encoding.UTF8.GetByteCount(block)
                    <= BlobAuditImportTarget.MaxBlockBytes
            )
        );
        Assert.Equal(
            ArchiveFileFormat.AuditBlockLines,
            blocks.Sum(block => block.Count(ch => ch == '\n'))
        );
    }

    [Fact]
    public async Task EachUtcDayAndVesselHasItsOwnImportedBlob()
    {
        await Target()
            .AppendBatchAsync(
                "prod-nasha",
                [
                    Record(1),
                    Record(2, at: _day.AddDays(1)),
                    Record(
                        3,
                        at: new DateTimeOffset(
                            2026,
                            12,
                            8,
                            23,
                            59,
                            0,
                            TimeSpan.FromHours(-5)
                        )
                    ),
                ],
                CancellationToken.None
            );

        Assert.Equal(
            [
                "imported/prod-nasha/nasha/2026/12/08.jsonl",
                "imported/prod-nasha/nasha/2026/12/09.jsonl",
            ],
            _container.Blobs.Keys.Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public async Task AFullPartCarriesOnInTheNextOne()
    {
        _container.Blob("imported/prod-nasha/nasha/2026/12/08.jsonl").Full =
            true;

        await Target()
            .AppendBatchAsync(
                "prod-nasha",
                [Record(1)],
                CancellationToken.None
            );

        Assert.Single(
            _container
                .Blobs["imported/prod-nasha/nasha/2026/12/08.1.jsonl"]
                .Lines
        );
    }

    [Fact]
    public async Task AnEntryWithNoMarkIsRefusedAndNothingIsWritten()
    {
        AuditRecord plain = Record(1) with { Imported = null };

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Target()
                .AppendBatchAsync(
                    "prod-nasha",
                    [Record(2), plain],
                    CancellationToken.None
                )
        );

        Assert.Empty(_container.Blobs.Values.SelectMany(blob => blob.Lines));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    public async Task ASourceThatCannotBeAPathSegmentIsRefused(string source)
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Target()
                .AppendBatchAsync(source, [Record(1)], CancellationToken.None)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Target()
                .ExistingEntryIdsAsync(
                    source,
                    Vessels.Nasha,
                    CancellationToken.None
                )
        );
    }

    [Fact]
    public async Task ABlobFailureIsThrownNotSwallowed()
    {
        _container.Blob("imported/prod-nasha/nasha/2026/12/08.jsonl").Failure =
            new RequestFailedException(500, "boom");

        await Assert.ThrowsAsync<RequestFailedException>(() =>
            Target()
                .AppendBatchAsync(
                    "prod-nasha",
                    [Record(1)],
                    CancellationToken.None
                )
        );
    }

    [Fact]
    public async Task ExistingIdsAreThoseOfThatSourceAndVesselOnly()
    {
        BlobAuditImportTarget target = Target();
        await target.AppendBatchAsync(
            "prod-nasha",
            [Record(1), Record(2)],
            CancellationToken.None
        );
        await target.AppendBatchAsync(
            "prod-nasha",
            [Record(3, vessel: Vessels.Sim)],
            CancellationToken.None
        );
        await target.AppendBatchAsync(
            "other",
            [Record(4, mark: _mark with { Source = "other" })],
            CancellationToken.None
        );
        await new BlobAuditLog(_container).AppendAsync(
            Record(5).Entry,
            CancellationToken.None
        );

        IReadOnlySet<string> ids = await target.ExistingEntryIdsAsync(
            "prod-nasha",
            Vessels.Nasha,
            CancellationToken.None
        );

        Assert.Equal(
            [$"{1:x32}", $"{2:x32}"],
            ids.Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public async Task ASearchCopyFailureIsAResultNotAnException()
    {
        FailingIndex index = new();

        Result result = await Target(index)
            .IndexAsync(Record(1), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.DoesNotContain("aaaaaaaa", result.Error.Message);
        Assert.Equal(1, index.Attempts);
    }

    [Fact]
    public async Task ACancelledSearchCopyWriteIsStillCancelled()
    {
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            Target(new FailingIndex(new OperationCanceledException()))
                .IndexAsync(Record(1), CancellationToken.None)
        );
    }

    [Fact]
    public async Task TheSearchCopyCarriesTheMarkAndTheSameEntryId()
    {
        List<AuditRecord> written = [];
        Result result = await Target(new CapturingIndex(written))
            .IndexAsync(Record(1), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(_mark, Assert.Single(written).Imported);
        Assert.Equal($"{1:x32}", written[0].EntryId);
    }

    [Fact]
    public void TheCosmosDocumentCarriesTheMarkAndAnOwnEntryCarriesNone()
    {
        JsonObject marked = CosmosAuditIndex.ToDocument(Record(1));
        JsonObject own = CosmosAuditIndex.ToDocument(
            Record(2) with
            {
                Imported = null,
            }
        );

        Assert.Equal("prod-nasha", (string?)marked["imported"]!["source"]);
        Assert.Equal(_mark, CosmosAuditIndex.FromDocument(marked).Imported);
        Assert.False(own.ContainsKey("imported"));
        Assert.Null(CosmosAuditIndex.FromDocument(own).Imported);
    }

    [Fact]
    public async Task TheReindexReadsImportedBlobsOfTheVesselAndCountsThemApart()
    {
        BlobAuditImportTarget target = Target();
        await new BlobAuditLog(_container).AppendAsync(
            Record(9).Entry,
            CancellationToken.None
        );
        await target.AppendBatchAsync(
            "prod-nasha",
            [Record(1), Record(2)],
            CancellationToken.None
        );
        await target.AppendBatchAsync(
            "prod-nasha",
            [Record(3, vessel: Vessels.Sim)],
            CancellationToken.None
        );
        BlobAuditSource source = new(_container);
        CapturingIndex index = new([]);

        AuditReindexReport report = await new AuditReindexer(
            source,
            index,
            source
        ).RunAsync(Vessels.Nasha, apply: true, CancellationToken.None);

        Assert.Equal(1, report.Read);
        Assert.Equal(2, report.ImportedRead);
        Assert.Equal(2, report.ImportedDistinct);
        Assert.Equal(3, report.Written);
        Assert.Equal(
            [null, _mark, _mark],
            index
                .Written.Select(record => record.Imported)
                .OrderBy(mark => mark is null ? 0 : 1)
        );
    }

    [Fact]
    public async Task TheOwnSourceNeverReadsTheImportedArea()
    {
        await Target()
            .AppendBatchAsync(
                "prod-nasha",
                [Record(1)],
                CancellationToken.None
            );

        List<AuditRecord> own = [];
        await foreach (
            AuditRecord record in new BlobAuditSource(_container).ReadAllAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        )
        {
            own.Add(record);
        }

        Assert.Empty(own);
    }

    [Fact]
    public async Task TheInMemoryTargetKeepsTheMarkAndRefusesAnIdClash()
    {
        InMemoryAuditLog log = new();
        await log.AppendBatchAsync(
            "prod-nasha",
            [Record(1)],
            CancellationToken.None
        );

        AuditPage page = (
            await log.SearchAsync(
                new AuditQuery(Vessels.Nasha),
                CancellationToken.None
            )
        ).Value;

        Assert.Equal(_mark, Assert.Single(page.Records).Imported);
        Assert.Equal(
            [$"{1:x32}"],
            await log.ExistingEntryIdsAsync(
                "prod-nasha",
                Vessels.Nasha,
                CancellationToken.None
            )
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            log.AppendBatchAsync(
                "prod-nasha",
                [Record(1)],
                CancellationToken.None
            )
        );
    }

    private sealed class FailingIndex(Exception? failure = null) : IAuditIndex
    {
        public int Attempts { get; private set; }

        public Task UpsertAsync(
            AuditRecord record,
            CancellationToken cancellationToken
        )
        {
            Attempts++;
            throw failure ?? new InvalidOperationException("index is down");
        }
    }

    private sealed class CapturingIndex(List<AuditRecord> written) : IAuditIndex
    {
        public List<AuditRecord> Written => written;

        public Task UpsertAsync(
            AuditRecord record,
            CancellationToken cancellationToken
        )
        {
            written.Add(record);
            return Task.CompletedTask;
        }
    }
}

public sealed class SqliteAuditImportFacts : IDisposable
{
    private static readonly ImportMark _mark = new(
        "prod-nasha",
        "archive-1",
        new DateTimeOffset(2027, 1, 5, 10, 0, 0, TimeSpan.Zero)
    );

    private readonly TempSqliteFile _file = new();

    public void Dispose() => _file.Dispose();

    [Fact]
    public async Task ImportedRowsKeepTheMarkAndSearchReturnsIt()
    {
        SqliteDatabase database = _file.NewDatabase();
        SqliteAuditLog log = new(database);
        SqliteAuditImportTarget target = new(database);
        await log.AppendAsync(
            AuditImportTargetFacts.Record(9).Entry,
            CancellationToken.None
        );

        await target.AppendBatchAsync(
            "prod-nasha",
            [AuditImportTargetFacts.Record(1)],
            CancellationToken.None
        );

        AuditPage page = (
            await log.SearchAsync(
                new AuditQuery(Vessels.Nasha),
                CancellationToken.None
            )
        ).Value;
        Assert.Equal(2, page.Records.Count);
        Assert.Equal(
            _mark,
            page.Records.Single(r => r.EntryId == $"{1:x32}").Imported
        );
        Assert.Null(page.Records.Single(r => r.EntryId != $"{1:x32}").Imported);
    }

    [Fact]
    public async Task ARerunIsANoOpButAnIdClashWithAnOwnEntryThrows()
    {
        SqliteDatabase database = _file.NewDatabase();
        SqliteAuditLog log = new(database);
        SqliteAuditImportTarget target = new(database);
        AuditRecord record = AuditImportTargetFacts.Record(1);
        await target.AppendBatchAsync(
            "prod-nasha",
            [record],
            CancellationToken.None
        );

        await target.AppendBatchAsync(
            "prod-nasha",
            [record],
            CancellationToken.None
        );

        Assert.Single(
            (
                await log.SearchAsync(
                    new AuditQuery(Vessels.Nasha),
                    CancellationToken.None
                )
            )
                .Value
                .Records
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            target.AppendBatchAsync(
                "someone-else",
                [
                    record with
                    {
                        Imported = _mark with { Source = "someone-else" },
                    },
                ],
                CancellationToken.None
            )
        );
    }

    [Fact]
    public async Task ExistingIdsAndTheExportSourceSeparateOwnFromImported()
    {
        SqliteDatabase database = _file.NewDatabase();
        SqliteAuditLog log = new(database);
        SqliteAuditImportTarget target = new(database);
        await log.AppendAsync(
            AuditImportTargetFacts.Record(9).Entry,
            CancellationToken.None
        );
        await target.AppendBatchAsync(
            "prod-nasha",
            [AuditImportTargetFacts.Record(1)],
            CancellationToken.None
        );

        IReadOnlySet<string> ids = await target.ExistingEntryIdsAsync(
            "prod-nasha",
            Vessels.Nasha,
            CancellationToken.None
        );
        IReadOnlySet<string> none = await target.ExistingEntryIdsAsync(
            "other",
            Vessels.Nasha,
            CancellationToken.None
        );
        List<AuditRecord> own = [];
        await foreach (
            AuditRecord record in new SqliteAuditSource(database).ReadAllAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        )
        {
            own.Add(record);
        }

        Assert.Equal([$"{1:x32}"], ids);
        Assert.Empty(none);
        Assert.Null(Assert.Single(own).Imported);
    }

    [Fact]
    public async Task AnEntryWithNoMarkForTheSourceIsRefused()
    {
        SqliteAuditImportTarget target = new(_file.NewDatabase());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            target.AppendBatchAsync(
                "prod-nasha",
                [AuditImportTargetFacts.Record(1) with { Imported = null }],
                CancellationToken.None
            )
        );
    }
}
