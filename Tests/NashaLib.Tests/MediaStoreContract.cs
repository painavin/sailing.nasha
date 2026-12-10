/*
 * Module Name
 *
 *      MediaStoreContract.cs
 *
 * Abstract
 *
 *      What every media store must do (decision #58), run against the in-memory and the Local file store: links are for
 *      one blob and one verb, expire, can't be tampered with, and delete and prefix delete leave nothing behind.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;
using NashaLib.Storage.InMemory;
using NashaLib.Storage.Local;

using Xunit;

namespace NashaLib.Tests;

public abstract class MediaStoreContract
{
    protected static readonly DateTimeOffset Start = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private static readonly string _noteId = LogbookIds.NewId();

    protected FixedTimeProvider Clock { get; } = new(Start);

    protected MediaOptions Options { get; } = new();

    protected abstract LocalMediaStoreBase Create();

    private static string Blob(string? attachmentId = null) => NoteMedia.BlobName(Vessels.Nasha, _noteId, attachmentId ?? LogbookIds.NewId());

    private static Func<string, string?> QueryOf(string url)
    {
        var query = HttpUtility.ParseQueryString(new Uri("http://localhost" + url).Query);
        return name => query[name];
    }

    private static Stream Body(params byte[] bytes) => new MemoryStream(bytes);

    private static async Task<(LocalMediaStoreBase Store, string Name)> UploadedAsync(LocalMediaStoreBase store, params byte[] bytes)
    {
        var name = Blob();
        var grant = await store.GrantUploadAsync(name, CancellationToken.None);
        Assert.True((await store.PutAsync(name, QueryOf(grant.Url), Body(bytes), CancellationToken.None)).IsSuccess);
        return (store, name);
    }

    [Fact]
    public async Task AnUploadLinkIsRelativeSignedAndExpiresAtTheConfiguredTime()
    {
        var store = Create();
        var name = Blob();

        var grant = await store.GrantUploadAsync(name, CancellationToken.None);

        Assert.StartsWith($"/api/local-media/{name}?", grant.Url, StringComparison.Ordinal);
        Assert.Equal(Start.AddMinutes(Options.UploadUrlMinutes), grant.ExpiresAt);
        Assert.Equal("w", QueryOf(grant.Url)("sp"));
        Assert.False(store.SupportsBlockUpload);
    }

    [Fact]
    public async Task APutThroughTheLinkStoresTheFileAndTheServerCanSeeItsSizeAndFirstBytes()
    {
        var (store, name) = await UploadedAsync(Create(), 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4);

        Assert.Equal(8, (await store.GetInfoAsync(name, CancellationToken.None))!.SizeBytes);
        Assert.Equal([0xFF, 0xD8, 0xFF], await store.ReadHeadAsync(name, 3, CancellationToken.None));
        Assert.Equal(8, (await store.ReadHeadAsync(name, 16, CancellationToken.None)).Length);
    }

    [Fact]
    public async Task ANameNobodyUploadedHasNoInfo()
    {
        var store = Create();

        Assert.Null(await store.GetInfoAsync(Blob(), CancellationToken.None));
        Assert.False(await store.DeleteAsync(Blob(), CancellationToken.None));
    }

    [Fact]
    public async Task AReadLinkReturnsTheFileWithTheTypeAndNameTheServerChose()
    {
        var (store, name) = await UploadedAsync(Create(), 1, 2, 3);

        var grant = await store.GrantReadAsync(new MediaReadRequest(name, "image/jpeg", "winch & more.jpg"), CancellationToken.None);
        var file = await store.GetAsync(name, QueryOf(grant.Url), CancellationToken.None);

        Assert.Equal("r", QueryOf(grant.Url)("sp"));
        Assert.Equal(Start.AddMinutes(Options.ReadUrlMinutes), grant.ExpiresAt);
        Assert.Equal([1, 2, 3], file.Value.Bytes);
        Assert.Equal("image/jpeg", file.Value.ContentType);
        Assert.Equal("winch & more.jpg", file.Value.FileName);
    }

    [Fact]
    public async Task AnUploadLinkCannotReadAndAReadLinkCannotWrite()
    {
        var (store, name) = await UploadedAsync(Create(), 1, 2, 3);
        var upload = await store.GrantUploadAsync(name, CancellationToken.None);
        var read = await store.GrantReadAsync(new MediaReadRequest(name, "image/jpeg", "a.jpg"), CancellationToken.None);

        var readWithUpload = await store.GetAsync(name, QueryOf(upload.Url), CancellationToken.None);
        var writeWithRead = await store.PutAsync(name, QueryOf(read.Url), Body(9), CancellationToken.None);

        Assert.Equal(ErrorKind.Forbidden, readWithUpload.Error?.Kind);
        Assert.Equal(ErrorKind.Forbidden, writeWithRead.Error?.Kind);
        Assert.Equal(3, (await store.GetInfoAsync(name, CancellationToken.None))!.SizeBytes);
    }

    [Fact]
    public async Task ALinkIsForOneBlobOnly()
    {
        var store = Create();
        var mine = Blob();
        var other = Blob();
        var grant = await store.GrantUploadAsync(mine, CancellationToken.None);

        var result = await store.PutAsync(other, QueryOf(grant.Url), Body(1), CancellationToken.None);

        Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
        Assert.Null(await store.GetInfoAsync(other, CancellationToken.None));
    }

    [Fact]
    public async Task ALinkStopsWorkingAtItsExpiry()
    {
        var store = Create();
        var name = Blob();
        var grant = await store.GrantUploadAsync(name, CancellationToken.None);

        Clock.Now = grant.ExpiresAt.AddSeconds(-1);
        var before = await store.PutAsync(name, QueryOf(grant.Url), Body(1), CancellationToken.None);
        Clock.Now = grant.ExpiresAt;
        var at = await store.PutAsync(name, QueryOf(grant.Url), Body(2), CancellationToken.None);

        Assert.True(before.IsSuccess);
        Assert.Equal(ErrorKind.Forbidden, at.Error?.Kind);
    }

    [Theory]
    [InlineData("sp", "w")]
    [InlineData("se", "99999999999")]
    [InlineData("sig", "AAAA")]
    [InlineData("ct", "text/html")]
    public async Task ChangingAnyPartOfALinkBreaksItsSignature(string part, string value)
    {
        var store = Create();
        var (_, name) = await UploadedAsync(store, 1);
        var grant = await store.GrantReadAsync(new MediaReadRequest(name, "image/jpeg", "a.jpg"), CancellationToken.None);
        var original = QueryOf(grant.Url);

        var result = await store.GetAsync(name, key => key == part ? value : original(key), CancellationToken.None);

        Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
    }

    [Fact]
    public async Task ALinkFromAnotherProcessDoesNotWork()
    {
        var first = Create();
        var second = Create();
        var name = Blob();
        var grant = await first.GrantUploadAsync(name, CancellationToken.None);

        var result = await second.PutAsync(name, QueryOf(grant.Url), Body(1), CancellationToken.None);

        Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
    }

    [Fact]
    public async Task AFileLargerThanAnyAttachmentIsRefused()
    {
        var store = Create();
        var name = Blob();
        var grant = await store.GrantUploadAsync(name, CancellationToken.None);

        var result = await store.PutAsync(name, QueryOf(grant.Url), new MemoryStream(new byte[LogbookLimits.MaxAttachmentBytes + 1]), CancellationToken.None);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Null(await store.GetInfoAsync(name, CancellationToken.None));
    }

    [Fact]
    public async Task APutReplacesAnEarlierFile()
    {
        var store = Create();
        var (_, name) = await UploadedAsync(store, 1, 2, 3);
        var grant = await store.GrantUploadAsync(name, CancellationToken.None);

        await store.PutAsync(name, QueryOf(grant.Url), Body(7), CancellationToken.None);

        Assert.Equal(1, (await store.GetInfoAsync(name, CancellationToken.None))!.SizeBytes);
    }

    [Fact]
    public async Task DeleteRemovesTheFileAndAPrefixDeleteRemovesEveryFileOfTheNoteOnly()
    {
        var store = Create();
        var noteA = LogbookIds.NewId();
        var noteB = LogbookIds.NewId();
        var a1 = NoteMedia.BlobName(Vessels.Nasha, noteA, LogbookIds.NewId());
        var a2 = NoteMedia.BlobName(Vessels.Nasha, noteA, LogbookIds.NewId());
        var b1 = NoteMedia.BlobName(Vessels.Nasha, noteB, LogbookIds.NewId());
        foreach (var name in new[] { a1, a2, b1 })
        {
            var grant = await store.GrantUploadAsync(name, CancellationToken.None);
            await store.PutAsync(name, QueryOf(grant.Url), Body(1), CancellationToken.None);
        }

        Assert.True(await store.DeleteAsync(a1, CancellationToken.None));
        Assert.Null(await store.GetInfoAsync(a1, CancellationToken.None));
        Assert.NotNull(await store.GetInfoAsync(a2, CancellationToken.None));

        await store.DeletePrefixAsync(NoteMedia.NotePrefix(Vessels.Nasha, noteA), CancellationToken.None);

        Assert.Null(await store.GetInfoAsync(a2, CancellationToken.None));
        Assert.NotNull(await store.GetInfoAsync(b1, CancellationToken.None));
        await store.DeletePrefixAsync(NoteMedia.NotePrefix(Vessels.Nasha, noteA), CancellationToken.None);
    }

    [Fact]
    public async Task ListingGivesNamesAndSizesUnderThePrefixOnly()
    {
        var store = Create();
        var (_, mine) = await UploadedAsync(store, 1, 2, 3);
        var other = NoteMedia.BlobName(Vessels.Sim, _noteId, LogbookIds.NewId());
        var grant = await store.GrantUploadAsync(other, CancellationToken.None);
        await store.PutAsync(other, QueryOf(grant.Url), Body(9), CancellationToken.None);

        var listed = new System.Collections.Generic.List<MediaBlobEntry>();
        await foreach (var entry in store.ListAsync(Vessels.Nasha + "/", CancellationToken.None))
        {
            listed.Add(entry);
        }

        var found = Assert.Single(listed);
        Assert.Equal((mine, 3L), (found.Name, found.SizeBytes));
    }

    [Theory]
    [InlineData("nasha/../../etc/passwd")]
    [InlineData("../x")]
    [InlineData("nasha/not-an-id/not-an-id")]
    [InlineData("")]
    public async Task ANameThatIsNotOneTheServerMakesNeverReachesTheStore(string name)
    {
        var store = Create();

        await Assert.ThrowsAsync<ArgumentException>(() => store.GrantUploadAsync(name, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => store.GetInfoAsync(name, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => store.DeleteAsync(name, CancellationToken.None));
        var put = await store.PutAsync(name, _ => null, Body(1), CancellationToken.None);
        Assert.Equal(ErrorKind.Forbidden, put.Error?.Kind);
    }

    [Theory]
    [InlineData("nasha/")]
    [InlineData("../")]
    [InlineData("nasha/zzzz/")]
    public async Task APrefixThatIsNotANoteFolderIsRefused(string prefix) =>
        await Assert.ThrowsAsync<ArgumentException>(() => Create().DeletePrefixAsync(prefix, CancellationToken.None));
}

public sealed class InMemoryMediaStoreFacts : MediaStoreContract
{
    protected override LocalMediaStoreBase Create() => new InMemoryMediaStore(Clock, Options);
}

public sealed class LocalMediaStoreFacts : MediaStoreContract, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nasha-media-" + Guid.NewGuid().ToString("N"));

    protected override LocalMediaStoreBase Create() => new LocalMediaStore(_root, Clock, Options);

    [Fact]
    public async Task FilesAreOnDiskUnderTheRootAndNothingIsLeftHalfWritten()
    {
        var store = Create();
        var name = NoteMedia.BlobName(Vessels.Nasha, LogbookIds.NewId(), LogbookIds.NewId());
        var grant = await store.GrantUploadAsync(name, CancellationToken.None);

        await store.PutAsync(name, key => System.Web.HttpUtility.ParseQueryString(new Uri("http://x" + grant.Url).Query)[key], new MemoryStream([1, 2]), CancellationToken.None);

        Assert.Equal([1, 2], await File.ReadAllBytesAsync(Path.Combine(_root, name.Replace('/', Path.DirectorySeparatorChar))));
        Assert.Empty(System.IO.Directory.GetFiles(_root, "*.tmp", SearchOption.AllDirectories));
    }

    public void Dispose()
    {
        if (System.IO.Directory.Exists(_root))
        {
            System.IO.Directory.Delete(_root, recursive: true);
        }
    }
}
