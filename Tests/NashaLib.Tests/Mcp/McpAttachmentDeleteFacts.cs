/*
 * Module Name
 *
 *      McpAttachmentDeleteFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 9
 *
 * Abstract
 *
 *      delete_attachment is thin: a note file or an item file goes to the
 *      API's own delete, and the API's answers and refusals come back.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Logbook;
using Xunit;
using Result = NashaLib.Common.Result;

namespace NashaLib.Tests;

public class McpAttachmentDeleteFacts
{
    private const string ReadyId = "0190f3a2b4c57d8e9f0a1b2c3d4e5f61";
    private const string PendingId = "0190f3a2b4c57d8e9f0a1b2c3d4e5f62";

    private static Task<McpClient> ConnectAsync(
        McpTestHost server,
        string role
    ) =>
        server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = [role] })
        );

    private static string TextOf(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    private static NoteAttachment FileOf(
        string id,
        NoteAttachmentStatus status,
        bool isMoney = false
    ) =>
        new(
            id,
            NoteAttachmentKind.Photo,
            "saw.jpg",
            "image/jpeg",
            1000,
            isMoney,
            status
        );

    // A project with one note, made through the tools.
    private static async Task<(string ProjectId, string NoteId)> SeedNoteAsync(
        McpClient client
    )
    {
        JsonNode project = JsonNode.Parse(
            TextOf(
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
            )
        )!;
        string projectId = project["id"]!.GetValue<string>();
        JsonNode note = JsonNode.Parse(
            TextOf(
                await client.CallToolAsync(
                    "create_note",
                    new Dictionary<string, object?>
                    {
                        ["projectId"] = projectId,
                        ["text"] = "Photos",
                    }
                )
            )
        )!;
        return (projectId, note["id"]!.GetValue<string>());
    }

    private static async Task<string> SeedItemAsync(McpTestHost server)
    {
        InventoryApi inventory =
            server.Services.GetRequiredService<InventoryApi>();
        Result<SpareResponse> item = await inventory.CreateAsync(
            McpWriteToolFacts.PrincipalOf("owner"),
            Vessels.Nasha,
            new CreateSpareRequest("Hacksaw", "Engines", 1, 0)
            {
                Kind = SpareKind.Tool,
            },
            default
        );
        Assert.True(item.IsSuccess, item.ToString());
        Result<Spare> stored = await server
            .Services.GetRequiredService<IInventoryStore>()
            .UpdateAsync(
                Vessels.Nasha,
                item.Value.Id,
                spare =>
                    spare with
                    {
                        Attachments =
                        [
                            FileOf(ReadyId, NoteAttachmentStatus.Ready),
                            FileOf(PendingId, NoteAttachmentStatus.Pending),
                        ],
                    },
                default
            );
        Assert.True(stored.IsSuccess, stored.ToString());
        return item.Value.Id;
    }

    private static async Task<IReadOnlyList<string>> ItemFilesAsync(
        McpTestHost server,
        string spareId
    )
    {
        Result<InventoryResponse> items = await server
            .Services.GetRequiredService<InventoryApi>()
            .ListAsync(
                McpWriteToolFacts.PrincipalOf("owner"),
                Vessels.Nasha,
                null,
                null,
                "Tool",
                default
            );
        return
        [
            .. items
                .Value.Items.Single(item => item.Id == spareId)
                .Attachments.Select(file => file.Id),
        ];
    }

    private static async Task<string> SeedNoteFilesAsync(
        McpTestHost server,
        string projectId,
        string noteId
    )
    {
        // The API's own upload route makes the files; a Money receipt
        // needs a Money editor.
        LogbookApi logbook = server.Services.GetRequiredService<LogbookApi>();
        NashaPrincipal owner = McpWriteToolFacts.PrincipalOf("owner");
        ILocalMediaEndpoint media =
            server.Services.GetRequiredService<ILocalMediaEndpoint>();
        string receiptId = "";
        foreach (bool isMoney in new[] { false, true })
        {
            Result<UploadAttachmentResponse> upload =
                await logbook.RequestUploadAsync(
                    owner,
                    new UploadAttachmentCommand(
                        new NoteRef(Vessels.Nasha, projectId, noteId),
                        new UploadAttachmentRequest(
                            NoteAttachmentKind.Photo,
                            "a.jpg",
                            "image/jpeg",
                            1000,
                            isMoney
                        )
                    ),
                    default
                );
            Assert.True(upload.IsSuccess, upload.ToString());
            string url = upload.Value.Upload!.Url;
            System.Collections.Specialized.NameValueCollection query =
                System.Web.HttpUtility.ParseQueryString(
                    new Uri("http://localhost" + url).Query
                );
            byte[] bytes = new byte[1000];
            new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }.CopyTo(bytes, 0);
            Result put = await media.PutAsync(
                new Uri("http://localhost" + url).AbsolutePath[
                    "/api/local-media/".Length..
                ],
                name => query[name],
                new System.IO.MemoryStream(bytes),
                default
            );
            Assert.True(put.IsSuccess, put.ToString());
            Result<ProjectNoteResponse> done =
                await logbook.CompleteUploadAsync(
                    owner,
                    new AttachmentRef(
                        Vessels.Nasha,
                        projectId,
                        noteId,
                        upload.Value.Attachment.Id
                    ),
                    default
                );
            Assert.True(done.IsSuccess, done.ToString());
            receiptId = isMoney ? upload.Value.Attachment.Id : receiptId;
        }

        return receiptId;
    }

    private static async Task<IReadOnlyList<NoteAttachmentResponse>> FilesAsync(
        McpTestHost server,
        string projectId,
        string role = "owner"
    )
    {
        Result<ProjectNoteListResponse> notes = await server
            .Services.GetRequiredService<LogbookApi>()
            .ListNotesAsync(
                McpWriteToolFacts.PrincipalOf(role),
                new ProjectRef(Vessels.Nasha, projectId),
                default
            );
        return Assert.Single(notes.Value.Notes).Attachments;
    }

    [Fact]
    public async Task ItIsAnEditorToolAnnouncedAsDestructive()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        McpClientTool tool = Assert.Single(await editor.ListToolsAsync(), t =>
            t.Name == "delete_attachment"
        );

        Assert.True(tool.ProtocolTool.Annotations?.DestructiveHint);
        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.Contains("permanently", tool.Description);
        Assert.Contains("cannot be undone", tool.Description);
        Assert.Contains("Confirm with the person", tool.Description);

        foreach (string role in new[] { "crew", "lookout" })
        {
            await using McpClient below = await ConnectAsync(server, role);
            Assert.DoesNotContain(await below.ListToolsAsync(), t =>
                t.Name == "delete_attachment"
            );
        }
    }

    [Fact]
    public async Task ANoteFileIsDeletedThroughTheLogbookRoute()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        (string projectId, string noteId) = await SeedNoteAsync(editor);
        await SeedNoteFilesAsync(server, projectId, noteId);
        IReadOnlyList<NoteAttachmentResponse> before = await FilesAsync(
            server,
            projectId
        );
        string fileId = before.First(file => !file.IsMoney).Id;

        CallToolResult answer = await editor.CallToolAsync(
            "delete_attachment",
            new Dictionary<string, object?>
            {
                ["projectId"] = projectId,
                ["noteId"] = noteId,
                ["attachmentId"] = fileId,
            }
        );

        Assert.True(answer.IsError != true, TextOf(answer));
        JsonNode note = JsonNode.Parse(TextOf(answer))!;
        Assert.Equal(noteId, note["id"]!.GetValue<string>());
        Assert.DoesNotContain(note["attachments"]!.AsArray(), file =>
            file!["id"]!.GetValue<string>() == fileId
        );
        Assert.Equal(
            before.Count - 1,
            (await FilesAsync(server, projectId)).Count
        );
        Assert.Contains(server.Audit, entry =>
            entry.Actor == TestMcpTokens.Oid
            && entry.Action != AuditActions.McpToolCall
        );
    }

    [Fact]
    public async Task AnItemFileIsDeletedThroughTheInventoryRoute()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        string spareId = await SeedItemAsync(server);

        CallToolResult answer = await editor.CallToolAsync(
            "delete_attachment",
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = ReadyId,
            }
        );

        Assert.True(answer.IsError != true, TextOf(answer));
        Assert.Equal(
            spareId,
            JsonNode.Parse(TextOf(answer))!["id"]!.GetValue<string>()
        );
        Assert.Equal([PendingId], await ItemFilesAsync(server, spareId));
    }

    [Fact]
    public async Task BothOwnersOrNoOwnerIsRefusedAndNothingIsDeleted()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        string spareId = await SeedItemAsync(server);

        foreach (
            Dictionary<string, object?> arguments in new[]
            {
                new Dictionary<string, object?>
                {
                    ["projectId"] = "p1",
                    ["noteId"] = "n1",
                    ["spareId"] = spareId,
                    ["attachmentId"] = ReadyId,
                },
                new Dictionary<string, object?> { ["attachmentId"] = ReadyId },
                new Dictionary<string, object?>
                {
                    ["projectId"] = "p1",
                    ["attachmentId"] = ReadyId,
                },
            }
        )
        {
            CallToolResult refused = await editor.CallToolAsync(
                "delete_attachment",
                arguments
            );
            Assert.True(refused.IsError);
            Assert.Contains("projectId", TextOf(refused));
        }

        Assert.Equal(
            [ReadyId, PendingId],
            await ItemFilesAsync(server, spareId)
        );
    }

    [Fact]
    public async Task ARoleBelowEditorIsRefusedByTheApiAndKeepsTheFile()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        string spareId = await SeedItemAsync(server);
        InventoryMediaApi api =
            server.Services.GetRequiredService<InventoryMediaApi>();

        // The tool is hidden below Editor; the API's own answer for the
        // same call is a refusal.
        Result<SpareResponse> crew = await api.DeleteAttachmentAsync(
            McpWriteToolFacts.PrincipalOf("crew"),
            new SpareAttachmentRef(Vessels.Nasha, spareId, ReadyId),
            default
        );
        Assert.True(crew.IsFailure);
        await using McpClient below = await ConnectAsync(server, "crew");
        await Assert.ThrowsAsync<ModelContextProtocol.McpProtocolException>(
            () =>
                below
                    .CallToolAsync(
                        "delete_attachment",
                        new Dictionary<string, object?>
                        {
                            ["spareId"] = spareId,
                            ["attachmentId"] = ReadyId,
                        }
                    )
                    .AsTask()
        );
        Assert.Equal(
            [ReadyId, PendingId],
            await ItemFilesAsync(server, spareId)
        );
    }

    // A link goes through the same create_attachment tool as a file.
    private static async Task<string> AddLinkAsync(
        McpClient editor,
        string projectId,
        string noteId,
        string name
    )
    {
        CallToolResult added = await editor.CallToolAsync(
            "create_attachment",
            new Dictionary<string, object?>
            {
                ["projectId"] = projectId,
                ["noteId"] = noteId,
                ["kind"] = "Link",
                ["url"] = $"https://example.com/{name}",
                ["title"] = name.ToUpperInvariant(),
            }
        );
        Assert.True(added.IsError != true, TextOf(added));
        JsonNode answer = JsonNode.Parse(TextOf(added))!;
        Assert.Equal(
            "Ready",
            answer["attachment"]!["status"]!.GetValue<string>()
        );
        Assert.Null(answer["upload"]);
        return answer["attachment"]!["id"]!.GetValue<string>();
    }

    [Fact]
    public async Task ANoteLinkIsDeletedByIdAndTheOtherLinkStays()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        (string projectId, _) = await SeedNoteAsync(editor);
        JsonNode made = JsonNode.Parse(
            TextOf(
                await editor.CallToolAsync(
                    "create_note",
                    new Dictionary<string, object?>
                    {
                        ["projectId"] = projectId,
                        ["text"] = "Links",
                    }
                )
            )
        )!;
        string noteId = made["id"]!.GetValue<string>();
        string linkId = await AddLinkAsync(editor, projectId, noteId, "a");
        string otherId = await AddLinkAsync(editor, projectId, noteId, "b");

        CallToolResult answer = await editor.CallToolAsync(
            "delete_attachment",
            new Dictionary<string, object?>
            {
                ["projectId"] = projectId,
                ["noteId"] = noteId,
                ["attachmentId"] = linkId,
            }
        );

        Assert.True(answer.IsError != true, TextOf(answer));
        JsonNode note = JsonNode.Parse(TextOf(answer))!;
        JsonArray left = note["attachments"]!.AsArray();
        Assert.Equal(otherId, Assert.Single(left)!["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task AnItemLinkIsDeletedByIdAndNoBlobIsTouched()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        string spareId = await SeedItemAsync(server);
        Result<Spare> stored = await server
            .Services.GetRequiredService<IInventoryStore>()
            .UpdateAsync(
                Vessels.Nasha,
                spareId,
                spare =>
                    spare with
                    {
                        Attachments =
                        [
                            .. spare.Attachments,
                            new NoteAttachment(
                                "0190f3a2b4c57d8e9f0a1b2c3d4e5f63",
                                NoteAttachmentKind.Link,
                                "",
                                "",
                                0,
                                false,
                                NoteAttachmentStatus.Ready
                            )
                            {
                                Url = "https://example.com/manual",
                                Title = "Manual",
                            },
                        ],
                    },
                default
            );
        Assert.True(stored.IsSuccess, stored.ToString());

        CallToolResult answer = await editor.CallToolAsync(
            "delete_attachment",
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = "0190f3a2b4c57d8e9f0a1b2c3d4e5f63",
            }
        );

        Assert.True(answer.IsError != true, TextOf(answer));
        Assert.Equal(
            [ReadyId, PendingId],
            await ItemFilesAsync(server, spareId)
        );
    }

    [Fact]
    public async Task AnUnknownFileIsTheApisNotFoundAndTouchesNothing()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        string spareId = await SeedItemAsync(server);
        (string projectId, string noteId) = await SeedNoteAsync(editor);

        CallToolResult item = await editor.CallToolAsync(
            "delete_attachment",
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = "no-such-file",
            }
        );
        CallToolResult note = await editor.CallToolAsync(
            "delete_attachment",
            new Dictionary<string, object?>
            {
                ["projectId"] = projectId,
                ["noteId"] = noteId,
                ["attachmentId"] = "no-such-file",
            }
        );

        Assert.True(item.IsError);
        Assert.True(note.IsError);
        Assert.Equal(
            [ReadyId, PendingId],
            await ItemFilesAsync(server, spareId)
        );
    }

    [Fact]
    public async Task APendingItemFileIsDeletedAsTheApiDoes()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        string spareId = await SeedItemAsync(server);

        CallToolResult answer = await editor.CallToolAsync(
            "delete_attachment",
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = PendingId,
            }
        );

        Assert.True(answer.IsError != true, TextOf(answer));
        Assert.Equal([ReadyId], await ItemFilesAsync(server, spareId));
    }
}
