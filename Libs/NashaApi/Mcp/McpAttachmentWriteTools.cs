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
 *      Photo and PDF uploads to a logbook note or item, and their deletion: each tool forwards to the
 *      LogbookApi method its route calls, as the caller. The file itself
 *      goes straight to the write-only address the first tool returns.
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
            Name = "create_attachment_upload",
            ReadOnly = false,
            Destructive = false,
            Idempotent = false
        ),
        McpToolAccess(McpToolAreas.Connector, Role.Editor),
        Description(
            "WRITES: adds a pending photo or PDF to a logbook note "
                + "(projectId and noteId) or to an inventory item "
                + "(spareId), exactly one of the two, and returns it with a short-lived, write-only address for "
                + "ONE file (url, method, headers, expiresAt). PUT the "
                + "file to that address yourself, with that method and "
                + "those headers (for example curl -T), then call "
                + "complete_attachment_upload. kind is Photo (JPEG or "
                + "WebP, at most the site's Largest photo setting, 1 MB "
                + "unless the Owner changed it; a larger photo is "
                + "refused and the refusal names the current limit; "
                + "nothing shrinks or re-encodes it, so shrink it first, "
                + "for example sips -Z 2048 on a Mac) or Document (PDF "
                + "only). "
                + "sizeBytes must be the exact size. You must state isMoney on "
                + "every call: true for receipts, invoices and quotes "
                + "(Money area; only Money editors may, otherwise the "
                + "site refuses), false for everything else (Logbook "
                + "area, visible to everyone who can read the logbook). "
                + "Optional capture (capturedAt UTC, latitude -90 to 90, "
                + "longitude -180 to 180; both coordinates or neither) is "
                + "when and where the photo was taken, kept for Editor "
                + "and Owner only. Upload one file at a "
                + "time per note. No video: put YouTube links in a "
                + "note's links. Repeating the call adds another pending "
                + "file. vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> CreateAttachmentUpload(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        NoteAttachmentKind kind,
        string fileName,
        string contentType,
        long sizeBytes,
        bool isMoney,
        string? projectId = null,
        string? noteId = null,
        string? spareId = null,
        string? caption = null,
        AttachmentCapture? capture = null,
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

            UploadAttachmentRequest request = new(
                kind,
                fileName,
                contentType,
                sizeBytes,
                isMoney
            )
            {
                Caption = caption,
                Capture = capture,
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
            "WRITES: tells the site the file has been PUT to the address "
                + "create_attachment_upload returned. The site checks the "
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
