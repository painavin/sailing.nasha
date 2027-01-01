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
 *      Photo and PDF uploads to a logbook note: each tool forwards to the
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
public sealed class McpAttachmentWriteTools(LogbookApi logbookApi)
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
            "WRITES: adds a pending photo or PDF to a logbook note and "
                + "returns it with a short-lived, write-only address for "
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
        string projectId,
        string noteId,
        NoteAttachmentKind kind,
        string fileName,
        string contentType,
        long sizeBytes,
        bool isMoney,
        string? caption = null,
        AttachmentCapture? capture = null,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.RequestUploadAsync(
                    principal,
                    new UploadAttachmentCommand(
                        new NoteRef(
                            vesselId ?? Vessels.Nasha,
                            projectId,
                            noteId
                        ),
                        new UploadAttachmentRequest(
                            kind,
                            fileName,
                            contentType,
                            sizeBytes,
                            isMoney
                        )
                        {
                            Caption = caption,
                            Capture = capture,
                        }
                    ),
                    cancellationToken
                )
            )
        );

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
                + "attachment becomes Ready. Returns the note as JSON. "
                + "vesselId defaults to 'nasha'."
        )
    ]
    public Task<CallToolResult> CompleteAttachmentUpload(
        RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken,
        string projectId,
        string noteId,
        string attachmentId,
        string? vesselId = null
    ) =>
        McpToolCalls.AsCallerAsync(context, async principal =>
            McpToolResults.From(
                await logbookApi.CompleteUploadAsync(
                    principal,
                    new AttachmentRef(
                        vesselId ?? Vessels.Nasha,
                        projectId,
                        noteId,
                        attachmentId
                    ),
                    cancellationToken
                )
            )
        );
}
