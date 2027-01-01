/*
 * Module Name
 *
 *      InventoryMediaAuditFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      An item's file routes audit the data change even when the blob step
 *      throws (the exception still reaches the caller), and a receipt is
 *      deleted only by someone who may read Money.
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
using Microsoft.Extensions.Logging.Abstractions;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;
using M = NashaLib.Tests.InventoryMediaFixture;

namespace NashaLib.Tests;

public class InventoryMediaAuditFacts
{
    private static InventoryMediaApi ApiOver(M fixture, IMediaStore media) =>
        new(
            fixture.Inventory,
            fixture.Store,
            media,
            fixture.Audit,
            new RoleGuard(),
            new TestOptionsMonitor<MediaOptions>(fixture.MediaSettings),
            fixture.Clock,
            NullLogger<InventoryMediaApi>.Instance
        );

    [Fact]
    public async Task ARequestWhoseBlobStepThrowsStillAuditsTheAddedFile()
    {
        M fixture = new();
        await fixture.SeedAsync();
        InventoryMediaApi api = ApiOver(
            fixture,
            new FailingMedia(fixture.Media, failGrant: true)
        );

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await api.RequestUploadAsync(
                F.Editor,
                new UploadSpareAttachmentCommand(
                    Vessels.Nasha,
                    M.SpareId,
                    M.PhotoRequest()
                ),
                M.None
            )
        );

        Assert.Equal(
            AuditActions.InventoryAttachmentAdd,
            Assert.Single(fixture.Audit.Entries).Action
        );
        Assert.Equal(4, (await fixture.StoredAsync()).Attachments.Count);
    }

    [Fact]
    public async Task ADeleteWhoseBlobStepThrowsStillAuditsTheRemoval()
    {
        M fixture = new();
        await fixture.SeedAsync();
        InventoryMediaApi api = ApiOver(
            fixture,
            new FailingMedia(fixture.Media, failDelete: true)
        );

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await api.DeleteAttachmentAsync(
                F.Editor,
                fixture.Ref(M.ReadyId),
                M.None
            )
        );

        Assert.Equal(
            AuditActions.InventoryAttachmentRemove,
            Assert.Single(fixture.Audit.Entries).Action
        );
        Assert.DoesNotContain((await fixture.StoredAsync()).Attachments, file =>
            file.Id == M.ReadyId
        );
    }

    [Fact]
    public async Task AnEditorDeletesAReceiptAndACallerWithoutAccessCannot()
    {
        M fixture = new();
        await fixture.SeedAsync();

        Result<SpareResponse> crew = await fixture.Api.DeleteAttachmentAsync(
            F.Crew,
            fixture.Ref(M.ReceiptId),
            M.None
        );
        Result<SpareResponse> editor = await fixture.Api.DeleteAttachmentAsync(
            F.Editor,
            fixture.Ref(M.ReceiptId),
            M.None
        );

        Assert.Equal(ErrorKind.NotFound, crew.Error?.Kind);
        Assert.True(editor.IsSuccess, editor.ToString());
        Assert.DoesNotContain((await fixture.StoredAsync()).Attachments, file =>
            file.Id == M.ReceiptId
        );
    }

    private sealed class FailingMedia(
        IMediaStore inner,
        bool failGrant = false,
        bool failDelete = false
    ) : IMediaStore
    {
        public bool SupportsBlockUpload => inner.SupportsBlockUpload;

        public Task<MediaGrant> GrantUploadAsync(
            string blobName,
            CancellationToken cancellationToken
        ) =>
            failGrant
                ? throw new InvalidOperationException("Blob store is down.")
                : inner.GrantUploadAsync(blobName, cancellationToken);

        public Task<MediaGrant> GrantReadAsync(
            MediaReadRequest request,
            CancellationToken cancellationToken
        ) => inner.GrantReadAsync(request, cancellationToken);

        public Task<MediaBlobInfo?> GetInfoAsync(
            string blobName,
            CancellationToken cancellationToken
        ) => inner.GetInfoAsync(blobName, cancellationToken);

        public Task<byte[]> ReadHeadAsync(
            string blobName,
            int count,
            CancellationToken cancellationToken
        ) => inner.ReadHeadAsync(blobName, count, cancellationToken);

        public Task<bool> DeleteAsync(
            string blobName,
            CancellationToken cancellationToken
        ) =>
            failDelete
                ? throw new InvalidOperationException("Blob store is down.")
                : inner.DeleteAsync(blobName, cancellationToken);

        public Task DeletePrefixAsync(
            string prefix,
            CancellationToken cancellationToken
        ) => inner.DeletePrefixAsync(prefix, cancellationToken);

        public IAsyncEnumerable<MediaBlobEntry> ListAsync(
            string prefix,
            CancellationToken cancellationToken
        ) => inner.ListAsync(prefix, cancellationToken);
    }
}
