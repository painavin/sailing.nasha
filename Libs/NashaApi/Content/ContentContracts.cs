/*
 * Module Name
 *
 *      ContentContracts.cs
 *
 * Reference
 *
 *      docs/architecture/content/posts.md section 5
 *      docs/architecture/content/posts.md section 5.5
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      The posts API's five routes, requests and responses. NashaWeb publishes
 *      them as OpenAPI, and the site's TypeScript types are generated from that
 *      document (never hand-written).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using NashaLib.Content;

namespace NashaApi.Apis;

public static class ContentRoutes
{
    // 1. GET: every read, for any caller. Query: kind, postId (one post; a post
    //    the caller may not read is a 404), state (Editor and Owner only),
    //    cursor, limit.
    public const string Journal = "vessels/{vesselId}/journal";

    // 2. PUT: create (Create true, the first save), save, publish and unpublish
    //    (the body's State says which); the id is made by the browser. The last
    //    save wins (no ETag). 3. DELETE.
    public const string Post = "vessels/{vesselId}/posts/{postId}";

    // 4. POST: ask to upload a photo.
    public const string Media = "vessels/{vesselId}/posts/{postId}/media";

    // 5. POST after the browser has uploaded: the server checks the file and
    //    marks it Ready.
    public const string MediaComplete =
        "vessels/{vesselId}/posts/{postId}/media/{mediaId}/complete";

    // The query-string names of GET Journal.
    public const string KindParameter = "kind";

    public const string StateParameter = "state";

    // Leaves one kind out: the Journal page asks for everything but guides.
    public const string ExcludeKindParameter = "excludeKind";

    // One post by its id: Editor and Owner get it in any state, everyone else
    // only when they may read it.
    public const string PostIdParameter = "postId";

    public const string CursorParameter = "cursor";

    public const string LimitParameter = "limit";
}

// The whole post as the Editor holds it; the media list is never sent (the
// server owns it). State says what is wanted: Draft saves, Published publishes
// (checks run), Unpublished takes it down.
public sealed record PostWriteRequest(
    string Kind,
    string Body,
    PostAudience Audience,
    PostState State
)
{
    // True only on the first save of a post the browser has just made (the id
    // must not exist; 409 if it does). A later save of a missing id is a 404.
    public bool Create { get; init; }

    public string? CoverMediaId { get; init; }
}

// Url is a short-lived read link, null while Pending. Photos load straight from
// storage with it.
public sealed record PostMediaResponse(
    string MediaId,
    PostMediaStatus Status,
    string FileName,
    string ContentType,
    long SizeBytes,
    string? Url
)
{
    public int? Width { get; init; }

    public int? Height { get; init; }
}

// One complete post: everything needed to draw it, in the one call that
// returned it. The body is the editor's JSON document as one text string; the
// server never parses it.
public sealed record PostResponse(
    string PostId,
    string Kind,
    PostState State,
    string Body,
    PostAudience Audience,
    IReadOnlyList<PostMediaResponse> Media,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
)
{
    public string? CoverMediaId { get; init; }

    public DateTimeOffset? PublishedAt { get; init; }

    // The author's display name; never an object id or an email.
    public string? AuthorName { get; init; }
}

// NextCursor is absent on the last page. Public answers are cacheable; an
// answer for a signed-in caller is private, no-store.
public sealed record PostPageResponse(
    IReadOnlyList<PostResponse> Posts,
    string? NextCursor
);

public sealed record PostMediaUploadRequest(
    string FileName,
    string ContentType,
    long SizeBytes
);

// The new media (Pending) and where to upload it.
public sealed record PostMediaUploadResponse(
    PostMediaResponse Media,
    UploadGrantResponse Upload
);

public sealed record PostMediaCompleteResponse(PostMediaResponse Media);
