/*
 * Module Name
 *
 *      FakePostDocuments.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 9
 *
 * Abstract
 *
 *      An IPostDocuments in memory that answers as the Cosmos container does
 *      (404, 409, a version that changes on every write), and a wrapper that
 *      lets a test land another write between a read and a replace.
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
using NashaLib.Content;

namespace NashaLib.Tests;

internal sealed class FakePostDocuments : IPostDocuments
{
    private readonly Dictionary<
        (string Vessel, string Id),
        (JsonObject Body, long Version)
    > _documents = [];

    private long _version;

    public Task<StoredPostDocument?> ReadAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult<StoredPostDocument?>(
            _documents.TryGetValue(
                (vesselId, id),
                out (JsonObject Body, long Version) found
            )
                ? new StoredPostDocument(
                    (JsonObject)found.Body.DeepClone(),
                    found.Version.ToString()
                )
                : null
        );

    public Task<PostWriteStatus> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    )
    {
        string id = document["id"]!.GetValue<string>();
        if (_documents.ContainsKey((vesselId, id)))
        {
            return Task.FromResult(PostWriteStatus.AlreadyExists);
        }

        _documents[(vesselId, id)] = (
            (JsonObject)document.DeepClone(),
            ++_version
        );
        return Task.FromResult(PostWriteStatus.Ok);
    }

    public Task<PostWriteStatus> ReplaceAsync(
        string vesselId,
        JsonObject document,
        string version,
        CancellationToken cancellationToken
    )
    {
        string id = document["id"]!.GetValue<string>();
        if (
            !_documents.TryGetValue(
                (vesselId, id),
                out (JsonObject Body, long Version) found
            )
        )
        {
            return Task.FromResult(PostWriteStatus.NotFound);
        }

        if (found.Version.ToString() != version)
        {
            return Task.FromResult(PostWriteStatus.VersionChanged);
        }

        _documents[(vesselId, id)] = (
            (JsonObject)document.DeepClone(),
            ++_version
        );
        return Task.FromResult(PostWriteStatus.Ok);
    }

    public Task<PostWriteStatus> DeleteAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            _documents.Remove((vesselId, id))
                ? PostWriteStatus.Ok
                : PostWriteStatus.NotFound
        );

    public Task<IReadOnlyList<JsonObject>> QueryAsync(
        PostQuery query,
        PostCursor? after,
        int take,
        CancellationToken cancellationToken
    )
    {
        List<JsonObject> mine = [];
        foreach (
            ((string vessel, string _), (JsonObject body, long _)) in _documents
        )
        {
            if (vessel == query.VesselId)
            {
                mine.Add((JsonObject)body.DeepClone());
            }
        }

        return Task.FromResult<IReadOnlyList<JsonObject>>(
            PostListing.Select(
                mine,
                PostDocumentMapping.ToPost,
                query,
                after,
                take
            )
        );
    }
}

// Runs `beforeReplace(attempt)` (1, 2, ...) just before each replace goes to
// the inner container, so a test can land a write in between.
internal sealed class RacingPostDocuments : IPostDocuments
{
    private readonly IPostDocuments _inner;

    private readonly Func<int, Task> _beforeReplace;

    private int _attempt;

    public RacingPostDocuments(
        IPostDocuments inner,
        Func<int, Task> beforeReplace
    )
    {
        _inner = inner;
        _beforeReplace = beforeReplace;
    }

    public int Replaces => _attempt;

    public Task<StoredPostDocument?> ReadAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    ) => _inner.ReadAsync(vesselId, id, cancellationToken);

    public Task<PostWriteStatus> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    ) => _inner.CreateAsync(vesselId, document, cancellationToken);

    public async Task<PostWriteStatus> ReplaceAsync(
        string vesselId,
        JsonObject document,
        string version,
        CancellationToken cancellationToken
    )
    {
        await _beforeReplace(++_attempt);
        return await _inner.ReplaceAsync(
            vesselId,
            document,
            version,
            cancellationToken
        );
    }

    public Task<PostWriteStatus> DeleteAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    ) => _inner.DeleteAsync(vesselId, id, cancellationToken);

    public Task<IReadOnlyList<JsonObject>> QueryAsync(
        PostQuery query,
        PostCursor? after,
        int take,
        CancellationToken cancellationToken
    ) => _inner.QueryAsync(query, after, take, cancellationToken);
}
