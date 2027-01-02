/*
 * Module Name
 *
 *      InventoryMediaApiFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      An item's photos and PDFs: the whole upload flow, the refusals of a
 *      wrong size or signature, the upload slot's life, Money, capture and
 *      limits.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;
using M = NashaLib.Tests.InventoryMediaFixture;

namespace NashaLib.Tests;

public class InventoryMediaApiFacts
{
    private static readonly AttachmentCapture _capture = new(
        F.Now.AddHours(-2),
        26.98765,
        -80.12345
    );

    // ---- The whole flow ----

    [Fact]
    public async Task APhotoGoesFromRequestThroughCompleteAndReadToDelete()
    {
        M fixture = new();
        await fixture.SeedAsync();

        UploadSpareAttachmentResponse requested = await fixture.RequestAsync();
        string id = requested.Attachment.Id;
        Assert.Equal(NoteAttachmentStatus.Pending, requested.Attachment.Status);
        Assert.Equal("PUT", requested.Upload!.Method);
        Assert.Equal(
            F.Now.AddMinutes(fixture.MediaSettings.UploadUrlMinutes),
            requested.Upload!.ExpiresAt
        );
        Assert.Equal(
            M.BlobOf(M.SpareId, id),
            M.BlobName(requested.Upload!.Url)
        );
        NoteAttachment pending = (
            await fixture.StoredAsync()
        ).Attachments.Single(file => file.Id == id);
        Assert.Equal(F.Now, pending.RequestedAt);

        await fixture.UploadAsync(
            requested.Upload!,
            F.FileBytes(MediaFiles.JpegType, 1000)
        );
        Result<SpareResponse> completed = await fixture.Api.CompleteUploadAsync(
            F.Editor,
            fixture.Ref(id),
            M.None
        );
        Assert.True(completed.IsSuccess, completed.ToString());
        Assert.Equal(
            NoteAttachmentStatus.Ready,
            (await fixture.StoredAsync())
                .Attachments.Single(file => file.Id == id)
                .Status
        );

        Result<AttachmentReadResponse> read =
            await fixture.Api.GetAttachmentReadAsync(
                F.Crew,
                fixture.Ref(id),
                M.None
            );
        Assert.True(read.IsSuccess, read.ToString());
        Assert.Equal(
            F.Now.AddMinutes(fixture.MediaSettings.ReadUrlMinutes),
            read.Value.ExpiresAt
        );
        Result<LocalMediaFile> file = await fixture.Media.GetAsync(
            M.BlobName(read.Value.Url),
            M.QueryOf(read.Value.Url),
            M.None
        );
        Assert.Equal(1000, (await file.Value.BytesAsync()).Length);
        Assert.Equal("image/jpeg", file.Value.ContentType);
        Assert.Equal("drill.jpg", file.Value.FileName);

        Result<SpareResponse> deleted = await fixture.Api.DeleteAttachmentAsync(
            F.Editor,
            fixture.Ref(id),
            M.None
        );
        Assert.True(deleted.IsSuccess, deleted.ToString());
        Assert.DoesNotContain((await fixture.StoredAsync()).Attachments, file =>
            file.Id == id
        );
        Assert.False(fixture.Media.Contains(M.BlobOf(M.SpareId, id)));
        Assert.Equal(
            [
                AuditActions.InventoryAttachmentAdd,
                AuditActions.InventoryAttachmentReady,
                AuditActions.InventoryAttachmentRemove,
            ],
            fixture.Audit.Entries.Select(entry => entry.Action).ToArray()
        );
        Assert.All(fixture.Audit.Entries, entry =>
        {
            Assert.Equal("spare", entry.TargetType);
            Assert.Equal(M.SpareId, entry.TargetId);
            Assert.Equal(["attachments"], entry.ChangedFields);
        });
    }

    [Fact]
    public async Task APdfGoesThroughTheSameFlow()
    {
        M fixture = new();
        await fixture.SeedAsync();

        UploadSpareAttachmentResponse requested = await fixture.RequestAsync(
            M.PdfRequest()
        );
        await fixture.UploadAsync(
            requested.Upload!,
            F.FileBytes(MediaFiles.PdfType, 2048)
        );
        Result<SpareResponse> completed = await fixture.Api.CompleteUploadAsync(
            F.Owner,
            fixture.Ref(requested.Attachment.Id),
            M.None
        );

        Assert.True(completed.IsSuccess, completed.ToString());
        NoteAttachment stored = (
            await fixture.StoredAsync()
        ).Attachments.Single(file => file.Id == requested.Attachment.Id);
        Assert.Equal(NoteAttachmentStatus.Ready, stored.Status);
        Assert.Equal(NoteAttachmentKind.Document, stored.Kind);
        Assert.Equal("application/pdf", stored.ContentType);
    }

    [Fact]
    public async Task CompleteRepeatedOnAReadyFileChangesNothing()
    {
        M fixture = new();
        await fixture.SeedAsync();

        Result<SpareResponse> again = await fixture.Api.CompleteUploadAsync(
            F.Editor,
            fixture.Ref(M.ReadyId),
            M.None
        );

        Assert.True(again.IsSuccess, again.ToString());
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AddingAFileLeavesTheItemsStampAndCountAlone()
    {
        M fixture = new();
        Spare before = await fixture.SeedAsync();

        await fixture.RequestAsync();

        Spare after = await fixture.StoredAsync();
        Assert.Equal(before.Stamp, after.Stamp);
        Assert.Equal(before.OnHand, after.OnHand);
        Assert.Equal(before.Name, after.Name);
    }

    // ---- Refused uploads ----

    [Fact]
    public async Task AFileOfTheWrongSizeIsRefusedAndBothBlobAndAttachmentGo()
    {
        M fixture = new();
        await fixture.SeedAsync();
        UploadSpareAttachmentResponse requested = await fixture.RequestAsync(
            M.PhotoRequest(1000)
        );
        await fixture.UploadAsync(
            requested.Upload!,
            F.FileBytes(MediaFiles.JpegType, 900)
        );

        Result<SpareResponse> completed = await fixture.Api.CompleteUploadAsync(
            F.Editor,
            fixture.Ref(requested.Attachment.Id),
            M.None
        );

        Assert.Equal(ErrorKind.Validation, completed.Error?.Kind);
        Assert.DoesNotContain((await fixture.StoredAsync()).Attachments, file =>
            file.Id == requested.Attachment.Id
        );
        Assert.False(
            fixture.Media.Contains(M.BlobOf(M.SpareId, requested.Attachment.Id))
        );
        Assert.Equal(
            AuditActions.InventoryAttachmentRemove,
            fixture.Audit.Entries[^1].Action
        );
    }

    [Fact]
    public async Task ARenamedFileWithTheWrongMagicNumberIsRefusedAndRemoved()
    {
        M fixture = new();
        await fixture.SeedAsync();
        UploadSpareAttachmentResponse requested = await fixture.RequestAsync(
            M.PhotoRequest(1000)
        );
        // A PDF's first bytes under a photo's name.
        await fixture.UploadAsync(
            requested.Upload!,
            F.FileBytes(MediaFiles.PdfType, 1000)
        );

        Result<SpareResponse> completed = await fixture.Api.CompleteUploadAsync(
            F.Editor,
            fixture.Ref(requested.Attachment.Id),
            M.None
        );

        Assert.Equal(ErrorKind.Validation, completed.Error?.Kind);
        Assert.DoesNotContain((await fixture.StoredAsync()).Attachments, file =>
            file.Id == requested.Attachment.Id
        );
        Assert.False(
            fixture.Media.Contains(M.BlobOf(M.SpareId, requested.Attachment.Id))
        );
    }

    [Fact]
    public async Task CompleteBeforeTheUploadIsAnErrorAndKeepsTheSlot()
    {
        M fixture = new();
        await fixture.SeedAsync();
        UploadSpareAttachmentResponse requested = await fixture.RequestAsync();

        Result<SpareResponse> completed = await fixture.Api.CompleteUploadAsync(
            F.Editor,
            fixture.Ref(requested.Attachment.Id),
            M.None
        );

        Assert.Equal(ErrorKind.Validation, completed.Error?.Kind);
        Assert.Equal(
            NoteAttachmentStatus.Pending,
            (await fixture.StoredAsync())
                .Attachments.Single(file => file.Id == requested.Attachment.Id)
                .Status
        );
    }

    // ---- The upload slot ----

    [Fact]
    public async Task AnExpiredSlotIsRefusedAndARenewedOneWorks()
    {
        M fixture = new();
        await fixture.SeedAsync();
        UploadSpareAttachmentResponse requested = await fixture.RequestAsync();
        fixture.Clock.Advance(TimeSpan.FromMinutes(31));

        Result expired = await fixture.Media.PutAsync(
            M.BlobName(requested.Upload!.Url),
            M.QueryOf(requested.Upload!.Url),
            new System.IO.MemoryStream(F.FileBytes(MediaFiles.JpegType, 1000)),
            M.None
        );
        Result<UploadSpareAttachmentResponse> renewed =
            await fixture.Api.RenewUploadAsync(
                F.Editor,
                fixture.Ref(requested.Attachment.Id),
                M.None
            );

        Assert.Equal(ErrorKind.Forbidden, expired.Error?.Kind);
        Assert.True(renewed.IsSuccess, renewed.ToString());
        Assert.Equal(
            fixture.Clock.Now.AddMinutes(
                fixture.MediaSettings.UploadUrlMinutes
            ),
            renewed.Value.Upload!.ExpiresAt
        );
        Assert.Equal(
            fixture.Clock.Now,
            (await fixture.StoredAsync())
                .Attachments.Single(file => file.Id == requested.Attachment.Id)
                .RequestedAt
        );
        await fixture.UploadAsync(
            renewed.Value.Upload!,
            F.FileBytes(MediaFiles.JpegType, 1000)
        );
        Result<SpareResponse> completed = await fixture.Api.CompleteUploadAsync(
            F.Editor,
            fixture.Ref(requested.Attachment.Id),
            M.None
        );
        Assert.True(completed.IsSuccess, completed.ToString());
        Assert.Contains(fixture.Audit.Entries, entry =>
            entry.Action == AuditActions.InventoryAttachmentRenew
        );
    }

    [Fact]
    public async Task RenewOnAReadyFileIsAConflict()
    {
        M fixture = new();
        await fixture.SeedAsync();

        Result<UploadSpareAttachmentResponse> renewed =
            await fixture.Api.RenewUploadAsync(
                F.Editor,
                fixture.Ref(M.ReadyId),
                M.None
            );

        Assert.Equal(ErrorKind.Conflict, renewed.Error?.Kind);
    }

    // ---- Reading ----

    [Fact]
    public async Task APendingFileIsNeverReadable()
    {
        M fixture = new();
        await fixture.SeedAsync();

        foreach (
            NashaApi.Helpers.NashaPrincipal caller in new[]
            {
                F.Crew,
                F.Editor,
                F.Owner,
            }
        )
        {
            Result<AttachmentReadResponse> read =
                await fixture.Api.GetAttachmentReadAsync(
                    caller,
                    fixture.Ref(M.PendingId),
                    M.None
                );
            Assert.Equal(ErrorKind.NotFound, read.Error?.Kind);
        }
    }

    [Fact]
    public async Task ALinkReadsAsItsOwnAddressAndCanBeDeleted()
    {
        M fixture = new();
        Spare spare = await fixture.SeedAsync();
        const string linkId = "dddddddd000040008000000000000001";
        NoteAttachment link = new(
            linkId,
            NoteAttachmentKind.Link,
            string.Empty,
            string.Empty,
            0,
            false,
            NoteAttachmentStatus.Ready
        )
        {
            Url = "https://example.com/manual",
            Title = "Manual",
        };
        await fixture.Store.UpdateAsync(
            spare.VesselId,
            spare.Id,
            current =>
                current with
                {
                    Attachments = [.. current.Attachments, link],
                },
            M.None
        );

        Result<AttachmentReadResponse> read =
            await fixture.Api.GetAttachmentReadAsync(
                F.Editor,
                fixture.Ref(linkId),
                M.None
            );
        Result<SpareResponse> deleted = await fixture.Api.DeleteAttachmentAsync(
            F.Editor,
            fixture.Ref(linkId),
            M.None
        );

        Assert.Equal(link.Url, read.Value.Url);
        Assert.Null(read.Value.ExpiresAt);
        Assert.True(deleted.IsSuccess, deleted.ToString());
        Assert.DoesNotContain((await fixture.StoredAsync()).Attachments, file =>
            file.Id == linkId
        );
    }

    // ---- Money ----

    [Fact]
    public async Task AReceiptIsReadableByMoneyReadersOnly()
    {
        M fixture = new();
        await fixture.SeedAsync();

        Dictionary<LogbookCaller, ErrorKind?> outcome = [];
        foreach (
            LogbookCaller caller in new[]
            {
                LogbookCaller.Lookout,
                LogbookCaller.Crew,
                LogbookCaller.Editor,
                LogbookCaller.Owner,
            }
        )
        {
            outcome[caller] = (
                await fixture.Api.GetAttachmentReadAsync(
                    F.As(caller),
                    fixture.Ref(M.ReceiptId),
                    M.None
                )
            )
                .Error
                ?.Kind;
        }

        Assert.Equal(ErrorKind.NotFound, outcome[LogbookCaller.Lookout]);
        Assert.Equal(ErrorKind.NotFound, outcome[LogbookCaller.Crew]);
        Assert.Null(outcome[LogbookCaller.Editor]);
        Assert.Null(outcome[LogbookCaller.Owner]);
    }

    [Fact]
    public async Task APhotoIsReadableByCrewAndLookout()
    {
        M fixture = new();
        await fixture.SeedAsync();

        foreach (
            LogbookCaller caller in new[]
            {
                LogbookCaller.Lookout,
                LogbookCaller.Crew,
            }
        )
        {
            Result<AttachmentReadResponse> read =
                await fixture.Api.GetAttachmentReadAsync(
                    F.As(caller),
                    fixture.Ref(M.ReadyId),
                    M.None
                );
            Assert.True(read.IsSuccess, $"{caller}: {read}");
        }
    }

    [Fact]
    public async Task AMoneyUploadFromSomeoneWhoCannotEditMoneyIsAFourHundred()
    {
        M fixture = new();
        await fixture.SeedAsync();

        // Crew and Lookout are refused earlier (404); the Money check itself
        // is the note's rule.
        Result money = LogbookRules.CheckMoneyEdit(
            true,
            new HashSet<Role> { Role.Crew }
        );
        Result<UploadSpareAttachmentResponse> crew =
            await fixture.Api.RequestUploadAsync(
                F.Crew,
                new UploadSpareAttachmentCommand(
                    Vessels.Nasha,
                    M.SpareId,
                    M.PdfRequest(isMoney: true)
                ),
                M.None
            );

        Assert.Equal(ErrorKind.Validation, money.Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, crew.Error?.Kind);
        Assert.Equal(3, (await fixture.StoredAsync()).Attachments.Count);
    }

    [Fact]
    public async Task AnEditorCanAddAReceipt()
    {
        M fixture = new();
        await fixture.SeedAsync();

        UploadSpareAttachmentResponse requested = await fixture.RequestAsync(
            M.PdfRequest(isMoney: true)
        );

        Assert.True(requested.Attachment.IsMoney);
        Assert.True(
            (await fixture.StoredAsync())
                .Attachments.Single(file => file.Id == requested.Attachment.Id)
                .IsMoney
        );
    }

    // ---- Capture and caption ----

    [Fact]
    public async Task CaptureIsKeptForAnEditorAndNamedNeverValuedInTheAudit()
    {
        M fixture = new();
        await fixture.SeedAsync();

        UploadSpareAttachmentResponse requested = await fixture.RequestAsync(
            M.PhotoRequest() with
            {
                Caption = "Chuck and case",
                Capture = _capture,
            }
        );

        Assert.Equal(_capture, requested.Attachment.Capture);
        NoteAttachment stored = (
            await fixture.StoredAsync()
        ).Attachments.Single(file => file.Id == requested.Attachment.Id);
        Assert.Equal(_capture, stored.Capture);
        Assert.Equal("Chuck and case", stored.Caption);
        AuditEntry entry = fixture.Audit.Entries.Single();
        Assert.Equal(
            ["attachments", "caption", "capture"],
            entry.ChangedFields
        );
        Assert.DoesNotContain(entry.ChangedFields, field =>
            field.Contains("Chuck", StringComparison.Ordinal)
            || field.Contains("26.9", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task CaptureIsNulledInTheAnswerToCrewAndKeptForAnEditor()
    {
        M fixture = new();
        Spare spare = await fixture.SeedAsync();
        await fixture.Store.UpdateAsync(
            spare.VesselId,
            spare.Id,
            current =>
                current with
                {
                    Attachments =
                    [
                        .. current.Attachments.Select(file =>
                            file.Id == M.ReadyId
                                ? file with
                                {
                                    Capture = _capture,
                                }
                                : file
                        ),
                    ],
                },
            M.None
        );

        SpareResponse? asCrew = await ItemAsync(fixture, F.Crew);
        SpareResponse? asEditor = await ItemAsync(fixture, F.Editor);

        Assert.Null(
            asCrew
                ?.Attachments.SingleOrDefault(file => file.Id == M.ReadyId)
                ?.Capture
        );
        Assert.Equal(
            _capture,
            asEditor
                ?.Attachments.SingleOrDefault(file => file.Id == M.ReadyId)
                ?.Capture
        );
        Assert.DoesNotContain(asCrew?.Attachments ?? [], file =>
            file.Id == M.ReceiptId
        );
        Assert.Contains(asEditor?.Attachments ?? [], file =>
            file.Id == M.ReceiptId
        );
    }

    private static async Task<SpareResponse?> ItemAsync(
        M fixture,
        NashaApi.Helpers.NashaPrincipal caller
    )
    {
        Result<InventoryResponse> list = await fixture.Inventory.ListAsync(
            caller,
            Vessels.Nasha,
            null,
            null,
            null,
            M.None
        );
        return list.Value.Items.SingleOrDefault(item => item.Id == M.SpareId);
    }

    // ---- Limits ----

    [Fact]
    public async Task APhotoOverTheLimitAndAWrongTypeAreRefusedBeforeASlotIsIssued()
    {
        M fixture = new();
        await fixture.SeedAsync();

        Result<UploadSpareAttachmentResponse> tooBig =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadSpareAttachmentCommand(
                    Vessels.Nasha,
                    M.SpareId,
                    M.PhotoRequest(fixture.MediaSettings.MaxPhotoBytes + 1)
                ),
                M.None
            );
        Result<UploadSpareAttachmentResponse> wrongType =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadSpareAttachmentCommand(
                    Vessels.Nasha,
                    M.SpareId,
                    M.PhotoRequest() with
                    {
                        ContentType = "image/gif",
                    }
                ),
                M.None
            );

        Assert.Equal(ErrorKind.Validation, tooBig.Error?.Kind);
        Assert.Contains("sizeBytes", tooBig.Error!.FieldErrors!.Keys);
        Assert.Equal(ErrorKind.Validation, wrongType.Error?.Kind);
        Assert.Contains("contentType", wrongType.Error!.FieldErrors!.Keys);
        Assert.Equal(3, (await fixture.StoredAsync()).Attachments.Count);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AnItemHoldsAtMostTheNotesNumberOfAttachments()
    {
        M fixture = new();
        Spare spare = await fixture.SeedAsync();
        List<NoteAttachment> full = [];
        for (
            int attachmentIdx = 0;
            attachmentIdx < LogbookLimits.MaxAttachmentsPerNote;
            attachmentIdx++
        )
        {
            full.Add(
                M.Attachment(
                    LogbookIds.NewId(),
                    NoteAttachmentStatus.Ready,
                    isMoney: false
                )
            );
        }

        await fixture.Store.UpdateAsync(
            spare.VesselId,
            spare.Id,
            current => current with { Attachments = full },
            M.None
        );

        Result<UploadSpareAttachmentResponse> refused =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadSpareAttachmentCommand(
                    Vessels.Nasha,
                    M.SpareId,
                    M.PhotoRequest()
                ),
                M.None
            );

        Assert.Equal(ErrorKind.Validation, refused.Error?.Kind);
        Assert.Equal(
            LogbookLimits.MaxAttachmentsPerNote,
            (await fixture.StoredAsync()).Attachments.Count
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AMissingBodyIsAValidationError()
    {
        M fixture = new();
        await fixture.SeedAsync();

        Result<UploadSpareAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadSpareAttachmentCommand(
                    Vessels.Nasha,
                    M.SpareId,
                    null!
                ),
                M.None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
    }
}
