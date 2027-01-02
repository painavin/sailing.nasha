/*
 * Module Name
 *
 *      CosmosAuditIndex.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 3
 *      docs/architecture/common/storage.md section 2
 *
 * Abstract
 *
 *      The searchable copy of the audit log in Azure: the Cosmos `audit`
 *      container, partition key vessel id, one document per entry whose id is
 *      the entry's own id, so a write is an upsert and a reindex is
 *      idempotent. The write-once blobs stay the record. Query text is fixed
 *      with parameters only; ORDER BY at, id needs the composite index in
 *      Infra/modules/cosmos.bicep.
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
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;

namespace NashaLib.Common;

// The two calls the index needs of the container, so tests can stand in for
// it; CosmosAuditContainer is the Cosmos SDK behind it.
internal interface IAuditIndexContainer
{
    Task UpsertAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    );

    Task<IReadOnlyList<JsonObject>> QueryAsync(
        string vesselId,
        QueryDefinition query,
        CancellationToken cancellationToken
    );
}

internal sealed class CosmosAuditContainer : IAuditIndexContainer
{
    private readonly Container _container;

    public CosmosAuditContainer(Container container)
    {
        _container = container
            ?? throw new ArgumentNullException(nameof(container));
    }

    public async Task UpsertAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    )
    {
        using MemoryStream content = new(
            JsonSerializer.SerializeToUtf8Bytes(document, StorageJson.Options),
            writable: false
        );
        using ResponseMessage response = await _container.UpsertItemStreamAsync(
            content,
            new PartitionKey(vesselId),
            new ItemRequestOptions { EnableContentResponseOnWrite = false },
            cancellationToken
        );
        response.EnsureSuccessStatusCode();
    }

    public async Task<IReadOnlyList<JsonObject>> QueryAsync(
        string vesselId,
        QueryDefinition query,
        CancellationToken cancellationToken
    )
    {
        List<JsonObject> found = [];
        using FeedIterator iterator = _container.GetItemQueryStreamIterator(
            query,
            requestOptions: new QueryRequestOptions
            {
                PartitionKey = new PartitionKey(vesselId),
            }
        );
        while (iterator.HasMoreResults)
        {
            using ResponseMessage page = await iterator.ReadNextAsync(
                cancellationToken
            );
            page.EnsureSuccessStatusCode();
            JsonNode? parsed = await JsonNode.ParseAsync(
                page.Content,
                cancellationToken: cancellationToken
            );
            JsonArray documents =
                parsed?["Documents"] as JsonArray
                ?? throw new InvalidDataException(
                    "An audit query page had no Documents."
                );
            found.AddRange(
                documents.Select(item =>
                    item?.DeepClone() as JsonObject
                    ?? throw new InvalidDataException(
                        "An audit query returned a non-document."
                    )
                )
            );
        }

        return found;
    }
}

internal sealed class CosmosAuditIndex : IAuditIndex, IAuditSearch
{
    private readonly IAuditIndexContainer _container;

    public CosmosAuditIndex(IAuditIndexContainer container)
    {
        _container = container
            ?? throw new ArgumentNullException(nameof(container));
    }

    public Task UpsertAsync(
        AuditRecord record,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(record);

        return _container.UpsertAsync(
            record.Entry.VesselId,
            ToDocument(record),
            cancellationToken
        );
    }

    public async Task<Result<AuditPage>> SearchAsync(
        AuditQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        Result valid = query.Validate();
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        List<AuditRecord> records =
        [
            .. (
                await _container.QueryAsync(
                    query.VesselId,
                    BuildQuery(query),
                    cancellationToken
                )
            ).Select(FromDocument),
        ];
        if (records.Count <= query.PageSize)
        {
            return new AuditPage(records, null);
        }

        records = records.Take(query.PageSize).ToList();
        return new AuditPage(records, AuditCursor.Encode(records[^1]));
    }

    internal static JsonObject ToDocument(AuditRecord record)
    {
        AuditEntry entry = record.Entry;
        JsonObject document = new()
        {
            ["id"] = record.EntryId,
            ["vesselId"] = entry.VesselId,
            ["at"] = StoredInstant.ToEpochMilliseconds(entry.At),
            ["actor"] = entry.Actor,
            ["action"] = entry.Action,
            ["targetType"] = entry.TargetType,
            ["targetId"] = entry.TargetId,
            ["changedFields"] = new JsonArray(
                entry.ChangedFields.Select(field => (JsonNode?)field).ToArray()
            ),
        };
        if (entry.ParentId is not null)
        {
            document["parentId"] = entry.ParentId;
        }

        if (record.Imported is { } mark)
        {
            document["imported"] = new JsonObject
            {
                ["source"] = mark.Source,
                ["archive"] = mark.Archive,
                ["at"] = StoredInstant.ToEpochMilliseconds(mark.At),
            };
        }

        return document;
    }

    internal static AuditRecord FromDocument(JsonObject document)
    {
        string Text(string name) =>
            (string?)document[name]
            ?? throw new InvalidDataException(
                $"An audit index document has no {name}."
            );

        long at = (long?)document["at"]
            ?? throw new InvalidDataException(
                "An audit index document has no at."
            );
        string[] fields = document["changedFields"] is JsonArray array
            ? [.. array.Select(field => (string?)field ?? string.Empty)]
            : [];
        return new AuditRecord(
            Text("id"),
            new AuditEntry(
                StoredInstant.FromEpochMilliseconds(at),
                Text("actor"),
                Text("vesselId"),
                Text("action"),
                Text("targetType"),
                Text("targetId"),
                fields
            )
            {
                ParentId = (string?)document["parentId"],
            }
        )
        {
            Imported = document["imported"] is JsonObject mark
                ? new ImportMark(
                    (string?)mark["source"]
                        ?? throw new InvalidDataException(
                            "An audit index mark has no source."
                        ),
                    (string?)mark["archive"]
                        ?? throw new InvalidDataException(
                            "An audit index mark has no archive."
                        ),
                    StoredInstant.FromEpochMilliseconds(
                        (long?)mark["at"]
                            ?? throw new InvalidDataException(
                                "An audit index mark has no at."
                            )
                    )
                )
                : null,
        };
    }

    // Newest first; the cursor and the one extra row that says there is a next
    // page are handled by the caller and by TOP.
    internal static QueryDefinition BuildQuery(AuditQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        StringBuilder text = new(
            "SELECT TOP @limit * FROM c WHERE c.vesselId = @vessel"
        );
        Dictionary<string, object> parameters = new()
        {
            ["@limit"] = query.PageSize + 1,
            ["@vessel"] = query.VesselId,
        };

        void AddEquals(string property, string name, string? value)
        {
            if (value is null)
            {
                return;
            }

            text.Append($" AND c.{property} = {name}");
            parameters[name] = value;
        }

        AddEquals("action", "@action", query.Action);
        AddEquals("targetType", "@targetType", query.TargetType);
        AddEquals("targetId", "@targetId", query.TargetId);
        AddEquals("parentId", "@parentId", query.ParentId);
        AddEquals("actor", "@actor", query.Actor);
        if (query.ActionPrefix is not null)
        {
            text.Append(" AND STARTSWITH(c.action, @prefix)");
            parameters["@prefix"] = query.ActionPrefix;
        }

        if (query.RelatedTo is not null)
        {
            text.Append(
                " AND (c.targetId = @related OR c.parentId = @related)"
            );
            parameters["@related"] = query.RelatedTo;
        }

        if (query.From is { } from)
        {
            text.Append(" AND c[\"at\"] >= @from");
            parameters["@from"] = from.ToUnixTimeMilliseconds();
        }

        if (query.To is { } to)
        {
            text.Append(" AND c[\"at\"] <= @to");
            parameters["@to"] = to.ToUnixTimeMilliseconds();
        }

        if (
            query.Cursor is not null
            && AuditCursor.TryDecode(
                query.Cursor,
                out (long AtMs, string EntryId) position
            )
        )
        {
            text.Append(
                " AND (c[\"at\"] < @afterAt OR (c[\"at\"] = @afterAt AND c.id < @afterId))"
            );
            parameters["@afterAt"] = position.AtMs;
            parameters["@afterId"] = position.EntryId;
        }

        text.Append(" ORDER BY c[\"at\"] DESC, c.id DESC");
        QueryDefinition definition = new(text.ToString());
        foreach ((string name, object value) in parameters)
        {
            definition = definition.WithParameter(name, value);
        }

        return definition;
    }
}
