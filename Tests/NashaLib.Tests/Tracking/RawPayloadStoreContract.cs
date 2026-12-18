/*
 * Module Name
 *
 *      RawPayloadStoreContract.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      What every raw payload store keeps, run on InMemory, Local and the Blob
 *      store over a fake container: content-hash names, one blob per content,
 *      gzip round trip, never overwritten, bad names refused. The Blob store
 *      has no emulator here; its fake models If-None-Match, so the real SDK
 *      call is checked only after deployment.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public abstract class RawPayloadStoreContract
{
    private static readonly DateTimeOffset _noon = new(
        2025,
        6,
        15,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static CancellationToken None => CancellationToken.None;

    private IRawPayloadStore? _store;

    protected IRawPayloadStore Store => _store ??= CreateStore();

    internal abstract IRawPayloadStore CreateStore();

    private static RawPayloadUpload Upload(
        string text = "<kml>synthetic</kml>",
        string source = "inreach-1",
        string? fileName = "export.kml"
    ) =>
        new(
            source,
            _noon,
            new RawPayload(Encoding.UTF8.GetBytes(text), "application/xml")
            {
                FileName = fileName,
            }
        );

    [Fact]
    public async Task TheNameIsDerivedFromTheContentHashSourceAndDate()
    {
        StoredRawPayload stored = (await Store.PutAsync(Upload(), None)).Value;

        Assert.Matches(
            @"^raw/inreach-1/2025/06/[0-9a-f]{16}\.kml\.gz$",
            stored.Name
        );
        Assert.Equal(
            Encoding.UTF8.GetByteCount("<kml>synthetic</kml>"),
            stored.Bytes
        );
        Assert.False(stored.AlreadyStored);
    }

    [Fact]
    public async Task TheSameContentIsStoredOnceAndTheNameIsStable()
    {
        StoredRawPayload first = (await Store.PutAsync(Upload(), None)).Value;
        StoredRawPayload second = (await Store.PutAsync(Upload(), None)).Value;

        Assert.Equal(first.Name, second.Name);
        Assert.True(second.AlreadyStored);
        Assert.Equal(first.Name, RawPayloadName.For(Upload()));
    }

    [Fact]
    public async Task DifferentContentGetsADifferentName()
    {
        StoredRawPayload first = (
            await Store.PutAsync(Upload("a"), None)
        ).Value;
        StoredRawPayload second = (
            await Store.PutAsync(Upload("b"), None)
        ).Value;

        Assert.NotEqual(first.Name, second.Name);
    }

    [Fact]
    public async Task ItReadsBackTheOriginalBytesAndExistsSaysSo()
    {
        string name = (await Store.PutAsync(Upload("hello raw"), None))
            .Value
            .Name;

        Assert.True((await Store.ExistsAsync(name, None)).Value);
        await using Stream stream = (
            await Store.OpenReadAsync(name, None)
        ).Value;
        using StreamReader reader = new(stream);
        Assert.Equal("hello raw", await reader.ReadToEndAsync());
    }

    [Fact]
    public async Task AMissingPayloadIsNotFoundAndDoesNotExist()
    {
        string name = "raw/inreach-1/2025/06/0123456789abcdef.kml.gz";

        Assert.False((await Store.ExistsAsync(name, None)).Value);
        Assert.Equal(
            ErrorKind.NotFound,
            (await Store.OpenReadAsync(name, None)).Error!.Kind
        );
    }

    [Theory]
    [InlineData("../etc/passwd")]
    [InlineData("raw/../../x/2025/06/0123456789abcdef.kml.gz")]
    [InlineData("raw/inreach-1/2025/06/NOTHEX.kml.gz")]
    [InlineData("")]
    public async Task ABadNameIsRefusedBeforeAnyPathOrBlobIsTouched(string name)
    {
        Assert.Equal(
            ErrorKind.Validation,
            (await Store.ExistsAsync(name, None)).Error!.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (await Store.OpenReadAsync(name, None)).Error!.Kind
        );
    }

    [Fact]
    public async Task AnEmptyPayloadAndABadSourceAreRefused()
    {
        Assert.Equal(
            ErrorKind.Validation,
            (
                await Store.PutAsync(
                    new RawPayloadUpload(
                        "inreach-1",
                        _noon,
                        new RawPayload(Array.Empty<byte>(), "text/plain")
                    ),
                    None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (await Store.PutAsync(Upload(source: "../x"), None)).Error!.Kind
        );
    }

    [Theory]
    [InlineData("export.KML", "application/xml", "kml")]
    [InlineData(null, "application/json", "json")]
    [InlineData(null, "application/vnd.google-earth.kml+xml", "xml")]
    [InlineData("weird.name.toolongextension", "text/plain", "txt")]
    [InlineData(null, "application/octet-stream", "bin")]
    public void TheExtensionComesFromTheFileNameThenTheContentType(
        string? fileName,
        string contentType,
        string expected
    )
    {
        string name = RawPayloadName.For(
            new RawPayloadUpload(
                "inreach-1",
                _noon,
                new RawPayload(new byte[] { 1 }, contentType)
                {
                    FileName = fileName,
                }
            )
        );

        Assert.EndsWith($".{expected}.gz", name, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDateIsTheUtcDateOfTheGivenInstant()
    {
        DateTimeOffset late = new(
            2025,
            6,
            30,
            23,
            30,
            0,
            TimeSpan.FromHours(-5)
        );

        string name = RawPayloadName.For(
            new RawPayloadUpload(
                "inreach-1",
                late,
                new RawPayload(new byte[] { 1 }, "text/plain")
            )
        );

        Assert.Contains("/2025/07/", name, StringComparison.Ordinal);
    }
}

public sealed class InMemoryRawPayloadStoreFacts : RawPayloadStoreContract
{
    internal override IRawPayloadStore CreateStore() =>
        new InMemoryRawPayloadStore();
}

public sealed class LocalRawPayloadStoreFacts
    : RawPayloadStoreContract,
        IDisposable
{
    private readonly string _folder = Path.Combine(
        Path.GetTempPath(),
        $"nasha-raw-{Guid.NewGuid():N}"
    );

    internal override IRawPayloadStore CreateStore() =>
        new LocalRawPayloadStore(_folder);

    [Fact]
    public async Task TheFileLivesUnderTheNameAndIsReadOnly()
    {
        string name = (
            await Store.PutAsync(
                new RawPayloadUpload(
                    "inreach-1",
                    new DateTimeOffset(2025, 6, 15, 0, 0, 0, TimeSpan.Zero),
                    new RawPayload(new byte[] { 1, 2 }, "text/plain")
                ),
                CancellationToken.None
            )
        )
            .Value
            .Name;

        string path = Path.Combine(
            _folder,
            name["raw/".Length..].Replace('/', Path.DirectorySeparatorChar)
        );
        Assert.True(File.Exists(path));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
        Assert.Empty(
            System.IO.Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")
        );
    }

    public void Dispose()
    {
        if (System.IO.Directory.Exists(_folder))
        {
            foreach (
                string file in System.IO.Directory.EnumerateFiles(
                    _folder,
                    "*",
                    SearchOption.AllDirectories
                )
            )
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            System.IO.Directory.Delete(_folder, recursive: true);
        }
    }
}

public sealed class BlobRawPayloadStoreFacts : RawPayloadStoreContract
{
    internal sealed class FakeRawBlobContainer : IRawBlobContainer
    {
        public Dictionary<string, byte[]> Blobs { get; } =
            new(StringComparer.Ordinal);

        public int CreateAttempts { get; private set; }

        // Another writer creates the blob between the existence check and the
        // create.
        public bool LoseRaceOnce { get; set; }

        public Task<bool> ExistsAsync(
            string name,
            CancellationToken cancellationToken
        ) => Task.FromResult(Blobs.ContainsKey(name));

        public Task<bool> CreateIfAbsentAsync(
            string name,
            byte[] compressed,
            CancellationToken cancellationToken
        )
        {
            CreateAttempts++;
            if (LoseRaceOnce)
            {
                LoseRaceOnce = false;
                Blobs[name] = compressed;
            }

            return Task.FromResult(Blobs.TryAdd(name, compressed));
        }

        public Task<Stream?> OpenReadAsync(
            string name,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<Stream?>(
                Blobs.TryGetValue(name, out byte[]? bytes)
                    ? new MemoryStream(bytes)
                    : null
            );
    }

    internal override IRawPayloadStore CreateStore() =>
        new BlobRawPayloadStore(new FakeRawBlobContainer());

    [Fact]
    public async Task TheSameContentIsNeverUploadedTwice()
    {
        FakeRawBlobContainer container = new();
        BlobRawPayloadStore store = new(container);
        RawPayloadUpload upload = new(
            "inreach-1",
            _noonFor,
            new RawPayload(new byte[] { 1, 2, 3 }, "text/plain")
        );

        await store.PutAsync(upload, CancellationToken.None);
        await store.PutAsync(upload, CancellationToken.None);

        Assert.Equal(1, container.CreateAttempts);
        Assert.Single(container.Blobs);
    }

    [Fact]
    public async Task LosingTheCreateRaceToAnIdenticalWriterIsCountedAsAlreadyStoredNotAnError()
    {
        FakeRawBlobContainer container = new() { LoseRaceOnce = true };
        BlobRawPayloadStore store = new(container);

        Result<StoredRawPayload> stored = await store.PutAsync(
            new RawPayloadUpload(
                "inreach-1",
                _noonFor,
                new RawPayload(new byte[] { 9 }, "text/plain")
            ),
            CancellationToken.None
        );

        Assert.True(stored.Value.AlreadyStored);
        Assert.Single(container.Blobs);
    }

    [Fact]
    public async Task TheBlobHoldsGzipNotThePlainContent()
    {
        FakeRawBlobContainer container = new();
        BlobRawPayloadStore store = new(container);
        byte[] plain = new byte[2000];

        string name = (
            await store.PutAsync(
                new RawPayloadUpload(
                    "inreach-1",
                    _noonFor,
                    new RawPayload(plain, "text/plain")
                ),
                CancellationToken.None
            )
        )
            .Value
            .Name;

        byte[] blob = container.Blobs[name];
        Assert.True(blob.Length < plain.Length);
        Assert.Equal([0x1f, 0x8b], blob[..2]);
    }

    private static readonly DateTimeOffset _noonFor = new(
        2025,
        6,
        15,
        12,
        0,
        0,
        TimeSpan.Zero
    );
}
