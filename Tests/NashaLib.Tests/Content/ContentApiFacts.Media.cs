/*
 * Module Name
 *
 *      ContentApiFacts.Media.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-media.md section 3
 *      docs/architecture/content/post-media.md section 4
 *      docs/architecture/content/posts.md section 5.5
 *
 * Abstract
 *
 *      Routes 4 and 5 of posts over an in-memory media store and a small
 *      stand-in post store with the contract's UpdateAsync behaviour (re-apply
 *      the change when a write lands in between, then Busy): uploads, bad
 *      files, the 100-photo limit, concurrent writes, and who may call.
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
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Content;
using NashaLib.Logbook;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

// Builds the real ContentApi for the media routes; the other dependencies are
// not used by routes 4 and 5.
internal static class MediaApiFactory
{
    public static ContentApi Make(
        IPostStore posts,
        IMediaStore media,
        MediaOptions options,
        DateTimeOffset now
    ) =>
        new(
            posts,
            media,
            new TestOptionsMonitor<MediaOptions>(options),
            new InMemoryAuditLog(),
            new FakePeopleDirectory([]),
            new RoleGuard(),
            TestRateLimiter.New(),
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            new FixedTimeProvider(now),
            new FakeLogger<ContentApi>()
        );
}

// The store contract's UpdateAsync, with a hook that lets a "concurrent save"
// land between the read and the write.
internal sealed class MediaFakePostStore : IPostStore
{
    private readonly Dictionary<string, Post> _posts = new(
        StringComparer.Ordinal
    );

    public int Tries { get; private set; }

    // Runs once per try, after the read and before the write; returning true
    // makes the write collide.
    public Func<int, Post, Post?>? ConcurrentSave { get; set; }

    public void Seed(Post post) => _posts[post.PostId] = post;

    public Post Current(string postId) => _posts[postId];

    public Task<Post?> GetAsync(
        string vesselId,
        string postId,
        CancellationToken cancellationToken
    ) => Task.FromResult(_posts.GetValueOrDefault(postId));

    public Task<PostPage> ListAsync(
        PostQuery query,
        CancellationToken cancellationToken
    ) => Task.FromResult(new PostPage([.. _posts.Values], null));

    public Task<Result<Post>> CreateAsync(
        Post post,
        CancellationToken cancellationToken
    )
    {
        _posts[post.PostId] = post;
        return Task.FromResult(Result.Success(post));
    }

    public Task<Result<Post>> UpdateAsync(
        string vesselId,
        string postId,
        Func<Post, Result<Post>> change,
        CancellationToken cancellationToken
    )
    {
        for (int tryIdx = 1; tryIdx <= 3; tryIdx++)
        {
            Tries = tryIdx;
            if (!_posts.TryGetValue(postId, out Post? read))
            {
                return Task.FromResult<Result<Post>>(
                    PostStoreErrors.NotFound(postId)
                );
            }

            Result<Post> changed = change(read);
            if (changed.IsFailure)
            {
                return Task.FromResult(changed);
            }

            if (ConcurrentSave?.Invoke(tryIdx, read) is { } landed)
            {
                _posts[postId] = landed;
                continue;
            }

            _posts[postId] = changed.Value;
            return Task.FromResult(changed);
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
                : Result.Failure(PostStoreErrors.NotFound(postId))
        );
}

public class ContentApiMediaFacts
{
    private const string PostId = "01JF3K8Z4Q";

    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        16,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly NashaPrincipal _editor = ApiHarness.SignedIn(
        new Guid("cccccccc-0000-4000-8000-000000000001"),
        Role.Editor
    );

    private readonly MediaFakePostStore _posts = new();

    private readonly InMemoryMediaStore _media;

    private readonly MediaOptions _options = new();

    private readonly ContentApi _api;

    public ContentApiMediaFacts()
    {
        _media = new InMemoryMediaStore(
            new FixedTimeProvider(_now),
            new TestOptionsMonitor<MediaOptions>(_options)
        );
        _api = MediaApiFactory.Make(_posts, _media, _options, _now);
        _posts.Seed(PostOf(PostState.Draft));
    }

    private static Post PostOf(
        PostState state,
        IReadOnlyList<PostMedia>? media = null
    ) =>
        new(
            PostId,
            Vessels.Nasha,
            "blog",
            state,
            "Body",
            PostAudience.Owner,
            media ?? [],
            _now,
            "author",
            _now,
            "author"
        );

    private static PostMediaUploadRequest Photo(
        long size = 1000,
        string type = "image/jpeg"
    ) => new("pump.jpg", type, size);

    private Task<Result<PostMediaUploadResponse>> RequestAsync(
        NashaPrincipal? who = null,
        PostMediaUploadRequest? body = null,
        string vesselId = Vessels.Nasha,
        string postId = PostId
    ) =>
        _api.RequestPhotoUploadAsync(
            who ?? _editor,
            new PostPhotoUploadCommand(vesselId, postId, body ?? Photo()),
            CancellationToken.None
        );

    private Task<Result<PostMediaCompleteResponse>> CompleteAsync(
        string mediaId,
        NashaPrincipal? who = null,
        string vesselId = Vessels.Nasha
    ) =>
        _api.CompletePhotoUploadAsync(
            who ?? _editor,
            new PostPhotoCompleteCommand(vesselId, PostId, mediaId),
            CancellationToken.None
        );

    private static byte[] Jpeg(int size) =>
        [0xFF, 0xD8, 0xFF, .. new byte[size - 3]];

    private async Task<string> PendingWithBlobAsync(
        byte[] bytes,
        long announcedSize
    )
    {
        Result<PostMediaUploadResponse> requested = await RequestAsync(
            body: Photo(announcedSize)
        );
        string mediaId = requested.Value.Media.MediaId;
        _media.Put(PostBlobNames.For(Vessels.Nasha, PostId, mediaId), bytes);
        return mediaId;
    }

    [Fact]
    public async Task AnUploadRequestAddsAPendingPhotoAndGivesAWriteLinkForTheServerChosenBlob()
    {
        Result<PostMediaUploadResponse> result = await RequestAsync();

        PostMedia stored = Assert.Single(_posts.Current(PostId).Media);
        Assert.Equal(PostMediaStatus.Pending, stored.Status);
        Assert.Equal(result.Value.Media.MediaId, stored.MediaId);
        Assert.Null(result.Value.Media.Url);
        Assert.Equal("PUT", result.Value.Upload.Method);
        Assert.Contains(
            $"{Vessels.Nasha}/posts/{PostId}/{stored.MediaId}",
            result.Value.Upload.Url,
            StringComparison.Ordinal
        );
        Assert.Equal(
            "w",
            System.Web.HttpUtility.ParseQueryString(
                new Uri("http://x" + result.Value.Upload.Url).Query
            )["sp"]
        );
    }

    [Fact]
    public async Task AnUploadLeavesTheTextAndTheStateOfThePostAlone()
    {
        Post before = _posts.Current(PostId);

        await RequestAsync();

        Post after = _posts.Current(PostId);
        Assert.Equal(before with { Media = [] }, after with { Media = [] });
    }

    [Theory]
    [InlineData(PostState.Draft)]
    [InlineData(PostState.Published)]
    [InlineData(PostState.Unpublished)]
    public async Task APhotoCanBeAddedInAnyState(PostState state)
    {
        _posts.Seed(PostOf(state));

        Result<PostMediaUploadResponse> result = await RequestAsync();

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData("text/plain", 1000, "contentType")]
    [InlineData("image/png", 1000, "contentType")]
    [InlineData("image/jpeg", 0, "sizeBytes")]
    [InlineData("image/jpeg", 1_000_001, "sizeBytes")]
    public async Task ARequestThatIsNotAPhotoWithinTheLimitIsRefusedByField(
        string type,
        long size,
        string field
    )
    {
        Result<PostMediaUploadResponse> result = await RequestAsync(
            body: Photo(size, type)
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains(field, result.Error.FieldErrors!.Keys);
        Assert.Empty(_posts.Current(PostId).Media);
    }

    [Fact]
    public async Task AMissingBodyOrFileNameIsRefused()
    {
        Result<PostMediaUploadResponse> noBody =
            await _api.RequestPhotoUploadAsync(
                _editor,
                new PostPhotoUploadCommand(Vessels.Nasha, PostId, null),
                CancellationToken.None
            );
        Result<PostMediaUploadResponse> noName = await RequestAsync(
            body: new PostMediaUploadRequest(" ", "image/jpeg", 1000)
        );

        Assert.Equal(ErrorKind.Validation, noBody.Error!.Kind);
        Assert.Contains("fileName", noName.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task TheHundredAndFirstPhotoIsRefusedAndTheOneHundredthIsNot()
    {
        List<PostMedia> hundred =
        [
            .. Enumerable
                .Range(0, 99)
                .Select(photoIdx => new PostMedia(
                    $"photo{photoIdx:D6}",
                    PostMediaStatus.Ready,
                    "a.jpg",
                    "image/jpeg",
                    10
                )),
        ];
        _posts.Seed(PostOf(PostState.Draft, hundred));

        Result<PostMediaUploadResponse> last = await RequestAsync();
        Result<PostMediaUploadResponse> over = await RequestAsync();

        Assert.True(last.IsSuccess);
        Assert.Equal(ErrorKind.Validation, over.Error!.Kind);
        Assert.Contains("media", over.Error.FieldErrors!.Keys);
        Assert.Equal(100, _posts.Current(PostId).Media.Count);
    }

    [Fact]
    public async Task APostThatDoesNotExistIsNotFound()
    {
        Result<PostMediaUploadResponse> result = await RequestAsync(
            postId: "01JF3K8ZZZ"
        );

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }

    [Fact]
    public async Task ACompleteMakesTheFileReadyAndHandsOutAReadLink()
    {
        string mediaId = await PendingWithBlobAsync(Jpeg(1000), 1000);

        Result<PostMediaCompleteResponse> result = await CompleteAsync(mediaId);

        Assert.Equal(PostMediaStatus.Ready, result.Value.Media.Status);
        Assert.NotNull(result.Value.Media.Url);
        Assert.Equal(
            PostMediaStatus.Ready,
            _posts.Current(PostId).Media.Single().Status
        );
    }

    [Fact]
    public async Task ACompleteRepeatedIsAPlainSuccessThatWritesNothing()
    {
        string mediaId = await PendingWithBlobAsync(Jpeg(1000), 1000);
        await CompleteAsync(mediaId);
        Post afterFirst = _posts.Current(PostId);

        Result<PostMediaCompleteResponse> again = await CompleteAsync(mediaId);

        Assert.True(again.IsSuccess);
        Assert.Same(afterFirst, _posts.Current(PostId));
    }

    [Fact]
    public async Task ACompleteBeforeTheUploadIsRefusedAndKeepsTheItemPending()
    {
        Result<PostMediaUploadResponse> requested = await RequestAsync();

        Result<PostMediaCompleteResponse> result = await CompleteAsync(
            requested.Value.Media.MediaId
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal(
            PostMediaStatus.Pending,
            _posts.Current(PostId).Media.Single().Status
        );
    }

    [Fact]
    public async Task AFileThatIsNotTheAnnouncedSizeIsDeletedAndRemovedFromThePost()
    {
        string mediaId = await PendingWithBlobAsync(Jpeg(900), 1000);

        Result<PostMediaCompleteResponse> result = await CompleteAsync(mediaId);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Empty(_posts.Current(PostId).Media);
        Assert.Null(
            await _media.GetInfoAsync(
                PostBlobNames.For(Vessels.Nasha, PostId, mediaId),
                CancellationToken.None
            )
        );
    }

    [Fact]
    public async Task ARenamedFileWithTheWrongFirstBytesIsDeletedAndRemovedFromThePost()
    {
        string mediaId = await PendingWithBlobAsync(
            [.. "%PDF-1.7"u8, .. new byte[992]],
            1000
        );

        Result<PostMediaCompleteResponse> result = await CompleteAsync(mediaId);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Empty(_posts.Current(PostId).Media);
        Assert.Null(
            await _media.GetInfoAsync(
                PostBlobNames.For(Vessels.Nasha, PostId, mediaId),
                CancellationToken.None
            )
        );
    }

    [Fact]
    public async Task AMediaIdThePostDoesNotHaveIsNotFound()
    {
        Result<PostMediaCompleteResponse> result = await CompleteAsync(
            "0123456789abcdef"
        );

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }

    [Fact]
    public async Task ATextSaveLandingDuringAnUploadIsNotUndoneAndTheUploadIsNotLost()
    {
        _posts.ConcurrentSave = (tryIdx, read) =>
            tryIdx == 1 ? read with { Body = "Edited while uploading" } : null;

        Result<PostMediaUploadResponse> result = await RequestAsync();

        Post stored = _posts.Current(PostId);
        Assert.True(result.IsSuccess);
        Assert.Equal("Edited while uploading", stored.Body);
        Assert.Equal(
            result.Value.Media.MediaId,
            Assert.Single(stored.Media).MediaId
        );
        Assert.Equal(2, _posts.Tries);
    }

    [Fact]
    public async Task AnUploadThatKeepsCollidingIsBusyAfterThreeTries()
    {
        _posts.ConcurrentSave = (_, read) =>
            read with
            {
                Body = read.Body + "!",
            };

        Result<PostMediaUploadResponse> result = await RequestAsync();

        Assert.Equal(ErrorKind.Busy, result.Error!.Kind);
        Assert.Equal(3, _posts.Tries);
    }

    [Fact]
    public async Task AFileRejectedWhileTheSaveIsBusyKeepsItsItemSoACompleteCanBeRepeated()
    {
        string mediaId = await PendingWithBlobAsync(
            [.. "%PDF-1.7"u8, .. new byte[992]],
            1000
        );
        _posts.ConcurrentSave = (_, read) =>
            read with
            {
                Body = read.Body + "!",
            };

        Result<PostMediaCompleteResponse> busy = await CompleteAsync(mediaId);
        _posts.ConcurrentSave = null;
        Result<PostMediaCompleteResponse> retried = await CompleteAsync(
            mediaId
        );

        Assert.Equal(ErrorKind.Busy, busy.Error!.Kind);
        Assert.Equal(ErrorKind.Validation, retried.Error!.Kind);
        Assert.Empty(_posts.Current(PostId).Media);
    }

    [Fact]
    public async Task APdfIsAcceptedWithinTheLimitAndStoredAsAPendingPdf()
    {
        Result<PostMediaUploadResponse> result = await RequestAsync(
            body: new PostMediaUploadRequest(
                "manual.pdf",
                "application/pdf",
                50L * 1024 * 1024
            )
        );

        PostMedia stored = Assert.Single(_posts.Current(PostId).Media);
        Assert.Equal("application/pdf", stored.ContentType);
        Assert.Equal(PostMediaStatus.Pending, stored.Status);
        Assert.Equal(
            "application/pdf",
            result.Value.Upload.Headers["x-ms-blob-content-type"]
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50L * 1024 * 1024 + 1)]
    public async Task APdfOutsideTheSizeLimitIsRefused(long size)
    {
        Result<PostMediaUploadResponse> result = await RequestAsync(
            body: new PostMediaUploadRequest(
                "manual.pdf",
                "application/pdf",
                size
            )
        );

        Assert.Contains("sizeBytes", result.Error!.FieldErrors!.Keys);
        Assert.Empty(_posts.Current(PostId).Media);
    }

    [Fact]
    public async Task ACompletedPdfWithTheRightFirstBytesIsReadyWithAReadLink()
    {
        Result<PostMediaUploadResponse> requested = await RequestAsync(
            body: new PostMediaUploadRequest(
                "manual.pdf",
                "application/pdf",
                1000
            )
        );
        string mediaId = requested.Value.Media.MediaId;
        _media.Put(
            PostBlobNames.For(Vessels.Nasha, PostId, mediaId),
            [.. "%PDF-1.7"u8, .. new byte[992]]
        );

        Result<PostMediaCompleteResponse> result = await CompleteAsync(mediaId);

        Assert.Equal(PostMediaStatus.Ready, result.Value.Media.Status);
        Assert.NotNull(result.Value.Media.Url);
    }

    [Fact]
    public async Task APhotoRenamedToPdfIsDeletedAndRemovedFromThePost()
    {
        Result<PostMediaUploadResponse> requested = await RequestAsync(
            body: new PostMediaUploadRequest(
                "manual.pdf",
                "application/pdf",
                1000
            )
        );
        string mediaId = requested.Value.Media.MediaId;
        _media.Put(
            PostBlobNames.For(Vessels.Nasha, PostId, mediaId),
            Jpeg(1000)
        );

        Result<PostMediaCompleteResponse> result = await CompleteAsync(mediaId);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Empty(_posts.Current(PostId).Media);
        Assert.Null(
            await _media.GetInfoAsync(
                PostBlobNames.For(Vessels.Nasha, PostId, mediaId),
                CancellationToken.None
            )
        );
    }

    [Fact]
    public async Task ANewRequestAfterAnExpiredLinkMakesANewPendingPhoto()
    {
        Result<PostMediaUploadResponse> first = await RequestAsync();
        Result<PostMediaUploadResponse> second = await RequestAsync();

        Assert.NotEqual(first.Value.Media.MediaId, second.Value.Media.MediaId);
        Assert.Equal(2, _posts.Current(PostId).Media.Count);
    }
}

public class ContentMediaRoleFacts
{
    private const string PostId = "01JF3K8Z4Q";

    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        16,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static NashaPrincipal As(LogbookCaller caller) =>
        LogbookApiFixture.As(caller);

    private static ContentApi ApiWith(MediaFakePostStore posts)
    {
        MediaOptions options = new();
        InMemoryMediaStore media = new(
            new FixedTimeProvider(_now),
            new TestOptionsMonitor<MediaOptions>(options)
        );
        posts.Seed(
            new Post(
                PostId,
                Vessels.Nasha,
                "blog",
                PostState.Draft,
                "B",
                PostAudience.Owner,
                [],
                _now,
                "a",
                _now,
                "a"
            )
        );
        return MediaApiFactory.Make(posts, media, options, _now);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    public async Task ARoleOutsideEditorAndOwnerCannotRequestOrCompleteAndNothingChanges(
        LogbookCaller caller
    )
    {
        MediaFakePostStore posts = new();
        ContentApi api = ApiWith(posts);

        Result<PostMediaUploadResponse> request =
            await api.RequestPhotoUploadAsync(
                As(caller),
                new PostPhotoUploadCommand(
                    Vessels.Nasha,
                    PostId,
                    new PostMediaUploadRequest("a.jpg", "image/jpeg", 100)
                ),
                CancellationToken.None
            );
        Result<PostMediaCompleteResponse> complete =
            await api.CompletePhotoUploadAsync(
                As(caller),
                new PostPhotoCompleteCommand(
                    Vessels.Nasha,
                    PostId,
                    "0123456789abcdef"
                ),
                CancellationToken.None
            );

        Assert.Equal(ErrorKind.Forbidden, request.Error!.Kind);
        Assert.Equal(ErrorKind.Forbidden, complete.Error!.Kind);
        Assert.Empty(posts.Current(PostId).Media);
    }

    [Theory]
    [InlineData(LogbookCaller.Editor)]
    [InlineData(LogbookCaller.Owner)]
    public async Task EditorAndOwnerMayRequest(LogbookCaller caller)
    {
        ContentApi api = ApiWith(new MediaFakePostStore());

        Result<PostMediaUploadResponse> request =
            await api.RequestPhotoUploadAsync(
                As(caller),
                new PostPhotoUploadCommand(
                    Vessels.Nasha,
                    PostId,
                    new PostMediaUploadRequest("a.jpg", "image/jpeg", 100)
                ),
                CancellationToken.None
            );

        Assert.True(request.IsSuccess);
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundForBothRoutes()
    {
        ContentApi api = ApiWith(new MediaFakePostStore());

        Result<PostMediaUploadResponse> request =
            await api.RequestPhotoUploadAsync(
                As(LogbookCaller.Editor),
                new PostPhotoUploadCommand(
                    "atlantis",
                    PostId,
                    new PostMediaUploadRequest("a.jpg", "image/jpeg", 100)
                ),
                CancellationToken.None
            );
        Result<PostMediaCompleteResponse> complete =
            await api.CompletePhotoUploadAsync(
                As(LogbookCaller.Editor),
                new PostPhotoCompleteCommand(
                    "atlantis",
                    PostId,
                    "0123456789abcdef"
                ),
                CancellationToken.None
            );

        Assert.Equal(ErrorKind.NotFound, request.Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, complete.Error!.Kind);
    }

    [Theory]
    [InlineData("../etc")]
    [InlineData("a/b")]
    [InlineData("")]
    public async Task AnIdThatCouldNotExistIsNotFoundBeforeStorageIsTouched(
        string postId
    )
    {
        ContentApi api = ApiWith(new MediaFakePostStore());

        Result<PostMediaUploadResponse> request =
            await api.RequestPhotoUploadAsync(
                As(LogbookCaller.Editor),
                new PostPhotoUploadCommand(
                    Vessels.Nasha,
                    postId,
                    new PostMediaUploadRequest("a.jpg", "image/jpeg", 100)
                ),
                CancellationToken.None
            );

        Assert.Equal(ErrorKind.NotFound, request.Error!.Kind);
    }
}
