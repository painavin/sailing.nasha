/*
 * Module Name
 *
 *      ContentApi.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 1
 *      docs/architecture/content/post-api.md section 3
 *      docs/architecture/content/post-api.md section 8
 *      docs/architecture/content/posts.md section 5
 *
 * Abstract
 *
 *      Posts API operations, independent of the host: the shared constructor,
 *      the vessel and role check, the response mapping, the rate limits and the
 *      audit append. Routes 1 to 3 are in ContentApi.Journal.cs and
 *      ContentApi.Posts.cs.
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
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Content;
using NashaLib.Logbook;
using NashaLib.People;

namespace NashaApi.Apis;

// What route 1 asks. Every value is text so a bad one can't be refused before
// the role check.
public sealed record JournalQuery(string VesselId)
{
    public string? Kind { get; init; }

    public string? ExcludeKind { get; init; }

    public string? PostId { get; init; }

    public string? State { get; init; }

    public string? Cursor { get; init; }

    public string? Limit { get; init; }

    // The anonymous rate limit's key; null when the host can't tell.
    public string? CallerAddress { get; init; }
}

// Cacheable is true only for an anonymous caller's answer, which holds Public
// Published posts alone.
public sealed record JournalReadResult(PostPageResponse Page, bool Cacheable);

// Created is the 201 of the first save.
public sealed record PostWriteResult(PostResponse Post, bool Created);

public sealed record SavePostCommand(
    string VesselId,
    string PostId,
    PostWriteRequest? Request
);

public sealed record DeletePostCommand(string VesselId, string PostId);

public sealed partial class ContentApi(
    IPostStore store,
    IMediaStore media,
    IOptionsMonitor<MediaOptions> mediaOptions,
    IAuditLog auditLog,
    IPeopleDirectory directory,
    RoleGuard roleGuard,
    IRateLimiter rateLimiter,
    IOptionsMonitor<SiteOptions> site,
    TimeProvider timeProvider,
    ILogger<ContentApi> logger
)
{
    // Hosts refuse a larger body unread: six bytes (an escaped control
    // character) for each of the 200,000 body characters, with room for the
    // other fields.
    public const int MaxRequestBytes = 1536 * 1024;

    public const string PublicCacheControl = "public, max-age=60";

    public const int WritesPerMinute = 120;

    // The append outlives a caller who disconnects after the write, but never
    // hangs a request.
    public static readonly TimeSpan AuditAppendTimeout = TimeSpan.FromSeconds(
        30
    );

    private const string PostTarget = "post";

    private const string PublicPhotoCacheControl = "public, max-age=1800";

    private const string PrivatePhotoCacheControl = "private, no-store";

    private static readonly RateLimitPolicy _publicJournal = new(
        "public-journal",
        TimeSpan.FromMinutes(1)
    );

    private static readonly RateLimitPolicy _contentWrite = new(
        "content-write",
        TimeSpan.FromMinutes(1)
    );

    // Only a good anonymous answer is cacheable; every other answer stays
    // no-store.
    public static void MarkPublicCache(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = PublicCacheControl;
    }

    // The vessel and role check every operation starts with, so a host can run
    // it before reading a request body.
    public Result CheckAccess(
        NashaPrincipal principal,
        string vesselId,
        bool edit
    )
    {
        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            vesselId,
            edit
        );
        return access.IsSuccess ? Result.Success() : access.Error;
    }

    // Vessel first (unknown is 404, the simulator needs Editor), then, for a
    // write, the Content area's edit role.
    private Result<IReadOnlySet<Role>> Authorize(
        NashaPrincipal principal,
        string vesselId,
        bool edit
    )
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        Result<IReadOnlySet<Role>> vessel = roleGuard.RequireRole(
            principal,
            Vessels.ReadRole(vesselId)
        );
        if (vessel.IsFailure)
        {
            return vessel;
        }

        return roleGuard.RequireRole(
            principal,
            edit
                ? AreaRules.EditRole(Area.Content)
                : AreaRules.ReadRole(Area.Content)
        );
    }

    private static string Actor(NashaPrincipal principal) =>
        principal.User?.Value
        ?? throw new InvalidOperationException(
            "A write reached the store without a signed-in actor."
        );

    // A post above the caller's ceiling does not exist for them, in any route.
    private static bool IsAboveCeiling(Post post, PostAudience ceiling) =>
        post.State == PostState.Published && post.Audience > ceiling;

    // One post as the caller may see it. Read links only for photos the caller
    // may read: Public ones for readers, any for Editor and Owner.
    private async Task<PostResponse> ToResponseAsync(
        Post post,
        PostAudience ceiling,
        bool canManage,
        IReadOnlyDictionary<string, string> names,
        CancellationToken cancellationToken
    )
    {
        bool mayLink =
            post.State == PostState.Published
                ? post.Audience <= ceiling
                : canManage;
        DateTimeOffset expiry = PostRules.ReadLinkExpiry(
            timeProvider.GetUtcNow()
        );
        string photoCache =
            post.State == PostState.Published
            && post.Audience == PostAudience.Public
                ? PublicPhotoCacheControl
                : PrivatePhotoCacheControl;
        List<PostMediaResponse> photos = [];
        foreach (PostMedia item in post.Media)
        {
            string? url = null;
            if (mayLink && item.Status == PostMediaStatus.Ready)
            {
                MediaGrant grant = await media.GrantReadAsync(
                    new MediaReadRequest(
                        PostBlobNames.For(
                            post.VesselId,
                            post.PostId,
                            item.MediaId
                        ),
                        item.ContentType,
                        item.FileName
                    )
                    {
                        ExpiresAt = expiry,
                        CacheControl = photoCache,
                    },
                    cancellationToken
                );
                url = grant.Url;
            }

            photos.Add(
                new PostMediaResponse(
                    item.MediaId,
                    item.Status,
                    item.FileName,
                    item.ContentType,
                    item.SizeBytes,
                    url
                )
                {
                    Width = item.Width,
                    Height = item.Height,
                }
            );
        }

        return new PostResponse(
            post.PostId,
            post.Kind,
            post.State,
            post.Body,
            post.Audience,
            photos,
            post.CreatedAt,
            post.UpdatedAt
        )
        {
            CoverMediaId = post.CoverMediaId,
            PublishedAt = post.PublishedAt,
            AuthorName = names.TryGetValue(post.CreatedBy, out string? name)
                ? name
                : null,
        };
    }

    // Display names by object id; never an email. A directory failure throws,
    // so a page is never answered with the names left out.
    private async Task<IReadOnlyDictionary<string, string>> AuthorNamesAsync(
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<PortalPerson> people = await directory.ListAsync(
            cancellationToken
        );
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        foreach (PortalPerson person in people)
        {
            names[person.ObjectId] = person.DisplayName;
        }

        return names;
    }

    private static string Describe(PostAudience audience) =>
        audience.ToString().ToLowerInvariant();

    // The write has happened, but an edit that can't be audited must not look
    // successful, so this rethrows (a 500). Not the request's token: a caller
    // who disconnects now must not leave the write unaudited.
    private async Task AppendAuditAsync(AuditEntry entry)
    {
        using CancellationTokenSource timeout = new(
            AuditAppendTimeout,
            timeProvider
        );
        try
        {
            await auditLog.AppendAsync(entry, timeout.Token);
        }
        catch (Exception exception)
        {
            LogAuditFailed(
                logger,
                exception,
                entry.Action,
                entry.TargetType,
                entry.TargetId
            );
            throw;
        }
    }

    private AuditEntry AuditOf(
        NashaPrincipal principal,
        string vesselId,
        string action,
        string postId,
        params string[] changed
    ) =>
        new(
            timeProvider.GetUtcNow(),
            Actor(principal),
            vesselId,
            action,
            PostTarget,
            postId,
            changed
        );

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Content: the audit append failed after a successful {Action} of {TargetType} {TargetId}"
    )]
    private static partial void LogAuditFailed(
        ILogger logger,
        Exception exception,
        string action,
        string targetType,
        string targetId
    );
}
