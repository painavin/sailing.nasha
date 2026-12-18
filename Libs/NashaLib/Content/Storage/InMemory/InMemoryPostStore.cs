/*
 * Module Name
 *
 *      InMemoryPostStore.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 3
 *      docs/architecture/content/post-storage.md section 4
 *      docs/architecture/content/post-storage.md section 5
 *
 * Abstract
 *
 *      IPostStore in memory, for Local and tests, with the same answers as the
 *      Cosmos store: an update that finds another write landed in between reads
 *      again and applies the change again, at most three tries.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Content;

public sealed class InMemoryPostStore : IPostStore
{
    private readonly Lock _gate = new();

    private readonly Dictionary<
        (string VesselId, string PostId),
        Post
    > _posts = [];

    public Task<Post?> GetAsync(
        string vesselId,
        string postId,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            return Task.FromResult<Post?>(
                _posts.TryGetValue((vesselId, postId), out Post? stored)
                    ? stored
                    : null
            );
        }
    }

    public Task<PostPage> ListAsync(
        PostQuery query,
        CancellationToken cancellationToken
    )
    {
        PostCursor? after = PostListing.Check(query);
        lock (_gate)
        {
            List<Post> found = PostListing.Select(
                _posts.Values,
                post => post,
                query,
                after,
                query.Limit + 1
            );
            return Task.FromResult(PostListing.ToPage(found, query.Limit));
        }
    }

    public Task<Result<Post>> CreateAsync(
        Post post,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(post);

        if (!PostDocumentMapping.IsValidId(post.PostId))
        {
            return Task.FromResult<Result<Post>>(
                Error.Validation("postId", "The post id is not valid.")
            );
        }

        // The same refusal as the Cosmos store, so a bad post fails the same
        // way everywhere.
        PostListing.SortAt(post);
        lock (_gate)
        {
            if (!_posts.TryAdd((post.VesselId, post.PostId), post))
            {
                return Task.FromResult<Result<Post>>(
                    PostStoreErrors.AlreadyExists(post.PostId)
                );
            }

            return Task.FromResult<Result<Post>>(post);
        }
    }

    public Task<Result<Post>> UpdateAsync(
        string vesselId,
        string postId,
        Func<Post, Result<Post>> change,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(change);

        // Read, change and write under one lock: a lost race cannot happen
        // here, so there is nothing to retry.
        lock (_gate)
        {
            if (!_posts.TryGetValue((vesselId, postId), out Post? stored))
            {
                return Task.FromResult<Result<Post>>(
                    PostStoreErrors.NotFound(postId)
                );
            }

            Result<Post> changed = change(stored);
            if (changed.IsFailure)
            {
                return Task.FromResult(changed);
            }

            Post updated = changed.Value;
            if (updated.PostId != postId || updated.VesselId != vesselId)
            {
                throw new InvalidOperationException(
                    $"An update of post {postId} returned a post with another id or vessel."
                );
            }

            PostListing.SortAt(updated);
            _posts[(vesselId, postId)] = updated;
            return Task.FromResult(changed);
        }
    }

    public Task<Result> DeleteAsync(
        string vesselId,
        string postId,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            return Task.FromResult(
                _posts.Remove((vesselId, postId))
                    ? Result.Success()
                    : Result.Failure(PostStoreErrors.NotFound(postId))
            );
        }
    }
}
