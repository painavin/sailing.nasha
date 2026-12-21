/*
 * Module Name
 *
 *      ContentApiFacts.Publish.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 5.2
 *      docs/architecture/content/post-api.md section 6
 *      docs/architecture/content/post-api.md section 7
 *
 * Abstract
 *
 *      ContentApi publish facts: every check and the field it names, the slug
 *      made once, no photo removed at publish or unpublish, and the first
 *      publishedAt kept (part of ContentApiFacts).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Content;
using Xunit;

namespace NashaLib.Tests;

public sealed class ContentApiPublishFacts
{
    private static readonly string _id = ContentApiFixture.PostId(1);

    private static async Task<Result<PostWriteResult>> PublishAsync(
        ContentApiFixture fixture,
        PostWriteRequest request
    ) => await fixture.SaveAsync(ContentApiFixture.Editor, _id, request);

    [Fact]
    public async Task APostOfAnyKindPublishesWithNoTitleBecauseTheServerHasNone()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft, kind: PostKinds.Blog);
        fixture.Seed(2, PostState.Draft, kind: PostKinds.Journal);

        Result<PostWriteResult> blog = await PublishAsync(
            fixture,
            ContentApiFixture.Write(PostState.Published)
        );
        Result<PostWriteResult> journal = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            ContentApiFixture.PostId(2),
            ContentApiFixture.Write(
                PostState.Published,
                kind: PostKinds.Journal
            )
        );

        Assert.True(blog.IsSuccess);
        Assert.True(journal.IsSuccess);
    }

    [Fact]
    public async Task APostWithNoTextCannotBePublishedButADraftMayBeEmpty()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft);

        Result<PostWriteResult> empty = await PublishAsync(
            fixture,
            ContentApiFixture.Write(PostState.Published, body: "  \n ")
        );
        Result<PostWriteResult> draft = await PublishAsync(
            fixture,
            ContentApiFixture.Write(PostState.Draft, body: string.Empty)
        );

        Assert.Contains("body", empty.Error!.FieldErrors!.Keys);
        Assert.True(draft.IsSuccess);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("# Markdown ![](media:nothere) <script>alert(1)</script>")]
    [InlineData("{\"type\":\"doc\",\"content\":[")]
    public async Task ABodyThatIsNotValidJsonIsStoredAndReturnedByteForByte(
        string body
    )
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft);

        Result<PostWriteResult> result = await PublishAsync(
            fixture,
            ContentApiFixture.Write(PostState.Published, body: body)
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(body, result.Value.Post.Body);
        Assert.Equal(body, fixture.Store.Find(_id)!.Body);
    }

    [Fact]
    public async Task ADocumentWithImagesOfUnknownOrPendingPhotosAndNoAltTextStillPublishesUntouched()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(
            1,
            PostState.Draft,
            media:
            [
                ContentApiFixture.Photo(
                    ContentApiFixture.PendingPhotoId,
                    PostMediaStatus.Pending
                ),
            ]
        );
        string body =
            ContentApiFixture.Document("nothere", alt: string.Empty)
            + ContentApiFixture.Document(ContentApiFixture.PendingPhotoId);

        Result<PostWriteResult> result = await PublishAsync(
            fixture,
            ContentApiFixture.Write(PostState.Published, body: body)
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(body, fixture.Store.Find(_id)!.Body);
    }

    [Fact]
    public async Task TheCoverMustBeAReadyPhotoOfThePost()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(
            1,
            PostState.Draft,
            media:
            [
                ContentApiFixture.Photo(),
                ContentApiFixture.Photo(
                    ContentApiFixture.PendingPhotoId,
                    PostMediaStatus.Pending
                ),
            ]
        );

        Result<PostWriteResult> unknown = await PublishAsync(
            fixture,
            ContentApiFixture.Write(PostState.Published) with
            {
                CoverMediaId = "other",
            }
        );
        Result<PostWriteResult> pending = await PublishAsync(
            fixture,
            ContentApiFixture.Write(PostState.Published) with
            {
                CoverMediaId = ContentApiFixture.PendingPhotoId,
            }
        );
        Result<PostWriteResult> ready = await PublishAsync(
            fixture,
            ContentApiFixture.Write(PostState.Published) with
            {
                CoverMediaId = ContentApiFixture.PhotoId,
            }
        );

        Assert.Contains("coverMediaId", unknown.Error!.FieldErrors!.Keys);
        Assert.Contains("coverMediaId", pending.Error!.FieldErrors!.Keys);
        Assert.True(ready.IsSuccess);
    }

    [Fact]
    public async Task EveryFailedCheckIsReportedTogetherAndNothingIsWritten()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft);

        Result<PostWriteResult> result = await PublishAsync(
            fixture,
            ContentApiFixture.Write(
                PostState.Published,
                body: string.Empty
            ) with
            {
                CoverMediaId = "other",
            }
        );

        Assert.Equal(
            ["body", "coverMediaId"],
            result.Error!.FieldErrors!.Keys.Order(StringComparer.Ordinal)
        );
        Assert.Equal(PostState.Draft, fixture.Store.Find(_id)!.State);
    }

    [Fact]
    public async Task APublishRemovesNoPhotoAndNoBlob()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(
            1,
            PostState.Draft,
            media:
            [
                ContentApiFixture.Photo(),
                ContentApiFixture.Photo(ContentApiFixture.OtherPhotoId),
                ContentApiFixture.Photo(
                    ContentApiFixture.PendingPhotoId,
                    PostMediaStatus.Pending
                ),
            ]
        );
        foreach (
            string id in new[]
            {
                ContentApiFixture.PhotoId,
                ContentApiFixture.OtherPhotoId,
                ContentApiFixture.PendingPhotoId,
            }
        )
        {
            fixture.Media.Put(ContentApiFixture.BlobOf(_id, id), [1, 2, 3]);
        }

        Result<PostWriteResult> result = await PublishAsync(
            fixture,
            ContentApiFixture.Write(
                PostState.Published,
                body: "Nothing in the text."
            )
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(3, fixture.Store.Find(_id)!.Media.Count);
        Assert.Equal(3, fixture.Media.Count);
    }

    [Fact]
    public async Task UnpublishNeverRemovesAPhoto()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(
            1,
            PostState.Published,
            media: [ContentApiFixture.Photo()]
        );
        fixture.Media.Put(
            ContentApiFixture.BlobOf(_id, ContentApiFixture.PhotoId),
            [1]
        );

        await PublishAsync(
            fixture,
            ContentApiFixture.Write(
                PostState.Unpublished,
                body: "No photo in the text."
            )
        );

        Assert.Single(fixture.Store.Find(_id)!.Media);
        Assert.True(
            fixture.Media.Contains(
                ContentApiFixture.BlobOf(_id, ContentApiFixture.PhotoId)
            )
        );
    }

    [Fact]
    public async Task APostThatIsPublishedAgainAfterATakeDownKeepsItsFirstPublishedAt()
    {
        ContentApiFixture fixture = new();
        Post seeded = fixture.Seed(1, PostState.Unpublished);

        fixture.Clock.Advance(TimeSpan.FromDays(3));
        await PublishAsync(
            fixture,
            ContentApiFixture.Write(PostState.Published)
        );

        Assert.Equal(seeded.PublishedAt, fixture.Store.Find(_id)!.PublishedAt);
        Assert.Equal(
            ContentApiFixture.Now.AddDays(3),
            fixture.Store.Find(_id)!.UpdatedAt
        );
    }

    [Fact]
    public async Task APublishedPostIsEditedByPublishingAgainAndItsAudienceMayChange()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Published, PostAudience.Crew);

        await PublishAsync(
            fixture,
            ContentApiFixture.Write(PostState.Published, body: "Edited") with
            {
                Audience = PostAudience.Public,
            }
        );

        Post stored = fixture.Store.Find(_id)!;
        Assert.Equal("Edited", stored.Body);
        Assert.Equal(PostAudience.Public, stored.Audience);
    }

    [Fact]
    public async Task DeletingAPostDeletesItsPhotosByPrefixAndLeavesOtherPostsPhotosAlone()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft, media: [ContentApiFixture.Photo()]);
        fixture.Seed(2, PostState.Draft, media: [ContentApiFixture.Photo()]);
        fixture.Media.Put(
            ContentApiFixture.BlobOf(_id, ContentApiFixture.PhotoId),
            [1]
        );
        fixture.Media.Put(
            ContentApiFixture.BlobOf(
                ContentApiFixture.PostId(2),
                ContentApiFixture.PhotoId
            ),
            [1]
        );

        Result deleted = await fixture.DeleteAsync(
            ContentApiFixture.Editor,
            _id
        );

        Assert.True(deleted.IsSuccess);
        Assert.Null(fixture.Store.Find(_id));
        Assert.False(
            fixture.Media.Contains(
                ContentApiFixture.BlobOf(_id, ContentApiFixture.PhotoId)
            )
        );
        Assert.True(
            fixture.Media.Contains(
                ContentApiFixture.BlobOf(
                    ContentApiFixture.PostId(2),
                    ContentApiFixture.PhotoId
                )
            )
        );
    }

    [Fact]
    public async Task APublishedPostCannotBeDeletedAndAMissingOneIsNotFound()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Published);

        Result published = await fixture.DeleteAsync(
            ContentApiFixture.Editor,
            _id
        );
        Result missing = await fixture.DeleteAsync(
            ContentApiFixture.Editor,
            ContentApiFixture.PostId(2)
        );
        Result badId = await fixture.DeleteAsync(
            ContentApiFixture.Editor,
            "NOPE"
        );

        Assert.Equal(ErrorKind.Busy, published.Error?.Kind);
        Assert.NotNull(fixture.Store.Find(_id));
        Assert.Equal(ErrorKind.NotFound, missing.Error?.Kind);
        Assert.Contains("postId", badId.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task AnEditorCannotDeleteAPublishedOwnerPostEvenToLearnItExists()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Published, PostAudience.Owner);

        Result result = await fixture.DeleteAsync(
            ContentApiFixture.Editor,
            _id
        );

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
    }
}
