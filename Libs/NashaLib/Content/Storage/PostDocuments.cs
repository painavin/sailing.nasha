/*
 * Module Name
 *
 *      PostDocuments.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 1
 *      docs/architecture/content/post-storage.md section 3
 *
 * Abstract
 *
 *      The few raw operations CosmosPostStore needs from the `content`
 *      container, one vessel partition at a time. CosmosPostContainer
 *      implements them over the Cosmos SDK, SqlitePostDocuments over a local
 *      file. The version is the store's own check for a lost race and never
 *      leaves the store.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Content;

internal enum PostWriteStatus
{
    Ok,
    NotFound,
    AlreadyExists,

    // The stored version is not the one the caller read.
    VersionChanged,
}

internal sealed record StoredPostDocument(JsonObject Body, string Version);

internal interface IPostDocuments
{
    Task<StoredPostDocument?> ReadAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    );

    Task<PostWriteStatus> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    );

    // One conditional write: only if the stored version is `version`.
    Task<PostWriteStatus> ReplaceAsync(
        string vesselId,
        JsonObject document,
        string version,
        CancellationToken cancellationToken
    );

    Task<PostWriteStatus> DeleteAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    );

    // At most `take` documents of the query, in list order, already past
    // `after`.
    Task<IReadOnlyList<JsonObject>> QueryAsync(
        PostQuery query,
        PostCursor? after,
        int take,
        CancellationToken cancellationToken
    );
}
