/*
 * Module Name
 *
 *      CosmosAuditIndexFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 3
 *
 * Abstract
 *
 *      The Azure index store: the document an entry becomes (its own id as
 *      the document id, so a write is an upsert), the fixed query text and
 *      parameters for each filter, and a page cut from what the container
 *      answers. The container is a stand-in; the repo has no Cosmos emulator
 *      double, so the query text itself is checked here and not run.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class CosmosAuditIndexFacts
{
    private static readonly DateTimeOffset _at = new(
        2026,
        12,
        8,
        14,
        30,
        0,
        TimeSpan.Zero
    );

    private static readonly AuditRecord _record = new(
        "0123456789abcdef0123456789abcdef",
        new AuditEntry(
            _at,
            "aaaaaaaa-0000-4000-8000-000000000001",
            Vessels.Nasha,
            AuditActions.NoteCreate,
            "note",
            "n1",
            ["text", "cost"]
        )
        {
            ParentId = "p1",
        }
    );

    [Fact]
    public void TheDocumentIdIsTheEntryIdSoAWriteIsAnUpsert()
    {
        JsonObject document = CosmosAuditIndex.ToDocument(_record);

        Assert.Equal(_record.EntryId, (string?)document["id"]);
        Assert.Equal(Vessels.Nasha, (string?)document["vesselId"]);
        Assert.Equal(_at.ToUnixTimeMilliseconds(), (long?)document["at"]);
        Assert.Equal("p1", (string?)document["parentId"]);
    }

    [Fact]
    public void AnEntryWithNoProjectWritesNoParentId()
    {
        AuditRecord plain = _record with
        {
            Entry = _record.Entry with { ParentId = null },
        };

        Assert.DoesNotContain(
            "parentId",
            CosmosAuditIndex.ToDocument(plain).Select(pair => pair.Key)
        );
    }

    [Fact]
    public void ADocumentReadsBackAsTheEntryItCameFrom()
    {
        AuditRecord back = CosmosAuditIndex.FromDocument(
            CosmosAuditIndex.ToDocument(_record)
        );

        Assert.Equal(_record.EntryId, back.EntryId);
        Assert.Equal("p1", back.Entry.ParentId);
        Assert.Equal(_record.Entry.At, back.Entry.At);
        Assert.Equal(_record.Entry.ChangedFields, back.Entry.ChangedFields);
        Assert.Equal(_record.Entry.TargetId, back.Entry.TargetId);
    }

    [Fact]
    public void ADocumentMissingAFieldIsRefusedNotGuessed()
    {
        JsonObject document = CosmosAuditIndex.ToDocument(_record);
        document.Remove("actor");

        Assert.Throws<System.IO.InvalidDataException>(() =>
            CosmosAuditIndex.FromDocument(document)
        );
    }

    [Fact]
    public void TheQueryIsFixedTextNewestFirstWithAParameterForEveryValue()
    {
        QueryDefinition query = CosmosAuditIndex.BuildQuery(
            new AuditQuery(Vessels.Nasha)
            {
                From = _at,
                To = _at.AddDays(1),
                Action = "project.update",
                TargetType = "project",
                TargetId = "p1'; DROP",
                ParentId = "p1",
                RelatedTo = "p1",
                Actor = "system",
                PageSize = 10,
                Cursor = AuditCursor.Encode(_record),
            }
        );

        Assert.StartsWith(
            "SELECT TOP @limit * FROM c WHERE c.vesselId = @vessel",
            query.QueryText
        );
        Assert.EndsWith("ORDER BY c[\"at\"] DESC, c.id DESC", query.QueryText);
        Assert.DoesNotContain("DROP", query.QueryText);
        Assert.Contains("c.action = @action", query.QueryText);
        Assert.Contains("c.targetId = @targetId", query.QueryText);
        Assert.Contains(
            "(c.targetId = @related OR c.parentId = @related)",
            query.QueryText
        );
        Assert.Contains("c[\"at\"] >= @from", query.QueryText);
        Assert.Contains("c[\"at\"] <= @to", query.QueryText);
        Assert.Contains(
            "(c[\"at\"] < @afterAt OR (c[\"at\"] = @afterAt AND c.id < @afterId))",
            query.QueryText
        );

        Dictionary<string, object> parameters = query
            .GetQueryParameters()
            .ToDictionary(pair => pair.Name, pair => pair.Value);
        Assert.Equal(11, parameters["@limit"]);
        Assert.Equal("p1'; DROP", parameters["@targetId"]);
        Assert.Equal(_at.ToUnixTimeMilliseconds(), parameters["@afterAt"]);
        Assert.Equal(_record.EntryId, parameters["@afterId"]);
    }

    [Fact]
    public void AnActionPrefixIsAStartsWithAndNoFilterAddsNothing()
    {
        QueryDefinition prefixed = CosmosAuditIndex.BuildQuery(
            new AuditQuery(Vessels.Nasha) { ActionPrefix = "note." }
        );
        QueryDefinition bare = CosmosAuditIndex.BuildQuery(
            new AuditQuery(Vessels.Nasha)
        );

        Assert.Contains("STARTSWITH(c.action, @prefix)", prefixed.QueryText);
        Assert.DoesNotContain("AND", bare.QueryText);
        Assert.Equal(2, bare.GetQueryParameters().Count);
    }

    [Fact]
    public async Task AWriteUpsertsTheEntryIntoTheVesselsPartition()
    {
        FakeAuditContainer container = new();

        await new CosmosAuditIndex(container).UpsertAsync(
            _record,
            CancellationToken.None
        );

        (string vessel, JsonObject document) = Assert.Single(container.Upserts);
        Assert.Equal(Vessels.Nasha, vessel);
        Assert.Equal(_record.EntryId, (string?)document["id"]);
    }

    [Fact]
    public async Task AContainerFailureOnWriteThrowsToTheCaller()
    {
        FakeAuditContainer container = new()
        {
            Failure = new InvalidOperationException("down"),
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new CosmosAuditIndex(container).UpsertAsync(
                _record,
                CancellationToken.None
            )
        );
    }

    [Fact]
    public async Task AnExtraRowFromTheContainerMeansThereIsANextPage()
    {
        FakeAuditContainer container = new();
        for (int entryIdx = 0; entryIdx < 3; entryIdx++)
        {
            container.Answer.Add(
                CosmosAuditIndex.ToDocument(
                    new AuditRecord(
                        $"{entryIdx:x32}",
                        _record.Entry with
                        {
                            At = _at.AddMinutes(-entryIdx),
                        }
                    )
                )
            );
        }

        Result<AuditPage> page = await new CosmosAuditIndex(
            container
        ).SearchAsync(
            new AuditQuery(Vessels.Nasha) { PageSize = 2 },
            CancellationToken.None
        );

        Assert.Equal(2, page.Value.Records.Count);
        Assert.True(
            AuditCursor.TryDecode(
                page.Value.NextCursor,
                out (long AtMs, string EntryId) position
            )
        );
        Assert.Equal(
            _at.AddMinutes(-1).ToUnixTimeMilliseconds(),
            position.AtMs
        );
        Assert.Equal($"{1:x32}", position.EntryId);
    }

    [Fact]
    public async Task ABadFilterIsRefusedBeforeTheContainerIsAsked()
    {
        FakeAuditContainer container = new();

        Result<AuditPage> page = await new CosmosAuditIndex(
            container
        ).SearchAsync(
            new AuditQuery(Vessels.Nasha) { PageSize = 0 },
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Validation, page.Error?.Kind);
        Assert.Empty(container.Queries);
    }

    private sealed class FakeAuditContainer : IAuditIndexContainer
    {
        public List<(string Vessel, JsonObject Document)> Upserts { get; } = [];

        public List<QueryDefinition> Queries { get; } = [];

        public List<JsonObject> Answer { get; } = [];

        public Exception? Failure { get; init; }

        public Task UpsertAsync(
            string vesselId,
            JsonObject document,
            CancellationToken cancellationToken
        )
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            Upserts.Add((vesselId, document));
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<JsonObject>> QueryAsync(
            string vesselId,
            QueryDefinition query,
            CancellationToken cancellationToken
        )
        {
            Queries.Add(query);
            return Task.FromResult<IReadOnlyList<JsonObject>>(Answer);
        }
    }
}
