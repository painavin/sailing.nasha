/*
 * Module Name
 *
 *      McpAttachmentWriteTools.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 9
 *      docs/architecture/logbook/photos-and-attachments.md
 *
 * Abstract
 *
 *      Adding a file, photo or link to a logbook note or item, completing a
 *      file, changing a caption or title, and deleting any: each tool
 *      forwards to the API method its route calls, as the caller. A file
 *      itself goes straight to the write-only address the first tool returns.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using Role = NashaLib.Common.Role;

namespace NashaApi.Mcp;

[McpServerToolType]
public sealed class McpAttachmentWriteTools(
    LogbookApi logbookApi,
    InventoryMediaApi inventoryMediaApi
)
{
    [
        McpServerTool(
            Name = "create_attachment",
            ReadOnly = false,
            Destructive = false,
            Idempotent = false
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: adds ONE attachment, a file, a photo or a link, to a "
                + "logbook note (projectId and noteId) or to an inventory "
                + "item (spareId), exactly one of the two. kind is Photo, "
                + "Document or Link. A LINK (kind Link; a YouTube address "
                + "is recognised): give url (https only) and an optional "
                + "title, and nothing else; it is stored Ready at once and "
                + "the note or item is returned as JSON. A FILE (Photo or "
                + "Document): returns it Pending with a short-lived, "
                + "write-only address for ONE file (url, method, headers, "
                + "expiresAt); PUT the file to that address yourself, with "
                + "that method and those headers (for example curl -T), "
                + "then call complete_attachment_upload. A Photo is JPEG "
                + "or WebP, at most the site's Largest photo setting, 1 MB "
                + "unless the Owner changed it; a larger photo is refused "
                + "and the refusal names the current limit; nothing "
                + "shrinks or re-encodes it, so shrink it first, for "
                + "example sips -Z 2048 on a Mac. A Document is a PDF. For "
                + "a file give fileName, contentType, sizeBytes (the exact "
                + "size) and isMoney: true for receipts, invoices and "
                + "quotes (Money area; only Money editors may, otherwise "
                + "the site refuses), false for everything else (visible "
                + "to everyone who can read the logbook). Optional caption, "
                + "and capture (capturedAt UTC, latitude -90 to 90, "
                + "longitude -180 to 180; both coordinates or neither), "
                + "when and where the photo was taken, kept for Editor and "
                + "Owner only. Add one attachment at a time per note. No "
                + "video files: add a YouTube address as a link. Repeating "
                + "the call adds another attachment. vesselId defaults to "
                + "'nasha'."
        )
    ]
    public Task<CallToolResult> CreateAttachment(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        NoteAttachmentKind kind,
        string? projectId = null,
        string? noteId = null,
        string? spareId = null,
        string? fileName = null,
        string? contentType = null,
        long? sizeBytes = null,
        bool? isMoney = null,
        string? caption = null,
        AttachmentCapture? capture = null,
        string? url = null,
        string? title = null,
        string? vesselId = null
    ) => McpToolCalls.AsCallerAsync(context, async principal =>
        {
            Error? refused = McpAttachmentOwner.Check(
                projectId,
                noteId,
                spareId
            );
            if (refused is not null)
            {
                return McpToolResults.Failed(refused);
            }

            if (!NoteLinks.IsLink(kind) && isMoney is null)
            {
                return McpToolResults.Failed(
                    Error.Validation(
                        "isMoney",
                        "State isMoney: true for a receipt, invoice or quote, false otherwise."
                    )
                );
            }

            UploadAttachmentRequest request = new(
                kind,
                fileName,
                contentType,
                sizeBytes ?? 0,
                isMoney ?? false
            )
            {
                Caption = caption,
                Capture = capture,
                Url = url,
                Title = title,
            };
            string vessel = vesselId ?? Vessels.Nasha;
            if (spareId is not null)
            {
                return McpToolResults.From(
                    await inventoryMediaApi.RequestUploadAsync(
                        principal,
                        new UploadSpareAttachmentCommand(
                            vessel,
                            spareId,
                            request
                        ),
                        cancellationToken
                    )
                );
            }

            return McpToolResults.From(
                await logbookApi.RequestUploadAsync(
                    principal,
                    new UploadAttachmentCommand(
                        new NoteRef(vessel, projectId!, noteId!),
                        request
                    ),
                    cancellationToken
                )
            );
        });

    [
        McpServerTool(
            Name = "complete_attachment_upload",
            ReadOnly = false,
            Destructive = false,
            Idempotent = true
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: for a FILE or photo only (a link is Ready at once): "
                + "tells the site the file has been PUT to the address "
                + "create_attachment returned. The site checks the "
                + "size and the file's first bytes; a file that does not "
                + "match is deleted and refused, otherwise the "
                + "attachment becomes Ready. Give the same note (projectId "
                + "and noteId) or item (spareId) as for the upload. "
                + "Returns the note or the item as JSON. "
                + "vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> CompleteAttachmentUpload(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string attachmentId,
        string? projectId = null,
        string? noteId = null,
        string? spareId = null,
        string? vesselId = null
    ) => McpToolCalls.AsCallerAsync(context, async principal =>
        {
            Error? refused = McpAttachmentOwner.Check(
                projectId,
                noteId,
                spareId
            );
            if (refused is not null)
            {
                return McpToolResults.Failed(refused);
            }

            string vessel = vesselId ?? Vessels.Nasha;
            if (spareId is not null)
            {
                return McpToolResults.From(
                    await inventoryMediaApi.CompleteUploadAsync(
                        principal,
                        new SpareAttachmentRef(vessel, spareId, attachmentId),
                        cancellationToken
                    )
                );
            }

            return McpToolResults.From(
                await logbookApi.CompleteUploadAsync(
                    principal,
                    new AttachmentRef(
                        vessel,
                        projectId!,
                        noteId!,
                        attachmentId
                    ),
                    cancellationToken
                )
            );
        });

    [
        McpServerTool(
            Name = "update_attachment",
            ReadOnly = false,
            Destructive = false,
            Idempotent = true
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: changes the caption of ONE file or photo, or the "
                + "title of ONE link (attachmentId, from list_project_notes "
                + "or list_spares), on a logbook note (projectId and "
                + "noteId) or an inventory item (spareId), exactly one of "
                + "the two. Give exactly one of caption (for a file or "
                + "photo) or title (for a link); the other kind is refused. "
                + "An empty text clears it. Nothing else about the "
                + "attachment changes. Returns the note or the item as "
                + "JSON. vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> UpdateAttachment(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string attachmentId,
        string? projectId = null,
        string? noteId = null,
        string? spareId = null,
        string? caption = null,
        string? title = null,
        string? vesselId = null
    ) => McpToolCalls.AsCallerAsync(context, async principal =>
        {
            Error? refused = McpAttachmentOwner.Check(
                projectId,
                noteId,
                spareId
            );
            if (refused is not null)
            {
                return McpToolResults.Failed(refused);
            }

            if ((caption is null) == (title is null))
            {
                return McpToolResults.Failed(
                    Error.Validation(
                        "Give exactly one of caption (a file or photo) or title (a link)."
                    )
                );
            }

            UpdateAttachmentRequest request = new()
            {
                Caption = caption,
                Title = title,
            };
            string vessel = vesselId ?? Vessels.Nasha;
            if (spareId is not null)
            {
                return McpToolResults.From(
                    await inventoryMediaApi.UpdateAttachmentAsync(
                        principal,
                        new UpdateSpareAttachmentCommand(
                            new SpareAttachmentRef(
                                vessel,
                                spareId,
                                attachmentId
                            ),
                            request
                        ),
                        cancellationToken
                    )
                );
            }

            return McpToolResults.From(
                await logbookApi.UpdateAttachmentAsync(
                    principal,
                    new UpdateAttachmentCommand(
                        new AttachmentRef(
                            vessel,
                            projectId!,
                            noteId!,
                            attachmentId
                        ),
                        request
                    ),
                    cancellationToken
                )
            );
        });

    [
        McpServerTool(
            Name = "delete_attachment",
            ReadOnly = false,
            Destructive = true,
            Idempotent = true
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "DELETES: permanently removes ONE file, photo or link "
                + "(attachmentId, from list_project_notes or list_spares) "
                + "from a logbook "
                + "note (projectId and noteId) or an inventory item "
                + "(spareId), exactly one of the two. It cannot be "
                + "undone. Prefer it to update_note or update_spare for one "
                + "link: those replace ALL the links. Confirm with the person first, naming the file. "
                + "Returns the note or the item as JSON. A file you may "
                + "not see, such as a Money receipt, is 'not found'. "
                + "vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> DeleteAttachment(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string attachmentId,
        string? projectId = null,
        string? noteId = null,
        string? spareId = null,
        string? vesselId = null
    ) => McpToolCalls.AsCallerAsync(context, async principal =>
        {
            Error? refused = McpAttachmentOwner.Check(
                projectId,
                noteId,
                spareId
            );
            if (refused is not null)
            {
                return McpToolResults.Failed(refused);
            }

            string vessel = vesselId ?? Vessels.Nasha;
            if (spareId is not null)
            {
                return McpToolResults.From(
                    await inventoryMediaApi.DeleteAttachmentAsync(
                        principal,
                        new SpareAttachmentRef(vessel, spareId, attachmentId),
                        cancellationToken
                    )
                );
            }

            return McpToolResults.From(
                await logbookApi.DeleteAttachmentAsync(
                    principal,
                    new AttachmentRef(
                        vessel,
                        projectId!,
                        noteId!,
                        attachmentId
                    ),
                    cancellationToken
                )
            );
        });
}

// An attachment belongs to a note (projectId and noteId) or an item
// (spareId): exactly one.
internal static class McpAttachmentOwner
{
    public static Error? Check(
        string? projectId,
        string? noteId,
        string? spareId
    )
    {
        bool hasNote = projectId is not null || noteId is not null;
        bool hasItem = spareId is not null;
        if (hasNote && hasItem)
        {
            return Error.Validation(
                "Give either projectId and noteId or spareId, not both."
            );
        }

        if (hasItem || (projectId is not null && noteId is not null))
        {
            return null;
        }

        return Error.Validation(
            hasNote
                ? "A note needs both projectId and noteId."
                : "Give projectId and noteId (a note) or spareId (an item)."
        );
    }
}
