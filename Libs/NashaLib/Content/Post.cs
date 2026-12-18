/*
 * Module Name
 *
 *      Post.cs
 *
 * Reference
 *
 *      docs/architecture/content/posts.md section 3
 *      docs/architecture/content/posts.md section 4
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      A blog post, journal entry or recipe: one copy, with a state and an
 *      audience. The body is the editor's (TipTap's) JSON document kept as one
 *      text string that the server never parses. Photos are listed in Media
 *      (the server owns the list); the image nodes in the body refer to them by
 *      media id.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Content;

public enum PostState
{
    // Never published; only Editor and Owner see it.
    Draft,

    // Readers whose role reaches the audience see it.
    Published,

    // Taken down and kept; only Editor and Owner see it.
    Unpublished,
}

// The lowest role that may read a published post; each level includes the ones
// above it (Public < Crew < Editor < Owner). Lookout reads Public only. The
// numbers are the order, so a caller who may read up to a ceiling may read
// every post at or below it.
public enum PostAudience
{
    Public = 0,
    Crew = 1,
    Editor = 2,
    Owner = 3,
}

public enum PostMediaStatus
{
    // From the upload request until the server has checked the file.
    Pending,

    Ready,
}

// A photo uploaded to the post. Only the server writes this list; a save never
// sends or changes it.
public sealed record PostMedia(
    string MediaId,
    PostMediaStatus Status,
    string FileName,
    string ContentType,
    long SizeBytes
)
{
    public int? Width { get; init; }

    public int? Height { get; init; }
}

public sealed record Post(
    string PostId,
    string VesselId,
    string Kind,
    PostState State,
    string Body,
    PostAudience Audience,
    IReadOnlyList<PostMedia> Media,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    DateTimeOffset UpdatedAt,
    string UpdatedBy
)
{
    public string? CoverMediaId { get; init; }

    public DateTimeOffset? PublishedAt { get; init; }

    public string? PublishedBy { get; init; }
}

public static class PostAccess
{
    // A caller whose ceiling is `ceiling` may read a Published post at or below
    // it. Drafts and unpublished posts are never read here.
    public static bool CanRead(Post post, PostAudience ceiling)
    {
        ArgumentNullException.ThrowIfNull(post);
        return post.State == PostState.Published && post.Audience <= ceiling;
    }
}
