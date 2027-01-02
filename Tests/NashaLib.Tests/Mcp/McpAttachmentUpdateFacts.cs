/*
 * Module Name
 *
 *      McpAttachmentUpdateFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 9
 *
 * Abstract
 *
 *      update_attachment is thin: a note attachment or an item attachment
 *      goes to the API's own update, and the API's answers and refusals come
 *      back.
 *
 * Author
 *
 *      Navin Pai
 *
 */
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

public class McpAttachmentUpdateFacts
{
    private const string FileId = "0190f3a2b4c57d8e9f0a1b2c3d4e5f61";
    private const string LinkId = "0190f3a2b4c57d8e9f0a1b2c3d4e5f63";

    private static Task<McpClient> ConnectAsync(
        McpTestHost server,
        string role
    ) =>
        server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = [role] })
        );

    private static string TextOf(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    private static async Task<string> SeedItemAsync(McpTestHost server)
    {
        Result<SpareResponse> item = await server
            .Services.GetRequiredService<InventoryApi>()
            .CreateAsync(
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
                            new NoteAttachment(
                                FileId,
                                NoteAttachmentKind.Photo,
                                "saw.jpg",
                                "image/jpeg",
                                1000,
                                false,
                                NoteAttachmentStatus.Ready
                            )
                            {
                                Caption = "Old",
                            },
                            new NoteAttachment(
                                LinkId,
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
        return item.Value.Id;
    }

    private static async Task<SpareResponse> ItemAsync(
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
        return items.Value.Items.Single(item => item.Id == spareId);
    }

    private static async Task<JsonNode> CallAsync(
        McpClient client,
        Dictionary<string, object?> arguments
    )
    {
        CallToolResult answer = await client.CallToolAsync(
            "update_attachment",
            arguments
        );
        Assert.True(answer.IsError != true, TextOf(answer));
        return JsonNode.Parse(TextOf(answer))!;
    }

    private static async Task<string> RefusedAsync(
        McpClient client,
        Dictionary<string, object?> arguments
    )
    {
        CallToolResult answer = await client.CallToolAsync(
            "update_attachment",
            arguments
        );
        Assert.True(answer.IsError);
        return TextOf(answer);
    }

    // A note with one link (by create_attachment) and one photo slot, whose
    // file stays Pending.
    private static async Task<(
        string ProjectId,
        string NoteId,
        string LinkId,
        string PhotoId
    )> SeedNoteAsync(McpClient client)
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
                        ["text"] = "Links",
                    }
                )
            )
        )!;
        string noteId = note["id"]!.GetValue<string>();
        JsonNode link = JsonNode.Parse(
            TextOf(
                await client.CallToolAsync(
                    "create_attachment",
                    new Dictionary<string, object?>
                    {
                        ["projectId"] = projectId,
                        ["noteId"] = noteId,
                        ["kind"] = "Link",
                        ["url"] = "https://example.com/a",
                        ["title"] = "A",
                    }
                )
            )
        )!;
        JsonNode photo = JsonNode.Parse(
            TextOf(
                await client.CallToolAsync(
                    "create_attachment",
                    new Dictionary<string, object?>
                    {
                        ["projectId"] = projectId,
                        ["noteId"] = noteId,
                        ["kind"] = "Photo",
                        ["fileName"] = "a.jpg",
                        ["contentType"] = "image/jpeg",
                        ["sizeBytes"] = 1000,
                        ["isMoney"] = false,
                        ["caption"] = "Old",
                    }
                )
            )
        )!;
        return (
            projectId,
            noteId,
            link["attachment"]!["id"]!.GetValue<string>(),
            photo["attachment"]!["id"]!.GetValue<string>()
        );
    }

    [Fact]
    public async Task ItIsAnEditorToolThatIsNotDestructiveAndIsIdempotent()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        McpClientTool tool = Assert.Single(await editor.ListToolsAsync(), t =>
            t.Name == "update_attachment"
        );

        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint);
        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint);

        foreach (string role in new[] { "crew", "lookout" })
        {
            await using McpClient below = await ConnectAsync(server, role);
            Assert.DoesNotContain(await below.ListToolsAsync(), t =>
                t.Name == "update_attachment"
            );
        }
    }

    [Fact]
    public async Task ANoteLinksTitleAndAFilesCaptionChangeOncePerCall()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        (string projectId, string noteId, string linkId, string photoId) =
            await SeedNoteAsync(editor);

        JsonNode titled = await CallAsync(
            editor,
            new Dictionary<string, object?>
            {
                ["projectId"] = projectId,
                ["noteId"] = noteId,
                ["attachmentId"] = linkId,
                ["title"] = "New title",
            }
        );
        JsonNode captioned = await CallAsync(
            editor,
            new Dictionary<string, object?>
            {
                ["projectId"] = projectId,
                ["noteId"] = noteId,
                ["attachmentId"] = photoId,
                ["caption"] = "New caption",
            }
        );

        Assert.Equal(
            "New title",
            titled["attachments"]!
                .AsArray()
                .Single(a => a!["id"]!.GetValue<string>() == linkId)![
                "title"
            ]!.GetValue<string>()
        );
        Assert.Equal(
            "New caption",
            captioned["attachments"]!
                .AsArray()
                .Single(a => a!["id"]!.GetValue<string>() == photoId)![
                "caption"
            ]!.GetValue<string>()
        );
        Assert.Equal(
            2,
            server.Audit.Count(entry =>
                entry.Action == AuditActions.NoteAttachmentUpdate
            )
        );
    }

    [Fact]
    public async Task AnItemFilesCaptionAndLinksTitleChangeAndAreAudited()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        string spareId = await SeedItemAsync(server);

        await CallAsync(
            editor,
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = FileId,
                ["caption"] = "Blade",
            }
        );
        await CallAsync(
            editor,
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = LinkId,
                ["title"] = "Guide",
            }
        );

        SpareResponse item = await ItemAsync(server, spareId);
        Assert.Equal(
            "Blade",
            item.Attachments.Single(file => file.Id == FileId).Caption
        );
        Assert.Equal(
            "Guide",
            item.Attachments.Single(file => file.Id == LinkId).Title
        );
        Assert.Equal(
            2,
            server.Audit.Count(entry =>
                entry.Action == AuditActions.InventoryAttachmentUpdate
            )
        );
    }

    [Fact]
    public async Task BothOwnersOrNoOwnerIsRefusedAndNothingChanges()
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
                    ["attachmentId"] = FileId,
                    ["caption"] = "X",
                },
                new Dictionary<string, object?>
                {
                    ["attachmentId"] = FileId,
                    ["caption"] = "X",
                },
                new Dictionary<string, object?>
                {
                    ["projectId"] = "p1",
                    ["attachmentId"] = FileId,
                    ["caption"] = "X",
                },
            }
        )
        {
            string refused = await RefusedAsync(editor, arguments);
            Assert.Contains("projectId", refused);
        }

        Assert.Equal(
            "Old",
            (await ItemAsync(server, spareId))
                .Attachments.Single(file => file.Id == FileId)
                .Caption
        );
        Assert.DoesNotContain(server.Audit, entry =>
            entry.Action == AuditActions.InventoryAttachmentUpdate
        );
    }

    [Fact]
    public async Task ExactlyOneOfCaptionAndTitleIsRequired()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        string spareId = await SeedItemAsync(server);

        await RefusedAsync(
            editor,
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = FileId,
            }
        );
        await RefusedAsync(
            editor,
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = FileId,
                ["caption"] = "X",
                ["title"] = "Y",
            }
        );

        Assert.DoesNotContain(server.Audit, entry =>
            entry.Action == AuditActions.InventoryAttachmentUpdate
        );
    }

    [Fact]
    public async Task AFileWithATitleAndALinkWithACaptionAreRefusedByTheApi()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        string spareId = await SeedItemAsync(server);

        await RefusedAsync(
            editor,
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = FileId,
                ["title"] = "Nope",
            }
        );
        await RefusedAsync(
            editor,
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = LinkId,
                ["caption"] = "Nope",
            }
        );

        SpareResponse item = await ItemAsync(server, spareId);
        Assert.Equal(
            "Old",
            item.Attachments.Single(file => file.Id == FileId).Caption
        );
        Assert.Equal(
            "Manual",
            item.Attachments.Single(file => file.Id == LinkId).Title
        );
        Assert.DoesNotContain(server.Audit, entry =>
            entry.Action == AuditActions.InventoryAttachmentUpdate
        );
    }

    [Fact]
    public async Task AnUnknownAttachmentIsTheApisNotFound()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        string spareId = await SeedItemAsync(server);

        await RefusedAsync(
            editor,
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = "no-such-file",
                ["caption"] = "X",
            }
        );
    }
}
