/*
 * Module Name
 *
 *      LogbookApi.Media.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/tracking/gps-fix-privacy.md section 1
 *      docs/architecture/logbook/logbook.md section 4
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      Files, photos and links on project notes: add one (a file asks for an
 *      upload slot and is completed after the browser's upload), read, change
 *      its caption or title, and delete. The browser talks to blob
 *      storage directly through links this API hands out after its role checks;
 *      the server names the blob, never the caller. Capture data (where and
 *      when a photo was taken) is Owner and Editor only.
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
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;

namespace NashaApi.Apis;

public sealed partial class LogbookApi
{
    // Many photos at once means several writers on one note; each retries on a
    // lost race before giving up with a 412.
    [FixedLimit(
        FixedLimitArea.Retries,
        "Tries to save a note when several photos upload at once and race",
        "attempts"
    )]
    private const int MutationAttempts = 8;

    public async Task<Result<UploadAttachmentResponse>> RequestUploadAsync(
        NashaPrincipal principal,
        UploadAttachmentCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        NoteRef target = command.Note;
        Result<IReadOnlySet<Role>> access = AuthorizeIds(
            principal,
            target.VesselId,
            [target.ProjectId, target.NoteId]
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (command.Request is not { } request)
        {
            return MissingBody();
        }

        IReadOnlySet<Role> roles = access.Value;
        if (LinkAttachments.IsLinkRequest(request))
        {
            return await AddLinkAsync(
                principal,
                target,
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

        // Defence in depth; today only Editor and Owner reach this far.
        AttachmentCapture? capture = NoteMedia.Normalise(request.Capture);
        if (capture is not null && !NoteMedia.CanSeeCapture(roles))
        {
            return Error.Validation(
                "capture",
                "Only an Editor or the Owner can record where and when a photo was taken."
            );
        }

        string? caption = EmptyToNull(request.Caption?.Trim());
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
        Result<Versioned<ProjectNote>> added = await MutateNoteAsync(
            target,
            note =>
                WithAttachments(note, [.. note.Attachments ?? [], attachment]),
            cancellationToken
        );
        if (added.IsFailure)
        {
            return added.Error;
        }

        Versioned<ProjectNote> stored = added.Value;
        MediaGrant grant = await media.GrantUploadAsync(
            NoteMedia.BlobName(
                stored.Value.VesselId,
                stored.Value.Id,
                attachment.Id
            ),
            cancellationToken
        );
        LogUploadRequested(
            logger,
            attachment.Id,
            stored.Value.Id,
            attachment.Kind,
            attachment.ContentType,
            attachment.SizeBytes,
            BlockCountOf(attachment.SizeBytes),
            attachment.IsMoney,
            stored.Value.Attachments.Count
        );
        LogGrantIssued(logger, "write", attachment.Id, grant.ExpiresAt - now);
        await AppendAuditAsync(
            new AuditEntry(
                now,
                Actor(principal),
                target.VesselId,
                AuditActions.NoteAttachmentAdd,
                NoteTarget,
                stored.Value.Id,
                Present([
                    "attachments",
                    caption is null ? null : "caption",
                    capture is null ? null : "capture",
                ])
            )
            {
                ParentId = target.ProjectId,
            }
        );
        return new UploadAttachmentResponse(
            ToResponse(attachment, roles),
            ToResponse(grant, attachment),
            stored.ETag
        );
    }

    // A link is stored Ready at once, with an id made once for its life.
    private async Task<Result<UploadAttachmentResponse>> AddLinkAsync(
        NashaPrincipal principal,
        NoteRef target,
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
        Result<Versioned<ProjectNote>> added = await MutateNoteAsync(
            target,
            note => WithAttachments(note, [.. note.Attachments ?? [], link]),
            cancellationToken
        );
        if (added.IsFailure)
        {
            return added.Error;
        }

        Versioned<ProjectNote> stored = added.Value;
        LogLinkAdded(
            logger,
            link.Id,
            stored.Value.Id,
            link.Kind,
            stored.Value.Attachments.Count
        );
        await AppendAuditAsync(
            new AuditEntry(
                timeProvider.GetUtcNow(),
                Actor(principal),
                target.VesselId,
                AuditActions.NoteAttachmentAdd,
                NoteTarget,
                stored.Value.Id,
                Present(["attachments", link.Title is null ? null : "title"])
            )
            {
                ParentId = target.ProjectId,
            }
        );
        return new UploadAttachmentResponse(
            ToResponse(link, roles),
            null,
            stored.ETag
        );
    }

    // A file's caption or a link's title; nothing else about it changes.
    public async Task<Result<ProjectNoteResponse>> UpdateAttachmentAsync(
        NashaPrincipal principal,
        UpdateAttachmentCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        AttachmentRef target = command.Target;
        Result<IReadOnlySet<Role>> access = AuthorizeIds(
            principal,
            target.VesselId,
            [target.ProjectId, target.NoteId, target.AttachmentId]
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (command.Request is not { } request)
        {
            return MissingBody();
        }

        IReadOnlySet<Role> roles = access.Value;
        Result<Versioned<ProjectNote>> changed = await MutateNoteAsync(
            target.Note,
            note =>
                ReplaceFile(
                    note,
                    target.AttachmentId,
                    roles,
                    current => LinkAttachments.ApplyText(current, request),
                    allowLink: true
                ),
            cancellationToken
        );
        if (changed.IsFailure)
        {
            return changed.Error;
        }

        await AppendAuditAsync(
            new AuditEntry(
                timeProvider.GetUtcNow(),
                Actor(principal),
                target.VesselId,
                AuditActions.NoteAttachmentUpdate,
                NoteTarget,
                target.NoteId,
                ["attachments"]
            )
            {
                ParentId = target.ProjectId,
            }
        );
        return ToResponse(
            changed.Value,
            roles,
            await PeopleAsync(cancellationToken)
        );
    }

    // The first link has expired and the file is still Pending: a fresh one,
    // and the clock for cleaning it starts again.
    public async Task<Result<UploadAttachmentResponse>> RenewUploadAsync(
        NashaPrincipal principal,
        AttachmentRef target,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);

        Result<IReadOnlySet<Role>> access = AuthorizeIds(
            principal,
            target.VesselId,
            [target.ProjectId, target.NoteId, target.AttachmentId]
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result<Versioned<ProjectNote>> renewed = await MutateNoteAsync(
            target.Note,
            note =>
                ReplaceFile(note, target.AttachmentId, access.Value, current =>
                    current.Status == NoteAttachmentStatus.Pending
                        ? current with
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

        Versioned<ProjectNote> stored = renewed.Value;
        await AppendAuditAsync(
            new AuditEntry(
                now,
                Actor(principal),
                target.VesselId,
                AuditActions.NoteAttachmentRenew,
                NoteTarget,
                target.NoteId,
                ["attachments"]
            )
            {
                ParentId = target.ProjectId,
            }
        );
        NoteAttachment file = stored.Value.Attachments.First(candidate =>
            candidate.Id == target.AttachmentId
        );
        MediaGrant grant = await media.GrantUploadAsync(
            NoteMedia.BlobName(stored.Value.VesselId, stored.Value.Id, file.Id),
            cancellationToken
        );
        LogUploadRenewed(logger, file.Id, stored.Value.Id);
        LogGrantIssued(logger, "write", file.Id, grant.ExpiresAt - now);
        return new UploadAttachmentResponse(
            ToResponse(file, access.Value),
            ToResponse(grant, file),
            stored.ETag
        );
    }

    // The browser says it has finished: the blob must exist, be the size
    // announced and begin with the right magic number. Anything else deletes
    // the blob and the attachment, so a renamed file never becomes a photo or a
    // PDF.
    public async Task<Result<ProjectNoteResponse>> CompleteUploadAsync(
        NashaPrincipal principal,
        AttachmentRef target,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);

        Result<IReadOnlySet<Role>> access = AuthorizeIds(
            principal,
            target.VesselId,
            [target.ProjectId, target.NoteId, target.AttachmentId]
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        IReadOnlySet<Role> roles = access.Value;
        Result<(Versioned<ProjectNote> Note, NoteAttachment File)> found =
            await FindFileAsync(target, roles, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Versioned<ProjectNote>? stored, NoteAttachment? file) = found.Value;
        if (file.Status == NoteAttachmentStatus.Ready)
        {
            LogUploadAlreadyReady(logger, file.Id, stored.Value.Id);
            return ToResponse(
                stored,
                roles,
                await PeopleAsync(cancellationToken)
            );
        }

        string blobName = NoteMedia.BlobName(
            stored.Value.VesselId,
            stored.Value.Id,
            file.Id
        );
        MediaBlobInfo? info = await media.GetInfoAsync(
            blobName,
            cancellationToken
        );
        if (info is null)
        {
            LogBlobMissing(
                logger,
                file.Id,
                stored.Value.Id,
                file.Kind,
                file.SizeBytes
            );
            return Error.Validation(
                "attachments",
                "The file hasn't been uploaded yet."
            );
        }

        UploadProblem? problem = await CheckUploadedAsync(
            blobName,
            file,
            info,
            cancellationToken
        );
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (problem is not null)
        {
            LogVerifyFailed(
                logger,
                file.Id,
                stored.Value.Id,
                file.Kind,
                file.ContentType,
                file.SizeBytes,
                info.SizeBytes,
                problem.Reason
            );
            await media.DeleteAsync(blobName, cancellationToken);
            Result<Versioned<ProjectNote>> removed = await RemoveFileAsync(
                principal,
                target.Note,
                file,
                cancellationToken
            );
            if (removed.IsFailure && removed.Error.Kind != ErrorKind.NotFound)
            {
                return removed.Error;
            }

            await AppendAuditAsync(
                new AuditEntry(
                    now,
                    Actor(principal),
                    target.VesselId,
                    AuditActions.NoteAttachmentRemove,
                    NoteTarget,
                    target.NoteId,
                    ["attachments"]
                )
                {
                    ParentId = target.ProjectId,
                }
            );
            return Error.Validation("attachments", problem.Message);
        }

        Result<Versioned<ProjectNote>> ready = await MutateNoteAsync(
            target.Note,
            note =>
                ReplaceFile(note, file.Id, roles, current =>
                    current with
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

        LogUploadVerified(
            logger,
            file.Id,
            stored.Value.Id,
            file.Kind,
            file.ContentType,
            info.SizeBytes
        );
        await AppendAuditAsync(
            new AuditEntry(
                now,
                Actor(principal),
                target.VesselId,
                AuditActions.NoteAttachmentReady,
                NoteTarget,
                target.NoteId,
                ["attachments"]
            )
            {
                ParentId = target.ProjectId,
            }
        );
        return ToResponse(
            ready.Value,
            roles,
            await PeopleAsync(cancellationToken)
        );
    }

    // After the area and Money checks; a Pending file or a receipt the caller
    // can't read is a plain 404; a link answers with its own address.
    public async Task<Result<AttachmentReadResponse>> GetAttachmentReadAsync(
        NashaPrincipal principal,
        AttachmentRef target,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);

        Result<IReadOnlySet<Role>> access = AuthorizeIds(
            principal,
            target.VesselId,
            [target.ProjectId, target.NoteId, target.AttachmentId],
            edit: false
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<(Versioned<ProjectNote> Note, NoteAttachment File)> found =
            await FindFileAsync(
                target,
                access.Value,
                cancellationToken,
                allowLink: true
            );
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Versioned<ProjectNote>? stored, NoteAttachment? file) = found.Value;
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
                NoteMedia.BlobName(
                    stored.Value.VesselId,
                    stored.Value.Id,
                    file.Id
                ),
                file.ContentType,
                file.FileName
            ),
            cancellationToken
        );
        LogGrantIssued(
            logger,
            "read",
            file.Id,
            grant.ExpiresAt - timeProvider.GetUtcNow()
        );
        return new AttachmentReadResponse(grant.Url, grant.ExpiresAt);
    }

    public async Task<Result<ProjectNoteResponse>> DeleteAttachmentAsync(
        NashaPrincipal principal,
        AttachmentRef target,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);

        Result<IReadOnlySet<Role>> access = AuthorizeIds(
            principal,
            target.VesselId,
            [target.ProjectId, target.NoteId, target.AttachmentId]
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        IReadOnlySet<Role> roles = access.Value;
        Result<(Versioned<ProjectNote> Note, NoteAttachment File)> found =
            await FindFileAsync(
                target,
                roles,
                cancellationToken,
                allowLink: true
            );
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Versioned<ProjectNote>? stored, NoteAttachment? file) = found.Value;
        Result<Versioned<ProjectNote>> removed = await RemoveFileAsync(
            principal,
            target.Note,
            file,
            cancellationToken
        );
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        if (!NoteLinks.IsLink(file.Kind))
        {
            await media.DeleteAsync(
                NoteMedia.BlobName(
                    stored.Value.VesselId,
                    stored.Value.Id,
                    file.Id
                ),
                cancellationToken
            );
        }

        LogAttachmentRemoved(
            logger,
            file.Id,
            stored.Value.Id,
            file.Kind,
            file.Status
        );
        await AppendAuditAsync(
            new AuditEntry(
                timeProvider.GetUtcNow(),
                Actor(principal),
                target.VesselId,
                AuditActions.NoteAttachmentRemove,
                NoteTarget,
                target.NoteId,
                ["attachments"]
            )
            {
                ParentId = target.ProjectId,
            }
        );
        return ToResponse(
            removed.Value,
            roles,
            await PeopleAsync(cancellationToken)
        );
    }

    // Null when the stored file is what was announced.
    private async Task<UploadProblem?> CheckUploadedAsync(
        string blobName,
        NoteAttachment file,
        MediaBlobInfo info,
        CancellationToken cancellationToken
    )
    {
        if (info.SizeBytes != file.SizeBytes)
        {
            return new UploadProblem(
                "size",
                "The uploaded file isn't the size it was announced as."
            );
        }

        byte[] head = await media.ReadHeadAsync(
            blobName,
            MediaFiles.HeadBytes,
            cancellationToken
        );
        return MediaFiles.SignatureMatches(file.ContentType, head)
            ? null
            : new UploadProblem(
                "signature",
                file.Kind == NoteAttachmentKind.Photo
                    ? "The file isn't a genuine JPEG or WebP photo."
                    : "The file isn't a genuine PDF."
            );
    }

    private sealed record UploadProblem(string Reason, string Message);

    private int BlockCountOf(long sizeBytes) =>
        (int)
            Math.Max(
                1,
                (sizeBytes + mediaOptions.CurrentValue.BlockSizeBytes - 1)
                    / mediaOptions.CurrentValue.BlockSizeBytes
            );

    // One of the note's files, among those this caller may see (a receipt is
    // Money-area); a link only when allowLink is set.
    private async Task<
        Result<(Versioned<ProjectNote> Note, NoteAttachment File)>
    > FindFileAsync(
        AttachmentRef target,
        IReadOnlySet<Role> roles,
        CancellationToken cancellationToken,
        bool allowLink = false
    )
    {
        Result<Versioned<ProjectNote>> stored = await store.GetNoteAsync(
            target.VesselId,
            target.ProjectId,
            target.NoteId,
            cancellationToken
        );
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        NoteAttachment? file = LogbookRules
            .VisibleAttachments(stored.Value.Value, roles)
            .FirstOrDefault(attachment =>
                attachment.Id == target.AttachmentId
                && (allowLink || !NoteLinks.IsLink(attachment.Kind))
            );
        return file is null ? AttachmentNotFound() : (stored.Value, file);
    }

    // Reads, changes and replaces the note, again from the top when someone
    // else replaced it first.
    private async Task<Result<Versioned<ProjectNote>>> MutateNoteAsync(
        NoteRef target,
        Func<ProjectNote, Result<ProjectNote>> change,
        CancellationToken cancellationToken
    )
    {
        for (int attempt = 1; ; attempt++)
        {
            Result<Versioned<ProjectNote>> stored = await store.GetNoteAsync(
                target.VesselId,
                target.ProjectId,
                target.NoteId,
                cancellationToken
            );
            if (stored.IsFailure)
            {
                return stored.Error;
            }

            Result<ProjectNote> changed = change(stored.Value.Value);
            if (changed.IsFailure)
            {
                return changed.Error;
            }

            Result<Versioned<ProjectNote>> replaced =
                await store.ReplaceNoteAsync(
                    changed.Value,
                    stored.Value.ETag,
                    cancellationToken
                );
            if (
                replaced.IsSuccess
                || replaced.Error.Kind != ErrorKind.Conflict
                || attempt == MutationAttempts
            )
            {
                return replaced;
            }
        }
    }

    // A Ready file can't be the last thing on a text-less note (400), but a
    // Pending one that never arrived takes the empty note with it.
    private async Task<Result<Versioned<ProjectNote>>> RemoveFileAsync(
        NashaPrincipal principal,
        NoteRef target,
        NoteAttachment file,
        CancellationToken cancellationToken
    )
    {
        Result<Versioned<ProjectNote>> removed = await MutateNoteAsync(
            target,
            note => WithoutFile(note, file.Id),
            cancellationToken
        );
        if (
            removed.IsSuccess
            || file.Status != NoteAttachmentStatus.Pending
            || removed.Error.Kind != ErrorKind.Validation
        )
        {
            return removed;
        }

        Result<Versioned<ProjectNote>> stored = await store.GetNoteAsync(
            target.VesselId,
            target.ProjectId,
            target.NoteId,
            cancellationToken
        );
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        ProjectNote left = stored.Value.Value with
        {
            Attachments =
            [
                .. (stored.Value.Value.Attachments ?? []).Where(attachment =>
                    attachment.Id != file.Id
                ),
            ],
        };
        if (!LogbookRules.IsEmpty(left))
        {
            return removed;
        }

        Result deleted = await store.DeleteNoteAsync(
            target.VesselId,
            target.ProjectId,
            target.NoteId,
            stored.Value.ETag,
            cancellationToken
        );
        if (deleted.IsFailure)
        {
            return deleted.Error;
        }

        await AppendAuditAsync(
            new AuditEntry(
                timeProvider.GetUtcNow(),
                Actor(principal),
                target.VesselId,
                AuditActions.NoteDelete,
                NoteTarget,
                target.NoteId,
                _noFields
            )
            {
                ParentId = target.ProjectId,
            }
        );
        return new Versioned<ProjectNote>(left, stored.Value.ETag);
    }

    // The note's stamp is left alone: adding a photo isn't editing the text, so
    // the note doesn't read "edited".
    private static Result<ProjectNote> WithAttachments(
        ProjectNote note,
        IReadOnlyList<NoteAttachment> attachments
    )
    {
        ProjectNote changed = note with { Attachments = attachments };
        Result valid = LogbookRules.ValidateNote(changed);
        return valid.IsFailure ? valid.Error : changed;
    }

    private static Result<ProjectNote> WithoutFile(
        ProjectNote note,
        string attachmentId
    ) =>
        note.Attachments?.Any(attachment => attachment.Id == attachmentId)
        == true
            ? WithAttachments(
                note,
                [
                    .. note.Attachments.Where(attachment =>
                        attachment.Id != attachmentId
                    ),
                ]
            )
            : AttachmentNotFound();

    private static Result<ProjectNote> ReplaceFile(
        ProjectNote note,
        string attachmentId,
        IReadOnlySet<Role> roles,
        Func<NoteAttachment, Result<NoteAttachment>> change,
        bool allowLink = false
    )
    {
        NoteAttachment? current = LogbookRules
            .VisibleAttachments(note, roles)
            .FirstOrDefault(attachment =>
                attachment.Id == attachmentId
                && (allowLink || !NoteLinks.IsLink(attachment.Kind))
            );
        if (current is null)
        {
            return AttachmentNotFound();
        }

        Result<NoteAttachment> changed = change(current);
        return changed.IsFailure
            ? changed.Error
            : WithAttachments(
                note,
                [
                    .. note.Attachments!.Select(attachment =>
                        attachment.Id == attachmentId
                            ? changed.Value
                            : attachment
                    ),
                ]
            );
    }

    private UploadGrantResponse ToResponse(
        MediaGrant grant,
        NoteAttachment file
    ) =>
        ToResponse(
            grant,
            file,
            media.SupportsBlockUpload,
            mediaOptions.CurrentValue.BlockSizeBytes
        );

    internal static UploadGrantResponse ToResponse(
        MediaGrant grant,
        NoteAttachment file,
        bool supportsBlockUpload,
        int blockSizeBytes
    ) =>
        new(
            grant.Url,
            "PUT",
            grant.ExpiresAt,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["x-ms-blob-type"] = "BlockBlob",
                ["x-ms-blob-content-type"] = file.ContentType,
            },
            supportsBlockUpload,
            blockSizeBytes
        );

    // A note's files go with the note. The data is already gone, so a failure
    // here is logged for the clean-up, not turned into an error.
    private async Task DeleteFilesAsync(string vesselId, string noteId)
    {
        using CancellationTokenSource timeout = new(
            AuditAppendTimeout,
            timeProvider
        );
        try
        {
            await media.DeletePrefixAsync(
                NoteMedia.NotePrefix(vesselId, noteId),
                timeout.Token
            );
        }
        catch (Exception exception)
        {
            LogFilesNotDeleted(logger, exception, vesselId, noteId);
        }
    }

    private static Error AttachmentNotFound() =>
        Error.NotFound("The attachment was not found.");

    // Step lines for the attachment flow: ids, kinds, counts and sizes only,
    // never a file name, caption, link or SAS.
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "UploadRequested attachment {AttachmentId} on note {NoteId}: kind {Kind}, {ContentType}, {SizeBytes} bytes, {BlockCount} block(s), money {IsMoney}, {NoteAttachmentCount} attachment(s) on the note"
    )]
    private static partial void LogUploadRequested(
        ILogger logger,
        string attachmentId,
        string noteId,
        NoteAttachmentKind kind,
        string contentType,
        long sizeBytes,
        int blockCount,
        bool isMoney,
        int noteAttachmentCount
    );

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "LinkAdded attachment {AttachmentId} on note {NoteId}: kind {Kind}, {NoteAttachmentCount} attachment(s) on the note"
    )]
    private static partial void LogLinkAdded(
        ILogger logger,
        string attachmentId,
        string noteId,
        NoteAttachmentKind kind,
        int noteAttachmentCount
    );

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "UploadRenewed attachment {AttachmentId} on note {NoteId}"
    )]
    private static partial void LogUploadRenewed(
        ILogger logger,
        string attachmentId,
        string noteId
    );

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "SasIssued {Permission} for attachment {AttachmentId}, valid {LifetimeSeconds:F0} s"
    )]
    private static partial void LogGrantIssued(
        ILogger logger,
        string permission,
        string attachmentId,
        double lifetimeSeconds
    );

    private static void LogGrantIssued(
        ILogger logger,
        string permission,
        string attachmentId,
        TimeSpan lifetime
    ) =>
        LogGrantIssued(logger, permission, attachmentId, lifetime.TotalSeconds);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "UploadAlreadyReady attachment {AttachmentId} on note {NoteId}: complete repeated, nothing to do"
    )]
    private static partial void LogUploadAlreadyReady(
        ILogger logger,
        string attachmentId,
        string noteId
    );

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "UploadBlobMissing attachment {AttachmentId} on note {NoteId}: complete was called but no blob exists (kind {Kind}, expected {ExpectedBytes} bytes)"
    )]
    private static partial void LogBlobMissing(
        ILogger logger,
        string attachmentId,
        string noteId,
        NoteAttachmentKind kind,
        long expectedBytes
    );

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "UploadVerifyFailed attachment {AttachmentId} on note {NoteId}: {Reason} check failed (kind {Kind}, declared {ContentType}, expected {ExpectedBytes} bytes, actual {ActualBytes} bytes); blob and attachment removed"
    )]
    private static partial void LogVerifyFailed(
        ILogger logger,
        string attachmentId,
        string noteId,
        NoteAttachmentKind kind,
        string contentType,
        long expectedBytes,
        long actualBytes,
        string reason
    );

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "UploadVerified attachment {AttachmentId} on note {NoteId}: kind {Kind}, {ContentType}, {ActualBytes} bytes"
    )]
    private static partial void LogUploadVerified(
        ILogger logger,
        string attachmentId,
        string noteId,
        NoteAttachmentKind kind,
        string contentType,
        long actualBytes
    );

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "AttachmentRemoved {AttachmentId} on note {NoteId}: kind {Kind}, was {Status}"
    )]
    private static partial void LogAttachmentRemoved(
        ILogger logger,
        string attachmentId,
        string noteId,
        NoteAttachmentKind kind,
        NoteAttachmentStatus status
    );

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Logbook: the files of note {NoteId} on {VesselId} were not deleted with it"
    )]
    private static partial void LogFilesNotDeleted(
        ILogger logger,
        Exception exception,
        string vesselId,
        string noteId
    );
}
