/*
 * Module Name
 *
 *      McpAttachmentToolFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 9
 *      docs/architecture/logbook/photos-and-attachments.md
 *
 * Abstract
 *
 *      The two upload tools are thin: the API's own answers and refusals,
 *      the whole flow on the local media store, and no read address ever
 *      returned.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using Result = NashaLib.Common.Result;

namespace NashaLib.Tests;

public class McpAttachmentToolFacts
{
    private const string Prefix = "/api/local-media/";

    private static Task<McpClient> ConnectAsync(
        McpTestHost server,
        string role
    ) =>
        server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = [role] })
        );

    private static JsonNode JsonOf(CallToolResult result)
    {
        string text = Assert
            .IsType<TextContentBlock>(Assert.Single(result.Content))
            .Text;
        Assert.True(result.IsError != true, text);
        return JsonNode.Parse(text)!;
    }

    // A project with one note, made through the tools.
    private static async Task<(string ProjectId, string NoteId)> SeedNoteAsync(
        McpClient client
    )
    {
        JsonNode project = JsonOf(
            await client.CallToolAsync(
                "create_project",
                new Dictionary<string, object?>
                {
                    ["title"] = "Winch",
                    ["category"] = "Rigging",
                    ["priority"] = "Normal",
                    ["status"] = "Planned",
                }
            )
        );
        string projectId = project["id"]!.GetValue<string>();
        JsonNode note = JsonOf(
            await client.CallToolAsync(
                "create_note",
                new Dictionary<string, object?>
                {
                    ["projectId"] = projectId,
                    ["text"] = "Photos",
                }
            )
        );
        return (projectId, note["id"]!.GetValue<string>());
    }

    private static Dictionary<string, object?> RequestOf(
        string projectId,
        string noteId,
        string kind = "Photo",
        string contentType = "image/jpeg",
        long size = 1000
    ) =>
        new()
        {
            ["projectId"] = projectId,
            ["noteId"] = noteId,
            ["kind"] = kind,
            ["fileName"] = kind == "Photo" ? "winch.jpg" : "manual.pdf",
            ["contentType"] = contentType,
            ["sizeBytes"] = size,
            ["caption"] = "Winch",
            ["isMoney"] = false,
        };

    private static async Task<IReadOnlyList<ProjectNoteResponse>> NotesAsync(
        McpTestHost server,
        string projectId
    )
    {
        Result<ProjectNoteListResponse> notes = await server
            .Services.GetRequiredService<LogbookApi>()
            .ListNotesAsync(
                McpWriteToolFacts.PrincipalOf("owner"),
                new ProjectRef(Vessels.Nasha, projectId),
                default
            );
        return notes.Value.Notes;
    }

    private static Func<string, string?> QueryOf(string url)
    {
        NameValueCollection query = HttpUtility.ParseQueryString(
            new Uri("http://localhost" + url).Query
        );
        return name => query[name];
    }

    private static string BlobOf(string url) =>
        new Uri("http://localhost" + url).AbsolutePath[Prefix.Length..];

    private static byte[] BytesOf(byte[] head, int size)
    {
        byte[] bytes = new byte[size];
        head.CopyTo(bytes, 0);
        return bytes;
    }

    private static readonly byte[] _jpeg = [0xFF, 0xD8, 0xFF, 0xE0];

    private static readonly byte[] _pdf = [.. "%PDF-1.7"u8];

    [Theory]
    [InlineData("editor")]
    [InlineData("owner")]
    public async Task TheRequestStoresAPendingFileAndGivesAWriteOnlyAddress(
        string role
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await ConnectAsync(server, role);
        (string projectId, string noteId) = await SeedNoteAsync(client);

        JsonNode answer = JsonOf(
            await client.CallToolAsync(
                "create_attachment_upload",
                RequestOf(projectId, noteId)
            )
        );

        // What the tool says is what the API holds: one Pending photo.
        ProjectNoteResponse note = Assert.Single(
            await NotesAsync(server, projectId)
        );
        NoteAttachmentResponse stored = Assert.Single(note.Attachments);
        JsonNode attachment = answer["attachment"]!;
        Assert.Equal(stored.Id, attachment["id"]!.GetValue<string>());
        Assert.Equal("Pending", attachment["status"]!.GetValue<string>());
        Assert.Equal("winch.jpg", stored.FileName);
        Assert.Equal("Winch", stored.Caption);
        Assert.False(stored.IsMoney);
        Assert.Null(stored.Capture);
        Assert.Equal("PUT", answer["upload"]!["method"]!.GetValue<string>());
        Assert.Contains(
            Prefix,
            answer["upload"]!["url"]!.GetValue<string>(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task IsMoneyIsARequiredArgument()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await ConnectAsync(server, "editor");
        (string projectId, string noteId) = await SeedNoteAsync(client);
        Dictionary<string, object?> request = RequestOf(projectId, noteId);
        request.Remove("isMoney");

        Assert.Contains(
            "isMoney",
            Assert
                .Single(await client.ListToolsAsync(), tool =>
                    tool.Name == "create_attachment_upload"
                )
                .ProtocolTool.InputSchema.GetProperty("required")
                .ToString(),
            StringComparison.Ordinal
        );
        await Assert.ThrowsAnyAsync<Exception>(async () =>
            JsonOf(
                await client.CallToolAsync("create_attachment_upload", request)
            )
        );
        Assert.Empty(
            Assert.Single(await NotesAsync(server, projectId)).Attachments
        );
    }

    [Fact]
    public async Task IsMoneyFromAMoneyEditorIsAMoneyFileCrewCannotSee()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await ConnectAsync(server, "editor");
        (string projectId, string noteId) = await SeedNoteAsync(client);
        Dictionary<string, object?> request = RequestOf(projectId, noteId);
        request["isMoney"] = true;

        JsonNode answer = JsonOf(
            await client.CallToolAsync("create_attachment_upload", request)
        );

        Assert.True(answer["attachment"]!["isMoney"]!.GetValue<bool>());
        NoteAttachmentResponse stored = Assert.Single(
            Assert.Single(await NotesAsync(server, projectId)).Attachments
        );
        Assert.True(stored.IsMoney);
        Result<ProjectNoteListResponse> asCrew = await server
            .Services.GetRequiredService<LogbookApi>()
            .ListNotesAsync(
                McpWriteToolFacts.PrincipalOf("crew"),
                new ProjectRef(Vessels.Nasha, projectId),
                default
            );
        Assert.Empty(Assert.Single(asCrew.Value.Notes).Attachments);
    }

    [Fact]
    public async Task IsMoneyFromBelowEditorIsRefusedAndStoresNothing()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        await using McpClient crew = await ConnectAsync(server, "crew");
        (string projectId, string noteId) = await SeedNoteAsync(editor);
        Dictionary<string, object?> request = RequestOf(projectId, noteId);
        request["isMoney"] = true;

        // The tool's role gate hides the tool below Editor; the API's own
        // Money check (400) is the same Editor and Owner rule.
        await Assert.ThrowsAsync<McpProtocolException>(async () =>
            await crew.CallToolAsync("create_attachment_upload", request)
        );
        Assert.Empty(
            Assert.Single(await NotesAsync(server, projectId)).Attachments
        );
    }

    [Theory]
    [InlineData("editor")]
    [InlineData("owner")]
    public async Task CaptureIsStoredAndNeverShownToCrew(string role)
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await ConnectAsync(server, role);
        (string projectId, string noteId) = await SeedNoteAsync(client);
        Dictionary<string, object?> request = RequestOf(projectId, noteId);
        request["capture"] = new Dictionary<string, object?>
        {
            ["capturedAt"] = "2027-01-01T10:00:00Z",
            ["latitude"] = 25.5,
            ["longitude"] = -80.25,
        };

        JsonOf(await client.CallToolAsync("create_attachment_upload", request));

        NoteAttachmentResponse stored = Assert.Single(
            Assert.Single(await NotesAsync(server, projectId)).Attachments
        );
        Assert.Equal(25.5, stored.Capture!.Latitude);
        Assert.Equal(-80.25, stored.Capture.Longitude);
        Result<ProjectNoteListResponse> asCrew = await server
            .Services.GetRequiredService<LogbookApi>()
            .ListNotesAsync(
                McpWriteToolFacts.PrincipalOf("crew"),
                new ProjectRef(Vessels.Nasha, projectId),
                default
            );
        Assert.All(Assert.Single(asCrew.Value.Notes).Attachments, attachment =>
            Assert.Null(attachment.Capture)
        );
    }

    [Theory]
    [InlineData(25.5, null)]
    [InlineData(95.0, 10.0)]
    [InlineData(10.0, 190.0)]
    public async Task AnInvalidCaptureIsTheApisErrorAndStoresNothing(
        double? latitude,
        double? longitude
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await ConnectAsync(server, "owner");
        (string projectId, string noteId) = await SeedNoteAsync(client);
        Dictionary<string, object?> request = RequestOf(projectId, noteId);
        request["capture"] = new Dictionary<string, object?>
        {
            ["capturedAt"] = "2027-01-01T10:00:00Z",
            ["latitude"] = latitude,
            ["longitude"] = longitude,
        };

        CallToolResult refused = await client.CallToolAsync(
            "create_attachment_upload",
            request
        );

        Assert.True(refused.IsError);
        Assert.Empty(
            Assert.Single(await NotesAsync(server, projectId)).Attachments
        );
    }

    [Fact]
    public async Task APhotoGoesThroughTheWholeFlowAndBecomesReady()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await ConnectAsync(server, "editor");
        ILocalMediaEndpoint media =
            server.Services.GetRequiredService<ILocalMediaEndpoint>();
        (string projectId, string noteId) = await SeedNoteAsync(client);
        JsonNode answer = JsonOf(
            await client.CallToolAsync(
                "create_attachment_upload",
                RequestOf(projectId, noteId)
            )
        );
        string url = answer["upload"]!["url"]!.GetValue<string>();

        Result put = await media.PutAsync(
            BlobOf(url),
            QueryOf(url),
            new MemoryStream(BytesOf(_jpeg, 1000)),
            default
        );
        Assert.True(put.IsSuccess, put.ToString());
        JsonNode done = JsonOf(
            await client.CallToolAsync(
                "complete_attachment_upload",
                new Dictionary<string, object?>
                {
                    ["projectId"] = projectId,
                    ["noteId"] = noteId,
                    ["attachmentId"] = answer["attachment"]![
                        "id"
                    ]!.GetValue<string>(),
                }
            )
        );

        Assert.Equal(
            "Ready",
            done["attachments"]![0]!["status"]!.GetValue<string>()
        );
        // The answer holds no address of any kind.
        Assert.DoesNotContain(
            "http",
            done.ToJsonString(),
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(
            Prefix,
            done.ToJsonString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AFileThatIsNotWhatItSaidIsDeletedAtComplete()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await ConnectAsync(server, "owner");
        ILocalMediaEndpoint media =
            server.Services.GetRequiredService<ILocalMediaEndpoint>();
        (string projectId, string noteId) = await SeedNoteAsync(client);
        JsonNode answer = JsonOf(
            await client.CallToolAsync(
                "create_attachment_upload",
                RequestOf(projectId, noteId)
            )
        );
        string url = answer["upload"]!["url"]!.GetValue<string>();

        // A PDF sent as a photo.
        Result put = await media.PutAsync(
            BlobOf(url),
            QueryOf(url),
            new MemoryStream(BytesOf(_pdf, 1000)),
            default
        );
        Assert.True(put.IsSuccess, put.ToString());
        CallToolResult done = await client.CallToolAsync(
            "complete_attachment_upload",
            new Dictionary<string, object?>
            {
                ["projectId"] = projectId,
                ["noteId"] = noteId,
                ["attachmentId"] = answer["attachment"]![
                    "id"
                ]!.GetValue<string>(),
            }
        );

        Assert.True(done.IsError);
        Assert.Empty(
            Assert.Single(await NotesAsync(server, projectId)).Attachments
        );
    }

    [Fact]
    public async Task ARefusedRequestIsTheApisErrorAndStoresNothing()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await ConnectAsync(server, "editor");
        (string projectId, string noteId) = await SeedNoteAsync(client);

        CallToolResult wrongType = await client.CallToolAsync(
            "create_attachment_upload",
            RequestOf(projectId, noteId, contentType: "image/png")
        );
        CallToolResult tooBig = await client.CallToolAsync(
            "create_attachment_upload",
            RequestOf(projectId, noteId, size: 100_000_000_000)
        );
        CallToolResult wrongDocument = await client.CallToolAsync(
            "create_attachment_upload",
            RequestOf(projectId, noteId, "Document", "image/jpeg")
        );
        CallToolResult noNote = await client.CallToolAsync(
            "create_attachment_upload",
            RequestOf(projectId, "no-such-note")
        );
        CallToolResult noAttachment = await client.CallToolAsync(
            "complete_attachment_upload",
            new Dictionary<string, object?>
            {
                ["projectId"] = projectId,
                ["noteId"] = noteId,
                ["attachmentId"] = "nothing",
            }
        );

        Assert.All(
            new[] { wrongType, tooBig, wrongDocument, noNote, noAttachment },
            result => Assert.True(result.IsError)
        );
        Assert.Empty(
            Assert.Single(await NotesAsync(server, projectId)).Attachments
        );
    }

    [Fact]
    public async Task ADocumentIsAPdfAndNoToolReturnsAReadAddress()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await ConnectAsync(server, "owner");
        ILocalMediaEndpoint media =
            server.Services.GetRequiredService<ILocalMediaEndpoint>();
        (string projectId, string noteId) = await SeedNoteAsync(client);

        JsonNode answer = JsonOf(
            await client.CallToolAsync(
                "create_attachment_upload",
                RequestOf(
                    projectId,
                    noteId,
                    "Document",
                    "application/pdf",
                    2000
                )
            )
        );

        // The address writes and cannot read.
        string url = answer["upload"]!["url"]!.GetValue<string>();
        Result<LocalMediaFile> read = await media.GetAsync(
            BlobOf(url),
            QueryOf(url),
            default
        );
        Assert.True(read.IsFailure);
        // Only get_attachment_download returns a read address, and no tool
        // returns a storage key.
        IList<McpClientTool> tools = await client.ListToolsAsync();
        Assert.DoesNotContain(tools, tool =>
            tool.Name.Contains("read_link", StringComparison.Ordinal)
            || tool.Name.Contains("storage", StringComparison.Ordinal)
            || tool.Name.Contains("blob", StringComparison.Ordinal)
        );
        Assert.Equal(
            ["get_attachment_download"],
            tools
                .Select(tool => tool.Name)
                .Where(name =>
                    name.Contains("download", StringComparison.Ordinal)
                )
        );
        Assert.Equal(
            [
                "complete_attachment_upload",
                "create_attachment_upload",
                "delete_attachment",
                "get_attachment_download",
            ],
            tools
                .Select(tool => tool.Name)
                .Where(name =>
                    name.Contains("attachment", StringComparison.Ordinal)
                )
                .Order()
        );
    }

    private static async Task<string> UploadReadyAsync(
        McpTestHost server,
        McpClient client,
        string projectId,
        string noteId,
        byte[] bytes
    )
    {
        ILocalMediaEndpoint media =
            server.Services.GetRequiredService<ILocalMediaEndpoint>();
        JsonNode answer = JsonOf(
            await client.CallToolAsync(
                "create_attachment_upload",
                RequestOf(projectId, noteId, size: bytes.Length)
            )
        );
        string url = answer["upload"]!["url"]!.GetValue<string>();
        Result put = await media.PutAsync(
            BlobOf(url),
            QueryOf(url),
            new MemoryStream(bytes),
            default
        );
        Assert.True(put.IsSuccess, put.ToString());
        string id = answer["attachment"]!["id"]!.GetValue<string>();
        JsonOf(
            await client.CallToolAsync(
                "complete_attachment_upload",
                new Dictionary<string, object?>
                {
                    ["projectId"] = projectId,
                    ["noteId"] = noteId,
                    ["attachmentId"] = id,
                }
            )
        );
        return id;
    }

    private static Dictionary<string, object?> DownloadOf(
        string projectId,
        string noteId,
        string attachmentId
    ) =>
        new()
        {
            ["projectId"] = projectId,
            ["noteId"] = noteId,
            ["attachmentId"] = attachmentId,
        };

    [Fact]
    public async Task TheDownloadLinkReadsTheUploadedFileAndIsTheApisAnswer()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        ILocalMediaEndpoint media =
            server.Services.GetRequiredService<ILocalMediaEndpoint>();
        (string projectId, string noteId) = await SeedNoteAsync(editor);
        byte[] bytes = BytesOf(_jpeg, 1000);
        bytes[500] = 7;
        string id = await UploadReadyAsync(
            server,
            editor,
            projectId,
            noteId,
            bytes
        );
        LogbookApi logbook = server.Services.GetRequiredService<LogbookApi>();

        foreach (string role in new[] { "crew", "editor", "owner" })
        {
            await using McpClient client = await ConnectAsync(server, role);
            CallToolResult tool = await client.CallToolAsync(
                "get_attachment_download",
                DownloadOf(projectId, noteId, id)
            );
            Result<AttachmentReadResponse> api =
                await logbook.GetAttachmentReadAsync(
                    McpWriteToolFacts.PrincipalOf(role),
                    new AttachmentRef(Vessels.Nasha, projectId, noteId, id),
                    default
                );
            Assert.True(api.IsSuccess);
            JsonNode link = JsonOf(tool);
            Assert.Equal(
                api.Value.ExpiresAt,
                link["expiresAt"]!.GetValue<DateTimeOffset>()
            );
            string url = link["url"]!.GetValue<string>();
            Result<LocalMediaFile> file = await media.GetAsync(
                BlobOf(url),
                QueryOf(url),
                default
            );
            Assert.True(file.IsSuccess, file.ToString());
            Assert.Equal(bytes, file.Value.Bytes);
        }

        // The call is audited by name only: the link is in no audit entry.
        Assert.DoesNotContain(server.Audit, entry =>
            entry.Action == AuditActions.McpToolCall
            && entry.ChangedFields.Any(field =>
                field.Contains("local-media", StringComparison.Ordinal)
            )
        );
    }

    [Fact]
    public async Task ADownloadIsHiddenBelowCrewAndRefusedForWhatTheApiHides()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        (string projectId, string noteId) = await SeedNoteAsync(editor);

        // Pending: uploaded request only.
        JsonNode pending = JsonOf(
            await editor.CallToolAsync(
                "create_attachment_upload",
                RequestOf(projectId, noteId)
            )
        );
        string pendingId = pending["attachment"]!["id"]!.GetValue<string>();

        // A Money receipt, made through the API (the tool has no flag).
        LogbookApi logbook = server.Services.GetRequiredService<LogbookApi>();
        ILocalMediaEndpoint media =
            server.Services.GetRequiredService<ILocalMediaEndpoint>();
        NashaPrincipal owner = McpWriteToolFacts.PrincipalOf("owner");
        Result<UploadAttachmentResponse> receipt =
            await logbook.RequestUploadAsync(
                owner,
                new UploadAttachmentCommand(
                    new NoteRef(Vessels.Nasha, projectId, noteId),
                    new UploadAttachmentRequest(
                        NoteAttachmentKind.Photo,
                        "receipt.jpg",
                        "image/jpeg",
                        1000,
                        true
                    )
                ),
                default
            );
        Assert.True(receipt.IsSuccess, receipt.ToString());
        string receiptUrl = receipt.Value.Upload.Url;
        Result put = await media.PutAsync(
            BlobOf(receiptUrl),
            QueryOf(receiptUrl),
            new MemoryStream(BytesOf(_jpeg, 1000)),
            default
        );
        Assert.True(put.IsSuccess, put.ToString());
        Result<ProjectNoteResponse> done = await logbook.CompleteUploadAsync(
            owner,
            new AttachmentRef(
                Vessels.Nasha,
                projectId,
                noteId,
                receipt.Value.Attachment.Id
            ),
            default
        );
        Assert.True(done.IsSuccess, done.ToString());
        string receiptId = receipt.Value.Attachment.Id;

        await using McpClient crew = await ConnectAsync(server, "crew");
        Assert.True(
            (
                await crew.CallToolAsync(
                    "get_attachment_download",
                    DownloadOf(projectId, noteId, pendingId)
                )
            ).IsError
        );
        Assert.True(
            (
                await crew.CallToolAsync(
                    "get_attachment_download",
                    DownloadOf(projectId, noteId, receiptId)
                )
            ).IsError
        );
        Assert.True(
            (
                await editor.CallToolAsync(
                    "get_attachment_download",
                    DownloadOf(projectId, noteId, "no-such-file")
                )
            ).IsError
        );
        Assert.True(
            (
                await editor.CallToolAsync(
                    "get_attachment_download",
                    DownloadOf(projectId, noteId, receiptId)
                )
            ).IsError != true
        );

        // Below Crew (no role) the tool is not listed and a call is refused.
        await using McpClient guest = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = null })
        );
        Assert.DoesNotContain(await guest.ListToolsAsync(), tool =>
            tool.Name == "get_attachment_download"
        );
        await Assert.ThrowsAsync<ModelContextProtocol.McpProtocolException>(
            () =>
                guest
                    .CallToolAsync(
                        "get_attachment_download",
                        DownloadOf(projectId, noteId, pendingId)
                    )
                    .AsTask()
        );
    }
}
