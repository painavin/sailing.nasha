/*
 * Module Name
 *
 *      FakeLogbookDocuments.cs
 *
 * Abstract
 *
 *      An in-memory logbook container that answers as Cosmos does (ETags, 404,
 *      409, 412, all-or-nothing batches of at most 100, the queries' filters
 *      and order), with hooks to interrupt a delete or race a create against
 *      one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaLib.Tests;

internal sealed class FakeLogbookDocuments : ILogbookDocuments
{
    private readonly Lock _gate = new();

    private readonly Dictionary<
        (string VesselId, string Id),
        StoredDocument
    > _documents = [];

    private long _version;

    // Batches executed, by size, so tests can see the limit was kept.
    public List<int> BatchSizes { get; } = [];

    // Throws instead of running a batch once this many have run: an interrupted
    // delete.
    public int? FailBatchesAfter { get; set; }

    // Answers every delete with this status and removes nothing.
    public DocumentStatus? DeleteStatus { get; set; }

    // Runs after a create has been written, before the store's next call: room
    // for a racing delete.
    public Func<Task>? AfterCreate { get; set; }

    // The same, after a replace and after a query; each runs once.
    public Func<Task>? AfterReplace { get; set; }

    public Func<LogbookQuery, Task>? AfterQuery { get; set; }

    // Every call the store made, so tests can show it made none.
    public int Calls => _calls;

    private int _calls;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _documents.Count;
            }
        }
    }

    public JsonObject? Raw(string vesselId, string id)
    {
        lock (_gate)
        {
            return _documents.TryGetValue(
                (vesselId, id),
                out StoredDocument? stored
            )
                ? (JsonObject)stored.Body.DeepClone()
                : null;
        }
    }

    public Task<StoredDocument?> ReadAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        Called(cancellationToken);
        lock (_gate)
        {
            return Task.FromResult(
                _documents.TryGetValue(
                    (vesselId, id),
                    out StoredDocument? stored
                )
                    ? Copy(stored)
                    : null
            );
        }
    }

    public async Task<DocumentWrite> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    )
    {
        Called(cancellationToken);
        DocumentWrite written;
        lock (_gate)
        {
            (string vesselId, string) key = (vesselId, IdOf(document));
            written = _documents.ContainsKey(key)
                ? new DocumentWrite(DocumentStatus.AlreadyExists)
                : Store(key, document);
        }

        if (
            written.Status == DocumentStatus.Ok
            && AfterCreate is { } afterCreate
        )
        {
            AfterCreate = null;
            await afterCreate();
        }

        return written;
    }

    public async Task<DocumentWrite> ReplaceAsync(
        string vesselId,
        JsonObject document,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        Called(cancellationToken);
        DocumentWrite written;
        lock (_gate)
        {
            (string vesselId, string) key = (vesselId, IdOf(document));
            written =
                !_documents.TryGetValue(key, out StoredDocument? current)
                    ? new DocumentWrite(DocumentStatus.NotFound)
                : current.ETag != ifMatch
                    ? new DocumentWrite(DocumentStatus.PreconditionFailed)
                : Store(key, document);
        }

        if (
            written.Status == DocumentStatus.Ok
            && AfterReplace is { } afterReplace
        )
        {
            AfterReplace = null;
            await afterReplace();
        }

        return written;
    }

    public Task<DocumentWrite> DeleteAsync(
        string vesselId,
        string id,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        Called(cancellationToken);
        if (DeleteStatus is { } forced)
        {
            return Task.FromResult(new DocumentWrite(forced));
        }

        lock (_gate)
        {
            if (
                !_documents.TryGetValue(
                    (vesselId, id),
                    out StoredDocument? current
                )
            )
            {
                return Task.FromResult(
                    new DocumentWrite(DocumentStatus.NotFound)
                );
            }

            if (ifMatch is not null && current.ETag != ifMatch)
            {
                return Task.FromResult(
                    new DocumentWrite(DocumentStatus.PreconditionFailed)
                );
            }

            _documents.Remove((vesselId, id));
            return Task.FromResult(new DocumentWrite(DocumentStatus.Ok));
        }
    }

    public Task<BatchWrite> ReplaceAndCreateAsync(
        string vesselId,
        JsonObject replacement,
        string ifMatch,
        IReadOnlyList<JsonObject> creations,
        CancellationToken cancellationToken
    )
    {
        Called(cancellationToken);
        lock (_gate)
        {
            if (creations.Count + 1 > ILogbookDocuments.MaxBatchOperations)
            {
                throw new InvalidOperationException(
                    $"A batch of {creations.Count + 1} operations is over Cosmos's limit."
                );
            }

            (string VesselId, string Id) key = (vesselId, IdOf(replacement));
            if (!_documents.TryGetValue(key, out StoredDocument? current))
            {
                return Task.FromResult(new BatchWrite(DocumentStatus.NotFound));
            }

            if (current.ETag != ifMatch)
            {
                return Task.FromResult(
                    new BatchWrite(DocumentStatus.PreconditionFailed)
                );
            }

            if (
                creations.Any(creation =>
                    _documents.ContainsKey((vesselId, IdOf(creation)))
                )
            )
            {
                return Task.FromResult(
                    new BatchWrite(DocumentStatus.AlreadyExists)
                );
            }

            BatchSizes.Add(creations.Count + 1);
            List<string> etags = [Store(key, replacement).ETag!];
            foreach (JsonObject creation in creations)
            {
                etags.Add(Store((vesselId, IdOf(creation)), creation).ETag!);
            }

            return Task.FromResult(new BatchWrite(DocumentStatus.Ok, etags));
        }
    }

    public Task<DocumentWrite> DeleteBatchAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    )
    {
        Called(cancellationToken);
        lock (_gate)
        {
            // Cosmos refuses an oversized batch outright.
            if (ids.Count > ILogbookDocuments.MaxBatchOperations)
            {
                throw new InvalidOperationException(
                    $"A batch of {ids.Count} operations is over Cosmos's limit."
                );
            }

            if (FailBatchesAfter is { } limit && BatchSizes.Count >= limit)
            {
                throw new TimeoutException(
                    "Simulated: the delete was interrupted."
                );
            }

            BatchSizes.Add(ids.Count);
            if (ids.Any(id => !_documents.ContainsKey((vesselId, id))))
            {
                return Task.FromResult(
                    new DocumentWrite(DocumentStatus.NotFound)
                );
            }

            foreach (string id in ids)
            {
                _documents.Remove((vesselId, id));
            }

            return Task.FromResult(new DocumentWrite(DocumentStatus.Ok));
        }
    }

    public async Task<IReadOnlyList<StoredDocument>> QueryAsync(
        string vesselId,
        LogbookQuery query,
        CancellationToken cancellationToken
    )
    {
        Called(cancellationToken);
        IReadOnlyList<StoredDocument> result = Query(vesselId, query);
        if (AfterQuery is { } afterQuery)
        {
            AfterQuery = null;
            await afterQuery(query);
        }

        return result;
    }

    private IReadOnlyList<StoredDocument> Query(
        string vesselId,
        LogbookQuery query
    )
    {
        lock (_gate)
        {
            IEnumerable<StoredDocument> matches = Matching(vesselId, query);
            IEnumerable<StoredDocument> ordered = query.Kind switch
            {
                LogbookQueryKind.Notes => matches
                    .OrderByDescending(stored =>
                        StoredInstant.ReadField(
                            stored.Body["recordedAt"],
                            IdOf(stored.Body),
                            "recordedAt"
                        )
                            is { } recorded
                            ? StoredInstant.ToEpochMilliseconds(recorded)
                            : long.MinValue
                    )
                    .ThenByDescending(
                        stored => IdOf(stored.Body),
                        StringComparer.Ordinal
                    ),
                LogbookQueryKind.Children => matches.Select(
                    stored => new StoredDocument(
                        new JsonObject { ["id"] = IdOf(stored.Body) },
                        string.Empty
                    )
                ),
                LogbookQueryKind.Segments => matches
                    .OrderBy(stored =>
                        stored.Body["start"] is JsonValue start
                        && start.TryGetValue<long>(out long startMs)
                            ? startMs
                            : 0
                    )
                    .ThenBy(
                        stored => IdOf(stored.Body),
                        StringComparer.Ordinal
                    ),
                LogbookQueryKind.ProjectRows => matches.Select(
                    stored => new StoredDocument(
                        new JsonObject
                        {
                            ["projectId"] = Clone(stored.Body["projectId"]),
                            ["status"] = Clone(stored.Body["status"]),
                            ["priority"] = Clone(stored.Body["priority"]),
                            ["completedDate"] = Clone(
                                stored.Body["completedDate"]
                            ),
                            ["updatedAt"] = Clone(
                                stored.Body["stamp"]?["updatedAt"]
                            ),
                        },
                        string.Empty
                    )
                ),
                LogbookQueryKind.NoteTallies => matches.Select(
                    stored => new StoredDocument(
                        new JsonObject
                        {
                            ["projectId"] = Clone(stored.Body["projectId"]),
                            ["attachments"] = Clone(stored.Body["attachments"]),
                            ["cost"] = Clone(stored.Body["cost"]),
                        },
                        string.Empty
                    )
                ),
                LogbookQueryKind.TasksDueBefore => matches.Select(
                    stored => new StoredDocument(
                        new JsonObject
                        {
                            ["projectId"] = Clone(stored.Body["projectId"]),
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
                            ["projectId"] = Clone(stored.Body["projectId"]),
                            ["recordedAt"] = Clone(stored.Body["recordedAt"]),
                            ["spentOn"] = Clone(stored.Body["spentOn"]),
                            ["cost"] = Clone(stored.Body["cost"]),
                        },
                        string.Empty
                    )),
                LogbookQueryKind.NoteSearchRows => matches.Select(
                    stored => new StoredDocument(
                        new JsonObject
                        {
                            ["projectId"] = Clone(stored.Body["projectId"]),
                            ["text"] = Clone(stored.Body["text"]),
                            ["attachments"] = Clone(stored.Body["attachments"]),
                            ["cost"] = Clone(stored.Body["cost"]),
                        },
                        string.Empty
                    )
                ),
                _ => matches.OrderBy(
                    stored => IdOf(stored.Body),
                    StringComparer.Ordinal
                ),
            };
            return ordered.Select(Copy).ToList();
        }
    }

    public Task<int> CountAsync(
        string vesselId,
        LogbookQuery query,
        CancellationToken cancellationToken
    )
    {
        Called(cancellationToken);
        lock (_gate)
        {
            return Task.FromResult(Matching(vesselId, query).Count());
        }
    }

    private IEnumerable<StoredDocument> Matching(
        string vesselId,
        LogbookQuery query
    )
    {
        string[] types = query.Kind switch
        {
            LogbookQueryKind.Projects
            or LogbookQueryKind.ProjectRows
            or LogbookQueryKind.ProjectsByIds => ["project"],
            LogbookQueryKind.Tasks
            or LogbookQueryKind.TasksOfProjects
            or LogbookQueryKind.TasksDueBefore
            or LogbookQueryKind.TasksOfVessel => ["task"],
            LogbookQueryKind.Notes
            or LogbookQueryKind.NoteTallies
            or LogbookQueryKind.NoteSearchRows
            or LogbookQueryKind.NoteCosts => ["note"],
            LogbookQueryKind.People => ["person"],
            LogbookQueryKind.Segments => ["segment"],
            LogbookQueryKind.Spares => ["spare"],
            _ => ["task", "note"],
        };
        return _documents
            .Where(entry => entry.Key.VesselId == vesselId)
            .Select(entry => entry.Value)
            .Where(stored =>
                query.Kind == LogbookQueryKind.All
                || types.Contains((string?)stored.Body["type"])
            )
            .Where(stored =>
                query.Kind switch
                {
                    LogbookQueryKind.People
                    or LogbookQueryKind.All
                    or LogbookQueryKind.TasksOfVessel
                    or LogbookQueryKind.NoteSearchRows
                    or LogbookQueryKind.NoteCosts
                    or LogbookQueryKind.Spares => true,
                    LogbookQueryKind.Segments => (
                        query.From is not { } from
                        || (long)stored.Body["end"]!
                            >= StoredInstant.ToEpochMilliseconds(from)
                    )
                        && (
                            query.Until is not { } until
                            || (long)stored.Body["start"]!
                                < StoredInstant.ToEpochMilliseconds(until)
                        ),
                    LogbookQueryKind.Projects or LogbookQueryKind.ProjectRows =>
                        !stored.Body.ContainsKey("deleting")
                            && MatchesFilter(stored.Body, query.Filter),
                    LogbookQueryKind.ProjectsByIds => !stored.Body.ContainsKey(
                        "deleting"
                    ) && InIds(stored.Body, query.ProjectIds),
                    LogbookQueryKind.TasksOfProjects
                    or LogbookQueryKind.NoteTallies => InIds(
                        stored.Body,
                        query.ProjectIds
                    ),
                    LogbookQueryKind.TasksDueBefore => (string?)
                        stored.Body["status"] != "Done"
                        && StoredInstant.ReadField(
                            stored.Body["dueDate"],
                            IdOf(stored.Body),
                            "dueDate"
                        )
                            is { } due
                        && StoredInstant.ToEpochMilliseconds(due)
                            < StoredInstant.ToEpochMilliseconds(
                                query.Before!.Value
                            ),
                    _ => (string?)stored.Body["projectId"] == query.ProjectId,
                }
            );
    }

    private static bool InIds(JsonObject body, IReadOnlyList<string>? ids) =>
        ids is not null
        && ids.Contains((string?)body["projectId"] ?? string.Empty);

    private static bool MatchesFilter(
        JsonObject body,
        NashaLib.Logbook.ProjectFilter? filter
    ) =>
        filter is null
        || (
            filter.Matches(
                Enum.Parse<NashaLib.Logbook.ProjectStatus>(
                    (string)body["status"]!
                ),
                Enum.Parse<NashaLib.Logbook.ProjectPriority>(
                    (string)body["priority"]!
                )
            ) && CosmosDocumentMapping.MatchesKindAndSeries(body, filter)
        );

    private static JsonNode? Clone(JsonNode? node) => node?.DeepClone();

    // As Cosmos does: a new _etag on every write, system properties added, the
    // body a copy of what was sent.
    private DocumentWrite Store(
        (string VesselId, string Id) key,
        JsonObject document
    )
    {
        string etag =
            $"\"{(++_version).ToString("x8", CultureInfo.InvariantCulture)}-0000-0000-0000-000000000000\"";
        JsonObject body = (JsonObject)JsonNode.Parse(document.ToJsonString())!;
        body["_etag"] = etag;
        body["_ts"] = 1_765_000_000 + _version;
        _documents[key] = new StoredDocument(body, etag);
        return new DocumentWrite(DocumentStatus.Ok, etag);
    }

    private void Called(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _calls);
    }

    private static StoredDocument Copy(StoredDocument stored) =>
        stored with
        {
            Body = (JsonObject)stored.Body.DeepClone(),
        };

    private static string IdOf(JsonObject document) =>
        (string?)document["id"]
        ?? throw new InvalidOperationException("A document needs an id.");
}
