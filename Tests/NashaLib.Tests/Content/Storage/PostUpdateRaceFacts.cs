/*
 * Module Name
 *
 *      PostUpdateRaceFacts.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 5
 *      docs/architecture/content/post-storage.md section 9
 *
 * Abstract
 *
 *      An update that finds another write landed between its read and its write
 *      reads again and applies the change again, at most three tries, then
 *      Busy. So a save never undoes an upload that finished in between, and the
 *      reverse. Run over the fake container and over the SQLite stand-in.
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

public abstract class PostUpdateRaceContract
{
    private static readonly CancellationToken _none = CancellationToken.None;

    private static readonly PostMedia _photo = new(
        "M1",
        PostMediaStatus.Ready,
        "pump.jpg",
        "image/jpeg",
        10
    );

    internal abstract IPostDocuments CreateDocuments();

    // `landOnAttempts`: the replace attempts (1-based) before which another
    // writer adds a photo, through a second store.
    private async Task<(
        IPostStore Store,
        RacingPostDocuments Documents
    )> StoreWithRacesAsync(params int[] landOnAttempts)
    {
        IPostDocuments inner = CreateDocuments();
        CosmosPostStore other = new(inner);
        await other.CreateAsync(PostFixtures.Draft("A1"), _none);
        int landed = 0;
        RacingPostDocuments racing = new(inner, async attempt =>
        {
            if (Array.IndexOf(landOnAttempts, attempt) >= 0)
            {
                landed++;
                await other.UpdateAsync(
                    "nasha",
                    "A1",
                    post =>
                        post with
                        {
                            Media =
                            [
                                .. post.Media,
                                _photo with
                                {
                                    MediaId = $"M{landed}",
                                },
                            ],
                        },
                    _none
                );
            }
        });
        return (new CosmosPostStore(racing), racing);
    }

    [Fact]
    public async Task ASaveThatLosesTheRaceKeepsThePhotoThatLandedAndAppliesItsOwnChangeAgain()
    {
        (IPostStore store, RacingPostDocuments documents) =
            await StoreWithRacesAsync(1);
        List<int> mediaSeen = [];

        Result<Post> saved = await store.UpdateAsync(
            "nasha",
            "A1",
            post =>
            {
                mediaSeen.Add(post.Media.Count);
                return post with { Body = "Edited" };
            },
            _none
        );

        Assert.True(saved.IsSuccess);
        Assert.Equal([0, 1], mediaSeen);
        Assert.Equal(2, documents.Replaces);
        Post stored = (await store.GetAsync("nasha", "A1", _none))!;
        Assert.Equal("Edited", stored.Body);
        Assert.Equal(["M1"], stored.Media.Select(media => media.MediaId));
    }

    [Fact]
    public async Task AnUploadChangeThatLosesTheRaceToASaveKeepsTheText()
    {
        IPostDocuments inner = CreateDocuments();
        CosmosPostStore other = new(inner);
        await other.CreateAsync(PostFixtures.Draft("A1"), _none);
        RacingPostDocuments racing = new(inner, attempt =>
            attempt == 1
                ? other.UpdateAsync(
                    "nasha",
                    "A1",
                    post => post with { Body = "Saved text" },
                    _none
                )
                : Task.CompletedTask
        );

        Result<Post> uploaded = await new CosmosPostStore(racing).UpdateAsync(
            "nasha",
            "A1",
            post => post with { Media = [_photo] },
            _none
        );

        Assert.True(uploaded.IsSuccess);
        Post stored = (await other.GetAsync("nasha", "A1", _none))!;
        Assert.Equal("Saved text", stored.Body);
        Assert.Single(stored.Media);
    }

    [Fact]
    public async Task ThreeLostRacesGiveBusyAndWriteNothingOfTheCallers()
    {
        (IPostStore store, RacingPostDocuments documents) =
            await StoreWithRacesAsync(1, 2, 3);
        int runs = 0;

        Result<Post> saved = await store.UpdateAsync(
            "nasha",
            "A1",
            post =>
            {
                runs++;
                return post with { Body = "Edited" };
            },
            _none
        );

        Assert.Equal(ErrorKind.Busy, saved.Error?.Kind);
        Assert.Equal(3, runs);
        Assert.Equal(3, documents.Replaces);
        Assert.Equal(
            "Body A1",
            (await store.GetAsync("nasha", "A1", _none))?.Body
        );
    }

    [Fact]
    public async Task TwoLostRacesStillSucceedOnTheThirdTry()
    {
        (IPostStore store, _) = await StoreWithRacesAsync(1, 2);

        Result<Post> saved = await store.UpdateAsync(
            "nasha",
            "A1",
            post => post with { Body = "Edited" },
            _none
        );

        Assert.True(saved.IsSuccess);
        Assert.Equal(
            2,
            (await store.GetAsync("nasha", "A1", _none))!.Media.Count
        );
    }

    [Fact]
    public async Task APostDeletedWhileTheUpdateWasRunningIsNotFound()
    {
        IPostDocuments inner = CreateDocuments();
        CosmosPostStore other = new(inner);
        await other.CreateAsync(PostFixtures.Draft("A1"), _none);
        RacingPostDocuments racing = new(inner, _ =>
            other.DeleteAsync("nasha", "A1", _none)
        );

        Result<Post> saved = await new CosmosPostStore(racing).UpdateAsync(
            "nasha",
            "A1",
            post => post,
            _none
        );

        Assert.Equal(ErrorKind.NotFound, saved.Error?.Kind);
    }
}

public sealed class FakePostUpdateRaceFacts : PostUpdateRaceContract
{
    internal override IPostDocuments CreateDocuments() =>
        new FakePostDocuments();
}

public sealed class SqlitePostUpdateRaceFacts
    : PostUpdateRaceContract,
        IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override IPostDocuments CreateDocuments() =>
        new SqlitePostDocuments(_file.NewDatabase());

    public void Dispose() => _file.Dispose();
}
