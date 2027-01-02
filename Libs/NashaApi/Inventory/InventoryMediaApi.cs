/*
 * Module Name
 *
 *      InventoryMediaApi.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 3
 *      docs/architecture/inventory/inventory.md section 5
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      The routes for an item's files, photos and links: the note's add,
 *      complete, read, caption or title change and delete, with an inventory item as the owner. The item is
 *      rewritten through IInventoryStore.UpdateAsync (last write wins); the
 *      blob is named by the server and every blob or audit step happens once,
 *      after the update succeeded. Every refusal is a 404.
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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Logbook;

namespace NashaApi.Apis;

public sealed partial class InventoryMediaApi(
    InventoryApi inventoryApi,
    IInventoryStore store,
    IMediaStore media,
    IAuditLog auditLog,
    RoleGuard roleGuard,
    IOptionsMonitor<MediaOptions> mediaOptions,
    TimeProvider timeProvider,
    ILogger<InventoryMediaApi> logger
)
{
    private const string SpareTarget = "spare";

    private const string AttachmentsField = "attachments";

    // Same bound as the logbook's audit append.
    private static readonly TimeSpan _auditTimeout = TimeSpan.FromSeconds(30);

    public async Task<Result<UploadSpareAttachmentResponse>> RequestUploadAsync(
        NashaPrincipal principal,
        UploadSpareAttachmentCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            command.VesselId,
            [command.SpareId],
            edit: true
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (command.Request is not { } request)
        {
            return Error.Validation("The request needs a body.");
        }

        IReadOnlySet<Role> roles = access.Value;
        if (LinkAttachments.IsLinkRequest(request))
        {
            return await AddLinkAsync(
                principal,
                command,
                request,
                roles,
                cancellationToken
            );
        }

        Result notFile = LinkAttachments.CheckFile(request);
        if (notFile.IsFailure)
        {
            return notFile.Error;
        }

        Result money = LogbookRules.CheckMoneyEdit(request.IsMoney, roles);
        if (money.IsFailure)
        {
            return money.Error;
        }

        AttachmentCapture? capture = NoteMedia.Normalise(request.Capture);
        if (capture is not null && !NoteMedia.CanSeeCapture(roles))
        {
            return Error.Validation(
                "capture",
                "Only an Editor or the Owner can record where and when a photo was taken."
            );
        }

        string? caption = string.IsNullOrEmpty(request.Caption?.Trim())
            ? null
            : request.Caption.Trim();
        Result valid = NoteMedia.ValidateUpload(
            new NoteUploadInput(
                request.Kind,
                request.FileName?.Trim(),
                request.ContentType,
                request.SizeBytes
            )
            {
                Caption = caption,
                Capture = capture,
            },
            mediaOptions.CurrentValue.Limits
        );
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        NoteAttachment attachment = new(
            LogbookIds.NewId(),
            request.Kind,
            request.FileName!.Trim(),
            request.ContentType!.ToLowerInvariant(),
            request.SizeBytes,
            request.IsMoney,
            NoteAttachmentStatus.Pending
        )
        {
            Caption = caption,
            Capture = capture,
            RequestedAt = now,
        };
        Result<Spare> added = await store.UpdateAsync(
            command.VesselId,
            command.SpareId,
            current =>
                WithAttachments(current, [.. current.Attachments, attachment]),
            cancellationToken
        );
        if (added.IsFailure)
        {
            return added.Error;
        }

        // Audited before the blob step: a blob failure still propagates.
        await AppendAuditAsync(
            command.VesselId,
            principal,
            AuditActions.InventoryAttachmentAdd,
            command.SpareId,
            Present([
                AttachmentsField,
                caption is null ? null : "caption",
                capture is null ? null : "capture",
            ])
        );
        MediaGrant grant = await media.GrantUploadAsync(
            InventoryMedia.BlobName(
                command.VesselId,
                command.SpareId,
                attachment.Id
            ),
            cancellationToken
        );
        LogUploadRequested(
            logger,
            attachment.Id,
            command.SpareId,
            attachment.Kind,
            attachment.SizeBytes
        );
        return new UploadSpareAttachmentResponse(
            LogbookApi.ToResponse(attachment, roles),
            ToGrantResponse(grant, attachment)
        );
    }

    // A link is stored Ready at once, with an id made once for its life.
    private async Task<Result<UploadSpareAttachmentResponse>> AddLinkAsync(
        NashaPrincipal principal,
        UploadSpareAttachmentCommand command,
        UploadAttachmentRequest request,
        IReadOnlySet<Role> roles,
        CancellationToken cancellationToken
    )
    {
        Result<NoteAttachment> built = LinkAttachments.Build(request);
        if (built.IsFailure)
        {
            return built.Error;
        }

        NoteAttachment link = built.Value;
        Result<Spare> added = await store.UpdateAsync(
            command.VesselId,
            command.SpareId,
            current => WithAttachments(current, [.. current.Attachments, link]),
            cancellationToken
        );
        if (added.IsFailure)
        {
            return added.Error;
        }

        await AppendAuditAsync(
            command.VesselId,
            principal,
            AuditActions.InventoryAttachmentAdd,
            command.SpareId,
            Present([AttachmentsField, link.Title is null ? null : "title"])
        );
        LogLinkAdded(logger, link.Id, command.SpareId, link.Kind);
        return new UploadSpareAttachmentResponse(
            LogbookApi.ToResponse(link, roles),
            null
        );
    }

    // A file's caption or a link's title; nothing else about it changes.
    public async Task<Result<SpareResponse>> UpdateAttachmentAsync(
        NashaPrincipal principal,
        UpdateSpareAttachmentCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        SpareAttachmentRef target = command.Target;
        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            target.VesselId,
            [target.SpareId, target.AttachmentId],
            edit: true
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (command.Request is not { } request)
        {
            return Error.Validation("The request needs a body.");
        }

        IReadOnlySet<Role> roles = access.Value;
        Result<Spare> changed = await store.UpdateAsync(
            target.VesselId,
            target.SpareId,
            current =>
                ReplaceFile(
                    current,
                    target.AttachmentId,
                    roles,
                    file => LinkAttachments.ApplyText(file, request),
                    allowLink: true
                ),
            cancellationToken
        );
        if (changed.IsFailure)
        {
            return changed.Error;
        }

        await AppendAuditAsync(
            target.VesselId,
            principal,
            AuditActions.InventoryAttachmentUpdate,
            target.SpareId,
            [AttachmentsField]
        );
        return await inventoryApi.ToResponseAsync(
            changed.Value,
            roles,
            cancellationToken
        );
    }

    // The first link has expired and the file is still Pending: a fresh one,
    // and the clock for cleaning it starts again.
    public async Task<Result<UploadSpareAttachmentResponse>> RenewUploadAsync(
        NashaPrincipal principal,
        SpareAttachmentRef target,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);

        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            target.VesselId,
            [target.SpareId, target.AttachmentId],
            edit: true
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        IReadOnlySet<Role> roles = access.Value;
        DateTimeOffset now = timeProvider.GetUtcNow();
        Result<Spare> renewed = await store.UpdateAsync(
            target.VesselId,
            target.SpareId,
            current =>
                ReplaceFile(current, target.AttachmentId, roles, file =>
                    file.Status == NoteAttachmentStatus.Pending
                        ? file with
                        {
                            RequestedAt = now,
                        }
                        : Error.Conflict("The file is already uploaded.")
                ),
            cancellationToken
        );
        if (renewed.IsFailure)
        {
            return renewed.Error;
        }

        NoteAttachment file = renewed.Value.Attachments.First(candidate =>
            candidate.Id == target.AttachmentId
        );
        await AppendAuditAsync(
            target.VesselId,
            principal,
            AuditActions.InventoryAttachmentRenew,
            target.SpareId,
            [AttachmentsField]
        );
        MediaGrant grant = await media.GrantUploadAsync(
            InventoryMedia.BlobName(target.VesselId, target.SpareId, file.Id),
            cancellationToken
        );
        return new UploadSpareAttachmentResponse(
            LogbookApi.ToResponse(file, roles),
            ToGrantResponse(grant, file)
        );
    }

    // The blob must exist, be the size announced and begin with the right magic
    // number; anything else deletes the blob and the attachment.
    public async Task<Result<SpareResponse>> CompleteUploadAsync(
        NashaPrincipal principal,
        SpareAttachmentRef target,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);

        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            target.VesselId,
            [target.SpareId, target.AttachmentId],
            edit: true
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        IReadOnlySet<Role> roles = access.Value;
        Result<(Spare Spare, NoteAttachment File)> found = await FindFileAsync(
            target,
            roles,
            cancellationToken
        );
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Spare? spare, NoteAttachment? file) = found.Value;
        if (file.Status == NoteAttachmentStatus.Ready)
        {
            return await inventoryApi.ToResponseAsync(
                spare,
                roles,
                cancellationToken
            );
        }

        string blobName = InventoryMedia.BlobName(
            target.VesselId,
            target.SpareId,
            file.Id
        );
        MediaBlobInfo? info = await media.GetInfoAsync(
            blobName,
            cancellationToken
        );
        if (info is null)
        {
            return Error.Validation(
                AttachmentsField,
                "The file hasn't been uploaded yet."
            );
        }

        string? problem = await CheckUploadedAsync(
            blobName,
            file,
            info,
            cancellationToken
        );
        if (problem is not null)
        {
            LogVerifyFailed(logger, file.Id, target.SpareId, file.Kind);
            await media.DeleteAsync(blobName, cancellationToken);
            Result<Spare> removed = await store.UpdateAsync(
                target.VesselId,
                target.SpareId,
                current => WithoutFile(current, file.Id),
                cancellationToken
            );
            if (removed.IsFailure && removed.Error.Kind != ErrorKind.NotFound)
            {
                return removed.Error;
            }

            await AppendAuditAsync(
                target.VesselId,
                principal,
                AuditActions.InventoryAttachmentRemove,
                target.SpareId,
                [AttachmentsField]
            );
            return Error.Validation(AttachmentsField, problem);
        }

        Result<Spare> ready = await store.UpdateAsync(
            target.VesselId,
            target.SpareId,
            current =>
                ReplaceFile(current, file.Id, roles, stored =>
                    stored with
                    {
                        Status = NoteAttachmentStatus.Ready,
                    }
                ),
            cancellationToken
        );
        if (ready.IsFailure)
        {
            return ready.Error;
        }

        LogUploadVerified(logger, file.Id, target.SpareId, info.SizeBytes);
        await AppendAuditAsync(
            target.VesselId,
            principal,
            AuditActions.InventoryAttachmentReady,
            target.SpareId,
            [AttachmentsField]
        );
        return await inventoryApi.ToResponseAsync(
            ready.Value,
            roles,
            cancellationToken
        );
    }

    // After the area and Money checks; a Pending file or a receipt the caller
    // can't read is a plain 404; a link answers with its own address.
    public async Task<Result<AttachmentReadResponse>> GetAttachmentReadAsync(
        NashaPrincipal principal,
        SpareAttachmentRef target,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);

        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            target.VesselId,
            [target.SpareId, target.AttachmentId],
            edit: false
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<(Spare Spare, NoteAttachment File)> found = await FindFileAsync(
            target,
            access.Value,
            cancellationToken,
            allowLink: true
        );
        if (found.IsFailure)
        {
            return found.Error;
        }

        NoteAttachment file = found.Value.File;
        if (NoteLinks.IsLink(file.Kind))
        {
            return new AttachmentReadResponse(file.Url!, null);
        }

        if (file.Status != NoteAttachmentStatus.Ready)
        {
            return AttachmentNotFound();
        }

        MediaGrant grant = await media.GrantReadAsync(
            new MediaReadRequest(
                InventoryMedia.BlobName(
                    target.VesselId,
                    target.SpareId,
                    file.Id
                ),
                file.ContentType,
                file.FileName
            ),
            cancellationToken
        );
        return new AttachmentReadResponse(grant.Url, grant.ExpiresAt);
    }

    public async Task<Result<SpareResponse>> DeleteAttachmentAsync(
        NashaPrincipal principal,
        SpareAttachmentRef target,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);

        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            target.VesselId,
            [target.SpareId, target.AttachmentId],
            edit: true
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        IReadOnlySet<Role> roles = access.Value;
        bool isLink = false;
        Result<Spare> removed = await store.UpdateAsync(
            target.VesselId,
            target.SpareId,
            current =>
            {
                NoteAttachment? found = VisibleFile(
                    current,
                    target.AttachmentId,
                    roles,
                    allowLink: true
                );
                isLink = found is not null && NoteLinks.IsLink(found.Kind);
                return found is null
                    ? AttachmentNotFound()
                    : WithoutFile(current, target.AttachmentId);
            },
            cancellationToken
        );
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        // Audited before the blob step: a blob failure still propagates.
        await AppendAuditAsync(
            target.VesselId,
            principal,
            AuditActions.InventoryAttachmentRemove,
            target.SpareId,
            [AttachmentsField]
        );
        if (!isLink)
        {
            await media.DeleteAsync(
                InventoryMedia.BlobName(
                    target.VesselId,
                    target.SpareId,
                    target.AttachmentId
                ),
                cancellationToken
            );
        }

        LogAttachmentRemoved(logger, target.AttachmentId, target.SpareId);
        return await inventoryApi.ToResponseAsync(
            removed.Value,
            roles,
            cancellationToken
        );
    }

    // Vessel and Logbook area (a refusal is a 404, signed in or not), then
    // ids that could exist.
    private Result<IReadOnlySet<Role>> Authorize(
        NashaPrincipal principal,
        string vesselId,
        string[] ids,
        bool edit
    )
    {
        Result access = inventoryApi.CheckAccess(principal, vesselId, edit);
        if (access.IsFailure)
        {
            return access.Error;
        }

        return ids.All(InventoryMedia.IsId)
            ? Result.Success(roleGuard.GetEffectiveRoles(principal))
            : Error.NotFound("It was not found.");
    }

    // One of the item's files among those this caller may see (a receipt is
    // Money-area); a link only when allowLink is set.
    private async Task<
        Result<(Spare Spare, NoteAttachment File)>
    > FindFileAsync(
        SpareAttachmentRef target,
        IReadOnlySet<Role> roles,
        CancellationToken cancellationToken,
        bool allowLink = false
    )
    {
        IReadOnlyList<Spare> spares = await store.ListAsync(
            target.VesselId,
            cancellationToken
        );
        Spare? spare = spares.FirstOrDefault(candidate =>
            candidate.Id == target.SpareId
        );
        NoteAttachment? file = spare is null
            ? null
            : VisibleFile(spare, target.AttachmentId, roles, allowLink);
        return spare is null || file is null
            ? AttachmentNotFound()
            : (spare, file);
    }

    private static NoteAttachment? VisibleFile(
        Spare spare,
        string attachmentId,
        IReadOnlySet<Role> roles,
        bool allowLink = false
    ) =>
        spare.Attachments.FirstOrDefault(attachment =>
            attachment.Id == attachmentId
            && (allowLink || !NoteLinks.IsLink(attachment.Kind))
            && (!attachment.IsMoney || AreaRules.CanRead(roles, Area.Money))
        );

    // Null when the stored file is what was announced.
    private async Task<string?> CheckUploadedAsync(
        string blobName,
        NoteAttachment file,
        MediaBlobInfo info,
        CancellationToken cancellationToken
    )
    {
        if (info.SizeBytes != file.SizeBytes)
        {
            return "The uploaded file isn't the size it was announced as.";
        }

        byte[] head = await media.ReadHeadAsync(
            blobName,
            MediaFiles.HeadBytes,
            cancellationToken
        );
        return MediaFiles.SignatureMatches(file.ContentType, head) ? null
            : file.Kind == NoteAttachmentKind.Photo
                ? "The file isn't a genuine JPEG or WebP photo."
            : "The file isn't a genuine PDF.";
    }

    // The item's stamp is left alone: adding a photo isn't editing the item.
    private static Result<Spare> WithAttachments(
        Spare spare,
        IReadOnlyList<NoteAttachment> attachments
    )
    {
        Result valid = LogbookRules.ValidateAttachments(attachments);
        return valid.IsFailure
            ? valid.Error
            : spare with
            {
                Attachments = attachments,
            };
    }

    private static Result<Spare> WithoutFile(
        Spare spare,
        string attachmentId
    ) =>
        spare.Attachments.Any(attachment => attachment.Id == attachmentId)
            ? spare with
            {
                Attachments =
                [
                    .. spare.Attachments.Where(attachment =>
                        attachment.Id != attachmentId
                    ),
                ],
            }
            : AttachmentNotFound();

    private static Result<Spare> ReplaceFile(
        Spare spare,
        string attachmentId,
        IReadOnlySet<Role> roles,
        Func<NoteAttachment, Result<NoteAttachment>> change,
        bool allowLink = false
    )
    {
        NoteAttachment? current = VisibleFile(
            spare,
            attachmentId,
            roles,
            allowLink
        );
        if (current is null)
        {
            return AttachmentNotFound();
        }

        Result<NoteAttachment> changed = change(current);
        return changed.IsFailure
            ? changed.Error
            : WithAttachments(
                spare,
                [
                    .. spare.Attachments.Select(attachment =>
                        attachment.Id == attachmentId
                            ? changed.Value
                            : attachment
                    ),
                ]
            );
    }

    private UploadGrantResponse ToGrantResponse(
        MediaGrant grant,
        NoteAttachment file
    ) =>
        LogbookApi.ToResponse(
            grant,
            file,
            media.SupportsBlockUpload,
            mediaOptions.CurrentValue.BlockSizeBytes
        );

    // Field names only, never a caption or a place.
    private static List<string> Present(IEnumerable<string?> names) =>
        [.. names.OfType<string>()];

    private static Error AttachmentNotFound() =>
        Error.NotFound("The attachment was not found.");

    // The write has happened, so an entry that can't be written fails the
    // request (a 500) and is never swallowed. Not the request's token.
    private async Task AppendAuditAsync(
        string vesselId,
        NashaPrincipal principal,
        string action,
        string spareId,
        IReadOnlyList<string> fields
    )
    {
        using CancellationTokenSource timeout = new(
            _auditTimeout,
            timeProvider
        );
        await auditLog.AppendAsync(
            new AuditEntry(
                timeProvider.GetUtcNow(),
                principal.User?.Value
                    ?? throw new InvalidOperationException(
                        "A write reached the store without a signed-in actor."
                    ),
                vesselId,
                action,
                SpareTarget,
                spareId,
                fields
            ),
            timeout.Token
        );
    }

    // Ids, kinds and sizes only, never a file name, caption, link or SAS.
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "UploadRequested attachment {AttachmentId} on item {SpareId}: kind {Kind}, {SizeBytes} bytes"
    )]
    private static partial void LogUploadRequested(
        ILogger logger,
        string attachmentId,
        string spareId,
        NoteAttachmentKind kind,
        long sizeBytes
    );

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "LinkAdded attachment {AttachmentId} on item {SpareId}: kind {Kind}"
    )]
    private static partial void LogLinkAdded(
        ILogger logger,
        string attachmentId,
        string spareId,
        NoteAttachmentKind kind
    );

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "UploadVerifyFailed attachment {AttachmentId} on item {SpareId}: kind {Kind}; blob and attachment removed"
    )]
    private static partial void LogVerifyFailed(
        ILogger logger,
        string attachmentId,
        string spareId,
        NoteAttachmentKind kind
    );

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "UploadVerified attachment {AttachmentId} on item {SpareId}: {ActualBytes} bytes"
    )]
    private static partial void LogUploadVerified(
        ILogger logger,
        string attachmentId,
        string spareId,
        long actualBytes
    );

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "AttachmentRemoved {AttachmentId} on item {SpareId}"
    )]
    private static partial void LogAttachmentRemoved(
        ILogger logger,
        string attachmentId,
        string spareId
    );
}
