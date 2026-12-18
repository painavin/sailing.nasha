/*
 * Module Name
 *
 *      CosmosPostStore.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 3
 *      docs/architecture/content/post-storage.md section 4
 *      docs/architecture/content/post-storage.md section 5
 *
 * Abstract
 *
 *      IPostStore over IPostDocuments (Cosmos, or the local SQLite file). An
 *      update is read, change, one conditional write, retried when another
 *      write landed in between (at most three tries, then Busy). Expected
 *      answers are Results; anything unexpected throws.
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
using NashaLib.Common;

namespace NashaLib.Content;

internal sealed class CosmosPostStore : IPostStore
{
    // Lost races an update tolerates before it answers Busy.
    public const int MaxUpdateTries = 3;

    private readonly IPostDocuments _documents;

    public CosmosPostStore(IPostDocuments documents)
    {
        _documents = documents
            ?? throw new ArgumentNullException(nameof(documents));
    }

    public async Task<Post?> GetAsync(
        string vesselId,
        string postId,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vesselId);

        if (!PostDocumentMapping.IsValidId(postId))
        {
            return null;
        }

        StoredPostDocument? stored = await _documents.ReadAsync(
            vesselId,
            PostDocumentMapping.DocumentId(postId),
            cancellationToken
        );
        return stored is null ? null : PostDocumentMapping.ToPost(stored.Body);
    }

    public async Task<PostPage> ListAsync(
        PostQuery query,
        CancellationToken cancellationToken
    )
    {
        PostCursor? after = PostListing.Check(query);
        IReadOnlyList<JsonObject> documents = await _documents.QueryAsync(
            query,
            after,
            query.Limit + 1,
            cancellationToken
        );
        return PostListing.ToPage(
            [.. documents.Select(PostDocumentMapping.ToPost)],
            query.Limit
        );
    }

    public async Task<Result<Post>> CreateAsync(
        Post post,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(post);

        if (!PostDocumentMapping.IsValidId(post.PostId))
        {
            return Error.Validation("postId", "The post id is not valid.");
        }

        PostWriteStatus status = await _documents.CreateAsync(
            post.VesselId,
            PostDocumentMapping.ToDocument(post),
            cancellationToken
        );
        return status switch
        {
            PostWriteStatus.Ok => post,
            PostWriteStatus.AlreadyExists => PostStoreErrors.AlreadyExists(
                post.PostId
            ),
            _ => throw new InvalidOperationException(
                $"Creating a post answered {status}."
            ),
        };
    }

    public async Task<Result<Post>> UpdateAsync(
        string vesselId,
        string postId,
        Func<Post, Result<Post>> change,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vesselId);
        ArgumentNullException.ThrowIfNull(change);

        if (!PostDocumentMapping.IsValidId(postId))
        {
            return PostStoreErrors.NotFound(postId);
        }

        string documentId = PostDocumentMapping.DocumentId(postId);
        for (int tryIdx = 0; tryIdx < MaxUpdateTries; tryIdx++)
        {
            StoredPostDocument? stored = await _documents.ReadAsync(
                vesselId,
                documentId,
                cancellationToken
            );
            if (stored is null)
            {
                return PostStoreErrors.NotFound(postId);
            }

            Result<Post> changed = change(
                PostDocumentMapping.ToPost(stored.Body)
            );
            if (changed.IsFailure)
            {
                return changed;
            }

            Post updated = changed.Value;
            if (updated.PostId != postId || updated.VesselId != vesselId)
            {
                throw new InvalidOperationException(
                    $"An update of post {postId} returned a post with another id or vessel."
                );
            }

            PostWriteStatus status = await _documents.ReplaceAsync(
                vesselId,
                PostDocumentMapping.ToDocument(updated),
                stored.Version,
                cancellationToken
            );
            switch (status)
            {
                case PostWriteStatus.Ok:
                    return updated;
                case PostWriteStatus.NotFound:
                    return PostStoreErrors.NotFound(postId);
                case PostWriteStatus.VersionChanged:
                    continue;
                default:
                    throw new InvalidOperationException(
                        $"Updating a post answered {status}."
                    );
            }
        }

        return PostStoreErrors.Busy();
    }

    public async Task<Result> DeleteAsync(
        string vesselId,
        string postId,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vesselId);

        if (!PostDocumentMapping.IsValidId(postId))
        {
            return PostStoreErrors.NotFound(postId);
        }

        PostWriteStatus status = await _documents.DeleteAsync(
            vesselId,
            PostDocumentMapping.DocumentId(postId),
            cancellationToken
        );
        return status switch
        {
            PostWriteStatus.Ok => Result.Success(),
            PostWriteStatus.NotFound => PostStoreErrors.NotFound(postId),
            _ => throw new InvalidOperationException(
                $"Deleting a post answered {status}."
            ),
        };
    }
}
