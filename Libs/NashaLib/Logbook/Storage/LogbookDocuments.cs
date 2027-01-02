/*
 * Module Name
 *
 *      LogbookDocuments.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/logbook/logbook.md section 7
 *
 * Abstract
 *
 *      The few operations CosmosLogbookStore needs from the logbook container,
 *      one vessel partition at a time. CosmosLogbookContainer implements them
 *      over the Cosmos SDK; tests use an in-memory fake that behaves the same.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Logbook;

internal enum DocumentStatus
{
    Ok,
    NotFound,

    // Create: a document with this id is already in the partition.
    AlreadyExists,

    // If-Match didn't match the stored _etag.
    PreconditionFailed,
}

internal sealed record StoredDocument(JsonObject Body, string ETag);

internal sealed record DocumentWrite(
    DocumentStatus Status,
    string? ETag = null
);

// The result of one all-or-nothing batch: on Ok, the new ETag of each
// document in the order sent (the replacement, then the creations).
internal sealed record BatchWrite(
    DocumentStatus Status,
    IReadOnlyList<string>? ETags = null
);

internal enum LogbookQueryKind
{
    // Live projects (not being deleted), by id.
    Projects,
    Tasks,

    // Newest first: recordedAt DESC, id DESC (the composite index in
    // cosmos.bicep).
    Notes,

    // Everyone who has signed in, by id (the vessel's partition holds them,
    // people section 1).
    People,

    // Only ids: everything that goes when the project goes.
    Children,

    // Only what paging needs (projectId, status, priority, completedDate,
    // updatedAt) of the live projects matching Filter.
    ProjectRows,

    // The live projects with these ids, by id.
    ProjectsByIds,

    // The tasks of these projects, in no particular order.
    TasksOfProjects,

    // Only projectId and attachments, of these projects' notes.
    NoteTallies,

    // Only projectId, of every task that isn't Done and is due before Before.
    TasksDueBefore,

    // Every task of the vessel, in no particular order (search, logbook section
    // 7).
    TasksOfVessel,

    // Only projectId, text, attachments and cost, of every note of the vessel
    // (search reads the text; nothing else uses this).
    NoteSearchRows,

    // Only projectId, recordedAt and cost, of every note of the vessel that
    // has a cost (the Money card).
    NoteCosts,

    // Every document in the partition, whatever its type (`logbook verify`
    // reads it; nothing else should).
    All,

    // Track segments (type "segment") overlapping [From, Until), oldest start
    // first.
    Segments,

    // Every spare (type "spare") of the vessel, in no particular order.
    Spares,
}

// Filter narrows Projects (also counted) and ProjectRows; ProjectIds names the
// projects for the kinds that take a set.
internal sealed record LogbookQuery(
    LogbookQueryKind Kind,
    string? ProjectId = null
)
{
    public ProjectFilter? Filter { get; init; }

    public IReadOnlyList<string>? ProjectIds { get; init; }

    public DateTimeOffset? Before { get; init; }

    // Segments: the range a segment must overlap; either end may be open.
    public DateTimeOffset? From { get; init; }

    public DateTimeOffset? Until { get; init; }
}

internal interface ILogbookDocuments
{
    // Cosmos's transactional batch limit (operations per batch).
    const int MaxBatchOperations = 100;

    // Null when the document doesn't exist.
    Task<StoredDocument?> ReadAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    );

    Task<DocumentWrite> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    );

    Task<DocumentWrite> ReplaceAsync(
        string vesselId,
        JsonObject document,
        string ifMatch,
        CancellationToken cancellationToken
    );

    // A null ifMatch deletes whatever version is stored.
    Task<DocumentWrite> DeleteAsync(
        string vesselId,
        string id,
        string? ifMatch,
        CancellationToken cancellationToken
    );

    // Replaces one document (If-Match) and creates the others, together or
    // not at all: NotFound if the replaced one is gone, PreconditionFailed if
    // its ETag isn't ifMatch, AlreadyExists if a created id is taken. At most
    // MaxBatchOperations documents in all.
    Task<BatchWrite> ReplaceAndCreateAsync(
        string vesselId,
        JsonObject replacement,
        string ifMatch,
        IReadOnlyList<JsonObject> creations,
        CancellationToken cancellationToken
    );

    // All or nothing; NotFound when any of them is already gone. At most
    // MaxBatchOperations ids.
    Task<DocumentWrite> DeleteBatchAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    );

    Task<IReadOnlyList<StoredDocument>> QueryAsync(
        string vesselId,
        LogbookQuery query,
        CancellationToken cancellationToken
    );

    Task<int> CountAsync(
        string vesselId,
        LogbookQuery query,
        CancellationToken cancellationToken
    );
}
