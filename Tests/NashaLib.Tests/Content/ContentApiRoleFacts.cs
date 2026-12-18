/*
 * Module Name
 *
 *      ContentApiRoleFacts.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 10
 *
 * Abstract
 *
 *      One fact per route: a role outside the list can neither read nor edit,
 *      whatever the post (the matrix of section 10).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Content;
using Xunit;

namespace NashaLib.Tests;

public sealed class ContentApiRoleFacts
{
    private static readonly string _id = ContentApiFixture.PostId(1);

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    public async Task ARoleOutsideTheListCannotUseTheReadRouteToReachADraftOrAnotherState(
        LogbookCaller caller
    )
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft);

        Result<JournalReadResult> list = await fixture.ReadAsync(
            ContentApiFixture.As(caller)
        );
        Result<JournalReadResult> byState = await fixture.ReadAsync(
            ContentApiFixture.As(caller),
            new JournalQuery(Vessels.Nasha) { State = "Draft" }
        );
        Result<JournalReadResult> byId = await fixture.ReadAsync(
            ContentApiFixture.As(caller),
            new JournalQuery(Vessels.Nasha) { PostId = _id }
        );

        Assert.True(list.IsSuccess);
        Assert.Empty(list.Value.Page.Posts);
        Assert.Equal(ErrorKind.Forbidden, byState.Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, byId.Error?.Kind);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    public async Task ARoleOutsideTheListCannotSaveAPost(LogbookCaller caller)
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft);

        Result<PostWriteResult> save = await fixture.SaveAsync(
            ContentApiFixture.As(caller),
            _id,
            ContentApiFixture.Write(body: "Changed")
        );
        Result<PostWriteResult> create = await fixture.SaveAsync(
            ContentApiFixture.As(caller),
            ContentApiFixture.PostId(2),
            ContentApiFixture.Write(create: true)
        );
        Result access = fixture.Api.CheckAccess(
            ContentApiFixture.As(caller),
            Vessels.Nasha,
            edit: true
        );

        Assert.Equal(ErrorKind.Forbidden, save.Error?.Kind);
        Assert.Equal(ErrorKind.Forbidden, create.Error?.Kind);
        Assert.Equal(ErrorKind.Forbidden, access.Error?.Kind);
        Assert.Equal("Text 1", fixture.Store.Find(_id)!.Body);
        Assert.Null(fixture.Store.Find(ContentApiFixture.PostId(2)));
        Assert.Empty(fixture.Audit.Entries);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    public async Task ARoleOutsideTheListCannotDeleteAPost(LogbookCaller caller)
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft, media: [ContentApiFixture.Photo()]);
        fixture.Media.Put(
            ContentApiFixture.BlobOf(_id, ContentApiFixture.PhotoId),
            [1]
        );

        Result result = await fixture.DeleteAsync(
            ContentApiFixture.As(caller),
            _id
        );

        Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
        Assert.NotNull(fixture.Store.Find(_id));
        Assert.True(
            fixture.Media.Contains(
                ContentApiFixture.BlobOf(_id, ContentApiFixture.PhotoId)
            )
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    [Theory]
    [InlineData(LogbookCaller.Editor)]
    [InlineData(LogbookCaller.Owner)]
    public async Task EditorAndOwnerMayUseEveryRoute(LogbookCaller caller)
    {
        ContentApiFixture fixture = new();
        fixture.Seed(1, PostState.Draft);

        Assert.True(
            (
                await fixture.ReadAsync(
                    ContentApiFixture.As(caller),
                    new JournalQuery(Vessels.Nasha) { State = "All" }
                )
            ).IsSuccess
        );
        Assert.True(
            (
                await fixture.SaveAsync(
                    ContentApiFixture.As(caller),
                    _id,
                    ContentApiFixture.Write()
                )
            ).IsSuccess
        );
        Assert.True(
            (
                await fixture.DeleteAsync(ContentApiFixture.As(caller), _id)
            ).IsSuccess
        );
    }
}
