/*
 * Module Name
 *
 *      LogbookApi.Media.cs
 *
 * Abstract
 *
 *      Photos and PDFs on project notes (decision #58): ask for an upload slot, complete it after the browser's upload,
 *      read and delete. The browser talks to blob storage directly through links this API hands out after its role checks;
 *      the server names the blob, never the caller. Capture data (where and when a photo was taken) is Owner and Editor only.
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

using NashaLib;
using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

namespace NashaApi.Apis;

public sealed partial class LogbookApi
{
    // Many photos at once means several writers on one note; each retries on a lost race before giving up with a 412.
    private const int MutationAttempts = 8;

    public async Task<Result<UploadAttachmentResponse>> RequestUploadAsync(
        NashaPrincipal principal, UploadAttachmentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var target = command.Note;
        var access = AuthorizeIds(principal, target.VesselId, [target.ProjectId, target.NoteId]);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (command.Request is not { } request)
        {
            return MissingBody();
        }

        var roles = access.Value;
        var money = LogbookRules.CheckMoneyEdit(request.IsMoney, roles);
        if (money.IsFailure)
        {
            return money.Error;
        }

        // S2: defence in depth; today only Editor and Owner reach this far.
        var capture = NoteMedia.Normalise(request.Capture);
        if (capture is not null && !NoteMedia.CanSeeCapture(roles))
        {
            return Error.Validation("capture", "Only an Editor or the Owner can record where and when a photo was taken.");
        }

        var caption = EmptyToNull(request.Caption?.Trim());
        var valid = NoteMedia.ValidateUpload(new NoteUploadInput(request.Kind, request.FileName?.Trim(), request.ContentType, request.SizeBytes)
        {
            Caption = caption,
            Capture = capture,
        });
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        var now = timeProvider.GetUtcNow();
        var attachment = new NoteAttachment(
            LogbookIds.NewId(), request.Kind, request.FileName!.Trim(), request.ContentType.ToLowerInvariant(), request.SizeBytes, request.IsMoney, NoteAttachmentStatus.Pending)
        {
            Caption = caption,
            Capture = capture,
            RequestedAt = now,
        };
        var added = await MutateNoteAsync(target, note => WithAttachments(note, [.. note.Attachments ?? [], attachment]), cancellationToken);
        if (added.IsFailure)
        {
            return added.Error;
        }

        var stored = added.Value;
        var grant = await media.GrantUploadAsync(NoteMedia.BlobName(stored.Value.VesselId, stored.Value.Id, attachment.Id), cancellationToken);
        await AppendAuditAsync(new AuditEntry(
            now, Actor(principal), target.VesselId, AuditActions.NoteAttachmentAdd, NoteTarget, stored.Value.Id,
            Present(["attachments", caption is null ? null : "caption", capture is null ? null : "capture"])));
        return new UploadAttachmentResponse(ToResponse(attachment, roles), ToResponse(grant, attachment), stored.ETag);
    }

    // The first link has expired and the file is still Pending: a fresh one, and the clock for cleaning it starts again.
    public async Task<Result<UploadAttachmentResponse>> RenewUploadAsync(
        NashaPrincipal principal, AttachmentRef target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);

        var access = AuthorizeIds(principal, target.VesselId, [target.ProjectId, target.NoteId, target.AttachmentId]);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var now = timeProvider.GetUtcNow();
        var renewed = await MutateNoteAsync(target.Note, note => ReplaceFile(note, target.AttachmentId, access.Value, current =>
            current.Status == NoteAttachmentStatus.Pending ? current with { RequestedAt = now } : Error.Conflict("The file is already uploaded.")), cancellationToken);
        if (renewed.IsFailure)
        {
            return renewed.Error;
        }

        var stored = renewed.Value;
        await AppendAuditAsync(new AuditEntry(
            now, Actor(principal), target.VesselId, AuditActions.NoteAttachmentRenew, NoteTarget, target.NoteId, ["attachments"]));
        var file = stored.Value.Attachments.First(candidate => candidate.Id == target.AttachmentId);
        var grant = await media.GrantUploadAsync(NoteMedia.BlobName(stored.Value.VesselId, stored.Value.Id, file.Id), cancellationToken);
        return new UploadAttachmentResponse(ToResponse(file, access.Value), ToResponse(grant, file), stored.ETag);
    }

    // The browser says it has finished: the blob must exist, be the size announced and begin with the right magic number.
    // Anything else deletes the blob and the attachment, so a renamed file never becomes a photo or a PDF.
    public async Task<Result<ProjectNoteResponse>> CompleteUploadAsync(
        NashaPrincipal principal, AttachmentRef target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);

        var access = AuthorizeIds(principal, target.VesselId, [target.ProjectId, target.NoteId, target.AttachmentId]);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var roles = access.Value;
        var found = await FindFileAsync(target, roles, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var (stored, file) = found.Value;
        if (file.Status == NoteAttachmentStatus.Ready)
        {
            return ToResponse(stored, roles, await PeopleAsync(cancellationToken));
        }

        var blobName = NoteMedia.BlobName(stored.Value.VesselId, stored.Value.Id, file.Id);
        var info = await media.GetInfoAsync(blobName, cancellationToken);
        if (info is null)
        {
            return Error.Validation("attachments", "The file hasn't been uploaded yet.");
        }

        var problem = await CheckUploadedAsync(blobName, file, info, cancellationToken);
        var now = timeProvider.GetUtcNow();
        if (problem is not null)
        {
            await media.DeleteAsync(blobName, cancellationToken);
            var removed = await RemoveFileAsync(principal, target.Note, file, cancellationToken);
            if (removed.IsFailure && removed.Error.Kind != ErrorKind.NotFound)
            {
                return removed.Error;
            }

            await AppendAuditAsync(new AuditEntry(
                now, Actor(principal), target.VesselId, AuditActions.NoteAttachmentRemove, NoteTarget, target.NoteId, ["attachments"]));
            return Error.Validation("attachments", problem);
        }

        var ready = await MutateNoteAsync(target.Note, note => ReplaceFile(note, file.Id, roles, current => current with { Status = NoteAttachmentStatus.Ready }), cancellationToken);
        if (ready.IsFailure)
        {
            return ready.Error;
        }

        await AppendAuditAsync(new AuditEntry(
            now, Actor(principal), target.VesselId, AuditActions.NoteAttachmentReady, NoteTarget, target.NoteId, ["attachments"]));
        return ToResponse(ready.Value, roles, await PeopleAsync(cancellationToken));
    }

    // After the area and Money checks; a Pending file, a link or a receipt the caller can't read is a plain 404.
    public async Task<Result<AttachmentReadResponse>> GetAttachmentReadAsync(
        NashaPrincipal principal, AttachmentRef target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);

        var access = AuthorizeIds(principal, target.VesselId, [target.ProjectId, target.NoteId, target.AttachmentId], edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var found = await FindFileAsync(target, access.Value, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var (stored, file) = found.Value;
        if (file.Status != NoteAttachmentStatus.Ready)
        {
            return AttachmentNotFound();
        }

        var grant = await media.GrantReadAsync(
            new MediaReadRequest(NoteMedia.BlobName(stored.Value.VesselId, stored.Value.Id, file.Id), file.ContentType, file.FileName), cancellationToken);
        return new AttachmentReadResponse(grant.Url, grant.ExpiresAt);
    }

    public async Task<Result<ProjectNoteResponse>> DeleteAttachmentAsync(
        NashaPrincipal principal, AttachmentRef target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);

        var access = AuthorizeIds(principal, target.VesselId, [target.ProjectId, target.NoteId, target.AttachmentId]);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var roles = access.Value;
        var found = await FindFileAsync(target, roles, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var (stored, file) = found.Value;
        var removed = await RemoveFileAsync(principal, target.Note, file, cancellationToken);
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        await media.DeleteAsync(NoteMedia.BlobName(stored.Value.VesselId, stored.Value.Id, file.Id), cancellationToken);
        await AppendAuditAsync(new AuditEntry(
            timeProvider.GetUtcNow(), Actor(principal), target.VesselId, AuditActions.NoteAttachmentRemove, NoteTarget, target.NoteId, ["attachments"]));
        return ToResponse(removed.Value, roles, await PeopleAsync(cancellationToken));
    }

    // Null when the stored file is what was announced.
    private async Task<string?> CheckUploadedAsync(string blobName, NoteAttachment file, MediaBlobInfo info, CancellationToken cancellationToken)
    {
        if (info.SizeBytes != file.SizeBytes)
        {
            return "The uploaded file isn't the size it was announced as.";
        }

        var head = await media.ReadHeadAsync(blobName, NoteMedia.HeadBytes, cancellationToken);
        return NoteMedia.SignatureMatches(file.ContentType, head)
            ? null
            : file.Kind == NoteAttachmentKind.Photo ? "The file isn't a genuine JPEG or WebP photo." : "The file isn't a genuine PDF.";
    }

    // One of the note's files, among those this caller may see (a receipt is Money-area); links have no file to find.
    private async Task<Result<(Versioned<ProjectNote> Note, NoteAttachment File)>> FindFileAsync(
        AttachmentRef target, IReadOnlySet<Role> roles, CancellationToken cancellationToken)
    {
        var stored = await store.GetNoteAsync(target.VesselId, target.ProjectId, target.NoteId, cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        var file = LogbookRules.VisibleAttachments(stored.Value.Value, roles)
            .FirstOrDefault(attachment => attachment.Id == target.AttachmentId && !NoteLinks.IsLink(attachment.Kind));
        return file is null ? AttachmentNotFound() : (stored.Value, file);
    }

    // Reads, changes and replaces the note, again from the top when someone else replaced it first.
    private async Task<Result<Versioned<ProjectNote>>> MutateNoteAsync(
        NoteRef target, Func<ProjectNote, Result<ProjectNote>> change, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var stored = await store.GetNoteAsync(target.VesselId, target.ProjectId, target.NoteId, cancellationToken);
            if (stored.IsFailure)
            {
                return stored.Error;
            }

            var changed = change(stored.Value.Value);
            if (changed.IsFailure)
            {
                return changed.Error;
            }

            var replaced = await store.ReplaceNoteAsync(changed.Value, stored.Value.ETag, cancellationToken);
            if (replaced.IsSuccess || replaced.Error.Kind != ErrorKind.Conflict || attempt == MutationAttempts)
            {
                return replaced;
            }
        }
    }

    // Decision #68: a Ready file can't be the last thing on a text-less note (400), but a Pending one that never arrived takes the empty note with it.
    private async Task<Result<Versioned<ProjectNote>>> RemoveFileAsync(NashaPrincipal principal, NoteRef target, NoteAttachment file, CancellationToken cancellationToken)
    {
        var removed = await MutateNoteAsync(target, note => WithoutFile(note, file.Id), cancellationToken);
        if (removed.IsSuccess || file.Status != NoteAttachmentStatus.Pending || removed.Error.Kind != ErrorKind.Validation)
        {
            return removed;
        }

        var stored = await store.GetNoteAsync(target.VesselId, target.ProjectId, target.NoteId, cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        var left = stored.Value.Value with { Attachments = [.. (stored.Value.Value.Attachments ?? []).Where(attachment => attachment.Id != file.Id)] };
        if (!LogbookRules.IsEmpty(left))
        {
            return removed;
        }

        var deleted = await store.DeleteNoteAsync(target.VesselId, target.ProjectId, target.NoteId, stored.Value.ETag, cancellationToken);
        if (deleted.IsFailure)
        {
            return deleted.Error;
        }

        await AppendAuditAsync(new AuditEntry(
            timeProvider.GetUtcNow(), Actor(principal), target.VesselId, AuditActions.NoteDelete, NoteTarget, target.NoteId, _noFields));
        return new Versioned<ProjectNote>(left, stored.Value.ETag);
    }

    // The note's stamp is left alone: adding a photo isn't editing the text, so the note doesn't read "edited".
    private static Result<ProjectNote> WithAttachments(ProjectNote note, IReadOnlyList<NoteAttachment> attachments)
    {
        var changed = note with { Attachments = attachments };
        var valid = LogbookRules.ValidateNote(changed);
        return valid.IsFailure ? valid.Error : changed;
    }

    private static Result<ProjectNote> WithoutFile(ProjectNote note, string attachmentId) =>
        note.Attachments?.Any(attachment => attachment.Id == attachmentId && !NoteLinks.IsLink(attachment.Kind)) == true
            ? WithAttachments(note, [.. note.Attachments.Where(attachment => attachment.Id != attachmentId)])
            : AttachmentNotFound();

    private static Result<ProjectNote> ReplaceFile(
        ProjectNote note, string attachmentId, IReadOnlySet<Role> roles, Func<NoteAttachment, Result<NoteAttachment>> change)
    {
        var current = LogbookRules.VisibleAttachments(note, roles)
            .FirstOrDefault(attachment => attachment.Id == attachmentId && !NoteLinks.IsLink(attachment.Kind));
        if (current is null)
        {
            return AttachmentNotFound();
        }

        var changed = change(current);
        return changed.IsFailure
            ? changed.Error
            : WithAttachments(note, [.. note.Attachments!.Select(attachment => attachment.Id == attachmentId ? changed.Value : attachment)]);
    }

    private UploadGrantResponse ToResponse(MediaGrant grant, NoteAttachment file) =>
        new(
            grant.Url,
            "PUT",
            grant.ExpiresAt,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["x-ms-blob-type"] = "BlockBlob", ["x-ms-blob-content-type"] = file.ContentType },
            media.SupportsBlockUpload,
            mediaOptions.Value.BlockSizeBytes);

    // A note's files go with the note. The data is already gone, so a failure here is logged for the clean-up, not turned into an error.
    private async Task DeleteFilesAsync(string vesselId, string noteId)
    {
        using var timeout = new CancellationTokenSource(AuditAppendTimeout, timeProvider);
        try
        {
            await media.DeletePrefixAsync(NoteMedia.NotePrefix(vesselId, noteId), timeout.Token);
        }
        catch (Exception exception)
        {
            LogFilesNotDeleted(logger, exception, vesselId, noteId);
        }
    }

    private static Error AttachmentNotFound() => Error.NotFound("The attachment was not found.");

    [LoggerMessage(Level = LogLevel.Error, Message = "Logbook: the files of note {NoteId} on {VesselId} were not deleted with it")]
    private static partial void LogFilesNotDeleted(ILogger logger, Exception exception, string vesselId, string noteId);
}
