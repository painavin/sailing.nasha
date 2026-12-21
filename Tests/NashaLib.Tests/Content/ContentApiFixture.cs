/*
 * Module Name
 *
 *      ContentApiFixture.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 11
 *
 * Abstract
 *
 *      The posts API built over a fake post store (which can lose a race a set
 *      number of times), the in-memory media store and audit log, and a fixed
 *      clock; plus the callers and the request and post builders the facts
 *      share.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Content;
using NashaLib.Logbook;
using NashaLib.People;

namespace NashaLib.Tests;

// A store of our own, so the API is tested alone: UpdateAsync can lose a race a
// set number of times, as the real ones do.
internal sealed class FakePostStore : IPostStore
{
    private const int Tries = 3;

    private readonly Dictionary<string, Post> _posts = new(
        StringComparer.Ordinal
    );

    public int UpdateRuns { get; private set; }

    // How many of the next UpdateAsync tries lose the race (a write lands in
    // between), and what that other write does.
    public int RacesToLose { get; set; }

    public Func<Post, Post>? OtherWriter { get; set; }

    public IReadOnlyCollection<Post> All => _posts.Values;

    public Post? Find(string postId) => _posts.GetValueOrDefault(postId);

    public void Put(Post post) => _posts[post.PostId] = post;

    public Task<Post?> GetAsync(
        string vesselId,
        string postId,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            _posts.TryGetValue(postId, out Post? post)
            && post.VesselId == vesselId
                ? post
                : null
        );

    // Offset paging; a cursor that is not a number is a FormatException, as the
    // real stores treat a cursor they cannot read.
    public Task<PostPage> ListAsync(
        PostQuery query,
        CancellationToken cancellationToken
    )
    {
        IEnumerable<Post> found = _posts.Values.Where(post =>
            post.VesselId == query.VesselId
        );
        found = query.PostId is not null
            ? found.Where(post => post.PostId == query.PostId)
            : found.Where(post =>
                post.State == PostState.Published
                    ? post.Audience <= query.Ceiling
                        && query.States.Contains(post.State)
                    : query.States.Contains(post.State)
            );
        if (query.Kind is not null)
        {
            found = found.Where(post => post.Kind == query.Kind);
        }

        List<Post> ordered =
        [
            .. found
                .OrderByDescending(post => post.PublishedAt ?? post.UpdatedAt)
                .ThenBy(post => post.PostId, StringComparer.Ordinal),
        ];
        int offset = query.After is null
            ? 0
            : int.Parse(
                query.After,
                NumberStyles.None,
                CultureInfo.InvariantCulture
            );
        List<Post> items = [.. ordered.Skip(offset).Take(query.Limit)];
        string? next =
            offset + items.Count < ordered.Count
                ? (offset + items.Count).ToString(CultureInfo.InvariantCulture)
                : null;
        return Task.FromResult(new PostPage(items, next));
    }

    public Task<Result<Post>> CreateAsync(
        Post post,
        CancellationToken cancellationToken
    )
    {
        if (_posts.ContainsKey(post.PostId))
        {
            return Task.FromResult<Result<Post>>(
                PostStoreErrors.AlreadyExists(post.PostId)
            );
        }

        _posts[post.PostId] = post;
        return Task.FromResult<Result<Post>>(post);
    }

    public Task<Result<Post>> UpdateAsync(
        string vesselId,
        string postId,
        Func<Post, Result<Post>> change,
        CancellationToken cancellationToken
    )
    {
        for (int attempt = 0; attempt < Tries; attempt++)
        {
            if (
                !_posts.TryGetValue(postId, out Post? current)
                || current.VesselId != vesselId
            )
            {
                return Task.FromResult<Result<Post>>(
                    PostStoreErrors.NotFound(postId)
                );
            }

            UpdateRuns++;
            Result<Post> next = change(current);
            if (next.IsFailure)
            {
                return Task.FromResult(next);
            }

            if (RacesToLose > 0)
            {
                RacesToLose--;
                _posts[postId] = OtherWriter?.Invoke(current) ?? current;
                continue;
            }

            _posts[postId] = next.Value;
            return Task.FromResult(next);
        }

        return Task.FromResult<Result<Post>>(PostStoreErrors.Busy());
    }

    public Task<Result> DeleteAsync(
        string vesselId,
        string postId,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            _posts.Remove(postId)
                ? Result.Success()
                : PostStoreErrors.NotFound(postId)
        );
}

internal sealed class ContentApiFixture
{
    public static readonly DateTimeOffset Now = new(
        2026,
        12,
        16,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    public static readonly Guid OwnerId = new(
        "cccccccc-0000-4000-8000-000000000001"
    );
    public static readonly Guid EditorId = new(
        "cccccccc-0000-4000-8000-000000000002"
    );
    public static readonly Guid CrewId = new(
        "cccccccc-0000-4000-8000-000000000003"
    );
    public static readonly Guid LookoutId = new(
        "cccccccc-0000-4000-8000-000000000004"
    );
    public static readonly Guid GuestId = new(
        "cccccccc-0000-4000-8000-000000000005"
    );

    public const string PhotoId = "photo0000000000000001";

    public const string OtherPhotoId = "photo0000000000000002";

    public const string PendingPhotoId = "photo0000000000000003";

    public ContentApiFixture()
    {
        Media = new InMemoryMediaStore(
            Clock,
            new TestOptionsMonitor<MediaOptions>(new MediaOptions())
        );
        Api = new ContentApi(
            Store,
            Media,
            new TestOptionsMonitor<MediaOptions>(new MediaOptions()),
            Audit,
            Directory,
            new RoleGuard(),
            Limiter,
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            Clock,
            new FakeLogger<ContentApi>()
        );
    }

    public FakePostStore Store { get; } = new();

    public InMemoryAuditLog Audit { get; } = new();

    public InMemoryMediaStore Media { get; }

    public RateLimiter Limiter { get; } = TestRateLimiter.New();

    public FixedTimeProvider Clock { get; } = new(Now);

    public FakePeopleDirectory Directory { get; } =
        new([
            new(OwnerId.ToString("D"), "Navin", ["owner"], "navin@example.org"),
            new(
                EditorId.ToString("D"),
                "Shannon",
                ["editor"],
                "shannon@example.org"
            ),
        ]);

    public ContentApi Api { get; }

    public static NashaPrincipal As(LogbookCaller caller) =>
        caller switch
        {
            LogbookCaller.Anonymous => NashaPrincipal.Anonymous,
            LogbookCaller.Guest => ApiHarness.SignedIn(GuestId),
            LogbookCaller.Lookout => ApiHarness.SignedIn(
                LookoutId,
                Role.Lookout
            ),
            LogbookCaller.Crew => ApiHarness.SignedIn(CrewId, Role.Crew),
            LogbookCaller.Editor => ApiHarness.SignedIn(EditorId, Role.Editor),
            LogbookCaller.Owner => ApiHarness.SignedIn(OwnerId, Role.Owner),
            _ => throw new ArgumentOutOfRangeException(nameof(caller)),
        };

    public static NashaPrincipal Editor => As(LogbookCaller.Editor);

    public static NashaPrincipal Owner => As(LogbookCaller.Owner);

    // A valid ULID; the last four characters are the digits' last four.
    public static string PostId(int number) =>
        $"01JF3K8Z4Q0000000000{number.ToString("D6", CultureInfo.InvariantCulture)}";

    public static PostWriteRequest Write(
        PostState state = PostState.Draft,
        bool create = false,
        string kind = PostKinds.Blog,
        string body = "The engine room."
    ) => new(kind, body, PostAudience.Public, state) { Create = create };

    public static PostMedia Photo(
        string id = PhotoId,
        PostMediaStatus status = PostMediaStatus.Ready
    ) =>
        new(id, status, "pump.jpg", "image/jpeg", 1000)
        {
            Width = 800,
            Height = 600,
        };

    // A TipTap document as the editor writes it, kept as the text the server
    // stores untouched.
    public static string Document(
        string mediaId = PhotoId,
        string alt = "The old pump"
    ) =>
        "{\"type\":\"doc\",\"content\":[{\"type\":\"image\",\"attrs\":{\"mediaId\":\""
        + mediaId
        + "\",\"alt\":\""
        + alt
        + "\",\"title\":null}}]}";

    public Post Seed(
        int number,
        PostState state = PostState.Published,
        PostAudience audience = PostAudience.Public,
        string kind = PostKinds.Blog,
        IReadOnlyList<PostMedia>? media = null,
        string? body = null,
        string? postId = null
    )
    {
        Post post = new(
            postId ?? PostId(number),
            Vessels.Nasha,
            kind,
            state,
            body ?? "Text " + number,
            audience,
            media ?? [],
            Now.AddDays(-10),
            OwnerId.ToString("D"),
            Now.AddDays(-5),
            OwnerId.ToString("D")
        )
        {
            PublishedAt =
                state == PostState.Draft ? null : Now.AddDays(-number),
            PublishedBy =
                state == PostState.Draft ? null : OwnerId.ToString("D"),
        };
        Store.Put(post);
        return post;
    }

    public Task<Result<JournalReadResult>> ReadAsync(
        NashaPrincipal principal,
        JournalQuery? query = null
    ) =>
        Api.ReadJournalAsync(
            principal,
            query ?? new JournalQuery(Vessels.Nasha),
            CancellationToken.None
        );

    public Task<Result<PostWriteResult>> SaveAsync(
        NashaPrincipal principal,
        string postId,
        PostWriteRequest? request,
        string vesselId = Vessels.Nasha
    ) =>
        Api.SavePostAsync(
            principal,
            new SavePostCommand(vesselId, postId, request),
            CancellationToken.None
        );

    public Task<Result> DeleteAsync(
        NashaPrincipal principal,
        string postId,
        string vesselId = Vessels.Nasha
    ) =>
        Api.DeletePostAsync(
            principal,
            new DeletePostCommand(vesselId, postId),
            CancellationToken.None
        );

    public static string BlobOf(string postId, string mediaId) =>
        PostBlobNames.For(Vessels.Nasha, postId, mediaId);
}
