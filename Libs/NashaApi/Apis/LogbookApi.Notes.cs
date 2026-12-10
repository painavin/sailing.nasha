/*
 * Module Name
 *
 *      LogbookApi.Notes.cs
 *
 * Abstract
 *
 *      Listing, creating, updating and deleting a project's notes, part of LogbookApi.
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

using NashaApi.Helpers;

using NashaLib;
using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

namespace NashaApi.Apis;

public sealed partial class LogbookApi
{
    // Newest first, as the store lists them.
    public async Task<Result<ProjectNoteListResponse>> ListNotesAsync(
        NashaPrincipal principal, ProjectRef project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);

        var access = AuthorizeProject(principal, project, edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var notes = await store.ListNotesAsync(project.VesselId, project.ProjectId, cancellationToken);
        if (notes.IsFailure)
        {
            return notes.Error;
        }

        var people = await PeopleAsync(cancellationToken);
        return new ProjectNoteListResponse([.. notes.Value.Select(note => ToResponse(note, access.Value, people))]);
    }

    // File attachments are refused (400): they go through the upload routes (decision #58); links are stored (decision #57).
    public async Task<Result<ProjectNoteResponse>> CreateNoteAsync(
        NashaPrincipal principal, CreateNoteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var access = AuthorizeProject(principal, command.Project, edit: true);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var roles = access.Value;
        if (command.Request is null)
        {
            return MissingBody();
        }

        var attachments = command.Request.Attachments ?? [];

        // Defence in depth: today every Logbook writer may edit Money; a future role that may not is refused here.
        var money = LogbookRules.CheckMoneyEdit(attachments.Any(attachment => attachment?.IsMoney == true) || command.Request.Cost is not null, roles);
        if (money.IsFailure)
        {
            return money.Error;
        }

        if (attachments.Count > 0)
        {
            return Error.Validation("attachments", "Add a photo or a PDF with the note's upload route, after the note exists; links can be sent here.");
        }

        var links = NoteLinks.Build(ToInputs(command.Request.Links), otherAttachments: 0);
        if (links.IsFailure)
        {
            return links.Error;
        }

        var now = timeProvider.GetUtcNow();
        var actor = Actor(principal);
        var note = new ProjectNote(
            LogbookIds.NewId(), command.Project.VesselId, command.Project.ProjectId, command.Request.Text ?? string.Empty, now, links.Value,
            RoleRules.Satisfies(roles, Role.Owner) ? Role.Owner : Role.Editor,
            new AuditStamp(actor, now, actor, now))
        {
            Cost = command.Request.Cost,
        };
        var valid = LogbookRules.ValidateNote(note, command.Request.FilesFollow);
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        var created = await store.CreateNoteAsync(note, cancellationToken);
        if (created.IsFailure)
        {
            return created.Error;
        }

        LogNoteWritten(logger, "create", note.Id, note.Text.Length, links.Value.Count, note.Attachments.Count, note.Cost is not null, command.Request.FilesFollow);
        await AppendAuditAsync(
            new AuditEntry(now, actor, note.VesselId, AuditActions.NoteCreate, NoteTarget, note.Id, Present(
            [
                "text",
                note.Cost is null ? null : "cost",
                links.Value.Count == 0 ? null : "links",
            ])));
        return ToResponse(created.Value, roles, await PeopleAsync(cancellationToken));
    }

    // Replaces the text, the cost (decision #52) and, when sent, the links (decision #57); RecordedAt, AuthorRole, file attachments and Stamp.CreatedBy/CreatedAt come from the stored note.
    public async Task<Result<ProjectNoteResponse>> UpdateNoteAsync(
        NashaPrincipal principal, UpdateNoteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var target = command.Note;
        var access = AuthorizeIds(principal, target.VesselId, [target.ProjectId, target.NoteId]);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (command.Request is null)
        {
            return MissingBody();
        }

        var allowed = CheckIfMatch(command.IfMatch);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var stored = await store.GetNoteAsync(target.VesselId, target.ProjectId, target.NoteId, cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        if (stored.Value.ETag != command.IfMatch)
        {
            return Changed();
        }

        var now = timeProvider.GetUtcNow();
        var actor = Actor(principal);
        var before = stored.Value.Value;

        // Defence in depth, as for create: changing or clearing a cost is a Money edit.
        var money = LogbookRules.CheckMoneyEdit(command.Request.Cost != before.Cost, access.Value);
        if (money.IsFailure)
        {
            return money.Error;
        }

        var kept = before.Attachments ?? [];
        var attachments = kept;
        if (command.Request.Links is not null)
        {
            var files = kept.Where(attachment => !NoteLinks.IsLink(attachment.Kind)).ToList();
            var links = NoteLinks.Build(ToInputs(command.Request.Links), files.Count);
            if (links.IsFailure)
            {
                return links.Error;
            }

            attachments = [.. files, .. links.Value];
        }

        var note = before with { Text = command.Request.Text ?? string.Empty, Cost = command.Request.Cost, Attachments = attachments, Stamp = before.Stamp with { UpdatedBy = actor, UpdatedAt = now } };
        var valid = LogbookRules.ValidateNote(note);
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        var replaced = await store.ReplaceNoteAsync(note, command.IfMatch, cancellationToken);
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        IReadOnlyList<string> changed = Present(
        [
            IfChanged("text", before.Text, note.Text),
            IfChanged("cost", before.Cost, note.Cost),
            LinkUrls(kept).SequenceEqual(LinkUrls(attachments), StringComparer.Ordinal) ? null : "links",
        ]);
        LogNoteWritten(logger, "update", note.Id, note.Text.Length, attachments.Count(attachment => NoteLinks.IsLink(attachment.Kind)), attachments.Count, note.Cost is not null, filesFollow: false);
        await AppendAuditAsync(
            new AuditEntry(now, actor, note.VesselId, AuditActions.NoteUpdate, NoteTarget, note.Id, changed));
        return ToResponse(replaced.Value, access.Value, await PeopleAsync(cancellationToken));
    }

    public async Task<Result> DeleteNoteAsync(
        NashaPrincipal principal, DeleteNoteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var target = command.Note;
        var access = AuthorizeIds(principal, target.VesselId, [target.ProjectId, target.NoteId]);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var allowed = CheckIfMatch(command.IfMatch);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var deleted = await store.DeleteNoteAsync(target.VesselId, target.ProjectId, target.NoteId, command.IfMatch, cancellationToken);
        if (deleted.IsFailure)
        {
            return deleted.Error;
        }

        await DeleteFilesAsync(target.VesselId, target.NoteId);

        await AppendAuditAsync(
            new AuditEntry(timeProvider.GetUtcNow(), Actor(principal), target.VesselId, AuditActions.NoteDelete, NoteTarget, target.NoteId, _noFields));
        return Result.Success();
    }
}
