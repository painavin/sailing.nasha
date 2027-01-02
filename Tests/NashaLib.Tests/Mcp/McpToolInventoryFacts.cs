/*
 * Module Name
 *
 *      McpToolInventoryFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md sections 6, 8 and 9
 *      docs/architecture/inventory/inventory.md section 11
 *
 * Abstract
 *
 *      The Tools fields of the inventory tools and the item owner of the
 *      three attachment tools: thin wrappers that pass the API's whole
 *      request and answer. Facts that reach InventoryMediaApi or the
 *      kind, price and links rules pass once those streams are merged.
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
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using NashaApi.Apis;
using NashaApi.Mcp;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Logbook;
using Xunit;
using Role = NashaLib.Common.Role;

namespace NashaLib.Tests;

public class McpToolInventoryFacts
{
    private static readonly string[] _allRoles =
    [
        "",
        "guest",
        "lookout",
        "crew",
        "editor",
        "owner",
    ];

    private static Task<McpClient> ConnectAsync(
        McpTestHost server,
        string role
    ) =>
        server.ConnectAsync(
            TestMcpTokens.Bearer(
                new McpTokenRequest { Roles = role.Length == 0 ? null : [role] }
            )
        );

    private static string TextOf(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    private static JsonNode JsonOf(CallToolResult result)
    {
        Assert.True(result.IsError != true, TextOf(result));
        return JsonNode.Parse(TextOf(result))!;
    }

    private static InventoryApi Inventory(McpTestHost server) =>
        server.Services.GetRequiredService<InventoryApi>();

    private static async Task<string> SeedToolAsync(McpTestHost server)
    {
        Result<SpareResponse> tool = await Inventory(server)
            .CreateAsync(
                McpWriteToolFacts.PrincipalOf("owner"),
                Vessels.Nasha,
                new CreateSpareRequest("Hacksaw", "Engines", 1, 0)
                {
                    Kind = SpareKind.Tool,
                    Paid = 24.5m,
                    PurchasedAt = DateTimeOffset.Parse("2026-05-01T00:00:00Z"),
                },
                default
            );
        Assert.True(tool.IsSuccess, tool.ToString());
        return tool.Value.Id;
    }

    private static Dictionary<string, object?> UploadOf(string spareId) =>
        new()
        {
            ["spareId"] = spareId,
            ["kind"] = "Photo",
            ["fileName"] = "saw.jpg",
            ["contentType"] = "image/jpeg",
            ["sizeBytes"] = 1000,
            ["isMoney"] = false,
        };

    [Fact]
    public async Task ListSparesKindAnswersWhatTheApiAnswersForEachRole()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await SeedToolAsync(server);
        InventoryApi inventory = Inventory(server);

        foreach (string role in _allRoles.Where(r => r is not ("" or "guest")))
        {
            await using McpClient client = await ConnectAsync(server, role);
            foreach (string kind in new[] { "All", "Spare", "Tool" })
            {
                CallToolResult actual = await client.CallToolAsync(
                    "list_spares",
                    new Dictionary<string, object?> { ["kind"] = kind }
                );
                CallToolResult api = McpToolResults.From(
                    await inventory.ListAsync(
                        McpWriteToolFacts.PrincipalOf(role),
                        Vessels.Nasha,
                        null,
                        null,
                        kind,
                        default
                    )
                );
                Assert.Equal(api.IsError == true, actual.IsError == true);
                Assert.Equal(TextOf(api), TextOf(actual));
            }
        }
    }

    [Fact]
    public async Task ListSparesPassesTheCursorAndLimitAndAnswersTheTotal()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await SeedToolAsync(server);
        InventoryApi inventory = Inventory(server);
        await inventory.CreateAsync(
            McpWriteToolFacts.PrincipalOf("owner"),
            Vessels.Nasha,
            new CreateSpareRequest("Zinc", "Engines", 1, 0),
            default
        );
        await using McpClient client = await ConnectAsync(server, "crew");

        JsonNode first = JsonOf(
            await client.CallToolAsync(
                "list_spares",
                new Dictionary<string, object?> { ["limit"] = "1" }
            )
        );
        Assert.Equal(2, first["total"]!.GetValue<int>());
        Assert.Single(first["items"]!.AsArray());
        string cursor = first["nextCursor"]!.GetValue<string>();

        JsonNode second = JsonOf(
            await client.CallToolAsync(
                "list_spares",
                new Dictionary<string, object?>
                {
                    ["limit"] = "1",
                    ["cursor"] = cursor,
                }
            )
        );
        Assert.Equal("Zinc", second["items"]![0]!["name"]!.GetValue<string>());
        Assert.Null(second["nextCursor"]);

        CallToolResult bad = await client.CallToolAsync(
            "list_spares",
            new Dictionary<string, object?> { ["cursor"] = "nope" }
        );
        Assert.True(bad.IsError);
    }

    [Fact]
    public async Task ListSparesShowsThePriceToMoneyReadersOnly()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await SeedToolAsync(server);

        await using McpClient editor = await ConnectAsync(server, "editor");
        JsonNode seen = JsonOf(
            await editor.CallToolAsync(
                "list_spares",
                new Dictionary<string, object?> { ["kind"] = "Tool" }
            )
        );
        Assert.Equal(24.5m, seen["items"]![0]!["paid"]!.GetValue<decimal>());

        foreach (string role in new[] { "crew", "lookout" })
        {
            await using McpClient client = await ConnectAsync(server, role);
            JsonNode hidden = JsonOf(
                await client.CallToolAsync(
                    "list_spares",
                    new Dictionary<string, object?> { ["kind"] = "Tool" }
                )
            );
            Assert.Null(hidden["items"]![0]!["paid"]);
            Assert.Null(hidden["toolsSpent"]);
            Assert.Null(hidden["equipmentSpent"]);
        }
    }

    [Fact]
    public async Task CreateAndUpdateSparePassTheWholeRequestToTheApi()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");

        JsonNode created = JsonOf(
            await editor.CallToolAsync(
                "create_spare",
                new Dictionary<string, object?>
                {
                    ["name"] = "Hacksaw",
                    ["category"] = "Engines",
                    ["onHand"] = 1,
                    ["minimum"] = 0,
                    ["kind"] = "Tool",
                    ["paid"] = 24.5,
                    ["purchasedAt"] = "2026-05-01T00:00:00Z",
                }
            )
        );
        Assert.Equal("Tool", created["kind"]!.GetValue<string>());
        Assert.Equal(24.5m, created["paid"]!.GetValue<decimal>());
        Assert.Empty(created["attachments"]!.AsArray());
        string spareId = created["id"]!.GetValue<string>();
        CallToolResult link = await editor.CallToolAsync(
            "create_attachment",
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["kind"] = "Link",
                ["url"] = "https://example.com/saw",
                ["title"] = "Saw",
            }
        );
        Assert.True(link.IsError != true, TextOf(link));

        JsonNode updated = JsonOf(
            await editor.CallToolAsync(
                "update_spare",
                new Dictionary<string, object?>
                {
                    ["spareId"] = spareId,
                    ["name"] = "Hacksaw",
                    ["category"] = "Engines",
                    ["minimum"] = 0,
                    ["kind"] = "Tool",
                    ["paid"] = 30,
                }
            )
        );
        Assert.Equal(30m, updated["paid"]!.GetValue<decimal>());
        // An update never touches the item's attachments.
        Assert.Single(updated["attachments"]!.AsArray());
    }

    [Fact]
    public async Task ASparePriceIsRefusedWithTheApisOwnMessage()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");

        CallToolResult actual = await editor.CallToolAsync(
            "create_spare",
            new Dictionary<string, object?>
            {
                ["name"] = "Impeller",
                ["category"] = "Engines",
                ["onHand"] = 1,
                ["minimum"] = 1,
                ["paid"] = 10,
            }
        );
        CallToolResult api = McpToolResults.From(
            await Inventory(server)
                .CreateAsync(
                    McpWriteToolFacts.PrincipalOf("editor"),
                    Vessels.Nasha,
                    new CreateSpareRequest("Impeller", "Engines", 1, 1)
                    {
                        Paid = 10m,
                    },
                    default
                )
        );
        Assert.True(actual.IsError);
        Assert.Equal(TextOf(api), TextOf(actual));
    }

    [Fact]
    public async Task ACrewOrLookoutCannotReachTheMoneyFieldsOfAWriteTool()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        foreach (string role in new[] { "crew", "lookout" })
        {
            await using McpClient client = await ConnectAsync(server, role);
            Assert.DoesNotContain(await client.ListToolsAsync(), tool =>
                tool.Name is "create_spare" or "update_spare"
            );
            await Assert.ThrowsAsync<McpProtocolException>(async () =>
                await client.CallToolAsync(
                    "create_spare",
                    new Dictionary<string, object?>
                    {
                        ["name"] = "Hacksaw",
                        ["category"] = "Engines",
                        ["onHand"] = 1,
                        ["minimum"] = 0,
                        ["kind"] = "Tool",
                        ["paid"] = 24.5,
                    }
                )
            );
        }

        Result<InventoryResponse> stored = await Inventory(server)
            .ListAsync(
                McpWriteToolFacts.PrincipalOf("owner"),
                Vessels.Nasha,
                null,
                null,
                default
            );
        Assert.Empty(stored.Value.Items);
    }

    [Fact]
    public async Task TheInventoryToolDescriptionsNameTheToolRules()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient owner = await ConnectAsync(server, "owner");
        IList<McpClientTool> listed = await owner.ListToolsAsync();
        string Describe(string name) =>
            Assert.Single(listed, tool => tool.Name == name).Description;

        Assert.Contains("kind", Describe("list_spares"));
        Assert.Contains("Money", Describe("list_spares"));
        foreach (string name in new[] { "create_spare", "update_spare" })
        {
            string text = Describe(name);
            Assert.Contains("Tool", text);
            Assert.Contains("Money", text);
            Assert.Contains("paid", text);
        }

        foreach (
            string name in new[]
            {
                "create_attachment",
                "complete_attachment_upload",
                "get_attachment_download",
            }
        )
        {
            Assert.Contains("spareId", Describe(name));
        }

        // Still no storage key, secret or long-lived address in any of them.
        Assert.DoesNotContain(
            "storage key",
            Describe("get_attachment_download"),
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task AnAttachmentToolNeedsExactlyOneOwner()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");

        Dictionary<string, object?> both = UploadOf("s1");
        both["projectId"] = "p1";
        both["noteId"] = "n1";
        Dictionary<string, object?> neither = UploadOf("s1");
        neither.Remove("spareId");
        Dictionary<string, object?> halfNote = UploadOf("s1");
        halfNote.Remove("spareId");
        halfNote["projectId"] = "p1";

        foreach (
            Dictionary<string, object?> arguments in new[]
            {
                both,
                neither,
                halfNote,
            }
        )
        {
            CallToolResult refused = await editor.CallToolAsync(
                "create_attachment",
                arguments
            );
            Assert.True(refused.IsError);
            Assert.Contains("projectId", TextOf(refused));
        }

        foreach (
            (string tool, string? noteId) in new[]
            {
                ("complete_attachment_upload", (string?)"n1"),
                ("complete_attachment_upload", null),
                ("get_attachment_download", "n1"),
                ("get_attachment_download", null),
            }
        )
        {
            Dictionary<string, object?> arguments = new()
            {
                ["attachmentId"] = "a1",
            };
            if (noteId is not null)
            {
                // A note owner and an item owner together.
                arguments["projectId"] = "p1";
                arguments["noteId"] = noteId;
                arguments["spareId"] = "s1";
            }

            CallToolResult refused = await editor.CallToolAsync(
                tool,
                arguments
            );
            Assert.True(refused.IsError, tool);
            Assert.Contains("projectId", TextOf(refused));
        }
    }

    [Fact]
    public async Task AnItemUploadGoesToTheItemRoutesAndIsTheApisAnswer()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        string spareId = await SeedToolAsync(server);
        await using McpClient editor = await ConnectAsync(server, "editor");

        JsonNode answer = JsonOf(
            await editor.CallToolAsync("create_attachment", UploadOf(spareId))
        );
        string attachmentId = answer["attachment"]!["id"]!.GetValue<string>();
        Assert.Equal(
            "Pending",
            answer["attachment"]!["status"]!.GetValue<string>()
        );
        Assert.NotNull(answer["upload"]!["url"]);

        Result<InventoryResponse> stored = await Inventory(server)
            .ListAsync(
                McpWriteToolFacts.PrincipalOf("owner"),
                Vessels.Nasha,
                null,
                null,
                "Tool",
                default
            );
        Assert.Contains(
            Assert.Single(stored.Value.Items).Attachments,
            attachment => attachment.Id == attachmentId
        );

        // A wrong file is refused as the API refuses it, as an item.
        CallToolResult notUploaded = await editor.CallToolAsync(
            "complete_attachment_upload",
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = attachmentId,
            }
        );
        Assert.True(notUploaded.IsError);

        // A Pending file is not readable: the API's own 404.
        await using McpClient crew = await ConnectAsync(server, "crew");
        CallToolResult pending = await crew.CallToolAsync(
            "get_attachment_download",
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = attachmentId,
            }
        );
        Assert.True(pending.IsError);
    }

    [Fact]
    public async Task AReadyItemFileGivesAReadLinkAndALinkItsOwnAddress()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        string spareId = await SeedToolAsync(server);
        IInventoryStore store =
            server.Services.GetRequiredService<IInventoryStore>();
        Result<Spare> stored = await store.UpdateAsync(
            Vessels.Nasha,
            spareId,
            spare =>
                spare with
                {
                    Attachments =
                    [
                        new NoteAttachment(
                            "0190f3a2b4c57d8e9f0a1b2c3d4e5f61",
                            NoteAttachmentKind.Photo,
                            "saw.jpg",
                            "image/jpeg",
                            1000,
                            false,
                            NoteAttachmentStatus.Ready
                        ),
                        new NoteAttachment(
                            "0190f3a2b4c57d8e9f0a1b2c3d4e5f62",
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
        await using McpClient crew = await ConnectAsync(server, "crew");

        JsonNode answer = JsonOf(
            await crew.CallToolAsync(
                "get_attachment_download",
                new Dictionary<string, object?>
                {
                    ["spareId"] = spareId,
                    ["attachmentId"] = "0190f3a2b4c57d8e9f0a1b2c3d4e5f61",
                }
            )
        );
        Assert.False(string.IsNullOrEmpty(answer["url"]!.GetValue<string>()));
        Assert.NotNull(answer["expiresAt"]);

        CallToolResult link = await crew.CallToolAsync(
            "get_attachment_download",
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["attachmentId"] = "0190f3a2b4c57d8e9f0a1b2c3d4e5f62",
            }
        );
        Assert.True(link.IsError != true, TextOf(link));
        JsonNode linkAnswer = JsonOf(link);
        Assert.StartsWith("https://", linkAnswer["url"]!.GetValue<string>());
        Assert.Null(linkAnswer["expiresAt"]);
    }

    [Fact]
    public async Task AnUpdateWithoutPriceKeepsItAndClearPriceRemovesIt()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        string spareId = await SeedToolAsync(server);
        await using McpClient editor = await ConnectAsync(server, "editor");

        JsonNode kept = JsonOf(
            await editor.CallToolAsync(
                "update_spare",
                new Dictionary<string, object?>
                {
                    ["spareId"] = spareId,
                    ["name"] = "Hacksaw 2",
                    ["category"] = "Engines",
                    ["minimum"] = 0,
                    ["kind"] = "Tool",
                }
            )
        );
        Assert.Equal("Hacksaw 2", kept["name"]!.GetValue<string>());
        Assert.Equal(24.5m, kept["paid"]!.GetValue<decimal>());
        Assert.NotNull(kept["purchasedAt"]);

        JsonNode cleared = JsonOf(
            await editor.CallToolAsync(
                "update_spare",
                new Dictionary<string, object?>
                {
                    ["spareId"] = spareId,
                    ["name"] = "Hacksaw 2",
                    ["category"] = "Engines",
                    ["minimum"] = 0,
                    ["kind"] = "Tool",
                    ["clearPrice"] = true,
                }
            )
        );
        Assert.Null(cleared["paid"]);
        Assert.Null(cleared["purchasedAt"]);
    }

    [Fact]
    public async Task AnItemUploadBelowEditorIsHiddenAsForANote()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        string spareId = await SeedToolAsync(server);
        foreach (string role in new[] { "crew", "lookout" })
        {
            await using McpClient client = await ConnectAsync(server, role);
            await Assert.ThrowsAsync<McpProtocolException>(async () =>
                await client.CallToolAsync(
                    "create_attachment",
                    UploadOf(spareId)
                )
            );
        }
    }
}
