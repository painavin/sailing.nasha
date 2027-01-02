/*
 * Module Name
 *
 *      MediaStoreContract.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      What every media store must do, run against the in-memory and the Local
 *      file store: links are for one blob and one verb, expire, can't be
 *      tampered with, and delete and prefix delete leave nothing behind.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Microsoft.Data.Sqlite;
using NashaLib.Common;
using NashaLib.Content;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public abstract class MediaStoreContract
{
    protected static readonly DateTimeOffset Start = new(
        2026,
        12,
        9,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly string _noteId = LogbookIds.NewId();

    protected FixedTimeProvider Clock { get; } = new(Start);

    protected MediaOptions Options { get; } = new();

    protected abstract LocalMediaStoreBase Create();

    private static string Blob(string? attachmentId = null) =>
        NoteMedia.BlobName(
            Vessels.Nasha,
            _noteId,
            attachmentId ?? LogbookIds.NewId()
        );

    private static Func<string, string?> QueryOf(string url)
    {
        NameValueCollection query = HttpUtility.ParseQueryString(
            new Uri("http://localhost" + url).Query
        );
        return name => query[name];
    }

    private static Stream Body(params byte[] bytes) => new MemoryStream(bytes);

    private static async Task<(
        LocalMediaStoreBase Store,
        string Name
    )> UploadedAsync(LocalMediaStoreBase store, params byte[] bytes)
    {
        string name = Blob();
        MediaGrant grant = await store.GrantUploadAsync(
            name,
            CancellationToken.None
        );
        Assert.True(
            (
                await store.PutAsync(
                    name,
                    QueryOf(grant.Url),
                    Body(bytes),
                    CancellationToken.None
                )
            ).IsSuccess
        );
        return (store, name);
    }

    [Fact]
    public async Task AnUploadLinkIsRelativeSignedAndExpiresAtTheConfiguredTime()
    {
        LocalMediaStoreBase store = Create();
        string name = Blob();

        MediaGrant grant = await store.GrantUploadAsync(
            name,
            CancellationToken.None
        );

        Assert.StartsWith(
            $"/api/local-media/{name}?",
            grant.Url,
            StringComparison.Ordinal
        );
        Assert.Equal(
            Start.AddMinutes(Options.UploadUrlMinutes),
            grant.ExpiresAt
        );
        Assert.Equal("w", QueryOf(grant.Url)("sp"));
        Assert.False(store.SupportsBlockUpload);
    }

    [Fact]
    public async Task APutThroughTheLinkStoresTheFileAndTheServerCanSeeItsSizeAndFirstBytes()
    {
        (LocalMediaStoreBase? store, string? name) = await UploadedAsync(
            Create(),
            0xFF,
            0xD8,
            0xFF,
            0xE0,
            1,
            2,
            3,
            4
        );

        Assert.Equal(
            8,
            (await store.GetInfoAsync(name, CancellationToken.None))!.SizeBytes
        );
        Assert.Equal(
            [0xFF, 0xD8, 0xFF],
            await store.ReadHeadAsync(name, 3, CancellationToken.None)
        );
        Assert.Equal(
            8,
            (await store.ReadHeadAsync(name, 16, CancellationToken.None)).Length
        );
    }

    [Fact]
    public async Task ANameNobodyUploadedHasNoInfo()
    {
        LocalMediaStoreBase store = Create();

        Assert.Null(await store.GetInfoAsync(Blob(), CancellationToken.None));
        Assert.False(await store.DeleteAsync(Blob(), CancellationToken.None));
    }

    [Fact]
    public async Task AReadLinkReturnsTheFileWithTheTypeAndNameTheServerChose()
    {
        (LocalMediaStoreBase? store, string? name) = await UploadedAsync(
            Create(),
            1,
            2,
            3
        );

        MediaGrant grant = await store.GrantReadAsync(
            new MediaReadRequest(name, "image/jpeg", "winch & more.jpg"),
            CancellationToken.None
        );
        Result<LocalMediaFile> file = await store.GetAsync(
            name,
            QueryOf(grant.Url),
            CancellationToken.None
        );

        Assert.Equal("r", QueryOf(grant.Url)("sp"));
        Assert.Equal(Start.AddMinutes(Options.ReadUrlMinutes), grant.ExpiresAt);
        Assert.Equal([1, 2, 3], await file.Value.BytesAsync());
        Assert.Equal("image/jpeg", file.Value.ContentType);
        Assert.Equal("winch & more.jpg", file.Value.FileName);
    }

    [Fact]
    public async Task AnUploadLinkCannotReadAndAReadLinkCannotWrite()
    {
        (LocalMediaStoreBase? store, string? name) = await UploadedAsync(
            Create(),
            1,
            2,
            3
        );
        MediaGrant upload = await store.GrantUploadAsync(
            name,
            CancellationToken.None
        );
        MediaGrant read = await store.GrantReadAsync(
            new MediaReadRequest(name, "image/jpeg", "a.jpg"),
            CancellationToken.None
        );

        Result<LocalMediaFile> readWithUpload = await store.GetAsync(
            name,
            QueryOf(upload.Url),
            CancellationToken.None
        );
        Result writeWithRead = await store.PutAsync(
            name,
            QueryOf(read.Url),
            Body(9),
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Forbidden, readWithUpload.Error?.Kind);
        Assert.Equal(ErrorKind.Forbidden, writeWithRead.Error?.Kind);
        Assert.Equal(
            3,
            (await store.GetInfoAsync(name, CancellationToken.None))!.SizeBytes
        );
    }

    [Fact]
    public async Task ALinkIsForOneBlobOnly()
    {
        LocalMediaStoreBase store = Create();
        string mine = Blob();
        string other = Blob();
        MediaGrant grant = await store.GrantUploadAsync(
            mine,
            CancellationToken.None
        );

        Result result = await store.PutAsync(
            other,
            QueryOf(grant.Url),
            Body(1),
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
        Assert.Null(await store.GetInfoAsync(other, CancellationToken.None));
    }

    [Fact]
    public async Task ALinkStopsWorkingAtItsExpiry()
    {
        LocalMediaStoreBase store = Create();
        string name = Blob();
        MediaGrant grant = await store.GrantUploadAsync(
            name,
            CancellationToken.None
        );

        Clock.Now = grant.ExpiresAt.AddSeconds(-1);
        Result before = await store.PutAsync(
            name,
            QueryOf(grant.Url),
            Body(1),
            CancellationToken.None
        );
        Clock.Now = grant.ExpiresAt;
        Result at = await store.PutAsync(
            name,
            QueryOf(grant.Url),
            Body(2),
            CancellationToken.None
        );

        Assert.True(before.IsSuccess);
        Assert.Equal(ErrorKind.Forbidden, at.Error?.Kind);
    }

    [Theory]
    [InlineData("sp", "w")]
    [InlineData("se", "99999999999")]
    [InlineData("sig", "AAAA")]
    [InlineData("ct", "text/html")]
    public async Task ChangingAnyPartOfALinkBreaksItsSignature(
        string part,
        string value
    )
    {
        LocalMediaStoreBase store = Create();
        (LocalMediaStoreBase _, string? name) = await UploadedAsync(store, 1);
        MediaGrant grant = await store.GrantReadAsync(
            new MediaReadRequest(name, "image/jpeg", "a.jpg"),
            CancellationToken.None
        );
        Func<string, string?> original = QueryOf(grant.Url);

        Result<LocalMediaFile> result = await store.GetAsync(
            name,
            key => key == part ? value : original(key),
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
    }

    [Fact]
    public async Task ALinkFromAnotherProcessDoesNotWork()
    {
        LocalMediaStoreBase first = Create();
        LocalMediaStoreBase second = Create();
        string name = Blob();
        MediaGrant grant = await first.GrantUploadAsync(
            name,
            CancellationToken.None
        );

        Result result = await second.PutAsync(
            name,
            QueryOf(grant.Url),
            Body(1),
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
    }

    [Fact]
    public async Task AFileLargerThanAnyAttachmentIsRefused()
    {
        LocalMediaStoreBase store = Create();
        string name = Blob();
        MediaGrant grant = await store.GrantUploadAsync(
            name,
            CancellationToken.None
        );

        Result result = await store.PutAsync(
            name,
            QueryOf(grant.Url),
            new MemoryStream(new byte[MediaLimits.MaxAttachmentBytes + 1]),
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Null(await store.GetInfoAsync(name, CancellationToken.None));
    }

    [Fact]
    public async Task APutReplacesAnEarlierFile()
    {
        LocalMediaStoreBase store = Create();
        (LocalMediaStoreBase _, string? name) = await UploadedAsync(
            store,
            1,
            2,
            3
        );
        MediaGrant grant = await store.GrantUploadAsync(
            name,
            CancellationToken.None
        );

        await store.PutAsync(
            name,
            QueryOf(grant.Url),
            Body(7),
            CancellationToken.None
        );

        Assert.Equal(
            1,
            (await store.GetInfoAsync(name, CancellationToken.None))!.SizeBytes
        );
    }

    [Fact]
    public async Task DeleteRemovesTheFileAndAPrefixDeleteRemovesEveryFileOfTheNoteOnly()
    {
        LocalMediaStoreBase store = Create();
        string noteA = LogbookIds.NewId();
        string noteB = LogbookIds.NewId();
        string a1 = NoteMedia.BlobName(
            Vessels.Nasha,
            noteA,
            LogbookIds.NewId()
        );
        string a2 = NoteMedia.BlobName(
            Vessels.Nasha,
            noteA,
            LogbookIds.NewId()
        );
        string b1 = NoteMedia.BlobName(
            Vessels.Nasha,
            noteB,
            LogbookIds.NewId()
        );
        foreach (string? name in new[] { a1, a2, b1 })
        {
            MediaGrant grant = await store.GrantUploadAsync(
                name,
                CancellationToken.None
            );
            await store.PutAsync(
                name,
                QueryOf(grant.Url),
                Body(1),
                CancellationToken.None
            );
        }

        Assert.True(await store.DeleteAsync(a1, CancellationToken.None));
        Assert.Null(await store.GetInfoAsync(a1, CancellationToken.None));
        Assert.NotNull(await store.GetInfoAsync(a2, CancellationToken.None));

        await store.DeletePrefixAsync(
            NoteMedia.NotePrefix(Vessels.Nasha, noteA),
            CancellationToken.None
        );

        Assert.Null(await store.GetInfoAsync(a2, CancellationToken.None));
        Assert.NotNull(await store.GetInfoAsync(b1, CancellationToken.None));
        await store.DeletePrefixAsync(
            NoteMedia.NotePrefix(Vessels.Nasha, noteA),
            CancellationToken.None
        );
    }

    [Fact]
    public async Task ListingGivesNamesAndSizesUnderThePrefixOnly()
    {
        LocalMediaStoreBase store = Create();
        (LocalMediaStoreBase _, string? mine) = await UploadedAsync(
            store,
            1,
            2,
            3
        );
        string other = NoteMedia.BlobName(
            Vessels.Sim,
            _noteId,
            LogbookIds.NewId()
        );
        MediaGrant grant = await store.GrantUploadAsync(
            other,
            CancellationToken.None
        );
        await store.PutAsync(
            other,
            QueryOf(grant.Url),
            Body(9),
            CancellationToken.None
        );

        List<MediaBlobEntry> listed =
            new System.Collections.Generic.List<MediaBlobEntry>();
        await foreach (
            MediaBlobEntry entry in store.ListAsync(
                Vessels.Nasha + "/",
                CancellationToken.None
            )
        )
        {
            listed.Add(entry);
        }

        MediaBlobEntry found = Assert.Single(listed);
        Assert.Equal((mine, 3L), (found.Name, found.SizeBytes));
    }

    [Theory]
    [InlineData("nasha/../../etc/passwd")]
    [InlineData("../x")]
    [InlineData("nasha/not-an-id/not-an-id")]
    [InlineData("")]
    public async Task ANameThatIsNotOneTheServerMakesNeverReachesTheStore(
        string name
    )
    {
        LocalMediaStoreBase store = Create();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.GrantUploadAsync(name, CancellationToken.None)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.GetInfoAsync(name, CancellationToken.None)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.DeleteAsync(name, CancellationToken.None)
        );
        Result put = await store.PutAsync(
            name,
            _ => null,
            Body(1),
            CancellationToken.None
        );
        Assert.Equal(ErrorKind.Forbidden, put.Error?.Kind);
    }

    [Theory]
    [InlineData("nasha/")]
    [InlineData("../")]
    [InlineData("nasha/zzzz/")]
    public async Task APrefixThatIsNotANoteFolderIsRefused(string prefix) =>
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Create().DeletePrefixAsync(prefix, CancellationToken.None)
        );

    private static string PostBlob() =>
        PostBlobNames.For(
            Vessels.Nasha,
            "01JF3K8Z4Q",
            Guid.CreateVersion7().ToString("N")
        );

    [Fact]
    public async Task APostPhotoNameUploadsReadsAndDeletesLikeANoteFile()
    {
        LocalMediaStoreBase store = Create();
        string name = PostBlob();
        MediaGrant grant = await store.GrantUploadAsync(
            name,
            CancellationToken.None
        );

        Assert.True(
            (
                await store.PutAsync(
                    name,
                    QueryOf(grant.Url),
                    Body(0xFF, 0xD8, 0xFF),
                    CancellationToken.None
                )
            ).IsSuccess
        );
        Assert.Equal(
            3,
            (await store.GetInfoAsync(name, CancellationToken.None))!.SizeBytes
        );
        await store.DeletePrefixAsync(
            PostBlobNames.PrefixOf(Vessels.Nasha, "01JF3K8Z4Q"),
            CancellationToken.None
        );
        Assert.Null(await store.GetInfoAsync(name, CancellationToken.None));
    }

    [Fact]
    public async Task AReadLinkWithAnExpiryAndCacheControlHonoursThemAndTheOthersKeepTheDefaults()
    {
        (LocalMediaStoreBase? store, string? name) = await UploadedAsync(
            Create(),
            1,
            2,
            3
        );
        DateTimeOffset fixedExpiry = Start.AddMinutes(25);

        MediaGrant custom = await store.GrantReadAsync(
            new MediaReadRequest(name, "image/jpeg", "a.jpg")
            {
                ExpiresAt = fixedExpiry,
                CacheControl = "public, max-age=1800",
            },
            CancellationToken.None
        );
        MediaGrant plain = await store.GrantReadAsync(
            new MediaReadRequest(name, "image/jpeg", "a.jpg"),
            CancellationToken.None
        );

        Assert.Equal(fixedExpiry, custom.ExpiresAt);
        Assert.Equal(
            "public, max-age=1800",
            (
                await store.GetAsync(
                    name,
                    QueryOf(custom.Url),
                    CancellationToken.None
                )
            )
                .Value
                .CacheControl
        );
        Assert.Equal(Start.AddMinutes(Options.ReadUrlMinutes), plain.ExpiresAt);
        Assert.Equal(
            "private, no-store",
            (
                await store.GetAsync(
                    name,
                    QueryOf(plain.Url),
                    CancellationToken.None
                )
            )
                .Value
                .CacheControl
        );
    }

    [Fact]
    public async Task ACacheControlOnTheLinkCannotBeChangedWithoutBreakingTheSignature()
    {
        (LocalMediaStoreBase? store, string? name) = await UploadedAsync(
            Create(),
            1,
            2,
            3
        );
        MediaGrant grant = await store.GrantReadAsync(
            new MediaReadRequest(name, "image/jpeg", "a.jpg"),
            CancellationToken.None
        );
        Func<string, string?> original = QueryOf(grant.Url);

        Result<LocalMediaFile> result = await store.GetAsync(
            name,
            key => key == "cc" ? "public, max-age=999999" : original(key),
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
    }
}

public sealed class InMemoryMediaStoreFacts : MediaStoreContract
{
    protected override LocalMediaStoreBase Create() =>
        new InMemoryMediaStore(
            Clock,
            new TestOptionsMonitor<MediaOptions>(Options)
        );
}

public sealed class SqliteMediaStoreFacts : MediaStoreContract, IDisposable
{
    private readonly TempSqliteFile _file = new();

    protected override LocalMediaStoreBase Create() =>
        new SqliteMediaStore(
            new SqliteBlobs(_file.NewDatabase(), Clock),
            Clock,
            new TestOptionsMonitor<MediaOptions>(Options)
        );

    private async Task<string> UploadAsync(
        LocalMediaStoreBase store,
        string name,
        Stream body
    )
    {
        MediaGrant grant = await store.GrantUploadAsync(
            name,
            CancellationToken.None
        );
        Result put = await store.PutAsync(
            name,
            QueryOfUrl(grant.Url),
            body,
            CancellationToken.None
        );
        Assert.True(put.IsSuccess, put.ToString());
        return name;
    }

    private static Func<string, string?> QueryOfUrl(string url)
    {
        NameValueCollection query = HttpUtility.ParseQueryString(
            new Uri("http://localhost" + url).Query
        );
        return key => query[key];
    }

    private static string NewName() =>
        NoteMedia.BlobName(
            Vessels.Nasha,
            LogbookIds.NewId(),
            LogbookIds.NewId()
        );

    [Fact]
    public async Task ABigFileRoundTripsByteForByteAndIsReadInChunks()
    {
        LocalMediaStoreBase store = Create();
        byte[] big = new byte[5 * 1024 * 1024 + 123];
        new Random(7).NextBytes(big);
        string name = await UploadAsync(
            store,
            NewName(),
            new MemoryStream(big)
        );
        MediaGrant read = await store.GrantReadAsync(
            new MediaReadRequest(name, "image/jpeg", "big.jpg"),
            CancellationToken.None
        );

        Result<LocalMediaFile> file = await store.GetAsync(
            name,
            QueryOfUrl(read.Url),
            CancellationToken.None
        );

        Assert.Equal(big.Length, file.Value.Content.Length);
        // A read never returns more than one chunk, so the file is never
        // whole in memory.
        byte[] buffer = new byte[big.Length];
        int first = await file.Value.Content.ReadAsync(buffer);
        Assert.Equal(SqliteBlobs.ChunkBytes, first);
        await file.Value.Content.ReadExactlyAsync(
            buffer.AsMemory(first, buffer.Length - first)
        );
        Assert.True(buffer.AsSpan().SequenceEqual(big));
        await file.Value.Content.DisposeAsync();
        Assert.Equal(
            [big[0], big[1], big[2]],
            await store.ReadHeadAsync(name, 3, CancellationToken.None)
        );
        Assert.Equal(
            big.Length,
            (await store.GetInfoAsync(name, CancellationToken.None))!.SizeBytes
        );
    }

    [Fact]
    public async Task ASeekReadsTheBytesFromThere()
    {
        LocalMediaStoreBase store = Create();
        byte[] data = new byte[SqliteBlobs.ChunkBytes * 2 + 10];
        new Random(3).NextBytes(data);
        string name = await UploadAsync(
            store,
            NewName(),
            new MemoryStream(data)
        );
        MediaGrant read = await store.GrantReadAsync(
            new MediaReadRequest(name, "image/jpeg", "a.jpg"),
            CancellationToken.None
        );
        Result<LocalMediaFile> file = await store.GetAsync(
            name,
            QueryOfUrl(read.Url),
            CancellationToken.None
        );

        await using Stream content = file.Value.Content;
        content.Seek(SqliteBlobs.ChunkBytes + 5, SeekOrigin.Begin);
        byte[] got = new byte[8];
        await content.ReadExactlyAsync(got);

        Assert.Equal(
            data[(SqliteBlobs.ChunkBytes + 5)..(SqliteBlobs.ChunkBytes + 13)],
            got
        );
    }

    [Fact]
    public async Task AFailedOverwriteLeavesTheOldBytes()
    {
        LocalMediaStoreBase store = Create();
        string name = await UploadAsync(
            store,
            NewName(),
            new MemoryStream([1, 2, 3])
        );
        MediaGrant upload = await store.GrantUploadAsync(
            name,
            CancellationToken.None
        );

        await Assert.ThrowsAsync<IOException>(() =>
            store.PutAsync(
                name,
                QueryOfUrl(upload.Url),
                new BrokenAfterStream(SqliteBlobs.ChunkBytes + 10),
                CancellationToken.None
            )
        );

        Assert.Equal(
            [1, 2, 3],
            await store.ReadHeadAsync(name, 10, CancellationToken.None)
        );
        using SqliteConnection connection = new(
            new SqliteConnectionStringBuilder
            {
                DataSource = _file.DatabasePath,
            }.ToString()
        );
        await connection.OpenAsync();
        using SqliteCommand count = connection.CreateCommand();
        count.CommandText = "SELECT count(*) FROM blob_chunks";
        Assert.Equal(1L, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task AnOverwriteReplacesTheBytesAndLeavesNoOldChunks()
    {
        LocalMediaStoreBase store = Create();
        string name = await UploadAsync(
            store,
            NewName(),
            new MemoryStream(new byte[SqliteBlobs.ChunkBytes * 2])
        );

        await UploadAsync(store, name, new MemoryStream([9]));

        Assert.Equal(
            [9],
            await store.ReadHeadAsync(name, 10, CancellationToken.None)
        );
        using SqliteConnection connection = new(
            new SqliteConnectionStringBuilder
            {
                DataSource = _file.DatabasePath,
            }.ToString()
        );
        await connection.OpenAsync();
        using SqliteCommand count = connection.CreateCommand();
        count.CommandText = "SELECT count(*) FROM blob_chunks";
        Assert.Equal(1L, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task TwoConcurrentWritesOfDifferentBlobsBothLand()
    {
        LocalMediaStoreBase store = Create();
        string first = NewName();
        string second = NewName();
        byte[] a = new byte[SqliteBlobs.ChunkBytes * 3];
        byte[] b = new byte[SqliteBlobs.ChunkBytes * 3];
        Array.Fill(a, (byte)1);
        Array.Fill(b, (byte)2);

        await Task.WhenAll(
            UploadAsync(store, first, new MemoryStream(a)),
            UploadAsync(store, second, new MemoryStream(b))
        );

        Assert.Equal(
            a.Length,
            (await store.GetInfoAsync(first, CancellationToken.None))!.SizeBytes
        );
        Assert.Equal(
            [2],
            await store.ReadHeadAsync(second, 1, CancellationToken.None)
        );
        Assert.Equal(
            [1],
            await store.ReadHeadAsync(first, 1, CancellationToken.None)
        );
    }

    [Fact]
    public async Task PrefixListAndPrefixDeleteTouchOnlyTheirOwnNote()
    {
        LocalMediaStoreBase store = Create();
        string noteA = LogbookIds.NewId();
        string noteB = LogbookIds.NewId();
        string a1 = await UploadAsync(
            store,
            NoteMedia.BlobName(Vessels.Nasha, noteA, LogbookIds.NewId()),
            new MemoryStream([1])
        );
        await UploadAsync(
            store,
            NoteMedia.BlobName(Vessels.Nasha, noteA, LogbookIds.NewId()),
            new MemoryStream([2, 2])
        );
        string b1 = await UploadAsync(
            store,
            NoteMedia.BlobName(Vessels.Nasha, noteB, LogbookIds.NewId()),
            new MemoryStream([3])
        );
        string prefix = $"{Vessels.Nasha}/{noteA}/";

        List<MediaBlobEntry> listed = [];
        await foreach (
            MediaBlobEntry entry in store.ListAsync(
                prefix,
                CancellationToken.None
            )
        )
        {
            listed.Add(entry);
        }

        Assert.Equal(2, listed.Count);
        Assert.All(listed, entry => Assert.StartsWith(prefix, entry.Name));
        Assert.Contains(listed, entry =>
            entry.Name == a1 && entry.SizeBytes == 1
        );

        await store.DeletePrefixAsync(prefix, CancellationToken.None);

        Assert.Null(await store.GetInfoAsync(a1, CancellationToken.None));
        Assert.NotNull(await store.GetInfoAsync(b1, CancellationToken.None));
    }

    [Fact]
    public async Task ABodyOverTheLimitIsRefusedAndLeavesNoChunks()
    {
        LocalMediaStoreBase store = Create();
        string name = NewName();
        MediaGrant upload = await store.GrantUploadAsync(
            name,
            CancellationToken.None
        );

        Result result = await store.PutAsync(
            name,
            QueryOfUrl(upload.Url),
            new ZeroStream(MediaLimits.MaxAttachmentBytes + 1),
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Null(await store.GetInfoAsync(name, CancellationToken.None));
    }

    public void Dispose() => _file.Dispose();

    private sealed class BrokenAfterStream(long bytes) : Stream
    {
        private long _sent;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            if (_sent >= bytes)
            {
                throw new IOException("The connection dropped.");
            }

            int count = (int)Math.Min(buffer.Length, bytes - _sent);
            _sent += count;
            return ValueTask.FromResult(count);
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }

    private sealed class ZeroStream(long length) : Stream
    {
        private long _sent;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => _sent;
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            int count = (int)Math.Min(buffer.Length, length - _sent);
            buffer.Span[..count].Clear();
            _sent += count;
            return ValueTask.FromResult(count);
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }
}
