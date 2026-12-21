/*
 * Module Name
 *
 *      IPostStore.cs
 *
 * Reference
 *
 *      docs/architecture/content/posts.md section 3
 *      docs/architecture/content/posts.md section 5
 *      docs/architecture/content/posts.md section 5.5
 *
 * Abstract
 *
 *      Storage for posts, per vessel (the Cosmos `content` container, partition
 *      /vesselId). The last save wins: there is no ETag on this interface.
 *      UpdateAsync keeps a concurrent upload and a save from undoing each other
 *      by re-applying the change when another write lands in between.
 *      Implementations: Cosmos, in memory, and the local file stand-in.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Content;

// What a page of posts is asked for. Newest first: by PublishedAt for
// Published, by UpdatedAt for the others.
public sealed class PostQuery
{
    public PostQuery(string vesselId, PostAudience ceiling)
    {
        VesselId = vesselId;
        Ceiling = ceiling;
    }

    public string VesselId { get; }

    // The highest audience the caller may read. Applies to Published posts
    // only; Draft and Unpublished are returned only when States asks for them,
    // which the API allows for Editor and Owner alone.
    public PostAudience Ceiling { get; }

    // Default: Published only.
    public IReadOnlyCollection<PostState> States { get; init; } =
    [PostState.Published];

    public string? Kind { get; init; }

    // Posts of this kind are left out (the Journal list leaves out guides).
    public string? ExcludeKind { get; init; }

    // One post by its id. The store ignores States and Ceiling here; the API
    // lets Editor and Owner read any state and gives everyone else the post
    // only when PostAccess.CanRead says so (a post they may not read is a 404).
    public string? PostId { get; init; }

    // The NextCursor of the previous page; opaque to callers.
    public string? After { get; init; }

    public int Limit { get; init; } = 10;
}

// NextCursor is null on the last page.
public sealed record PostPage(IReadOnlyList<Post> Items, string? NextCursor);

public interface IPostStore
{
    Task<Post?> GetAsync(
        string vesselId,
        string postId,
        CancellationToken cancellationToken
    );

    Task<PostPage> ListAsync(
        PostQuery query,
        CancellationToken cancellationToken
    );

    // The first save of a post the browser made. An id that already exists is
    // refused (PostStoreErrors.AlreadyExists); a create never overwrites.
    Task<Result<Post>> CreateAsync(
        Post post,
        CancellationToken cancellationToken
    );

    // Reads the post, applies `change` (the editor's fields, or one media item)
    // and writes it with the database's own conditional write. If another write
    // landed in between, it reads again and applies `change` again, at most
    // three times, then PostStoreErrors.Busy. NotFound if the post is gone. A
    // failure returned by `change` is returned as it is and nothing is written.
    Task<Result<Post>> UpdateAsync(
        string vesselId,
        string postId,
        Func<Post, Result<Post>> change,
        CancellationToken cancellationToken
    );

    // NotFound if gone.
    Task<Result> DeleteAsync(
        string vesselId,
        string postId,
        CancellationToken cancellationToken
    );
}
