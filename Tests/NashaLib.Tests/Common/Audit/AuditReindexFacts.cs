/*
 * Module Name
 *
 *      AuditReindexFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 4
 *
 * Abstract
 *
 *      The reindex: every blob line becomes one upserted index entry, a dry
 *      run writes nothing, running it twice changes nothing, a line twice in
 *      a blob is one entry, a bad line stops it with the blob and line named,
 *      and the command refuses Local. The source is read-only by type: it has
 *      no way to write or delete a blob.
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
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class AuditReindexFacts
{
    private static readonly AuditEntry _entry = new(
        new DateTimeOffset(2026, 12, 8, 14, 30, 0, TimeSpan.Zero),
        "aaaaaaaa-0000-4000-8000-000000000001",
        Vessels.Nasha,
        AuditActions.NoteCreate,
        "note",
        "n1",
        ["text"]
    )
    {
        ParentId = "p1",
    };

    private static string Line(AuditEntry entry, string id) =>
        Encoding.UTF8.GetString(BlobAuditLog.LineFor(entry, id));

    private static AuditRecord[] Records(int count) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(idx => new AuditRecord(
                    $"{idx:x32}",
                    _entry with
                    {
                        At = _entry.At.AddMinutes(idx),
                    }
                )),
        ];

    [Fact]
    public async Task ApplyUpsertsEveryEntryOnce()
    {
        FakeSource source = new(Records(5));
        FakeIndex index = new();

        AuditReindexReport report = await new AuditReindexer(
            source,
            index
        ).RunAsync(Vessels.Nasha, apply: true, CancellationToken.None);

        Assert.Equal(new AuditReindexReport(5, 5, 5), report);
        Assert.Equal(5, index.Documents.Count);
    }

    [Fact]
    public async Task ADryRunReadsAndCountsButWritesNothing()
    {
        FakeSource source = new(Records(5));
        FakeIndex index = new();

        AuditReindexReport report = await new AuditReindexer(
            source,
            index
        ).RunAsync(Vessels.Nasha, apply: false, CancellationToken.None);

        Assert.Equal(new AuditReindexReport(5, 5, 0), report);
        Assert.Empty(index.Documents);
        Assert.Equal(0, index.Writes);
    }

    [Fact]
    public async Task RunningItTwiceLeavesTheSameIndex()
    {
        FakeSource source = new(Records(5));
        FakeIndex index = new();
        AuditReindexer reindexer = new(source, index);

        await reindexer.RunAsync(Vessels.Nasha, true, CancellationToken.None);
        Dictionary<string, AuditRecord> first = new(index.Documents);
        await reindexer.RunAsync(Vessels.Nasha, true, CancellationToken.None);

        Assert.Equal(first, index.Documents);
        Assert.Equal(5, index.Documents.Count);
    }

    [Fact]
    public async Task ALineWrittenTwiceByARetryIsOneEntry()
    {
        AuditRecord[] twice = [.. Records(2), .. Records(2)];

        AuditReindexReport report = await new AuditReindexer(
            new FakeSource(twice),
            new FakeIndex()
        ).RunAsync(Vessels.Nasha, true, CancellationToken.None);

        Assert.Equal(new AuditReindexReport(4, 2, 2), report);
    }

    [Fact]
    public async Task AnIndexFailureStopsTheRunAndReachesTheCaller()
    {
        FakeIndex index = new() { FailAfter = 2 };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AuditReindexer(new FakeSource(Records(5)), index).RunAsync(
                Vessels.Nasha,
                true,
                CancellationToken.None
            )
        );
        Assert.Equal(2, index.Documents.Count);
    }

    [Fact]
    public void ABlobLineBecomesTheEntryItWasWrittenFrom()
    {
        string text =
            Line(_entry, "id1") + Line(_entry with { ParentId = null }, "id2");

        List<AuditRecord> parsed =
        [
            .. BlobAuditSource.ParseLines(text, "nasha/2026/12/08.jsonl"),
        ];

        Assert.Equal(["id1", "id2"], parsed.Select(record => record.EntryId));
        Assert.Equal(_entry.At, parsed[0].Entry.At);
        Assert.Equal("p1", parsed[0].Entry.ParentId);
        Assert.Null(parsed[1].Entry.ParentId);
        Assert.Equal(["text"], parsed[0].Entry.ChangedFields);
    }

    [Fact]
    public void AnOlderLineWithNoParentIdStillParses()
    {
        string old =
            $"{{\"entryId\":\"id1\",\"at\":{_entry.At.ToUnixTimeMilliseconds()},\"actor\":\"{_entry.Actor}\",\"vesselId\":\"nasha\",\"action\":\"note.create\",\"targetType\":\"note\",\"targetId\":\"n1\",\"changedFields\":[\"text\"]}}\n";

        AuditRecord record = Assert.Single(
            BlobAuditSource.ParseLines(old, "nasha/2026/12/08.jsonl")
        );

        Assert.Null(record.Entry.ParentId);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"at\":1}")]
    [InlineData(
        "{\"entryId\":\"x\",\"at\":1,\"actor\":\"a\",\"vesselId\":\"nowhere\",\"action\":\"a\",\"targetType\":\"t\",\"targetId\":\"i\",\"changedFields\":[]}"
    )]
    public void ALineThatIsNotAnEntryStopsTheReadWithTheBlobAndLineNamed(
        string bad
    )
    {
        string text = Line(_entry, "id1") + bad + "\n";

        InvalidDataException thrown = Assert.Throws<InvalidDataException>(() =>
            _ = BlobAuditSource
                .ParseLines(text, "nasha/2026/12/08.jsonl")
                .ToList()
        );

        Assert.Contains("nasha/2026/12/08.jsonl line 2", thrown.Message);
    }

    [Fact]
    public async Task TheCommandRefusesALocalStoreThatHasNoIndex()
    {
        FakeConsole console = new(false);
        AuditReindexCommand command = new(
            new ServiceCollection().BuildServiceProvider(),
            console
        );

        Result result = await command.RunAsync(
            true,
            Vessels.Nasha,
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
    }

    [Fact]
    public async Task TheCommandIsADryRunUnlessApplyAndSaysSo()
    {
        FakeIndex index = new();
        FakeConsole console = new(false);
        AuditReindexCommand command = new(
            new ServiceCollection()
                .AddSingleton<IAuditRecordSource>(new FakeSource(Records(3)))
                .AddSingleton<IAuditIndex>(index)
                .BuildServiceProvider(),
            console
        );

        Result dry = await command.RunAsync(
            false,
            Vessels.Nasha,
            CancellationToken.None
        );
        string dryText = console.OutWriter.ToString();
        Result applied = await command.RunAsync(
            true,
            Vessels.Nasha,
            CancellationToken.None
        );

        Assert.True(dry.IsSuccess);
        Assert.Contains("Dry run", dryText);
        Assert.Contains("distinct: 3", dryText);
        Assert.True(applied.IsSuccess);
        Assert.Equal(3, index.Documents.Count);
    }

    [Fact]
    public async Task TheCommandRefusesAnUnknownVessel()
    {
        AuditReindexCommand command = new(
            new ServiceCollection().BuildServiceProvider(),
            new FakeConsole(false)
        );

        Result result = await command.RunAsync(
            true,
            "no-such-vessel",
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
    }

    [Fact]
    public void TheSourceInterfaceCanOnlyRead()
    {
        Assert.Equal(
            ["ReadAllAsync"],
            typeof(IAuditRecordSource)
                .GetMethods()
                .Select(method => method.Name)
        );
    }

    private sealed class FakeSource(AuditRecord[] records) : IAuditRecordSource
    {
        public async IAsyncEnumerable<AuditRecord> ReadAllAsync(
            string vesselId,
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            foreach (AuditRecord record in records)
            {
                yield return record;
            }

            await Task.CompletedTask;
        }
    }

    private sealed class FakeIndex : IAuditIndex
    {
        public Dictionary<string, AuditRecord> Documents { get; } = [];

        public int Writes { get; private set; }

        public int? FailAfter { get; init; }

        public Task UpsertAsync(
            AuditRecord record,
            CancellationToken cancellationToken
        )
        {
            if (FailAfter is { } limit && Writes >= limit)
            {
                throw new InvalidOperationException("the index is down");
            }

            Writes++;
            Documents[record.EntryId] = record;
            return Task.CompletedTask;
        }
    }
}
