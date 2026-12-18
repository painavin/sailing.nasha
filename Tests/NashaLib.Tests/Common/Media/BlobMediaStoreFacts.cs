/*
 * Module Name
 *
 *      BlobMediaStoreFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      The Azure media store's links, signed offline with a fake
 *      user-delegation key: an upload link is Create and Write on one blob over
 *      https, a read link is Read on one blob with the type, name and no-store
 *      the server chose, both are short-lived, and one key serves many links
 *      until it would not outlive the next. Nothing here reaches Azure.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Specialized;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public class BlobMediaStoreFacts
{
    private const string Account = "svnashastoragetest";

    private static readonly Uri _endpoint = new(
        $"https://{Account}.blob.core.windows.net/"
    );

    private static readonly DateTimeOffset _start = new(
        2026,
        12,
        9,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private readonly FixedTimeProvider _clock = new(_start);

    private readonly MediaOptions _options = new();

    private readonly FakeService _service = new(_endpoint);

    private BlobMediaStore Store =>
        new(
            _service,
            _service.GetBlobContainerClient("media"),
            _clock,
            new TestOptionsMonitor<MediaOptions>(_options)
        );

    private static string Blob() =>
        NoteMedia.BlobName(
            Vessels.Nasha,
            LogbookIds.NewId(),
            LogbookIds.NewId()
        );

    private static System.Collections.Specialized.NameValueCollection QueryOf(
        MediaGrant grant
    ) => HttpUtility.ParseQueryString(new Uri(grant.Url).Query);

    [Fact]
    public async Task AnUploadLinkCanOnlyCreateAndWriteOneBlobOverHttpsForTheConfiguredTime()
    {
        string name = Blob();

        MediaGrant grant = await Store.GrantUploadAsync(
            name,
            CancellationToken.None
        );

        NameValueCollection query = QueryOf(grant);
        Assert.StartsWith(
            $"https://{Account}.blob.core.windows.net/media/{name}?",
            grant.Url,
            StringComparison.Ordinal
        );
        Assert.Equal("cw", query["sp"]);
        Assert.Equal("b", query["sr"]);
        Assert.Equal("https", query["spr"]);
        Assert.Equal(
            _start.AddMinutes(_options.UploadUrlMinutes),
            grant.ExpiresAt
        );
        Assert.Equal(
            grant.ExpiresAt,
            DateTimeOffset
                .Parse(
                    query["se"]!,
                    System.Globalization.CultureInfo.InvariantCulture
                )
                .ToUniversalTime()
        );
        Assert.NotNull(query["sig"]);
        Assert.NotNull(query["skoid"]);
        Assert.Null(query["sip"]);
        foreach (
            char forbidden in new[]
            {
                'r',
                'd',
                'l',
                'a',
                'x',
                't',
                'm',
                'e',
                'i',
            }
        )
        {
            Assert.DoesNotContain(forbidden, query["sp"]!);
        }
    }

    [Fact]
    public async Task AReadLinkCanOnlyReadOneBlobAndCarriesTheTypeNameAndNoStore()
    {
        string name = Blob();

        MediaGrant grant = await Store.GrantReadAsync(
            new MediaReadRequest(
                name,
                "application/pdf",
                "Rigger quote £1.pdf"
            ),
            CancellationToken.None
        );

        NameValueCollection query = QueryOf(grant);
        Assert.Equal("r", query["sp"]);
        Assert.Equal("b", query["sr"]);
        Assert.Equal("https", query["spr"]);
        Assert.Equal(
            _start.AddMinutes(_options.ReadUrlMinutes),
            grant.ExpiresAt
        );
        Assert.Equal("application/pdf", query["rsct"]);
        Assert.Equal("private, no-store", query["rscc"]);
        Assert.Equal(
            "inline; filename*=UTF-8''Rigger%20quote%20%C2%A31.pdf",
            query["rscd"]
        );
    }

    [Fact]
    public async Task TheLinksAreShortLived()
    {
        MediaGrant upload = await Store.GrantUploadAsync(
            Blob(),
            CancellationToken.None
        );
        MediaGrant read = await Store.GrantReadAsync(
            new MediaReadRequest(Blob(), "image/jpeg", "a.jpg"),
            CancellationToken.None
        );

        Assert.True(upload.ExpiresAt - _start <= TimeSpan.FromHours(2));
        Assert.True(read.ExpiresAt - _start <= TimeSpan.FromHours(1));
        Assert.True(read.ExpiresAt < upload.ExpiresAt);
    }

    [Fact]
    public async Task OneKeySignsManyLinksAndANewOneIsFetchedBeforeItWouldNotOutliveTheLink()
    {
        BlobMediaStore store = Store;

        await store.GrantUploadAsync(Blob(), CancellationToken.None);
        await store.GrantReadAsync(
            new MediaReadRequest(Blob(), "image/jpeg", "a.jpg"),
            CancellationToken.None
        );
        Assert.Equal(1, _service.KeyRequests);

        _clock.Now =
            _start
            + BlobMediaStore.KeyLifetime
            - TimeSpan.FromMinutes(_options.UploadUrlMinutes)
            + TimeSpan.FromMinutes(1);
        await store.GrantUploadAsync(Blob(), CancellationToken.None);

        Assert.Equal(2, _service.KeyRequests);
        Assert.Equal(
            _clock.Now + BlobMediaStore.KeyLifetime,
            _service.LastKeyExpiry
        );
    }

    [Theory]
    [InlineData("nasha/../x")]
    [InlineData(
        "other/aaaaaaaa000040008000000000000001/aaaaaaaa000040008000000000000002"
    )]
    [InlineData("")]
    public async Task OnlyAServerMadeNameIsEverSigned(string name)
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Store.GrantUploadAsync(name, CancellationToken.None)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Store.GrantReadAsync(
                new MediaReadRequest(name, "image/jpeg", "a.jpg"),
                CancellationToken.None
            )
        );
        Assert.Equal(0, _service.KeyRequests);
    }

    [Fact]
    public async Task AFailureGettingTheKeyIsNotHidden()
    {
        _service.Fail = true;

        await Assert.ThrowsAsync<RequestFailedException>(() =>
            Store.GrantUploadAsync(Blob(), CancellationToken.None)
        );
    }

    [Fact]
    public void AzureTakesBlockUploads() =>
        Assert.True(Store.SupportsBlockUpload);

    private sealed class FakeService(Uri endpoint) : BlobServiceClient(endpoint)
    {
        public int KeyRequests { get; private set; }

        public DateTimeOffset LastKeyExpiry { get; private set; }

        public bool Fail { get; set; }

        public override Task<
            Response<UserDelegationKey>
        > GetUserDelegationKeyAsync(
            DateTimeOffset? startsOn,
            DateTimeOffset expiresOn,
            CancellationToken cancellationToken = default
        )
        {
            if (Fail)
            {
                throw new RequestFailedException(
                    403,
                    "The identity may not delegate."
                );
            }

            KeyRequests++;
            LastKeyExpiry = expiresOn;
            UserDelegationKey key = BlobsModelFactory.UserDelegationKey(
                "11111111-1111-4111-8111-111111111111",
                "22222222-2222-4222-8222-222222222222",
                startsOn ?? DateTimeOffset.UtcNow,
                expiresOn,
                "b",
                "2023-11-03",
                Convert.ToBase64String(new byte[32])
            );
            return Task.FromResult(Response.FromValue(key, null!));
        }
    }
}
