/*
 * Module Name
 *
 *      BlobAuditLogFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/common/storage.md section 2
 *      docs/architecture/common/audit-search.md section 3
 *
 * Abstract
 *
 *      The write-once audit log: one JSON line per entry in the vessel's blob
 *      for the UTC day, the day's blob created on first use (racing appends
 *      included), and every failure thrown, never swallowed. Fakes subclass the
 *      Azure SDK clients, as the SDK is designed for.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Core;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class BlobAuditLogFacts
{
    private static readonly AuditEntry _entry = new(
        new DateTimeOffset(2026, 12, 8, 14, 30, 0, TimeSpan.Zero),
        "aaaaaaaa-0000-4000-8000-000000000001",
        Vessels.Nasha,
        AuditActions.ProjectUpdate,
        "project",
        "p1",
        ["status", "blockedReason"]
    );

    private readonly FakeAuditContainer _container = new();

    private BlobAuditLog Log => new(_container);

    [Fact]
    public async Task TheDaysFirstEntryCreatesItsBlobThenAppendsOneLine()
    {
        await Log.AppendAsync(_entry, CancellationToken.None);

        FakeAppendBlob blob = _container.Blobs["nasha/2026/12/08.jsonl"];
        Assert.Equal(1, blob.Creates);
        Assert.Equal(BlobAuditLog.ContentType, blob.ContentType);
        string line = Assert.Single(blob.Lines);
        using JsonDocument json = JsonDocument.Parse(line);
        Assert.Equal(
            new DateTimeOffset(
                2026,
                12,
                8,
                14,
                30,
                0,
                TimeSpan.Zero
            ).ToUnixTimeMilliseconds(),
            json.RootElement.GetProperty("at").GetInt64()
        );
        Assert.Equal(
            "project.update",
            json.RootElement.GetProperty("action").GetString()
        );
        Assert.Equal(
            ["status", "blockedReason"],
            json.RootElement.GetProperty("changedFields")
                .EnumerateArray()
                .Select(field => field.GetString())
        );
    }

    [Fact]
    public async Task LaterEntriesAppendWithoutCreatingAgain()
    {
        await Log.AppendAsync(_entry, CancellationToken.None);
        await Log.AppendAsync(
            _entry with
            {
                Action = AuditActions.TaskCreate,
            },
            CancellationToken.None
        );

        FakeAppendBlob blob = _container.Blobs["nasha/2026/12/08.jsonl"];
        Assert.Equal(1, blob.Creates);
        Assert.Equal(2, blob.Lines.Count);
    }

    [Theory]
    [InlineData(
        "2026-12-08T23:30:00-05:00",
        Vessels.Nasha,
        "nasha/2026/12/09.jsonl"
    )]
    [InlineData(
        "2026-01-01T00:00:00+00:00",
        Vessels.Sim,
        "sim/2026/01/01.jsonl"
    )]
    public void EachVesselHasABlobPerUtcDay(
        string at,
        string vesselId,
        string expected
    )
    {
        AuditEntry entry = _entry with
        {
            At = DateTimeOffset.Parse(
                at,
                System.Globalization.CultureInfo.InvariantCulture
            ),
            VesselId = vesselId,
        };

        Assert.Equal(expected, BlobAuditLog.BlobNameFor(entry));
    }

    [Fact]
    public void AnEntryIsAlwaysExactlyOneLine()
    {
        string line = Encoding.UTF8.GetString(
            BlobAuditLog.LineFor(_entry with { TargetId = "two\nlines" }, "e1")
        );

        Assert.EndsWith("\n", line, StringComparison.Ordinal);
        Assert.Equal(1, line.Count(character => character == '\n'));
    }

    [Fact]
    public async Task AnotherAppendCreatingTheBlobFirstIsFine()
    {
        _container.Blob("nasha/2026/12/08.jsonl").CreatedByAnotherAppend = true;

        await Log.AppendAsync(_entry, CancellationToken.None);

        Assert.Single(_container.Blobs["nasha/2026/12/08.jsonl"].Lines);
    }

    [Fact]
    public async Task AFailedAppendThrows()
    {
        _container.Blob("nasha/2026/12/08.jsonl").Failure =
            new RequestFailedException(
                403,
                "This request is not authorized.",
                "AuthorizationPermissionMismatch",
                null
            );

        RequestFailedException thrown =
            await Assert.ThrowsAsync<RequestFailedException>(() =>
                Log.AppendAsync(_entry, CancellationToken.None)
            );

        Assert.Equal(403, thrown.Status);
    }

    [Fact]
    public async Task AFailedCreateThrows()
    {
        _container.Blob("nasha/2026/12/08.jsonl").CreateFailure =
            new RequestFailedException(
                404,
                "The specified container does not exist.",
                "ContainerNotFound",
                null
            );

        await Assert.ThrowsAsync<RequestFailedException>(() =>
            Log.AppendAsync(_entry, CancellationToken.None)
        );
    }

    [Fact]
    public async Task EachLineCarriesItsOwnEntryId()
    {
        await Log.AppendAsync(_entry, CancellationToken.None);
        await Log.AppendAsync(_entry, CancellationToken.None);

        List<string?> ids = _container
            .Blobs["nasha/2026/12/08.jsonl"]
            .Lines.Select(line =>
                JsonDocument
                    .Parse(line)
                    .RootElement.GetProperty("entryId")
                    .GetString()
            )
            .ToList();
        Assert.Equal(2, ids.Distinct().Count());
        Assert.All(ids, id => Assert.False(string.IsNullOrEmpty(id)));
    }

    [Fact]
    public async Task AFullDayCarriesOnInItsNextPart()
    {
        _container.Blob("nasha/2026/12/08.jsonl").Full = true;
        _container.Blob("nasha/2026/12/08.1.jsonl").Full = true;
        BlobAuditLog log = Log;

        await log.AppendAsync(_entry, CancellationToken.None);
        await log.AppendAsync(_entry, CancellationToken.None);

        Assert.Equal(
            2,
            _container.Blobs["nasha/2026/12/08.2.jsonl"].Lines.Count
        );
        // The second append went straight to the part in use.
        Assert.Equal(1, _container.Blobs["nasha/2026/12/08.jsonl"].Attempts);
        Assert.Equal(1, _container.Blobs["nasha/2026/12/08.1.jsonl"].Attempts);
    }

    [Fact]
    public async Task ADayWithEveryPartFullThrows()
    {
        foreach (int part in Enumerable.Range(0, BlobAuditLog.MaxPartsPerDay))
        {
            _container.Blob(BlobAuditLog.BlobNameFor(_entry, part)).Full = true;
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Log.AppendAsync(_entry, CancellationToken.None)
        );
    }

    [Theory]
    [InlineData(AuditLimits.MaxTargetIdLength + 1, 1, 1)]
    [InlineData(1, AuditLimits.MaxChangedFields + 1, 1)]
    [InlineData(1, 1, AuditLimits.MaxFieldNameLength + 1)]
    [InlineData(1, 1, 0)]
    public async Task EntriesOverTheLimitsAreBugs(
        int targetIdLength,
        int fieldCount,
        int fieldNameLength
    )
    {
        AuditEntry entry = _entry with
        {
            TargetId = new string('t', targetIdLength),
            ChangedFields = Enumerable
                .Repeat(new string('f', fieldNameLength), fieldCount)
                .ToList(),
        };

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Log.AppendAsync(entry, CancellationToken.None)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            new InMemoryAuditLog().AppendAsync(entry, CancellationToken.None)
        );
        Assert.Empty(_container.Blobs);
    }

    [Fact]
    public async Task EntriesAtTheLimitsAreKept()
    {
        AuditEntry entry = _entry with
        {
            TargetId = new string('t', AuditLimits.MaxTargetIdLength),
            ChangedFields = Enumerable
                .Repeat(
                    new string('f', AuditLimits.MaxFieldNameLength),
                    AuditLimits.MaxChangedFields
                )
                .ToList(),
        };

        await Log.AppendAsync(entry, CancellationToken.None);

        Assert.Single(_container.Blobs["nasha/2026/12/08.jsonl"].Lines);
    }

    [Fact]
    public async Task TheInMemoryLogRefusesUnknownVesselsToo()
    {
        InMemoryAuditLog log = new();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            log.AppendAsync(
                _entry with
                {
                    VesselId = "../nasha",
                },
                CancellationToken.None
            )
        );
        Assert.Empty(log.Entries);
    }

    [Fact]
    public async Task AnUnknownVesselIsABug()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Log.AppendAsync(
                _entry with
                {
                    VesselId = "../nasha",
                },
                CancellationToken.None
            )
        );
        Assert.Empty(_container.Blobs);
    }

    private BlobAuditLog LogWith(IAuditIndex index, FakeLogger logger) =>
        new(_container, index, logger);

    [Fact]
    public async Task TheIndexCopyIsWrittenAfterTheBlobWithTheSameEntryId()
    {
        RecordingIndex index = new(_container);

        await LogWith(index, new FakeLogger())
            .AppendAsync(
                _entry with
                {
                    ParentId = "p1",
                },
                CancellationToken.None
            );

        AuditRecord copy = Assert.Single(index.Records);
        Assert.Equal(1, index.BlobLinesWhenWritten);
        string line = Assert.Single(
            _container.Blobs["nasha/2026/12/08.jsonl"].Lines
        );
        using JsonDocument json = JsonDocument.Parse(line);
        Assert.Equal(
            json.RootElement.GetProperty("entryId").GetString(),
            copy.EntryId
        );
        Assert.Equal(
            "p1",
            json.RootElement.GetProperty("parentId").GetString()
        );
        Assert.Equal("p1", copy.Entry.ParentId);
    }

    [Fact]
    public async Task TheBlobLineIsTheSameWithOrWithoutAnIndex()
    {
        FakeAuditContainer other = new();
        await new BlobAuditLog(other).AppendAsync(
            _entry,
            CancellationToken.None
        );
        await LogWith(new RecordingIndex(_container), new FakeLogger())
            .AppendAsync(_entry, CancellationToken.None);

        static JsonObject WithoutId(string line)
        {
            JsonObject json = JsonNode.Parse(line)!.AsObject();
            json.Remove("entryId");
            return json;
        }

        Assert.Equal(
            WithoutId(other.Blobs["nasha/2026/12/08.jsonl"].Lines[0])
                .ToJsonString(),
            WithoutId(_container.Blobs["nasha/2026/12/08.jsonl"].Lines[0])
                .ToJsonString()
        );
    }

    [Fact]
    public async Task AnIndexFailureLeavesTheRequestSuccessfulAndIsLoggedAsAnError()
    {
        FakeLogger logger = new();
        RecordingIndex index = new(_container)
        {
            Failure = new InvalidOperationException("cosmos is down"),
        };

        await LogWith(index, logger)
            .AppendAsync(
                _entry with
                {
                    TargetId = "p-secret-free",
                },
                CancellationToken.None
            );

        Assert.Single(_container.Blobs["nasha/2026/12/08.jsonl"].Lines);
        FakeLogRecord record = Assert.Single(logger.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Error, record.Level);
        Assert.Contains(AuditActions.ProjectUpdate, record.Message);
        Assert.Contains("p-secret-free", record.Message);
        Assert.DoesNotContain("status", record.Message);
        Assert.IsType<InvalidOperationException>(record.Exception);
    }

    [Fact]
    public async Task ABlobFailureStillThrowsAndNothingIsIndexed()
    {
        _container.Blob("nasha/2026/12/08.jsonl").Failure =
            new RequestFailedException(
                403,
                "This request is not authorized.",
                "AuthorizationPermissionMismatch",
                null
            );
        RecordingIndex index = new(_container);

        await Assert.ThrowsAsync<RequestFailedException>(() =>
            LogWith(index, new FakeLogger())
                .AppendAsync(_entry, CancellationToken.None)
        );

        Assert.Empty(index.Records);
    }

    [Fact]
    public async Task AParentIdIsInTheBlobLineOnlyWhenThereIsOne()
    {
        await Log.AppendAsync(_entry, CancellationToken.None);
        await Log.AppendAsync(
            _entry with
            {
                ParentId = "p1",
            },
            CancellationToken.None
        );

        List<string> lines = _container.Blobs["nasha/2026/12/08.jsonl"].Lines;
        Assert.DoesNotContain("parentId", lines[0]);
        Assert.Contains("\"parentId\":\"p1\"", lines[1]);
    }

    private sealed class RecordingIndex(FakeAuditContainer container)
        : IAuditIndex
    {
        public List<AuditRecord> Records { get; } = [];

        public int BlobLinesWhenWritten { get; private set; }

        public Exception? Failure { get; init; }

        public Task UpsertAsync(
            AuditRecord record,
            CancellationToken cancellationToken
        )
        {
            BlobLinesWhenWritten = container.Blobs.Values.Sum(blob =>
                blob.Lines.Count
            );
            if (Failure is not null)
            {
                throw Failure;
            }

            Records.Add(record);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAuditContainer : BlobContainerClient
    {
        public Dictionary<string, FakeAppendBlob> Blobs { get; } = [];

        public FakeAppendBlob Blob(string name)
        {
            if (!Blobs.TryGetValue(name, out FakeAppendBlob? blob))
            {
                blob = new FakeAppendBlob();
                Blobs[name] = blob;
            }

            return blob;
        }

        protected override AppendBlobClient GetAppendBlobClientCore(
            string blobName
        ) => Blob(blobName);
    }

    private sealed class FakeAppendBlob : AppendBlobClient
    {
        private bool _exists;

        public List<string> Lines { get; } = [];

        public int Creates { get; private set; }

        public string? ContentType { get; private set; }

        public bool CreatedByAnotherAppend { get; set; }

        public RequestFailedException? Failure { get; set; }

        public RequestFailedException? CreateFailure { get; set; }

        // Holds its 50,000 blocks already.
        public bool Full { get; set; }

        public int Attempts { get; private set; }

        public override Task<Response<BlobAppendInfo>> AppendBlockAsync(
            Stream content,
            AppendBlobAppendBlockOptions? options = null,
            CancellationToken cancellationToken = default
        )
        {
            Attempts++;
            if (Failure is not null)
            {
                throw Failure;
            }

            if (Full)
            {
                throw new RequestFailedException(
                    409,
                    "The committed block count cannot exceed the maximum limit.",
                    BlobErrorCode.BlockCountExceedsLimit.ToString(),
                    null
                );
            }

            if (!_exists)
            {
                throw new RequestFailedException(
                    404,
                    "The specified blob does not exist.",
                    BlobErrorCode.BlobNotFound.ToString(),
                    null
                );
            }

            using StreamReader reader = new StreamReader(
                content,
                Encoding.UTF8
            );
            Lines.Add(reader.ReadToEnd());
            return Task.FromResult(
                Response.FromValue(
                    BlobsModelFactory.BlobAppendInfo(
                        new ETag("\"1\""),
                        DateTimeOffset.UnixEpoch,
                        null,
                        null,
                        null,
                        Lines.Count,
                        false,
                        null,
                        null
                    ),
                    new FakeResponse(201)
                )
            );
        }

        public override Task<Response<BlobContentInfo>> CreateIfNotExistsAsync(
            AppendBlobCreateOptions options,
            CancellationToken cancellationToken = default
        )
        {
            if (CreateFailure is not null)
            {
                throw CreateFailure;
            }

            // Already there: the SDK answers null rather than throwing.
            if (CreatedByAnotherAppend || _exists)
            {
                _exists = true;
                return Task.FromResult<Response<BlobContentInfo>>(null!);
            }

            _exists = true;
            Creates++;
            ContentType = options?.HttpHeaders?.ContentType;
            return Task.FromResult(
                Response.FromValue(
                    BlobsModelFactory.BlobContentInfo(
                        new ETag("\"0\""),
                        DateTimeOffset.UnixEpoch,
                        null,
                        null,
                        0
                    ),
                    new FakeResponse(201)
                )
            );
        }
    }

    private sealed class FakeResponse(int status) : Response
    {
        public override int Status => status;

        public override string ReasonPhrase => string.Empty;

        public override Stream? ContentStream { get; set; }

        public override string ClientRequestId { get; set; } = string.Empty;

        public override void Dispose() { }

        protected override bool ContainsHeader(string name) => false;

        protected override IEnumerable<HttpHeader> EnumerateHeaders() => [];

        protected override bool TryGetHeader(
            string name,
            [NotNullWhen(true)] out string? value
        )
        {
            value = null;
            return false;
        }

        protected override bool TryGetHeaderValues(
            string name,
            [NotNullWhen(true)] out IEnumerable<string>? values
        )
        {
            values = null;
            return false;
        }
    }
}
