/*
 * Module Name
 *
 *      PostListing.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 4
 *
 * Abstract
 *
 *      The list rules (filter, order, cursor) in code, for the stores that read
 *      the vessel's posts and filter in memory (in memory, SQLite). The Cosmos
 *      query is the same rules as text; the shared contract test holds them
 *      together.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

namespace NashaLib.Content;

internal static class PostListing
{
    // The time a post sorts by: when it was published, else when it was last
    // saved.
    public static DateTimeOffset SortAt(Post post)
    {
        ArgumentNullException.ThrowIfNull(post);

        return post.State == PostState.Published
            ? post.PublishedAt
                ?? throw new ArgumentException(
                    $"Published post {post.PostId} has no PublishedAt.",
                    nameof(post)
                )
            : post.UpdatedAt;
    }

    // These are bugs in the caller, not expected failures: the API checks them
    // first.
    public static PostCursor? Check(PostQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentException.ThrowIfNullOrWhiteSpace(query.VesselId);
        ArgumentOutOfRangeException.ThrowIfLessThan(query.Limit, 1);

        if (query.PostId is null && query.States.Count == 0)
        {
            throw new ArgumentException(
                "A list needs at least one state.",
                nameof(query)
            );
        }

        if (query.After is null)
        {
            return null;
        }

        return PostCursor.TryRead(query.After, out PostCursor? cursor)
            ? cursor
            : throw new ArgumentException(
                "The cursor is not one this store made.",
                nameof(query)
            );
    }

    public static bool Matches(Post post, PostQuery query)
    {
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(query);

        if (
            post.VesselId != query.VesselId
            || (query.Kind is not null && post.Kind != query.Kind)
            || (query.ExcludeKind is not null && post.Kind == query.ExcludeKind)
        )
        {
            return false;
        }

        // A read by id matches any state and audience: the API checks who may
        // see the post.
        return query.PostId is not null
            ? post.PostId == query.PostId
            : query.States.Contains(post.State)
                && (
                    post.State != PostState.Published
                    || post.Audience <= query.Ceiling
                );
    }

    // Matching items in list order, past the cursor, at most `take`.
    public static List<T> Select<T>(
        IEnumerable<T> items,
        Func<T, Post> postOf,
        PostQuery query,
        PostCursor? after,
        int take
    ) =>
        items
            .Select(item => (Item: item, Post: postOf(item)))
            .Where(entry => Matches(entry.Post, query))
            .Select(entry => (entry.Item, entry.Post, At: SortAt(entry.Post)))
            .Where(entry =>
                after is null
                || entry.At < after.SortAt
                || (
                    entry.At == after.SortAt
                    && string.CompareOrdinal(entry.Post.PostId, after.PostId)
                        < 0
                )
            )
            .OrderByDescending(entry => entry.At)
            .ThenByDescending(
                entry => entry.Post.PostId,
                StringComparer.Ordinal
            )
            .Take(take)
            .Select(entry => entry.Item)
            .ToList();

    // `found` holds up to Limit + 1 posts: the extra one only says there is a
    // next page.
    public static PostPage ToPage(IReadOnlyList<Post> found, int limit)
    {
        ArgumentNullException.ThrowIfNull(found);

        if (found.Count <= limit)
        {
            return new PostPage(found, null);
        }

        Post last = found[limit - 1];
        return new PostPage(
            [.. found.Take(limit)],
            new PostCursor(SortAt(last), last.PostId).Build()
        );
    }
}
