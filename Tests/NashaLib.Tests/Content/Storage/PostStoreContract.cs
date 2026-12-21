/*
 * Module Name
 *
 *      PostStoreContract.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 4
 *      docs/architecture/content/post-storage.md section 5
 *      docs/architecture/content/post-storage.md section 9
 *
 * Abstract
 *
 *      What every post store must do, run against the in-memory store, the
 *      SQLite stand-in and the Cosmos store over a fake container: create never
 *      overwrites, an update applies one change, the list is newest first, the
 *      cursor pages without gaps, and the audience ceiling cuts published posts
 *      only.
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
using NashaLib.Content;
using Xunit;

namespace NashaLib.Tests;

internal static class PostFixtures
{
    public static readonly DateTimeOffset Start = new(
        2026,
        12,
        16,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    public static Post Draft(
        string postId,
        string vesselId = "nasha",
        int minutes = 0
    ) =>
        new(
            postId,
            vesselId,
            PostKinds.Blog,
            PostState.Draft,
            $"Body {postId}",
            PostAudience.Owner,
            [],
            Start,
            "author",
            Start.AddMinutes(minutes),
            "author"
        );

    public static Post Published(
        string postId,
        PostAudience audience = PostAudience.Public,
        int minutes = 0,
        string vesselId = "nasha"
    ) =>
        Draft(postId, vesselId, minutes) with
        {
            State = PostState.Published,
            Audience = audience,
            PublishedAt = Start.AddMinutes(minutes),
            PublishedBy = "author",
        };
}

public abstract class PostStoreContract
{
    private static readonly CancellationToken _none = CancellationToken.None;

    protected abstract IPostStore Create();

    private static async Task<List<string>> AllIdsAsync(
        IPostStore store,
        PostQuery first
    )
    {
        List<string> ids = [];
        PostQuery query = first;
        while (true)
        {
            PostPage page = await store.ListAsync(query, _none);
            ids.AddRange(page.Items.Select(post => post.PostId));
            if (page.NextCursor is null)
            {
                return ids;
            }

            query = new PostQuery(first.VesselId, first.Ceiling)
            {
                States = first.States,
                Kind = first.Kind,
                Limit = first.Limit,
                After = page.NextCursor,
            };
        }
    }

    [Fact]
    public async Task ACreatedPostCanBeReadBack()
    {
        IPostStore store = Create();
        Post post = PostFixtures.Published("A1", PostAudience.Crew) with
        {
            Media =
            [
                new PostMedia(
                    "M1",
                    PostMediaStatus.Ready,
                    "pump.jpg",
                    "image/jpeg",
                    1234
                )
                {
                    Width = 800,
                    Height = 600,
                },
            ],
            CoverMediaId = "M1",
        };

        Result<Post> created = await store.CreateAsync(post, _none);

        Assert.True(created.IsSuccess);
        Post? read = await store.GetAsync("nasha", "A1", _none);
        Assert.NotNull(read);
        Assert.Equal(post.Body, read.Body);
        Assert.Equal(PostAudience.Crew, read.Audience);
        Assert.Equal(PostState.Published, read.State);
        Assert.Equal(post.PublishedAt, read.PublishedAt);
        PostMedia media = Assert.Single(read.Media);
        Assert.Equal(
            ("M1", PostMediaStatus.Ready, 800, 600),
            (media.MediaId, media.Status, media.Width, media.Height)
        );
    }

    [Fact]
    public async Task ABodyOfJsonTextWithQuotesAndNonAsciiIsReturnedByteForByte()
    {
        IPostStore store = Create();
        string body =
            "{\"type\":\"doc\",\"text\":\"Café \\\"quoted\\\" 北京 🐙 \\\\ <b>\"}";
        Post post = PostFixtures.Draft("A1") with { Body = body };

        await store.CreateAsync(post, _none);

        Assert.Equal(body, (await store.GetAsync("nasha", "A1", _none))!.Body);
    }

    [Fact]
    public async Task ReadingAPostThatIsNotThereGivesNull()
    {
        Assert.Null(await Create().GetAsync("nasha", "nope", _none));
    }

    [Fact]
    public async Task ACreateOverAnExistingIdIsRefusedAndLeavesTheFirstPostAsItWas()
    {
        IPostStore store = Create();
        Assert.True(
            (await store.CreateAsync(PostFixtures.Draft("A1"), _none)).IsSuccess
        );

        Result<Post> again = await store.CreateAsync(
            PostFixtures.Draft("A1") with
            {
                Body = "Other",
            },
            _none
        );

        Assert.Equal(ErrorKind.Validation, again.Error?.Kind);
        Assert.Equal(
            PostStoreErrors.AlreadyExists("A1").Message,
            again.Error?.Message
        );
        Assert.Equal(
            "Body A1",
            (await store.GetAsync("nasha", "A1", _none))?.Body
        );
    }

    [Fact]
    public async Task ACreateOverAnExistingGuideNameIsRefusedAndNeverOverwrites()
    {
        IPostStore store = Create();
        Post guide = PostFixtures.Draft("float-plan") with
        {
            Kind = PostKinds.Guide,
        };
        Assert.True((await store.CreateAsync(guide, _none)).IsSuccess);

        Result<Post> again = await store.CreateAsync(
            guide with
            {
                Body = "Other",
            },
            _none
        );

        Assert.Equal(PostStoreErrors.AlreadyExists("float-plan"), again.Error);
        Assert.Equal(
            "Body float-plan",
            (await store.GetAsync("nasha", "float-plan", _none))?.Body
        );
        Assert.Null(await store.GetAsync("nasha", "Float-Plan", _none));
    }

    [Theory]
    [InlineData("a/b")]
    [InlineData("a:b")]
    [InlineData("a b")]
    [InlineData("")]
    public async Task AnIdCosmosWouldRefuseIsAValidationErrorNotAnException(
        string postId
    )
    {
        Result<Post> created = await Create()
            .CreateAsync(PostFixtures.Draft(postId), _none);

        Assert.Equal(ErrorKind.Validation, created.Error?.Kind);
    }

    [Fact]
    public async Task APublishedPostWithoutAPublishedAtIsRefused()
    {
        Post broken = PostFixtures.Published("A1") with { PublishedAt = null };

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Create().CreateAsync(broken, _none)
        );
    }

    [Fact]
    public async Task AnUpdateAppliesTheChangeToTheStoredPostAndReturnsIt()
    {
        IPostStore store = Create();
        await store.CreateAsync(PostFixtures.Draft("A1"), _none);

        Result<Post> updated = await store.UpdateAsync(
            "nasha",
            "A1",
            post => post with { Body = "New" },
            _none
        );

        Assert.Equal("New", updated.Value.Body);
        Assert.Equal("New", (await store.GetAsync("nasha", "A1", _none))?.Body);
    }

    [Fact]
    public async Task AnUpdateOfAPostThatIsNotThereIsNotFound()
    {
        Result<Post> updated = await Create()
            .UpdateAsync("nasha", "nope", post => post, _none);

        Assert.Equal(ErrorKind.NotFound, updated.Error?.Kind);
    }

    [Fact]
    public async Task AFailureFromTheChangeIsReturnedAsItIsAndNothingIsWritten()
    {
        IPostStore store = Create();
        await store.CreateAsync(PostFixtures.Draft("A1"), _none);
        Error refusal = Error.Validation("title", "Needs a title.");

        Result<Post> updated = await store.UpdateAsync(
            "nasha",
            "A1",
            post => refusal,
            _none
        );

        Assert.Same(refusal, updated.Error);
        Assert.Equal(
            "Body A1",
            (await store.GetAsync("nasha", "A1", _none))?.Body
        );
    }

    [Fact]
    public async Task OfTwoSavesTheLaterOneWins()
    {
        IPostStore store = Create();
        await store.CreateAsync(PostFixtures.Draft("A1"), _none);

        await store.UpdateAsync(
            "nasha",
            "A1",
            post => post with { Body = "First" },
            _none
        );
        await store.UpdateAsync(
            "nasha",
            "A1",
            post => post with { Body = "Second" },
            _none
        );

        Assert.Equal(
            "Second",
            (await store.GetAsync("nasha", "A1", _none))?.Body
        );
    }

    [Fact]
    public async Task AnUpdateThatReturnsAnotherPostIdIsABug()
    {
        IPostStore store = Create();
        await store.CreateAsync(PostFixtures.Draft("A1"), _none);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.UpdateAsync(
                "nasha",
                "A1",
                post => post with { PostId = "B2" },
                _none
            )
        );
    }

    [Fact]
    public async Task ADeletedPostIsGoneAndDeletingItAgainIsNotFound()
    {
        IPostStore store = Create();
        await store.CreateAsync(PostFixtures.Draft("A1"), _none);

        Result first = await store.DeleteAsync("nasha", "A1", _none);
        Result second = await store.DeleteAsync("nasha", "A1", _none);

        Assert.True(first.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, second.Error?.Kind);
        Assert.Null(await store.GetAsync("nasha", "A1", _none));
    }

    [Fact]
    public async Task PostsOfAnotherVesselAreNeverSeen()
    {
        IPostStore store = Create();
        await store.CreateAsync(
            PostFixtures.Published("A1", vesselId: "sim"),
            _none
        );

        Assert.Null(await store.GetAsync("nasha", "A1", _none));
        Assert.Empty(
            (
                await store.ListAsync(
                    new PostQuery("nasha", PostAudience.Owner),
                    _none
                )
            ).Items
        );
    }

    [Fact]
    public async Task TheListIsNewestFirstByPublishedAtWithTiesBrokenByPostId()
    {
        IPostStore store = Create();
        await store.CreateAsync(PostFixtures.Published("A", minutes: 1), _none);
        await store.CreateAsync(PostFixtures.Published("C", minutes: 5), _none);
        await store.CreateAsync(PostFixtures.Published("B", minutes: 5), _none);

        PostPage page = await store.ListAsync(
            new PostQuery("nasha", PostAudience.Public),
            _none
        );

        Assert.Equal(["C", "B", "A"], page.Items.Select(post => post.PostId));
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task AFullListOnlyReturnsPublishedPostsByDefault()
    {
        IPostStore store = Create();
        await store.CreateAsync(PostFixtures.Published("P"), _none);
        await store.CreateAsync(PostFixtures.Draft("D"), _none);
        await store.CreateAsync(
            PostFixtures.Published("U") with
            {
                State = PostState.Unpublished,
            },
            _none
        );

        PostPage page = await store.ListAsync(
            new PostQuery("nasha", PostAudience.Owner),
            _none
        );

        Assert.Equal(["P"], page.Items.Select(post => post.PostId));
    }

    [Fact]
    public async Task DraftsAndUnpublishedPostsAreSortedByUpdatedAtAndReturnedOnlyWhenAsked()
    {
        IPostStore store = Create();
        await store.CreateAsync(PostFixtures.Draft("D", minutes: 3), _none);
        await store.CreateAsync(
            PostFixtures.Published("U", minutes: 1) with
            {
                State = PostState.Unpublished,
                UpdatedAt = PostFixtures.Start.AddMinutes(9),
            },
            _none
        );
        await store.CreateAsync(
            PostFixtures.Published("P", minutes: 20),
            _none
        );

        PostPage page = await store.ListAsync(
            new PostQuery("nasha", PostAudience.Public)
            {
                States =
                [
                    PostState.Draft,
                    PostState.Unpublished,
                    PostState.Published,
                ],
            },
            _none
        );

        Assert.Equal(["P", "U", "D"], page.Items.Select(post => post.PostId));
    }

    [Fact]
    public async Task TheAudienceCeilingCutsPublishedPostsButNeverADraftThatIsAskedFor()
    {
        IPostStore store = Create();
        await store.CreateAsync(
            PostFixtures.Published("Pub", PostAudience.Public, minutes: 1),
            _none
        );
        await store.CreateAsync(
            PostFixtures.Published("Crw", PostAudience.Crew, minutes: 2),
            _none
        );
        await store.CreateAsync(
            PostFixtures.Published("Edt", PostAudience.Editor, minutes: 3),
            _none
        );
        await store.CreateAsync(
            PostFixtures.Published("Own", PostAudience.Owner, minutes: 4),
            _none
        );
        await store.CreateAsync(PostFixtures.Draft("Drf", minutes: 5), _none);

        Assert.Equal(
            ["Pub"],
            (
                await store.ListAsync(
                    new PostQuery("nasha", PostAudience.Public),
                    _none
                )
            ).Items.Select(post => post.PostId)
        );
        Assert.Equal(
            ["Crw", "Pub"],
            (
                await store.ListAsync(
                    new PostQuery("nasha", PostAudience.Crew),
                    _none
                )
            ).Items.Select(post => post.PostId)
        );
        Assert.Equal(
            ["Own", "Edt", "Crw", "Pub"],
            (
                await store.ListAsync(
                    new PostQuery("nasha", PostAudience.Owner),
                    _none
                )
            ).Items.Select(post => post.PostId)
        );
        Assert.Equal(
            ["Drf", "Pub"],
            (
                await store.ListAsync(
                    new PostQuery("nasha", PostAudience.Public)
                    {
                        States = [PostState.Draft, PostState.Published],
                    },
                    _none
                )
            ).Items.Select(post => post.PostId)
        );
    }

    [Fact]
    public async Task KindNarrowsTheList()
    {
        IPostStore store = Create();
        await store.CreateAsync(PostFixtures.Published("A", minutes: 1), _none);
        await store.CreateAsync(
            PostFixtures.Published("B", minutes: 2) with
            {
                Kind = PostKinds.Journal,
            },
            _none
        );

        PostQuery journal = new("nasha", PostAudience.Public)
        {
            Kind = PostKinds.Journal,
        };

        Assert.Equal(
            ["B"],
            (await store.ListAsync(journal, _none)).Items.Select(post =>
                post.PostId
            )
        );
    }

    [Fact]
    public async Task AReadByPostIdFindsThePostInAnyStateAndAudience()
    {
        IPostStore store = Create();
        await store.CreateAsync(PostFixtures.Draft("D"), _none);
        await store.CreateAsync(
            PostFixtures.Published("O", PostAudience.Owner),
            _none
        );

        PostPage draft = await store.ListAsync(
            new PostQuery("nasha", PostAudience.Public) { PostId = "D" },
            _none
        );
        PostPage owner = await store.ListAsync(
            new PostQuery("nasha", PostAudience.Public) { PostId = "O" },
            _none
        );
        PostPage none = await store.ListAsync(
            new PostQuery("nasha", PostAudience.Public) { PostId = "X" },
            _none
        );

        Assert.Equal(["D"], draft.Items.Select(post => post.PostId));
        Assert.Equal(["O"], owner.Items.Select(post => post.PostId));
        Assert.Empty(none.Items);
    }

    [Fact]
    public async Task PagingWithTheCursorGivesEveryPostOnceWithNoGap()
    {
        IPostStore store = Create();
        for (int postIdx = 1; postIdx <= 7; postIdx++)
        {
            // Pairs share a time, so the tie-break by postId crosses a page
            // boundary.
            await store.CreateAsync(
                PostFixtures.Published($"P{postIdx}", minutes: postIdx / 2),
                _none
            );
        }

        List<string> ids = await AllIdsAsync(
            store,
            new PostQuery("nasha", PostAudience.Public) { Limit = 2 }
        );

        Assert.Equal(["P7", "P6", "P5", "P4", "P3", "P2", "P1"], ids);
    }

    [Fact]
    public async Task APostPublishedBetweenTwoPagesShiftsNothing()
    {
        IPostStore store = Create();
        for (int postIdx = 1; postIdx <= 4; postIdx++)
        {
            await store.CreateAsync(
                PostFixtures.Published($"P{postIdx}", minutes: postIdx),
                _none
            );
        }

        PostPage first = await store.ListAsync(
            new PostQuery("nasha", PostAudience.Public) { Limit = 2 },
            _none
        );
        await store.CreateAsync(
            PostFixtures.Published("New", minutes: 99),
            _none
        );
        PostPage second = await store.ListAsync(
            new PostQuery("nasha", PostAudience.Public)
            {
                Limit = 2,
                After = first.NextCursor,
            },
            _none
        );

        Assert.Equal(["P4", "P3"], first.Items.Select(post => post.PostId));
        Assert.Equal(["P2", "P1"], second.Items.Select(post => post.PostId));
        Assert.Null(second.NextCursor);
    }

    [Fact]
    public async Task APostUnpublishedBetweenTwoPagesIsSimplyAbsentFromTheNext()
    {
        IPostStore store = Create();
        for (int postIdx = 1; postIdx <= 4; postIdx++)
        {
            await store.CreateAsync(
                PostFixtures.Published($"P{postIdx}", minutes: postIdx),
                _none
            );
        }

        PostPage first = await store.ListAsync(
            new PostQuery("nasha", PostAudience.Public) { Limit = 2 },
            _none
        );
        await store.UpdateAsync(
            "nasha",
            "P2",
            post => post with { State = PostState.Unpublished },
            _none
        );
        PostPage second = await store.ListAsync(
            new PostQuery("nasha", PostAudience.Public)
            {
                Limit = 2,
                After = first.NextCursor,
            },
            _none
        );

        Assert.Equal(["P1"], second.Items.Select(post => post.PostId));
    }

    [Theory]
    [InlineData("not a cursor")]
    [InlineData("e30")]
    public async Task ACursorThisStoreDidNotMakeIsABugInTheCaller(string cursor)
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Create()
                .ListAsync(
                    new PostQuery("nasha", PostAudience.Public)
                    {
                        After = cursor,
                    },
                    _none
                )
        );
    }

    [Fact]
    public async Task AListWithNoStatesOrANonPositiveLimitIsABugInTheCaller()
    {
        IPostStore store = Create();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.ListAsync(
                new PostQuery("nasha", PostAudience.Public) { States = [] },
                _none
            )
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            store.ListAsync(
                new PostQuery("nasha", PostAudience.Public) { Limit = 0 },
                _none
            )
        );
    }
}

public sealed class InMemoryPostStoreFacts : PostStoreContract
{
    protected override IPostStore Create() => new InMemoryPostStore();
}

public sealed class CosmosPostStoreContractFacts : PostStoreContract
{
    protected override IPostStore Create() =>
        new CosmosPostStore(new FakePostDocuments());
}

public sealed class SqlitePostStoreContractFacts
    : PostStoreContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    protected override IPostStore Create() =>
        new CosmosPostStore(new SqlitePostDocuments(_file.NewDatabase()));

    public void Dispose() => _file.Dispose();
}
