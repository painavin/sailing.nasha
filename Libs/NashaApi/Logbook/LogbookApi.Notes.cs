/*
 * Module Name
 *
 *      LogbookApi.Notes.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *      docs/architecture/logbook/logbook.md section 5
 *
 * Abstract
 *
 *      Listing, creating, updating and deleting a project's notes, part of
 *      LogbookApi.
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
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaApi.Apis;

public sealed partial class LogbookApi
{
    // Newest first, as the store lists them.
    public async Task<Result<ProjectNoteListResponse>> ListNotesAsync(
        NashaPrincipal principal,
        ProjectRef project,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(project);

        Result<IReadOnlySet<Role>> access = AuthorizeProject(
            principal,
            project,
            edit: false
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<IReadOnlyList<Versioned<ProjectNote>>> notes =
            await store.ListNotesAsync(
                project.VesselId,
                project.ProjectId,
                cancellationToken
            );
        if (notes.IsFailure)
        {
            return notes.Error;
        }

        LogbookPeople people = await PeopleAsync(cancellationToken);
        return new ProjectNoteListResponse([
            .. notes.Value.Select(note =>
                ToResponse(note, access.Value, people)
            ),
        ]);
    }

    // File attachments are refused (400): they go through the upload routes;
    // links are stored.
    public async Task<Result<ProjectNoteResponse>> CreateNoteAsync(
        NashaPrincipal principal,
        CreateNoteCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        Result<IReadOnlySet<Role>> access = AuthorizeProject(
            principal,
            command.Project,
            edit: true
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        IReadOnlySet<Role> roles = access.Value;
        if (command.Request is null)
        {
            return MissingBody();
        }

        IReadOnlyList<NoteAttachmentRequest> attachments = command
            .Request
            .Attachments
            ?? [];

        // Defence in depth: today every Logbook writer may edit Money; a future
        // role that may not is refused here.
        Result money = LogbookRules.CheckMoneyEdit(
            attachments.Any(attachment => attachment?.IsMoney == true)
                || command.Request.Cost is not null,
            roles
        );
        if (money.IsFailure)
        {
            return money.Error;
        }

        if (attachments.Count > 0)
        {
            return Error.Validation(
                "attachments",
                "Add a photo or a PDF with the note's upload route, after the note exists; links can be sent here."
            );
        }

        Result<IReadOnlyList<NoteAttachment>> links = NoteLinks.Build(
            ToInputs(command.Request.Links),
            otherAttachments: 0
        );
        if (links.IsFailure)
        {
            return links.Error;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string actor = Actor(principal);
        ProjectNote note = new(
            LogbookIds.NewId(),
            command.Project.VesselId,
            command.Project.ProjectId,
            command.Request.Text ?? string.Empty,
            now,
            links.Value,
            RoleRules.Satisfies(roles, Role.Owner) ? Role.Owner : Role.Editor,
            new AuditStamp(actor, now, actor, now)
        )
        {
            Cost = command.Request.Cost,
        };
        Result valid = LogbookRules.ValidateNote(
            note,
            command.Request.FilesFollow
        );
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        Result<Versioned<ProjectNote>> created = await store.CreateNoteAsync(
            note,
            cancellationToken
        );
        if (created.IsFailure)
        {
            return created.Error;
        }

        LogNoteWritten(
            logger,
            "create",
            note.Id,
            note.Text.Length,
            links.Value.Count,
            note.Attachments.Count,
            note.Cost is not null,
            command.Request.FilesFollow
        );
        await BumpProjectAsync(
            note.VesselId,
            note.ProjectId,
            now,
            cancellationToken
        );
        await AppendAuditAsync(
            new AuditEntry(
                now,
                actor,
                note.VesselId,
                AuditActions.NoteCreate,
                NoteTarget,
                note.Id,
                Present([
                    "text",
                    note.Cost is null ? null : "cost",
                    links.Value.Count == 0 ? null : "links",
                ])
            )
            {
                ParentId = note.ProjectId,
            }
        );
        return ToResponse(
            created.Value,
            roles,
            await PeopleAsync(cancellationToken)
        );
    }

    // Replaces the text, the cost and, when sent, the links; RecordedAt,
    // AuthorRole, file attachments and Stamp.CreatedBy/CreatedAt come from the
    // stored note.
    public async Task<Result<ProjectNoteResponse>> UpdateNoteAsync(
        NashaPrincipal principal,
        UpdateNoteCommand command,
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

        if (command.Request is null)
        {
            return MissingBody();
        }

        Result allowed = CheckIfMatch(command.IfMatch);
        if (allowed.IsFailure)
        {
            return allowed.Error;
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

        if (stored.Value.ETag != command.IfMatch)
        {
            return Changed();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string actor = Actor(principal);
        ProjectNote before = stored.Value.Value;

        // Defence in depth, as for create: changing or clearing a cost is a
        // Money edit.
        Result money = LogbookRules.CheckMoneyEdit(
            command.Request.Cost != before.Cost,
            access.Value
        );
        if (money.IsFailure)
        {
            return money.Error;
        }

        IReadOnlyList<NoteAttachment> kept = before.Attachments ?? [];
        IReadOnlyList<NoteAttachment> attachments = kept;
        if (command.Request.Links is not null)
        {
            List<NoteAttachment> files = kept.Where(attachment =>
                    !NoteLinks.IsLink(attachment.Kind)
                )
                .ToList();
            Result<IReadOnlyList<NoteAttachment>> links = NoteLinks.Build(
                ToInputs(command.Request.Links),
                files.Count
            );
            if (links.IsFailure)
            {
                return links.Error;
            }

            attachments = [.. files, .. links.Value];
        }

        ProjectNote note = before with
        {
            Text = command.Request.Text ?? string.Empty,
            Cost = command.Request.Cost,
            Attachments = attachments,
            Stamp = before.Stamp with { UpdatedBy = actor, UpdatedAt = now },
        };
        Result valid = LogbookRules.ValidateNote(note);
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        Result<Versioned<ProjectNote>> replaced = await store.ReplaceNoteAsync(
            note,
            command.IfMatch,
            cancellationToken
        );
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        IReadOnlyList<string> changed = Present([
            IfChanged("text", before.Text, note.Text),
            IfChanged("cost", before.Cost, note.Cost),
            LinkUrls(kept)
                .SequenceEqual(LinkUrls(attachments), StringComparer.Ordinal)
                ? null
                : "links",
        ]);
        LogNoteWritten(
            logger,
            "update",
            note.Id,
            note.Text.Length,
            attachments.Count(attachment => NoteLinks.IsLink(attachment.Kind)),
            attachments.Count,
            note.Cost is not null,
            filesFollow: false
        );
        await BumpProjectAsync(
            note.VesselId,
            note.ProjectId,
            now,
            cancellationToken
        );
        await AppendAuditAsync(
            new AuditEntry(
                now,
                actor,
                note.VesselId,
                AuditActions.NoteUpdate,
                NoteTarget,
                note.Id,
                changed
            )
            {
                ParentId = note.ProjectId,
            }
        );
        return ToResponse(
            replaced.Value,
            access.Value,
            await PeopleAsync(cancellationToken)
        );
    }

    public async Task<Result> DeleteNoteAsync(
        NashaPrincipal principal,
        DeleteNoteCommand command,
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

        Result allowed = CheckIfMatch(command.IfMatch);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        Result deleted = await store.DeleteNoteAsync(
            target.VesselId,
            target.ProjectId,
            target.NoteId,
            command.IfMatch,
            cancellationToken
        );
        if (deleted.IsFailure)
        {
            return deleted.Error;
        }

        await DeleteFilesAsync(target.VesselId, target.NoteId);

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
        return Result.Success();
    }
}
