/*
 * Module Name
 *
 *      ContentApiFacts.Reading.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 3
 *      docs/architecture/content/post-api.md section 4.3
 *      docs/architecture/content/post-api.md section 8.3
 *
 * Abstract
 *
 *      ContentApi read facts: the audience ceiling of each role, state, postId,
 *      paging, photo links, the author name and the cache flag (part of
 *      ContentApiFacts).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Content;
using Xunit;

namespace NashaLib.Tests;

public sealed class ContentApiReadingFacts
{
    private static IReadOnlyList<int> NumbersIn(
        Result<JournalReadResult> result
    ) =>
        [
            .. result.Value.Page.Posts.Select(post =>
                int.Parse(
                    post.PostId[^6..],
                    System.Globalization.CultureInfo.InvariantCulture
                )
            ),
        ];

    private static ContentApiFixture SeededAudiences()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, audience: PostAudience.Public);
        fixture.Seed(2, audience: PostAudience.Crew);
        fixture.Seed(3, audience: PostAudience.Editor);
        fixture.Seed(4, audience: PostAudience.Owner);
        fixture.Seed(5, PostState.Draft);
        fixture.Seed(6, PostState.Unpublished);
        return fixture;
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous, 1)]
    [InlineData(LogbookCaller.Guest, 1)]
    [InlineData(LogbookCaller.Lookout, 2)]
    [InlineData(LogbookCaller.Crew, 2)]
    [InlineData(LogbookCaller.Editor, 3)]
    [InlineData(LogbookCaller.Owner, 4)]
    public async Task EachRoleReadsPublishedPostsUpToItsCeiling(
        LogbookCaller caller,
        int expected
    )
    {
        ContentApiFixture fixture = SeededAudiences();

        Result<JournalReadResult> result = await fixture.ReadAsync(
            ContentApiFixture.As(caller)
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(Enumerable.Range(1, expected), NumbersIn(result).Order());
    }

    [Fact]
    public async Task OnlyAnAnonymousAnswerIsCacheable()
    {
        ContentApiFixture fixture = SeededAudiences();

        Assert.True(
            (await fixture.ReadAsync(NashaApi.Helpers.NashaPrincipal.Anonymous))
                .Value
                .Cacheable
        );
        foreach (
            LogbookCaller caller in new[]
            {
                LogbookCaller.Guest,
                LogbookCaller.Lookout,
                LogbookCaller.Crew,
                LogbookCaller.Editor,
                LogbookCaller.Owner,
            }
        )
        {
            Assert.False(
                (await fixture.ReadAsync(ContentApiFixture.As(caller)))
                    .Value
                    .Cacheable
            );
        }
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    public async Task StateIsRefusedBelowEditorAndADraftByIdIsNotFound(
        LogbookCaller caller
    )
    {
        ContentApiFixture fixture = SeededAudiences();
        NashaApi.Helpers.NashaPrincipal principal = ContentApiFixture.As(
            caller
        );

        Result<JournalReadResult> state = await fixture.ReadAsync(
            principal,
            new JournalQuery(Vessels.Nasha) { State = "All" }
        );
        Result<JournalReadResult> published = await fixture.ReadAsync(
            principal,
            new JournalQuery(Vessels.Nasha) { State = "Published" }
        );
        Result<JournalReadResult> byId = await fixture.ReadAsync(
            principal,
            new JournalQuery(Vessels.Nasha)
            {
                PostId = ContentApiFixture.PostId(5),
            }
        );

        Assert.Equal(ErrorKind.Forbidden, state.Error?.Kind);
        Assert.Equal(ErrorKind.Forbidden, published.Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, byId.Error?.Kind);
    }

    [Fact]
    public async Task AnEditorReadsDraftsAndUnpublishedPostsWithState()
    {
        ContentApiFixture fixture = SeededAudiences();

        Result<JournalReadResult> all = await fixture.ReadAsync(
            ContentApiFixture.Editor,
            new JournalQuery(Vessels.Nasha) { State = "all" }
        );
        Result<JournalReadResult> drafts = await fixture.ReadAsync(
            ContentApiFixture.Editor,
            new JournalQuery(Vessels.Nasha) { State = "Draft" }
        );

        Assert.Equal([1, 2, 3, 5, 6], NumbersIn(all).Order());
        Assert.Equal([5], NumbersIn(drafts));
    }

    [Fact]
    public async Task AnUnknownStateIsRefusedAfterTheRoleCheck()
    {
        ContentApiFixture fixture = SeededAudiences();

        Result<JournalReadResult> result = await fixture.ReadAsync(
            ContentApiFixture.Editor,
            new JournalQuery(Vessels.Nasha) { State = "Everything" }
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("state", result.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task APostIdReadsADraftForAnEditorButNeverAPublishedPostAboveTheirCeiling()
    {
        ContentApiFixture fixture = SeededAudiences();

        Result<JournalReadResult> draft = await fixture.ReadAsync(
            ContentApiFixture.Editor,
            new JournalQuery(Vessels.Nasha)
            {
                PostId = ContentApiFixture.PostId(5),
            }
        );
        Result<JournalReadResult> ownerOnly = await fixture.ReadAsync(
            ContentApiFixture.Editor,
            new JournalQuery(Vessels.Nasha)
            {
                PostId = ContentApiFixture.PostId(4),
            }
        );
        Result<JournalReadResult> asOwner = await fixture.ReadAsync(
            ContentApiFixture.Owner,
            new JournalQuery(Vessels.Nasha)
            {
                PostId = ContentApiFixture.PostId(4),
            }
        );

        Assert.Equal([5], NumbersIn(draft));
        Assert.Equal(ErrorKind.NotFound, ownerOnly.Error?.Kind);
        Assert.Equal([4], NumbersIn(asOwner));
    }

    [Fact]
    public async Task APostByIdAboveTheCallersCeilingOrMissingIsNotFoundNeverForbidden()
    {
        ContentApiFixture fixture = new();
        Post crewPost = fixture.Seed(2, audience: PostAudience.Crew);
        Post publicPost = fixture.Seed(1);
        Post draft = fixture.Seed(3, PostState.Draft);

        Result<JournalReadResult> hidden = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { PostId = crewPost.PostId }
        );
        Result<JournalReadResult> asDraft = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { PostId = draft.PostId }
        );
        Result<JournalReadResult> missing = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha)
            {
                PostId = ContentApiFixture.PostId(99),
            }
        );
        Result<JournalReadResult> found = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { PostId = publicPost.PostId }
        );
        Result<JournalReadResult> asCrew = await fixture.ReadAsync(
            ContentApiFixture.As(LogbookCaller.Crew),
            new JournalQuery(Vessels.Nasha) { PostId = crewPost.PostId }
        );
        Result<JournalReadResult> asEditor = await fixture.ReadAsync(
            ContentApiFixture.Editor,
            new JournalQuery(Vessels.Nasha) { PostId = draft.PostId }
        );

        Assert.Equal(ErrorKind.NotFound, hidden.Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, asDraft.Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, missing.Error?.Kind);
        Assert.Equal([1], NumbersIn(found));
        Assert.Equal([2], NumbersIn(asCrew));
        Assert.Equal([3], NumbersIn(asEditor));
    }

    [Fact]
    public async Task KindNarrowsTheListAndAnUnknownKindIsRefused()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, kind: PostKinds.Blog);
        fixture.Seed(2, kind: PostKinds.Journal);

        Result<JournalReadResult> journal = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { Kind = "journal" }
        );
        Result<JournalReadResult> unknown = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { Kind = "poem" }
        );

        Assert.Equal([2], NumbersIn(journal));
        Assert.Contains("kind", unknown.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task APageHasANextCursorUntilTheLastPage()
    {
        ContentApiFixture fixture = new();
        for (int number = 1; number <= 5; number++)
        {
            fixture.Seed(number);
        }

        Result<JournalReadResult> first = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { Limit = "2" }
        );
        Result<JournalReadResult> second = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha)
            {
                Limit = "2",
                Cursor = first.Value.Page.NextCursor,
            }
        );
        Result<JournalReadResult> last = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha)
            {
                Limit = "2",
                Cursor = second.Value.Page.NextCursor,
            }
        );

        Assert.Equal([1, 2], NumbersIn(first));
        Assert.Equal([3, 4], NumbersIn(second));
        Assert.Equal([5], NumbersIn(last));
        Assert.Null(last.Value.Page.NextCursor);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("21")]
    [InlineData("-1")]
    [InlineData("many")]
    [InlineData("")]
    public async Task ALimitOutsideOneToTwentyIsRefused(string limit)
    {
        ContentApiFixture fixture = new();

        Result<JournalReadResult> result = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { Limit = limit }
        );

        Assert.Contains("limit", result.Error!.FieldErrors!.Keys);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("20")]
    public async Task TheLimitBoundsAreAccepted(string limit)
    {
        ContentApiFixture fixture = new();

        Assert.True(
            (
                await fixture.ReadAsync(
                    NashaApi.Helpers.NashaPrincipal.Anonymous,
                    new JournalQuery(Vessels.Nasha) { Limit = limit }
                )
            ).IsSuccess
        );
    }

    [Fact]
    public async Task ACursorTheStoreCannotReadIsRefusedAsACursorError()
    {
        ContentApiFixture fixture = new();

        Result<JournalReadResult> bad = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { Cursor = "not-a-number" }
        );
        Result<JournalReadResult> tooLong = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha) { Cursor = new string('9', 513) }
        );

        Assert.Contains("cursor", bad.Error!.FieldErrors!.Keys);
        Assert.Contains("cursor", tooLong.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task OnlyReadyPhotosGetALinkAndAnAnonymousReaderGetsLinksForPublicPostsAlone()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(
            1,
            media:
            [
                ContentApiFixture.Photo(),
                ContentApiFixture.Photo(
                    ContentApiFixture.PendingPhotoId,
                    PostMediaStatus.Pending
                ),
            ]
        );

        Result<JournalReadResult> result = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous
        );

        IReadOnlyList<PostMediaResponse> media = result
            .Value.Page.Posts.Single()
            .Media;
        Assert.NotNull(
            media.Single(item => item.MediaId == ContentApiFixture.PhotoId).Url
        );
        Assert.Null(
            media
                .Single(item =>
                    item.MediaId == ContentApiFixture.PendingPhotoId
                )
                .Url
        );
    }

    [Fact]
    public async Task AStoreThatReturnsTooMuchNeverLeaksAPostOrALink()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(
            2,
            audience: PostAudience.Crew,
            media: [ContentApiFixture.Photo()]
        );
        ReturnsEverythingStore everything = new(fixture.Store);
        ContentApi api = new(
            everything,
            fixture.Media,
            new TestOptionsMonitor<MediaOptions>(new MediaOptions()),
            fixture.Audit,
            fixture.Directory,
            new NashaApi.Helpers.RoleGuard(),
            fixture.Limiter,
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            fixture.Clock,
            new Microsoft.Extensions.Logging.Testing.FakeLogger<ContentApi>()
        );

        Result<JournalReadResult> result = await api.ReadJournalAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Nasha),
            default
        );

        Assert.Empty(result.Value.Page.Posts);
    }

    [Fact]
    public async Task APostCarriesTheAuthorsDisplayNameNeverTheObjectIdOrEmail()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1);

        PostResponse post = (
            await fixture.ReadAsync(NashaApi.Helpers.NashaPrincipal.Anonymous)
        ).Value.Page.Posts.Single();

        Assert.Equal("Navin", post.AuthorName);
        Assert.DoesNotContain(
            ContentApiFixture.OwnerId.ToString("D"),
            System.Text.Json.JsonSerializer.Serialize(post)
        );
        Assert.DoesNotContain(
            "example.org",
            System.Text.Json.JsonSerializer.Serialize(post)
        );
    }

    [Fact]
    public async Task AnAuthorMissingFromThePeopleListHasNoName()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1);
        fixture.Directory.People.Clear();

        PostResponse post = (
            await fixture.ReadAsync(NashaApi.Helpers.NashaPrincipal.Anonymous)
        ).Value.Page.Posts.Single();

        Assert.Null(post.AuthorName);
    }

    [Fact]
    public async Task ADirectoryFailureIsNotHiddenByAnAnswerWithoutNames()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1);
        fixture.Directory.Fails = true;

        await Assert.ThrowsAsync<System.Net.Http.HttpRequestException>(() =>
            fixture.ReadAsync(NashaApi.Helpers.NashaPrincipal.Anonymous)
        );
    }

    [Fact]
    public async Task AnAnonymousCallerIsRateLimitedAndASignedInOneIsNot()
    {
        ContentApiFixture fixture = new();
        int limit = new SiteOptions().PublicRateLimitPerMinute;
        JournalQuery query = new(Vessels.Nasha)
        {
            CallerAddress = "203.0.113.9",
        };

        for (int call = 0; call < limit; call++)
        {
            Assert.True(
                (
                    await fixture.ReadAsync(
                        NashaApi.Helpers.NashaPrincipal.Anonymous,
                        query
                    )
                ).IsSuccess
            );
        }

        Result<JournalReadResult> refused = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            query
        );

        Assert.Equal(ErrorKind.RateLimited, refused.Error?.Kind);
        Assert.True(
            (
                await fixture.ReadAsync(
                    ContentApiFixture.As(LogbookCaller.Crew),
                    query
                )
            ).IsSuccess
        );
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundAndTheSimulatorVesselNeedsAnEditor()
    {
        ContentApiFixture fixture = new();

        Result<JournalReadResult> unknown = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery("atlantis")
        );
        Result<JournalReadResult> simulator = await fixture.ReadAsync(
            NashaApi.Helpers.NashaPrincipal.Anonymous,
            new JournalQuery(Vessels.Sim)
        );
        Result<JournalReadResult> simulatorAsEditor = await fixture.ReadAsync(
            ContentApiFixture.Editor,
            new JournalQuery(Vessels.Sim)
        );

        Assert.Equal(ErrorKind.NotFound, unknown.Error?.Kind);
        Assert.Equal(ErrorKind.Forbidden, simulator.Error?.Kind);
        Assert.True(simulatorAsEditor.IsSuccess);
    }

    // A store that ignores the ceiling and the states, to show the API cuts the
    // answer itself.
    private sealed class ReturnsEverythingStore(FakePostStore inner)
        : IPostStore
    {
        public Task<Post?> GetAsync(
            string vesselId,
            string postId,
            System.Threading.CancellationToken cancellationToken
        ) => inner.GetAsync(vesselId, postId, cancellationToken);

        public Task<PostPage> ListAsync(
            PostQuery query,
            System.Threading.CancellationToken cancellationToken
        ) => Task.FromResult(new PostPage([.. inner.All], null));

        public Task<Result<Post>> CreateAsync(
            Post post,
            System.Threading.CancellationToken cancellationToken
        ) => inner.CreateAsync(post, cancellationToken);

        public Task<Result<Post>> UpdateAsync(
            string vesselId,
            string postId,
            System.Func<Post, Result<Post>> change,
            System.Threading.CancellationToken cancellationToken
        ) => inner.UpdateAsync(vesselId, postId, change, cancellationToken);

        public Task<Result> DeleteAsync(
            string vesselId,
            string postId,
            System.Threading.CancellationToken cancellationToken
        ) => inner.DeleteAsync(vesselId, postId, cancellationToken);
    }
}
