/*
 * Module Name
 *
 *      SqliteLogbookDocuments.cs
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 8
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      ILogbookDocuments over a local SQLite file, so CosmosLogbookStore and
 *      CosmosPeopleStore run unchanged on Local. One row per document, keyed by
 *      (vessel, id), with the body as JSON text and a new random ETag on every
 *      write. Answers as Cosmos does (404, 409, 412, all-or-nothing batches);
 *      queries load the vessel's rows of the wanted type and filter in memory,
 *      which is correct and fast enough for a local store.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NashaLib.Common;

namespace NashaLib.Logbook;

internal sealed class SqliteLogbookDocuments : ILogbookDocuments
{
    private readonly SqliteDatabase _database;

    private readonly TimeProvider _time;

    public SqliteLogbookDocuments(SqliteDatabase database, TimeProvider time)
    {
        _database = database
            ?? throw new ArgumentNullException(nameof(database));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public async Task<StoredDocument?> ReadAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT body, etag, updated_at FROM documents WHERE vessel_id = @vessel AND id = @id";
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue("@id", id);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        return await reader.ReadAsync(cancellationToken)
            ? ToStored(reader)
            : null;
    }

    public async Task<DocumentWrite> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(document);

        string etag = NewETag();
        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO documents (vessel_id, id, type, project_id, etag, updated_at, body)
            VALUES (@vessel, @id, @type, @project, @etag, @at, @body)
            ON CONFLICT (vessel_id, id) DO NOTHING
            """;
        AddDocumentParameters(command, vesselId, document, etag);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1
            ? new DocumentWrite(DocumentStatus.Ok, etag)
            : new DocumentWrite(DocumentStatus.AlreadyExists);
    }

    public async Task<DocumentWrite> ReplaceAsync(
        string vesselId,
        JsonObject document,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(ifMatch);

        string etag = NewETag();
        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            UPDATE documents SET type = @type, project_id = @project, etag = @etag, updated_at = @at, body = @body
            WHERE vessel_id = @vessel AND id = @id AND etag = @ifMatch
            """;
        AddDocumentParameters(command, vesselId, document, etag);
        command.Parameters.AddWithValue("@ifMatch", ifMatch);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1
            ? new DocumentWrite(DocumentStatus.Ok, etag)
            : await WhyNotWrittenAsync(
                connection,
                vesselId,
                IdOf(document),
                cancellationToken
            );
    }

    public async Task<DocumentWrite> DeleteAsync(
        string vesselId,
        string id,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "DELETE FROM documents WHERE vessel_id = @vessel AND id = @id AND (@ifMatch IS NULL OR etag = @ifMatch)";
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue(
            "@ifMatch",
            (object?)ifMatch ?? DBNull.Value
        );
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1
            ? new DocumentWrite(DocumentStatus.Ok)
            : await WhyNotWrittenAsync(
                connection,
                vesselId,
                id,
                cancellationToken
            );
    }

    public async Task<BatchWrite> ReplaceAndCreateAsync(
        string vesselId,
        JsonObject replacement,
        string ifMatch,
        IReadOnlyList<JsonObject> creations,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(replacement);
        ArgumentNullException.ThrowIfNull(ifMatch);
        ArgumentNullException.ThrowIfNull(creations);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            creations.Count + 1,
            ILogbookDocuments.MaxBatchOperations
        );

        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        // IMMEDIATE takes the write lock now, so the checks and the writes
        // can't be split by another writer.
        await ExecuteAsync(connection, "BEGIN IMMEDIATE", cancellationToken);
        try
        {
            string replacedETag = NewETag();
            await using SqliteCommand update = connection.CreateCommand();
            update.CommandText = """
                UPDATE documents SET type = @type, project_id = @project, etag = @etag, updated_at = @at, body = @body
                WHERE vessel_id = @vessel AND id = @id AND etag = @ifMatch
                """;
            AddDocumentParameters(update, vesselId, replacement, replacedETag);
            update.Parameters.AddWithValue("@ifMatch", ifMatch);
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                DocumentWrite why = await WhyNotWrittenAsync(
                    connection,
                    vesselId,
                    IdOf(replacement),
                    cancellationToken
                );
                await ExecuteAsync(
                    connection,
                    "ROLLBACK",
                    CancellationToken.None
                );
                return new BatchWrite(why.Status);
            }

            List<string> etags = [replacedETag];
            foreach (JsonObject creation in creations)
            {
                string etag = NewETag();
                await using SqliteCommand insert = connection.CreateCommand();
                insert.CommandText = """
                    INSERT INTO documents (vessel_id, id, type, project_id, etag, updated_at, body)
                    VALUES (@vessel, @id, @type, @project, @etag, @at, @body)
                    ON CONFLICT (vessel_id, id) DO NOTHING
                    """;
                AddDocumentParameters(insert, vesselId, creation, etag);
                if (await insert.ExecuteNonQueryAsync(cancellationToken) != 1)
                {
                    await ExecuteAsync(
                        connection,
                        "ROLLBACK",
                        CancellationToken.None
                    );
                    return new BatchWrite(DocumentStatus.AlreadyExists);
                }

                etags.Add(etag);
            }

            await ExecuteAsync(connection, "COMMIT", cancellationToken);
            return new BatchWrite(DocumentStatus.Ok, etags);
        }
        catch
        {
            await TryRollbackAsync(connection);
            throw;
        }
    }

    public async Task<DocumentWrite> DeleteBatchAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            ids.Count,
            ILogbookDocuments.MaxBatchOperations
        );

        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        // IMMEDIATE takes the write lock now, so the existence check and the
        // deletes can't be split by another writer.
        await ExecuteAsync(connection, "BEGIN IMMEDIATE", cancellationToken);
        try
        {
            foreach (string id in ids)
            {
                await using SqliteCommand exists = connection.CreateCommand();
                exists.CommandText =
                    "SELECT 1 FROM documents WHERE vessel_id = @vessel AND id = @id";
                exists.Parameters.AddWithValue("@vessel", vesselId);
                exists.Parameters.AddWithValue("@id", id);
                if (await exists.ExecuteScalarAsync(cancellationToken) is null)
                {
                    await ExecuteAsync(
                        connection,
                        "ROLLBACK",
                        CancellationToken.None
                    );
                    return new DocumentWrite(DocumentStatus.NotFound);
                }
            }

            foreach (string id in ids)
            {
                await using SqliteCommand delete = connection.CreateCommand();
                delete.CommandText =
                    "DELETE FROM documents WHERE vessel_id = @vessel AND id = @id";
                delete.Parameters.AddWithValue("@vessel", vesselId);
                delete.Parameters.AddWithValue("@id", id);
                await delete.ExecuteNonQueryAsync(cancellationToken);
            }

            await ExecuteAsync(connection, "COMMIT", cancellationToken);
            return new DocumentWrite(DocumentStatus.Ok);
        }
        catch
        {
            // Nothing is half-deleted: SQLite rolls back on close too, but say
            // so before the original error surfaces.
            await TryRollbackAsync(connection);
            throw;
        }
    }

    public async Task<IReadOnlyList<StoredDocument>> QueryAsync(
        string vesselId,
        LogbookQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        List<StoredDocument> matches = await MatchingAsync(
            vesselId,
            query,
            cancellationToken
        );
        IEnumerable<StoredDocument> ordered = query.Kind switch
        {
            LogbookQueryKind.Notes => matches
                .OrderByDescending(stored => RecordedAtOf(stored.Body))
                .ThenByDescending(
                    stored => IdOf(stored.Body),
                    StringComparer.Ordinal
                ),
            LogbookQueryKind.Segments => matches
                .OrderBy(stored => SegmentTimeOf(stored.Body, "start"))
                .ThenBy(stored => IdOf(stored.Body), StringComparer.Ordinal),
            LogbookQueryKind.Children => matches.Select(
                stored => new StoredDocument(
                    new JsonObject { ["id"] = IdOf(stored.Body) },
                    string.Empty
                )
            ),
            LogbookQueryKind.ProjectRows => matches.Select(
                stored => new StoredDocument(
                    new JsonObject
                    {
                        ["projectId"] = stored.Body["projectId"]?.DeepClone(),
                        ["status"] = stored.Body["status"]?.DeepClone(),
                        ["priority"] = stored.Body["priority"]?.DeepClone(),
                        ["completedDate"] = stored
                            .Body["completedDate"]
                            ?.DeepClone(),
                        ["updatedAt"] = stored
                            .Body["stamp"]
                            ?["updatedAt"]?.DeepClone(),
                    },
                    string.Empty
                )
            ),
            LogbookQueryKind.NoteTallies => matches.Select(
                stored => new StoredDocument(
                    new JsonObject
                    {
                        ["projectId"] = stored.Body["projectId"]?.DeepClone(),
                        ["attachments"] = stored
                            .Body["attachments"]
                            ?.DeepClone(),
                        ["cost"] = stored.Body["cost"]?.DeepClone(),
                    },
                    string.Empty
                )
            ),
            LogbookQueryKind.TasksDueBefore => matches.Select(
                stored => new StoredDocument(
                    new JsonObject
                    {
                        ["projectId"] = stored.Body["projectId"]?.DeepClone(),
                    },
                    string.Empty
                )
            ),
            LogbookQueryKind.NoteCosts => matches
                .Where(stored =>
                    CosmosDocumentMapping.CostOf(stored.Body) is not null
                )
                .Select(stored => new StoredDocument(
                    new JsonObject
                    {
                        ["projectId"] = stored.Body["projectId"]?.DeepClone(),
                        ["recordedAt"] = stored.Body["recordedAt"]?.DeepClone(),
                        ["spentOn"] = stored.Body["spentOn"]?.DeepClone(),
                        ["cost"] = stored.Body["cost"]?.DeepClone(),
                    },
                    string.Empty
                )),
            LogbookQueryKind.NoteSearchRows => matches.Select(
                stored => new StoredDocument(
                    new JsonObject
                    {
                        ["projectId"] = stored.Body["projectId"]?.DeepClone(),
                        ["text"] = stored.Body["text"]?.DeepClone(),
                        ["attachments"] = stored
                            .Body["attachments"]
                            ?.DeepClone(),
                        ["cost"] = stored.Body["cost"]?.DeepClone(),
                    },
                    string.Empty
                )
            ),
            _ => matches.OrderBy(
                stored => IdOf(stored.Body),
                StringComparer.Ordinal
            ),
        };
        return [.. ordered];
    }

    public async Task<int> CountAsync(
        string vesselId,
        LogbookQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        // As Cosmos does, only projects, tasks and notes are counted.
        if (
            query.Kind
            is not (
                LogbookQueryKind.Projects
                or LogbookQueryKind.Tasks
                or LogbookQueryKind.Notes
            )
        )
        {
            throw new ArgumentOutOfRangeException(
                nameof(query),
                query.Kind,
                "Only projects, tasks and notes are counted."
            );
        }

        return (await MatchingAsync(vesselId, query, cancellationToken)).Count;
    }

    private async Task<List<StoredDocument>> MatchingAsync(
        string vesselId,
        LogbookQuery query,
        CancellationToken cancellationToken
    )
    {
        string[] types = query.Kind switch
        {
            LogbookQueryKind.Projects
            or LogbookQueryKind.ProjectRows
            or LogbookQueryKind.ProjectsByIds =>
            [
                CosmosDocumentMapping.ProjectType,
            ],
            LogbookQueryKind.Tasks
            or LogbookQueryKind.TasksOfProjects
            or LogbookQueryKind.TasksDueBefore
            or LogbookQueryKind.TasksOfVessel =>
            [
                CosmosDocumentMapping.TaskType,
            ],
            LogbookQueryKind.Notes
            or LogbookQueryKind.NoteTallies
            or LogbookQueryKind.NoteSearchRows
            or LogbookQueryKind.NoteCosts => [CosmosDocumentMapping.NoteType],
            LogbookQueryKind.People => [CosmosDocumentMapping.PersonType],
            LogbookQueryKind.Children =>
            [
                CosmosDocumentMapping.TaskType,
                CosmosDocumentMapping.NoteType,
            ],
            LogbookQueryKind.All => [],
            LogbookQueryKind.Segments =>
            [
                NashaLib.Tracking.Segment.DocumentType,
            ],
            LogbookQueryKind.Spares => ["spare"],
            _ => throw new ArgumentOutOfRangeException(
                nameof(query),
                query.Kind,
                "Unknown logbook query."
            ),
        };
        bool byProject =
            query.Kind
            is LogbookQueryKind.Tasks
                or LogbookQueryKind.Notes
                or LogbookQueryKind.Children;
        if (byProject && query.ProjectId is null)
        {
            throw new ArgumentException(
                $"A {query.Kind} query needs a project id.",
                nameof(query)
            );
        }

        if (
            query.Kind
                is LogbookQueryKind.ProjectsByIds
                    or LogbookQueryKind.TasksOfProjects
                    or LogbookQueryKind.NoteTallies
            && query.ProjectIds is null
        )
        {
            throw new ArgumentException(
                $"A {query.Kind} query needs project ids.",
                nameof(query)
            );
        }

        if (
            query.Kind == LogbookQueryKind.TasksDueBefore
            && query.Before is null
        )
        {
            throw new ArgumentException(
                "A TasksDueBefore query needs a cutoff.",
                nameof(query)
            );
        }

        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT body, etag, updated_at FROM documents WHERE vessel_id = @vessel"
            + (
                types.Length == 0
                    ? string.Empty
                    : " AND type IN ("
                        + string.Join(
                            ", ",
                            types.Select((_, typeIdx) => $"@t{typeIdx}")
                        )
                        + ")"
            )
            + (byProject ? " AND project_id = @project" : string.Empty);
        command.Parameters.AddWithValue("@vessel", vesselId);
        for (int typeIdx = 0; typeIdx < types.Length; typeIdx++)
        {
            command.Parameters.AddWithValue($"@t{typeIdx}", types[typeIdx]);
        }

        if (byProject)
        {
            command.Parameters.AddWithValue("@project", query.ProjectId);
        }

        List<StoredDocument> matches = new();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            StoredDocument stored = ToStored(reader);
            if (Matches(stored.Body, query))
            {
                matches.Add(stored);
            }
        }

        return matches;
    }

    private static bool Matches(JsonObject body, LogbookQuery query) =>
        query.Kind switch
        {
            LogbookQueryKind.Projects or LogbookQueryKind.ProjectRows =>
                !body.ContainsKey(CosmosDocumentMapping.DeletingProperty)
                    && MatchesFilter(body, query.Filter),
            LogbookQueryKind.ProjectsByIds => !body.ContainsKey(
                CosmosDocumentMapping.DeletingProperty
            ) && InIds(body, query.ProjectIds),
            LogbookQueryKind.TasksOfProjects or LogbookQueryKind.NoteTallies =>
                InIds(body, query.ProjectIds),
            // Not Done, with a due date before the cutoff; text in the field
            // throws, naming the document.
            LogbookQueryKind.TasksDueBefore => (string?)body["status"]
                != ProjectTaskStatus.Done.ToString()
                && StoredInstant.ReadField(
                    body["dueDate"],
                    IdOf(body),
                    "dueDate"
                )
                    is { } due
                && StoredInstant.ToEpochMilliseconds(due)
                    < StoredInstant.ToEpochMilliseconds(query.Before!.Value),
            LogbookQueryKind.Segments => (
                query.From is not { } from
                || SegmentTimeOf(body, "end")
                    >= StoredInstant.ToEpochMilliseconds(from)
            )
                && (
                    query.Until is not { } until
                    || SegmentTimeOf(body, "start")
                        < StoredInstant.ToEpochMilliseconds(until)
                ),
            _ => true,
        };

    // A segment's times are epoch ms; text or a missing field throws, naming
    // the document.
    private static long SegmentTimeOf(JsonObject body, string field) =>
        StoredInstant.ReadField(body[field], IdOf(body), field) is { } time
            ? StoredInstant.ToEpochMilliseconds(time)
            : throw new InvalidDataException(
                $"Segment {IdOf(body)} has no {field}."
            );

    // A missing date sorts last; text throws, naming the document.
    private static long RecordedAtOf(JsonObject body) =>
        StoredInstant.ReadField(body["recordedAt"], IdOf(body), "recordedAt")
            is { } recorded
            ? StoredInstant.ToEpochMilliseconds(recorded)
            : long.MinValue;

    private static bool InIds(JsonObject body, IReadOnlyList<string>? ids) =>
        ids is not null
        && ids.Contains((string?)body["projectId"] ?? string.Empty);

    private static bool MatchesFilter(JsonObject body, ProjectFilter? filter) =>
        filter is null
        || (
            filter.Matches(
                Enum.Parse<ProjectStatus>((string)body["status"]!),
                Enum.Parse<ProjectPriority>((string)body["priority"]!)
            ) && CosmosDocumentMapping.MatchesKindAndSeries(body, filter)
        );

    // As Cosmos does: system properties are added on the way out, never stored
    // with the body.
    private static StoredDocument ToStored(SqliteDataReader reader)
    {
        JsonObject body =
            JsonNode.Parse(reader.GetString(0)) as JsonObject
            ?? throw new InvalidDataException(
                "A stored logbook document isn't a JSON object."
            );
        string etag = reader.GetString(1);
        body["_etag"] = etag;
        body["_ts"] = StoredInstant
            .ParseColumn(
                reader.GetString(2),
                $"documents.updated_at of {IdOf(body)}"
            )
            .ToUnixTimeSeconds();
        return new StoredDocument(body, etag);
    }

    private void AddDocumentParameters(
        SqliteCommand command,
        string vesselId,
        JsonObject document,
        string etag
    )
    {
        JsonObject stored = (JsonObject)document.DeepClone();
        stored.Remove("_etag");
        stored.Remove("_ts");
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue("@id", IdOf(document));
        command.Parameters.AddWithValue(
            "@type",
            (string?)document[CosmosDocumentMapping.TypeProperty]
                ?? string.Empty
        );
        command.Parameters.AddWithValue(
            "@project",
            (object?)(string?)document["projectId"] ?? DBNull.Value
        );
        command.Parameters.AddWithValue("@etag", etag);
        command.Parameters.AddWithValue(
            "@at",
            StoredInstant
                .ToEpochMilliseconds(_time.GetUtcNow())
                .ToString(CultureInfo.InvariantCulture)
        );
        command.Parameters.AddWithValue(
            "@body",
            JsonSerializer.Serialize(stored, StorageJson.Options)
        );
    }

    private static async Task<DocumentWrite> WhyNotWrittenAsync(
        SqliteConnection connection,
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT 1 FROM documents WHERE vessel_id = @vessel AND id = @id";
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue("@id", id);
        return await command.ExecuteScalarAsync(cancellationToken) is null
            ? new DocumentWrite(DocumentStatus.NotFound)
            : new DocumentWrite(DocumentStatus.PreconditionFailed);
    }

    private static async Task ExecuteAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task TryRollbackAsync(SqliteConnection connection)
    {
        try
        {
            await ExecuteAsync(connection, "ROLLBACK", CancellationToken.None);
        }
        catch (SqliteException)
        {
            // No transaction is open (it already ended): the error being thrown
            // is the one that matters.
        }
    }

    // Quoted and random, like Cosmos's.
    private static string NewETag() => $"\"{Guid.NewGuid():D}\"";

    private static string IdOf(JsonObject document) =>
        (string?)document[CosmosDocumentMapping.IdProperty]
        ?? throw new ArgumentException(
            "A logbook document needs an id.",
            nameof(document)
        );
}
