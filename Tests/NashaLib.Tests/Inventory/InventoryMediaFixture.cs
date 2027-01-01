/*
 * Module Name
 *
 *      InventoryMediaFixture.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      An InventoryMediaApi over in-memory stores, with helpers for the
 *      browser's steps (the link's query, the PUT) and a seeded item.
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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Microsoft.Extensions.Logging.Abstractions;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

internal sealed class InventoryMediaFixture
{
    public const string SpareId = "bbbbbbbb000040008000000000000001";

    public const string OtherSpareId = "bbbbbbbb000040008000000000000002";

    public const string ReadyId = "cccccccc000040008000000000000001";

    public const string PendingId = "cccccccc000040008000000000000002";

    public const string ReceiptId = "cccccccc000040008000000000000003";

    public static readonly DateTimeOffset Now = F.Now;

    public static CancellationToken None => CancellationToken.None;

    public InventoryMediaFixture()
    {
        Media = new InMemoryMediaStore(
            Clock,
            new TestOptionsMonitor<MediaOptions>(MediaSettings)
        );
        InventoryApi inventory = new(
            Store,
            Audit,
            new FakePeopleDirectory([]),
            new InventoryFiles(Media, NullLogger<InventoryFiles>.Instance),
            new RoleGuard(),
            new TestOptionsMonitor<LogbookOptions>(new LogbookOptions()),
            Clock
        );
        Inventory = inventory;
        Api = new InventoryMediaApi(
            inventory,
            Store,
            Media,
            Audit,
            new RoleGuard(),
            new TestOptionsMonitor<MediaOptions>(MediaSettings),
            Clock,
            NullLogger<InventoryMediaApi>.Instance
        );
    }

    public InMemoryInventoryStore Store { get; } = new();

    public InMemoryAuditLog Audit { get; } = new();

    public FixedTimeProvider Clock { get; } = new(Now);

    public MediaOptions MediaSettings { get; } = new();

    public InMemoryMediaStore Media { get; }

    public InventoryApi Inventory { get; }

    public InventoryMediaApi Api { get; }

    public SpareAttachmentRef Ref(string attachmentId) =>
        new(Vessels.Nasha, SpareId, attachmentId);

    public static string BlobOf(string spareId, string attachmentId) =>
        InventoryMedia.BlobName(Vessels.Nasha, spareId, attachmentId);

    // An item with a Ready photo, a Pending photo and a Ready receipt, each
    // with its blob where the file is Ready or Pending.
    public async Task<Spare> SeedAsync(string spareId = SpareId)
    {
        NoteAttachment[] files =
        [
            Attachment(ReadyId, NoteAttachmentStatus.Ready, isMoney: false),
            Attachment(
                PendingId,
                NoteAttachmentStatus.Pending,
                isMoney: false
            ) with
            {
                RequestedAt = Now.AddMinutes(-5),
            },
            Attachment(ReceiptId, NoteAttachmentStatus.Ready, isMoney: true),
        ];
        Spare spare = new(
            spareId,
            Vessels.Nasha,
            "Cordless drill",
            "Tools",
            1,
            0,
            new AuditStamp(
                "someone",
                Now.AddDays(-9),
                "someone",
                Now.AddDays(-9)
            )
        )
        {
            Kind = SpareKind.Tool,
            Attachments = files,
        };
        Result<Spare> created = await Store.CreateAsync(spare, None);
        foreach (NoteAttachment file in files)
        {
            Media.Put(
                BlobOf(spareId, file.Id),
                F.FileBytes(file.ContentType, (int)file.SizeBytes),
                Now.AddDays(-9)
            );
        }

        return created.Value;
    }

    public static NoteAttachment Attachment(
        string id,
        NoteAttachmentStatus status,
        bool isMoney
    ) =>
        new(
            id,
            isMoney ? NoteAttachmentKind.Document : NoteAttachmentKind.Photo,
            isMoney ? "receipt.pdf" : "drill.jpg",
            isMoney ? MediaFiles.PdfType : MediaFiles.JpegType,
            isMoney ? 2048 : 1000,
            isMoney,
            status
        );

    public static UploadAttachmentRequest PhotoRequest(long size = 1000) =>
        new(
            NoteAttachmentKind.Photo,
            "drill.jpg",
            MediaFiles.JpegType,
            size,
            false
        );

    public static UploadAttachmentRequest PdfRequest(
        long size = 2048,
        bool isMoney = false
    ) =>
        new(
            NoteAttachmentKind.Document,
            "manual.pdf",
            MediaFiles.PdfType,
            size,
            isMoney
        );

    public async Task<UploadSpareAttachmentResponse> RequestAsync(
        UploadAttachmentRequest? request = null,
        NashaPrincipal? caller = null
    )
    {
        Result<UploadSpareAttachmentResponse> result =
            await Api.RequestUploadAsync(
                caller ?? F.Editor,
                new UploadSpareAttachmentCommand(
                    Vessels.Nasha,
                    SpareId,
                    request ?? PhotoRequest()
                ),
                None
            );
        Assert.True(result.IsSuccess, result.ToString());
        return result.Value;
    }

    // What the browser does with the link: one PUT of the bytes.
    public async Task UploadAsync(UploadGrantResponse grant, byte[] bytes)
    {
        Result put = await Media.PutAsync(
            BlobName(grant.Url),
            QueryOf(grant.Url),
            new MemoryStream(bytes),
            None
        );
        Assert.True(put.IsSuccess, put.ToString());
    }

    public static Func<string, string?> QueryOf(string url)
    {
        NameValueCollection query = HttpUtility.ParseQueryString(
            new Uri("http://localhost" + url).Query
        );
        return name => query[name];
    }

    public static string BlobName(string url) =>
        new Uri("http://localhost" + url).AbsolutePath[
            "/api/local-media/".Length..
        ];

    public async Task<Spare> StoredAsync(string spareId = SpareId) =>
        (await Store.ListAsync(Vessels.Nasha, None)).Single(spare =>
            spare.Id == spareId
        );
}
