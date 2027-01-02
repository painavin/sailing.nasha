/*
 * Module Name
 *
 *      InventoryLinkFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *
 * Abstract
 *
 *      A link on an inventory item goes through the attachment route like a
 *      file: Ready at once, a stable id, its own address on read, a title
 *      change, the shared limit, the roles, the audit, and an item update that
 *      leaves attachments alone.
 *
 * Author
 *
 *      Navin Pai
 *
 */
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

public class InventoryLinkFacts
{
    private static UploadAttachmentRequest LinkRequest(
        string url = "https://example.com/manual",
        string? title = "Manual"
    ) => new(NoteAttachmentKind.Link) { Url = url, Title = title };

    [Fact]
    public async Task ALinkIsReadyAtOnceWithNoUploadAndAuditedOnce()
    {
        M fixture = new();
        await fixture.SeedAsync();

        UploadSpareAttachmentResponse added = await fixture.RequestAsync(
            LinkRequest()
        );

        Assert.Null(added.Upload);
        Assert.Equal(NoteAttachmentStatus.Ready, added.Attachment.Status);
        Assert.Equal("Manual", added.Attachment.Title);
        Assert.Contains((await fixture.StoredAsync()).Attachments, file =>
            file.Id == added.Attachment.Id
        );
        AuditEntry entry = Assert.Single(fixture.Audit.Entries);
        Assert.Equal(AuditActions.InventoryAttachmentAdd, entry.Action);
    }

    [Fact]
    public async Task AYouTubeAddressGetsItsVideoId()
    {
        M fixture = new();
        await fixture.SeedAsync();

        UploadSpareAttachmentResponse added = await fixture.RequestAsync(
            LinkRequest("https://youtu.be/dQw4w9WgXcQ")
        );

        Assert.Equal(NoteAttachmentKind.YouTube, added.Attachment.Kind);
        Assert.Equal("dQw4w9WgXcQ", added.Attachment.VideoId);
    }

    [Fact]
    public async Task TheReadRouteAnswersWithTheOwnAddressAndNoExpiry()
    {
        M fixture = new();
        await fixture.SeedAsync();
        UploadSpareAttachmentResponse added = await fixture.RequestAsync(
            LinkRequest()
        );

        AttachmentReadResponse read = (
            await fixture.Api.GetAttachmentReadAsync(
                F.Crew,
                fixture.Ref(added.Attachment.Id),
                M.None
            )
        ).Value;

        Assert.Equal("https://example.com/manual", read.Url);
        Assert.Null(read.ExpiresAt);
    }

    [Fact]
    public async Task ATitleIsChangedAndTheIdStaysThroughAnItemUpdate()
    {
        M fixture = new();
        Spare spare = await fixture.SeedAsync();
        UploadSpareAttachmentResponse added = await fixture.RequestAsync(
            LinkRequest()
        );

        SpareResponse renamed = (
            await fixture.Api.UpdateAttachmentAsync(
                F.Editor,
                new UpdateSpareAttachmentCommand(
                    fixture.Ref(added.Attachment.Id),
                    new UpdateAttachmentRequest { Title = " Guide " }
                ),
                M.None
            )
        ).Value;
        await fixture.Inventory.UpdateAsync(
            F.Editor,
            Vessels.Nasha,
            spare.Id,
            new UpdateSpareRequest(spare.Name, spare.Category, spare.Minimum),
            M.None
        );

        Assert.Equal(
            "Guide",
            renamed.Attachments.Single(a => a.Id == added.Attachment.Id).Title
        );
        NoteAttachment kept = (await fixture.StoredAsync()).Attachments.Single(
            file => file.Id == added.Attachment.Id
        );
        Assert.Equal("Guide", kept.Title);
        Assert.Equal(4, (await fixture.StoredAsync()).Attachments.Count);
        Assert.Contains(fixture.Audit.Entries, entry =>
            entry.Action == AuditActions.InventoryAttachmentUpdate
        );
    }

    [Fact]
    public async Task AFileFieldSentWithALinkIsRefused()
    {
        M fixture = new();
        await fixture.SeedAsync();

        Result<UploadSpareAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadSpareAttachmentCommand(
                    Vessels.Nasha,
                    M.SpareId,
                    LinkRequest() with
                    {
                        FileName = "a.jpg",
                        SizeBytes = 5,
                    }
                ),
                M.None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("fileName", result.Error!.FieldErrors!.Keys);
        Assert.Contains("sizeBytes", result.Error.FieldErrors.Keys);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task ABadAddressIsRefusedAndNothingIsStored()
    {
        M fixture = new();
        await fixture.SeedAsync();

        Result<UploadSpareAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadSpareAttachmentCommand(
                    Vessels.Nasha,
                    M.SpareId,
                    LinkRequest("http://example.com")
                ),
                M.None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("url", result.Error!.FieldErrors!.Keys);
        Assert.Equal(3, (await fixture.StoredAsync()).Attachments.Count);
    }

    [Theory]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    public async Task ACallerBelowEditorCannotAddALink(LogbookCaller caller)
    {
        M fixture = new();
        await fixture.SeedAsync();

        Result<UploadSpareAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.As(caller),
                new UploadSpareAttachmentCommand(
                    Vessels.Nasha,
                    M.SpareId,
                    LinkRequest()
                ),
                M.None
            );

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task ALinkCountsAgainstTheLimitSharedWithFiles()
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
                        .. Enumerable
                            .Range(0, LogbookLimits.MaxAttachmentsPerNote)
                            .Select(fileIdx =>
                                M.Attachment(
                                    LogbookIds.NewId(),
                                    NoteAttachmentStatus.Ready,
                                    isMoney: false
                                )
                            ),
                    ],
                },
            M.None
        );

        Result<UploadSpareAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadSpareAttachmentCommand(
                    Vessels.Nasha,
                    M.SpareId,
                    LinkRequest()
                ),
                M.None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
    }
}
