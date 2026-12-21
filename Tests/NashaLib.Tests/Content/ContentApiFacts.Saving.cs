/*
 * Module Name
 *
 *      ContentApiFacts.Saving.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 4.1
 *      docs/architecture/content/post-api.md section 5.1
 *      docs/architecture/content/post-api.md section 8.2
 *
 * Abstract
 *
 *      ContentApi PUT facts: every row of the state table, create versus save,
 *      the shape checks, the audience ceiling and the brake (part of
 *      ContentApiFacts).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Linq;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Content;
using Xunit;

namespace NashaLib.Tests;

public sealed class ContentApiSavingFacts
{
    private static readonly string _id = ContentApiFixture.PostId(1);

    [Fact]
    public async Task TheFirstSaveCreatesADraftAndAnswersCreated()
    {
        ContentApiFixture fixture = new();

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(create: true)
        );

        Assert.True(result.Value.Created);
        Post stored = fixture.Store.Find(_id)!;
        Assert.Equal(PostState.Draft, stored.State);
        Assert.Equal(
            ContentApiFixture.EditorId.ToString("D"),
            stored.CreatedBy
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task ACreateOverAnExistingIdIsAConflictAndNeverOverwrites()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft);

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(create: true, body: "Overwritten")
        );

        Assert.Equal(ErrorKind.Busy, result.Error?.Kind);
        Assert.Equal("Text 1", fixture.Store.Find(_id)!.Body);
    }

    [Fact]
    public async Task AGuideCanBeCreatedWithANameAndASecondCreateIsRefused()
    {
        ContentApiFixture fixture = new();
        PostWriteRequest guide = ContentApiFixture.Write(
            create: true,
            kind: PostKinds.Guide
        );

        Result<PostWriteResult> first = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            "float-plan",
            guide
        );
        Result<PostWriteResult> second = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            "float-plan",
            guide with
            {
                Body = "Overwritten",
            }
        );

        Assert.True(first.IsSuccess);
        Assert.Equal("float-plan", first.Value.Post.PostId);
        Assert.Equal(ErrorKind.Busy, second.Error?.Kind);
        Assert.Contains("name", second.Error!.Message);
        Assert.Equal(
            "The engine room.",
            fixture.Store.Find("float-plan")!.Body
        );
    }

    [Theory]
    [InlineData(PostKinds.Blog)]
    [InlineData(PostKinds.Journal)]
    [InlineData(PostKinds.Recipe)]
    public async Task AGuideNameIsRefusedOnCreateForAnyOtherKind(string kind)
    {
        ContentApiFixture fixture = new();

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            "float-plan",
            ContentApiFixture.Write(create: true, kind: kind)
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("postId", result.Error!.FieldErrors!.Keys);
        Assert.Empty(fixture.Store.All);
    }

    [Fact]
    public async Task ANamedGuideCannotBeSavedAsAnotherKindLater()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(
            1,
            PostState.Draft,
            kind: PostKinds.Guide,
            postId: "float-plan"
        );

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            "float-plan",
            ContentApiFixture.Write(kind: PostKinds.Blog)
        );
        Result<PostWriteResult> still = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            "float-plan",
            ContentApiFixture.Write(kind: PostKinds.Guide, body: "Edited")
        );

        Assert.Contains("postId", result.Error!.FieldErrors!.Keys);
        Assert.Equal("Edited", still.Value.Post.Body);
        Assert.Equal(PostKinds.Guide, fixture.Store.Find("float-plan")!.Kind);
    }

    [Fact]
    public async Task ALaterSaveOfAMissingIdIsNotFoundSoALateAutosaveCannotReviveADeletedPost()
    {
        ContentApiFixture fixture = new();

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write()
        );

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
        Assert.Empty(fixture.Store.All);
    }

    [Fact]
    public async Task ANewPostCannotBeCreatedUnpublished()
    {
        ContentApiFixture fixture = new();

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(PostState.Unpublished, create: true)
        );

        Assert.Contains("state", result.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task ANewPostMayBeCreatedAndPublishedInOneCall()
    {
        ContentApiFixture fixture = new();

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(PostState.Published, create: true)
        );

        Assert.True(result.Value.Created);
        Post stored = fixture.Store.Find(_id)!;
        Assert.Equal(PostState.Published, stored.State);
        Assert.Equal(ContentApiFixture.Now, stored.PublishedAt);
    }

    [Theory]
    [InlineData(PostState.Draft, PostState.Draft, true)]
    [InlineData(PostState.Draft, PostState.Published, true)]
    [InlineData(PostState.Draft, PostState.Unpublished, false)]
    [InlineData(PostState.Published, PostState.Published, true)]
    [InlineData(PostState.Published, PostState.Unpublished, true)]
    [InlineData(PostState.Published, PostState.Draft, false)]
    [InlineData(PostState.Unpublished, PostState.Unpublished, true)]
    [InlineData(PostState.Unpublished, PostState.Draft, true)]
    [InlineData(PostState.Unpublished, PostState.Published, true)]
    public async Task TheStateTableAllowsOnlyItsRows(
        PostState from,
        PostState to,
        bool allowed
    )
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, from);

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(to)
        );

        Assert.Equal(allowed, result.IsSuccess);
        Assert.Equal(allowed ? to : from, fixture.Store.Find(_id)!.State);
    }

    [Fact]
    public async Task PublishedToDraftIsAConflictAndDraftToUnpublishedIsAStateError()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Published);
        fixture.Seed(2, PostState.Draft);

        Result<PostWriteResult> backToDraft = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write()
        );
        Result<PostWriteResult> neverPublished = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            ContentApiFixture.PostId(2),
            ContentApiFixture.Write(PostState.Unpublished)
        );

        Assert.Equal(ErrorKind.Busy, backToDraft.Error?.Kind);
        Assert.Contains("state", neverPublished.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task ASaveReplacesTheEditorsFieldsAndNeverTheMediaList()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft, media: [ContentApiFixture.Photo()]);

        await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(body: "No photo in the text any more.")
        );

        Post stored = fixture.Store.Find(_id)!;
        Assert.Equal("No photo in the text any more.", stored.Body);
        Assert.Equal(
            [ContentApiFixture.PhotoId],
            stored.Media.Select(item => item.MediaId)
        );
        Assert.Equal(ContentApiFixture.Now, stored.UpdatedAt);
        Assert.Equal(
            ContentApiFixture.EditorId.ToString("D"),
            stored.UpdatedBy
        );
        Assert.Equal(ContentApiFixture.OwnerId.ToString("D"), stored.CreatedBy);
    }

    [Fact]
    public async Task EveryBadShapeFieldIsReportedTogether()
    {
        ContentApiFixture fixture = new();
        PostWriteRequest request = new(
            "poem",
            new string('b', 200_001),
            (PostAudience)9,
            (PostState)9
        )
        {
            Create = true,
            CoverMediaId = "bad id!",
        };

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            request
        );

        Assert.Equal(
            ["audience", "body", "coverMediaId", "kind", "state"],
            result.Error!.FieldErrors!.Keys.Order(System.StringComparer.Ordinal)
        );
        Assert.Empty(fixture.Store.All);
    }

    [Fact]
    public async Task TheLimitsAreAcceptedExactlyOnTheThreshold()
    {
        ContentApiFixture fixture = new();
        PostWriteRequest request = new(
            PostKinds.Blog,
            new string('b', 200_000),
            PostAudience.Public,
            PostState.Draft
        )
        {
            Create = true,
        };

        Assert.True(
            (
                await fixture.SaveAsync(ContentApiFixture.Editor, _id, request)
            ).IsSuccess
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-id")]
    [InlineData("01jf3k8z4q0000000000000001")]
    [InlineData("81JF3K8Z4Q0000000000000001")]
    public async Task APostIdThatIsNotAUlidIsRefused(string postId)
    {
        ContentApiFixture fixture = new();

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            postId,
            ContentApiFixture.Write(create: true)
        );

        Assert.Contains("postId", result.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task AMissingBodyIsAValidationError()
    {
        ContentApiFixture fixture = new();

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            null
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
    }

    [Fact]
    public async Task AnEditorCannotChangeAPublishedOwnerPostButMayDraftOneForTheOwner()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Published, PostAudience.Owner);

        Result<PostWriteResult> change = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(PostState.Published)
        );
        Result<PostWriteResult> unpublish = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(PostState.Unpublished)
        );
        Result<PostWriteResult> byOwner = await fixture.SaveAsync(
            ContentApiFixture.Owner,
            _id,
            ContentApiFixture.Write(PostState.Unpublished)
        );
        PostWriteRequest ownerDraft = ContentApiFixture.Write(create: true) with
        {
            Audience = PostAudience.Owner,
        };
        Result<PostWriteResult> draft = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            ContentApiFixture.PostId(2),
            ownerDraft
        );

        Assert.Equal(ErrorKind.NotFound, change.Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, unpublish.Error?.Kind);
        Assert.True(byOwner.IsSuccess);
        Assert.True(draft.IsSuccess);
    }

    [Fact]
    public async Task AnEditorCannotPublishForAnAudienceAboveTheirOwnRole()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft);

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(PostState.Published) with
            {
                Audience = PostAudience.Owner,
            }
        );

        Assert.Contains("audience", result.Error!.FieldErrors!.Keys);
        Assert.Equal(PostState.Draft, fixture.Store.Find(_id)!.State);
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundAndNothingIsWritten()
    {
        ContentApiFixture fixture = new();

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(create: true),
            "atlantis"
        );

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
        Assert.Empty(fixture.Store.All);
    }

    [Fact]
    public async Task SavesAreRateLimitedPerPerson()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft);

        for (int call = 0; call < ContentApi.WritesPerMinute; call++)
        {
            Assert.True(
                (
                    await fixture.SaveAsync(
                        ContentApiFixture.Editor,
                        _id,
                        ContentApiFixture.Write()
                    )
                ).IsSuccess
            );
        }

        Result<PostWriteResult> refused = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write()
        );

        Assert.Equal(ErrorKind.RateLimited, refused.Error?.Kind);
        Assert.True(
            (
                await fixture.SaveAsync(
                    ContentApiFixture.Owner,
                    _id,
                    ContentApiFixture.Write()
                )
            ).IsSuccess
        );
    }
}
