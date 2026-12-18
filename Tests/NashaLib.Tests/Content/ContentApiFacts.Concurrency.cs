/*
 * Module Name
 *
 *      ContentApiFacts.Concurrency.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 4.1
 *      docs/architecture/content/post-api.md section 8.4
 *      docs/architecture/content/posts.md section 5.5
 *
 * Abstract
 *
 *      ContentApi concurrency and audit facts: the change function works on the
 *      post the store just read, a lost race run twice audits and deletes once,
 *      three lost races are a conflict, the last save wins, and the audit
 *      entries (part of ContentApiFacts).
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

public sealed class ContentApiConcurrencyFacts
{
    private static readonly string _id = ContentApiFixture.PostId(1);

    [Fact]
    public async Task ASaveDoesNotUndoAPhotoAddedByAnotherWriteInTheMeantime()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft);
        fixture.Store.RacesToLose = 1;
        fixture.Store.OtherWriter = current =>
            current with
            {
                Media = [.. current.Media, ContentApiFixture.Photo()],
            };

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(body: "Saved")
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(2, fixture.Store.UpdateRuns);
        Assert.Equal("Saved", fixture.Store.Find(_id)!.Body);
        Assert.Equal(
            [ContentApiFixture.PhotoId],
            fixture.Store.Find(_id)!.Media.Select(item => item.MediaId)
        );
    }

    [Fact]
    public async Task APublishThatLostARaceWritesOneAuditEntryAndKeepsTheFile()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(
            1,
            PostState.Draft,
            media: [ContentApiFixture.Photo(ContentApiFixture.OtherPhotoId)]
        );
        fixture.Media.Put(
            ContentApiFixture.BlobOf(_id, ContentApiFixture.OtherPhotoId),
            [1]
        );
        fixture.Store.RacesToLose = 2;
        fixture.Store.OtherWriter = current => current;

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(PostState.Published)
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(3, fixture.Store.UpdateRuns);
        Assert.Single(fixture.Audit.Entries);
        Assert.Equal(1, fixture.Media.Count);
    }

    [Fact]
    public async Task ThreeLostRacesAreAConflictWithNoAuditEntryAndNoDeletedFile()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(
            1,
            PostState.Draft,
            media: [ContentApiFixture.Photo(ContentApiFixture.OtherPhotoId)]
        );
        fixture.Media.Put(
            ContentApiFixture.BlobOf(_id, ContentApiFixture.OtherPhotoId),
            [1]
        );
        fixture.Store.RacesToLose = 3;

        Result<PostWriteResult> result = await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(PostState.Published)
        );

        Assert.Equal(ErrorKind.Busy, result.Error?.Kind);
        Assert.Empty(fixture.Audit.Entries);
        Assert.Equal(1, fixture.Media.Count);
    }

    [Fact]
    public async Task TheLastOfTwoSavesWins()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft);

        await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(body: "First")
        );
        await fixture.SaveAsync(
            ContentApiFixture.Owner,
            _id,
            ContentApiFixture.Write(body: "Second")
        );

        Assert.Equal("Second", fixture.Store.Find(_id)!.Body);
    }

    [Fact]
    public async Task APublishWritesOneEntryNamingTheAudienceAndThePreviousOneWhenItChanged()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft);
        fixture.Seed(2, PostState.Published, PostAudience.Crew);

        await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(PostState.Published)
        );
        await fixture.SaveAsync(
            ContentApiFixture.Editor,
            ContentApiFixture.PostId(2),
            ContentApiFixture.Write(PostState.Published) with
            {
                Audience = PostAudience.Public,
            }
        );

        AuditEntry first = fixture.Audit.Entries[0];
        AuditEntry second = fixture.Audit.Entries[1];
        Assert.Equal(AuditActions.PostPublish, first.Action);
        Assert.Equal("post", first.TargetType);
        Assert.Equal(_id, first.TargetId);
        Assert.Equal(ContentApiFixture.EditorId.ToString("D"), first.Actor);
        Assert.Equal(["audience=public"], first.ChangedFields);
        Assert.Equal(
            ["audience=public", "previousAudience=crew"],
            second.ChangedFields
        );
    }

    [Fact]
    public async Task UnpublishAndDeleteAreAuditedAndADraftSaveIsNot()
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Published);
        fixture.Seed(2, PostState.Draft);

        await fixture.SaveAsync(
            ContentApiFixture.Editor,
            ContentApiFixture.PostId(2),
            ContentApiFixture.Write()
        );
        Assert.Empty(fixture.Audit.Entries);

        await fixture.SaveAsync(
            ContentApiFixture.Editor,
            _id,
            ContentApiFixture.Write(PostState.Unpublished)
        );
        await fixture.DeleteAsync(
            ContentApiFixture.Editor,
            ContentApiFixture.PostId(2)
        );

        Assert.Equal(
            [AuditActions.PostUnpublish, AuditActions.PostDelete],
            fixture.Audit.Entries.Select(entry => entry.Action)
        );
        Assert.All(fixture.Audit.Entries, entry =>
            Assert.DoesNotContain(
                "Body",
                string.Join(",", entry.ChangedFields),
                StringComparison.Ordinal
            )
        );
    }

    [Fact]
    public async Task AFailedAuditAppendFailsTheRequestLoudly()
    {
        ContentApiFixture fixture = new();
        ContentApi api = new(
            fixture.Store,
            fixture.Media,
            new TestOptionsMonitor<MediaOptions>(new MediaOptions()),
            new ThrowingAuditLog(),
            fixture.Directory,
            new NashaApi.Helpers.RoleGuard(),
            fixture.Limiter,
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            fixture.Clock,
            new Microsoft.Extensions.Logging.Testing.FakeLogger<ContentApi>()
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            api.SavePostAsync(
                ContentApiFixture.Editor,
                new SavePostCommand(
                    Vessels.Nasha,
                    _id,
                    ContentApiFixture.Write(PostState.Published, create: true)
                ),
                default
            )
        );
    }
}
