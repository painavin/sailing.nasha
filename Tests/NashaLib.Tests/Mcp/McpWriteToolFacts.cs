/*
 * Module Name
 *
 *      McpWriteToolFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md sections 8 and 9
 *
 * Abstract
 *
 *      The write tools of exposure levels 1 to 3 are thin: each is hidden
 *      below the API's role, forwards as the caller so the API's own audit
 *      entry is written, passes the API's refusal on and changes nothing
 *      when refused.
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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaApi.Mcp;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Tracking;
using Xunit;
using Result = NashaLib.Common.Result;
using Role = NashaLib.Common.Role;

namespace NashaLib.Tests;

public class McpWriteToolFacts
{
    // Tool -> the API's role for its route.
    private static readonly Dictionary<string, Role> _minimum = new()
    {
        ["create_note"] = Role.Editor,
        ["create_task"] = Role.Editor,
        ["create_spare"] = Role.Editor,
        ["create_project"] = Role.Editor,
        ["create_reading"] = Role.Editor,
        ["update_task"] = Role.Editor,
        ["update_note"] = Role.Editor,
        ["update_spare"] = Role.Editor,
        ["update_spare_stock"] = Role.Editor,
        ["set_process_failure_acknowledged"] = Role.Owner,
        ["update_project"] = Role.Editor,
        ["update_reading_series"] = Role.Owner,
        ["update_latest_reading"] = Role.Editor,
        ["set_stay_kind"] = Role.Owner,
        ["set_leg_end"] = Role.Owner,
        ["create_attachment"] = Role.Editor,
        ["complete_attachment_upload"] = Role.Editor,
        ["update_attachment"] = Role.Editor,
    };

    private static readonly HashSet<string> _notIdempotent =
    [
        "create_note",
        "create_task",
        "create_spare",
        "create_project",
        "create_reading",
        "update_spare_stock",
        "create_attachment",
    ];

    private static readonly string[] _roles =
    [
        "",
        "crew",
        "lookout",
        "editor",
        "owner",
    ];

    private static readonly DateTimeOffset _at = new(
        2031,
        5,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    public static IReadOnlySet<string> Names { get; } =
        _minimum.Keys.ToHashSet(StringComparer.Ordinal);

    // Arguments that satisfy each tool's required parameters and name
    // nothing that exists.
    private static readonly Dictionary<
        string,
        Dictionary<string, object?>
    > _arguments = new()
    {
        ["create_note"] = new() { ["projectId"] = "none", ["text"] = "t" },
        ["create_task"] = new()
        {
            ["projectId"] = "none",
            ["name"] = "t",
            ["status"] = "ToDo",
        },
        ["create_spare"] = new()
        {
            ["name"] = "Hidden spare",
            ["category"] = "Engines",
            ["onHand"] = 1,
            ["minimum"] = 1,
        },
        ["create_project"] = new()
        {
            ["title"] = "Hidden project",
            ["category"] = "Rigging",
            ["priority"] = "Normal",
            ["status"] = "Planned",
        },
        ["create_reading"] = new()
        {
            ["seriesId"] = "m-hidden01",
            ["value"] = 1,
            ["at"] = "2031-05-01T00:00:00Z",
        },
        ["update_task"] = new()
        {
            ["projectId"] = "none",
            ["taskId"] = "none",
            ["name"] = "t",
            ["status"] = "ToDo",
            ["ifMatch"] = "x",
        },
        ["update_note"] = new()
        {
            ["projectId"] = "none",
            ["noteId"] = "none",
            ["text"] = "t",
            ["ifMatch"] = "x",
        },
        ["update_spare"] = new()
        {
            ["spareId"] = "none",
            ["name"] = "t",
            ["category"] = "Engines",
            ["minimum"] = 1,
        },
        ["update_spare_stock"] = new() { ["spareId"] = "none", ["delta"] = 1 },
        ["set_process_failure_acknowledged"] = new()
        {
            ["at"] = "2031-05-01T00:00:00Z",
        },
        ["update_project"] = new()
        {
            ["projectId"] = "none",
            ["title"] = "t",
            ["category"] = "Rigging",
            ["priority"] = "Normal",
            ["status"] = "Planned",
            ["ifMatch"] = "x",
        },
        ["update_reading_series"] = new()
        {
            ["seriesId"] = "m-hidden01",
            ["name"] = "Hidden series",
            ["unit"] = "h",
        },
        ["update_latest_reading"] = new()
        {
            ["seriesId"] = "m-hidden01",
            ["value"] = 1,
        },
        ["set_stay_kind"] = new()
        {
            ["segmentId"] = "none",
            ["kind"] = "Marina",
        },
        ["set_leg_end"] = new() { ["segmentId"] = "none", ["ended"] = true },
        ["create_attachment"] = new()
        {
            ["projectId"] = "none",
            ["noteId"] = "none",
            ["kind"] = "Photo",
            ["fileName"] = "a.jpg",
            ["contentType"] = "image/jpeg",
            ["sizeBytes"] = 10,
        },
        ["complete_attachment_upload"] = new()
        {
            ["projectId"] = "none",
            ["noteId"] = "none",
            ["attachmentId"] = "none",
        },
        ["update_attachment"] = new()
        {
            ["projectId"] = "none",
            ["noteId"] = "none",
            ["attachmentId"] = "none",
            ["caption"] = "t",
        },
    };

    internal static NashaPrincipal PrincipalOf(string role)
    {
        IdentityKey.TryParse(TestMcpTokens.Oid, out IdentityKey? user);
        RoleRules.TryParseSiteRoleName(role, out Role parsed);
        return new NashaPrincipal
        {
            User = user,
            IdentityProvider = SignInProviders.Entra,
            Roles = new HashSet<Role>
            {
                role.Length == 0 ? Role.Guest : parsed,
            },
        };
    }

    private static Role HeldBy(string role) =>
        RoleRules.TryParseSiteRoleName(role, out Role parsed)
            ? parsed
            : Role.Public;

    private static T Api<T>(McpTestHost server)
        where T : notnull => server.Services.GetRequiredService<T>();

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

    // What the APIs wrote, as the caller: not the connector's own entries.
    private static List<AuditEntry> ApiAudit(McpTestHost server) =>
        server
            .Audit.Where(entry => entry.Action != AuditActions.McpToolCall)
            .ToList();

    // The entries the API wrote for the caller; the run lock adds its own
    // system entries to a tracking edit.
    private static List<AuditEntry> CallerAudit(McpTestHost server) =>
        ApiAudit(server)
            .Where(entry => entry.Actor == TestMcpTokens.Oid)
            .ToList();

    [Fact]
    public async Task WriteToolsDeclareThemselvesAsWritesNotDestructive()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient owner = await ConnectAsync(server, "owner");

        IList<McpClientTool> listed = await owner.ListToolsAsync();

        foreach (string name in Names)
        {
            McpClientTool tool = Assert.Single(listed, t => t.Name == name);
            Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, name);
            Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, name);
            Assert.Equal(
                !_notIdempotent.Contains(name),
                tool.ProtocolTool.Annotations?.IdempotentHint
            );
            Assert.StartsWith(
                "WRITES",
                tool.Description,
                StringComparison.Ordinal
            );
            // No client key: repeating a create repeats the write.
            Assert.DoesNotContain(
                "idempotency",
                tool.ProtocolTool.InputSchema.ToString(),
                StringComparison.OrdinalIgnoreCase
            );
        }

        // The one delete is delete_attachment (own facts); nothing above
        // these levels exists.
        Assert.DoesNotContain(listed, tool =>
            (
                tool.Name.StartsWith("delete_", StringComparison.Ordinal)
                && tool.Name != "delete_attachment"
            )
            || tool.Name
                is "update_post"
                    or "set_passage_visibility"
                    or "create_process_run"
                    or "set_setting"
                    or "send_boat_command"
        );
    }

    [Theory]
    [InlineData("web")]
    [InlineData("fn")]
    public async Task ARoleBelowTheApisRoleCannotSeeOrCallAWriteTool(
        string host
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);

        foreach (string role in _roles)
        {
            await using McpClient client = await ConnectAsync(server, role);
            IList<McpClientTool> listed = await client.ListToolsAsync();
            Role held = role.Length == 0 ? Role.Public : HeldBy(role);
            foreach ((string tool, Role minimum) in _minimum)
            {
                if (held >= minimum)
                {
                    Assert.Contains(listed, t => t.Name == tool);
                    continue;
                }

                Assert.DoesNotContain(listed, t => t.Name == tool);
                McpException refused =
                    await Assert.ThrowsAsync<McpProtocolException>(() =>
                        client.CallToolAsync(tool, _arguments[tool]).AsTask()
                    );
                Assert.Contains("Unknown tool", refused.Message);
            }
        }

        // Every refusal was stopped at the gate: no API wrote anything, and
        // nothing was created.
        Assert.Empty(ApiAudit(server));
        await using McpClient editor = await ConnectAsync(server, "editor");
        JsonNode spares = JsonOf(await editor.CallToolAsync("list_spares"));
        Assert.Empty(spares["items"]!.AsArray());
        JsonNode projects = JsonOf(await editor.CallToolAsync("list_projects"));
        Assert.DoesNotContain(
            "Hidden project",
            projects.ToJsonString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task NoteToolsCarryTheSpentOnDayAndTheApiChecksIt()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient owner = await ConnectAsync(server, "owner");
        JsonNode project = JsonOf(
            await owner.CallToolAsync(
                "create_project",
                new Dictionary<string, object?>
                {
                    ["title"] = "Winch service",
                    ["category"] = "Rigging",
                    ["priority"] = "High",
                    ["status"] = "Planned",
                }
            )
        );
        string projectId = project["id"]!.GetValue<string>();

        JsonNode note = JsonOf(
            await owner.CallToolAsync(
                "create_note",
                new Dictionary<string, object?>
                {
                    ["projectId"] = projectId,
                    ["text"] = "Paid for the winch",
                    ["cost"] = 80,
                    ["spentOn"] = "2020-03-10T12:00:00Z",
                }
            )
        );
        Assert.Equal(
            new DateTimeOffset(2020, 3, 10, 12, 0, 0, TimeSpan.Zero),
            note["spentOn"]!.GetValue<DateTimeOffset>()
        );

        CallToolResult withoutCost = await owner.CallToolAsync(
            "update_note",
            new Dictionary<string, object?>
            {
                ["projectId"] = projectId,
                ["noteId"] = note["id"]!.GetValue<string>(),
                ["text"] = "Paid for the winch",
                ["spentOn"] = "2020-03-10T12:00:00Z",
                ["ifMatch"] = note["etag"]!.GetValue<string>(),
            }
        );
        Assert.True(withoutCost.IsError);

        JsonNode cleared = JsonOf(
            await owner.CallToolAsync(
                "update_note",
                new Dictionary<string, object?>
                {
                    ["projectId"] = projectId,
                    ["noteId"] = note["id"]!.GetValue<string>(),
                    ["text"] = "Paid for the winch",
                    ["cost"] = 80,
                    ["ifMatch"] = note["etag"]!.GetValue<string>(),
                }
            )
        );
        Assert.Null(cleared["spentOn"]);
    }

    [Fact]
    public async Task ProjectWritesReachTheApiAsTheCallerAndTheApiAudits()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient owner = await ConnectAsync(server, "owner");
        LogbookApi logbook = Api<LogbookApi>(server);

        JsonNode project = JsonOf(
            await owner.CallToolAsync(
                "create_project",
                new Dictionary<string, object?>
                {
                    ["title"] = "Winch service",
                    ["category"] = "Rigging",
                    ["priority"] = "High",
                    ["status"] = "Planned",
                    ["money"] = new Dictionary<string, object?>
                    {
                        ["budget"] = 250,
                    },
                }
            )
        );
        string projectId = project["id"]!.GetValue<string>();
        Assert.Equal(250m, project["money"]!["budget"]!.GetValue<decimal>());
        Assert.Single(ApiAudit(server));
        Assert.Equal(TestMcpTokens.Oid, ApiAudit(server)[0].Actor);

        JsonNode task = JsonOf(
            await owner.CallToolAsync(
                "create_task",
                new Dictionary<string, object?>
                {
                    ["projectId"] = projectId,
                    ["name"] = "Grease",
                    ["status"] = "ToDo",
                }
            )
        );
        string taskId = task["id"]!.GetValue<string>();
        JsonNode updatedTask = JsonOf(
            await owner.CallToolAsync(
                "update_task",
                new Dictionary<string, object?>
                {
                    ["projectId"] = projectId,
                    ["taskId"] = taskId,
                    ["name"] = "Grease and test",
                    ["status"] = "Done",
                    ["ifMatch"] = task["etag"]!.GetValue<string>(),
                }
            )
        );
        Assert.Equal("Done", updatedTask["status"]!.GetValue<string>());

        JsonNode note = JsonOf(
            await owner.CallToolAsync(
                "create_note",
                new Dictionary<string, object?>
                {
                    ["projectId"] = projectId,
                    ["text"] = "First note",
                }
            )
        );
        JsonNode updatedNote = JsonOf(
            await owner.CallToolAsync(
                "update_note",
                new Dictionary<string, object?>
                {
                    ["projectId"] = projectId,
                    ["noteId"] = note["id"]!.GetValue<string>(),
                    ["text"] = "Second text",
                    ["ifMatch"] = note["etag"]!.GetValue<string>(),
                }
            )
        );
        Assert.Equal("Second text", updatedNote["text"]!.GetValue<string>());

        JsonNode updated = JsonOf(
            await owner.CallToolAsync(
                "update_project",
                new Dictionary<string, object?>
                {
                    ["projectId"] = projectId,
                    ["title"] = "Winch service 2",
                    ["category"] = "Rigging",
                    ["priority"] = "Low",
                    ["status"] = "Active",
                    ["ifMatch"] = project["etag"]!.GetValue<string>(),
                }
            )
        );
        Assert.Equal("Winch service 2", updated["title"]!.GetValue<string>());

        // Six writes, six entries of the API, all by the caller.
        List<AuditEntry> written = ApiAudit(server);
        Assert.Equal(6, written.Count);
        Assert.All(written, entry =>
            Assert.Equal(TestMcpTokens.Oid, entry.Actor)
        );
        // And the API, asked directly, holds what the tools wrote.
        Result<ProjectDetailResponse> stored = await logbook.GetProjectAsync(
            PrincipalOf("owner"),
            new ProjectRef(Vessels.Nasha, projectId),
            default
        );
        Assert.Equal("Winch service 2", stored.Value.Project.Title);
        Assert.Equal("Grease and test", Assert.Single(stored.Value.Tasks).Name);
        Assert.Equal(1, stored.Value.NotesTotal);
    }

    [Fact]
    public async Task ARefusedProjectWriteIsAToolErrorAndChangesNothing()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");
        LogbookApi logbook = Api<LogbookApi>(server);
        JsonNode project = JsonOf(
            await editor.CallToolAsync(
                "create_project",
                new Dictionary<string, object?>
                {
                    ["title"] = "Keep me",
                    ["category"] = "Rigging",
                    ["priority"] = "Normal",
                    ["status"] = "Planned",
                }
            )
        );
        string projectId = project["id"]!.GetValue<string>();
        int before = server.Audit.Count;

        // A stale etag: the API's refusal, not an exception.
        CallToolResult stale = await editor.CallToolAsync(
            "update_project",
            new Dictionary<string, object?>
            {
                ["projectId"] = projectId,
                ["title"] = "Changed",
                ["category"] = "Rigging",
                ["priority"] = "Normal",
                ["status"] = "Planned",
                ["ifMatch"] = "\"stale\"",
            }
        );
        // An unknown project.
        CallToolResult missing = await editor.CallToolAsync(
            "create_note",
            new Dictionary<string, object?>
            {
                ["projectId"] = "no-such-project",
                ["text"] = "x",
            }
        );

        Assert.True(stale.IsError);
        Assert.True(missing.IsError);
        Result<ProjectDetailResponse> stored = await logbook.GetProjectAsync(
            PrincipalOf("owner"),
            new ProjectRef(Vessels.Nasha, projectId),
            default
        );
        Assert.Equal("Keep me", stored.Value.Project.Title);
        Assert.Equal(0, stored.Value.NotesTotal);
        // Only the gate's two entries: the APIs wrote nothing.
        Assert.Equal(before + 2, server.Audit.Count);
        Assert.DoesNotContain(server.Audit.Skip(before), entry =>
            entry.Action != AuditActions.McpToolCall
        );
    }

    [Fact]
    public async Task SpareWritesReachTheApiAsTheCallerAndARefusalChangesNothing()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient editor = await ConnectAsync(server, "editor");

        JsonNode spare = JsonOf(
            await editor.CallToolAsync(
                "create_spare",
                new Dictionary<string, object?>
                {
                    ["name"] = "Impeller",
                    ["category"] = "Engines",
                    ["onHand"] = 2,
                    ["minimum"] = 1,
                }
            )
        );
        string spareId = spare["id"]!.GetValue<string>();
        JsonNode renamed = JsonOf(
            await editor.CallToolAsync(
                "update_spare",
                new Dictionary<string, object?>
                {
                    ["spareId"] = spareId,
                    ["name"] = "Raw water impeller",
                    ["category"] = "Engines",
                    ["minimum"] = 2,
                    ["critical"] = true,
                }
            )
        );
        Assert.Equal(2, renamed["onHand"]!.GetValue<int>());
        Assert.True(renamed["critical"]!.GetValue<bool>());
        JsonNode used = JsonOf(
            await editor.CallToolAsync(
                "update_spare_stock",
                new Dictionary<string, object?>
                {
                    ["spareId"] = spareId,
                    ["delta"] = -1,
                }
            )
        );
        Assert.Equal(1, used["onHand"]!.GetValue<int>());
        Assert.Equal(3, ApiAudit(server).Count);
        Assert.All(ApiAudit(server), entry =>
            Assert.Equal(TestMcpTokens.Oid, entry.Actor)
        );

        // More than is on hand: the API refuses and the count stays.
        CallToolResult tooMany = await editor.CallToolAsync(
            "update_spare_stock",
            new Dictionary<string, object?>
            {
                ["spareId"] = spareId,
                ["delta"] = -5,
            }
        );
        Assert.True(tooMany.IsError);
        Assert.Equal(3, ApiAudit(server).Count);
        InventoryApi inventory = Api<InventoryApi>(server);
        Result<InventoryResponse> stored = await inventory.ListAsync(
            PrincipalOf("editor"),
            Vessels.Nasha,
            null,
            null,
            default
        );
        Assert.Equal(1, Assert.Single(stored.Value.Items).OnHand);
    }

    [Fact]
    public async Task ReadingWritesReachTheApiAndTheSeriesAudienceIsAParameter()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient owner = await ConnectAsync(server, "owner");
        await using McpClient editor = await ConnectAsync(server, "editor");

        McpClientTool seriesTool = Assert.Single(
            await owner.ListToolsAsync(),
            tool => tool.Name == "update_reading_series"
        );
        Assert.Contains(
            "audience",
            seriesTool.ProtocolTool.InputSchema.ToString(),
            StringComparison.OrdinalIgnoreCase
        );
        JsonNode series = JsonOf(
            await owner.CallToolAsync(
                "update_reading_series",
                new Dictionary<string, object?>
                {
                    ["seriesId"] = "m-stbdeng1",
                    ["name"] = "Starboard engine",
                    ["unit"] = "h",
                    ["kind"] = "Counter",
                    ["category"] = "Engines",
                }
            )
        );
        Assert.Equal("Starboard engine", series["name"]!.GetValue<string>());
        // Left out, a new series starts as Crew, as the API does.
        Assert.Equal("Crew", series["audience"]!.GetValue<string>());

        JsonNode shared = JsonOf(
            await owner.CallToolAsync(
                "update_reading_series",
                new Dictionary<string, object?>
                {
                    ["seriesId"] = "m-stbdeng1",
                    ["name"] = "Starboard engine",
                    ["unit"] = "h",
                    ["audience"] = "Public",
                }
            )
        );
        Assert.Equal("Public", shared["audience"]!.GetValue<string>());
        // Below Owner the tool is not offered, as for every Owner tool.
        await Assert.ThrowsAsync<McpProtocolException>(async () =>
            await editor.CallToolAsync(
                "update_reading_series",
                new Dictionary<string, object?>
                {
                    ["seriesId"] = "m-stbdeng1",
                    ["name"] = "Starboard engine",
                    ["unit"] = "h",
                    ["audience"] = "Crew",
                }
            )
        );

        JsonNode added = JsonOf(
            await editor.CallToolAsync(
                "create_reading",
                new Dictionary<string, object?>
                {
                    ["seriesId"] = "m-stbdeng1",
                    ["value"] = 120.5,
                    ["at"] = _at.ToString("O"),
                }
            )
        );
        Assert.Equal(120.5, added["value"]!.GetValue<double>());
        JsonNode corrected = JsonOf(
            await editor.CallToolAsync(
                "update_latest_reading",
                new Dictionary<string, object?>
                {
                    ["seriesId"] = "m-stbdeng1",
                    ["value"] = 121.5,
                }
            )
        );
        Assert.Equal(121.5, corrected["value"]!.GetValue<double>());
        Assert.Equal(4, ApiAudit(server).Count);
        Assert.All(ApiAudit(server), entry =>
            Assert.Equal(TestMcpTokens.Oid, entry.Actor)
        );

        // An unknown series: the API's refusal, and nothing is written.
        CallToolResult unknown = await editor.CallToolAsync(
            "create_reading",
            new Dictionary<string, object?>
            {
                ["seriesId"] = "m-nonesuch",
                ["value"] = 1,
                ["at"] = _at.ToString("O"),
            }
        );
        Assert.True(unknown.IsError);
        Assert.Equal(4, ApiAudit(server).Count);
    }

    private static async Task<(Segment Stay, Segment Leg)> SeedSegmentsAsync(
        McpTestHost server
    )
    {
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay);
        Segment leg = SegmentStoreContract.Make(5) with { Open = true };
        await Api<ISegmentStore>(server)
            .UpsertAsync(Vessels.Nasha, [stay, leg], CancellationToken.None);
        return (stay, leg);
    }

    [Fact]
    public async Task SetStayKindForwardsToTheApiAndARefusalChangesNothing()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        (Segment stay, Segment leg) = await SeedSegmentsAsync(server);
        await using McpClient owner = await ConnectAsync(server, "owner");

        JsonNode kind = JsonOf(
            await owner.CallToolAsync(
                "set_stay_kind",
                new Dictionary<string, object?>
                {
                    ["segmentId"] = stay.Id,
                    ["kind"] = "Anchor",
                }
            )
        );
        Assert.Equal("Anchor", kind["kind"]!.GetValue<string>());
        Assert.Equal("Owner", kind["source"]!.GetValue<string>());
        Assert.NotEmpty(CallerAudit(server));
        Assert.All(CallerAudit(server), entry =>
            Assert.Equal(TestMcpTokens.Oid, entry.Actor)
        );
        int written = CallerAudit(server).Count;

        CallToolResult noKind = await owner.CallToolAsync(
            "set_stay_kind",
            new Dictionary<string, object?>
            {
                ["segmentId"] = stay.Id,
                ["kind"] = null,
            }
        );
        Assert.True(noKind.IsError);
        Assert.Equal(written, CallerAudit(server).Count);

        // A refused call is not audited and marks nothing.
        int beforeRefusal = CallerAudit(server).Count;
        CallToolResult notAStay = await owner.CallToolAsync(
            "set_stay_kind",
            new Dictionary<string, object?>
            {
                ["segmentId"] = leg.Id,
                ["kind"] = "Marina",
            }
        );
        Assert.True(notAStay.IsError);
        Assert.Equal(beforeRefusal, CallerAudit(server).Count);
        IReadOnlyList<Segment> stored = (
            await Api<ISegmentStore>(server)
                .ListAsync(Vessels.Nasha, new SegmentRange(), default)
        ).Value;
        Assert.Null(stored.Single(segment => segment.Id == leg.Id).StayKind);
        Assert.Equal(
            StayKind.Anchor,
            stored.Single(segment => segment.Id == stay.Id).StayKind
        );
    }

    [Fact]
    public async Task TheTwoTrackingWritesBackToBackAreNotRefusedAsBusy()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        (Segment stay, Segment leg) = await SeedSegmentsAsync(server);
        await using McpClient owner = await ConnectAsync(server, "owner");

        CallToolResult ended = await owner.CallToolAsync(
            "set_leg_end",
            new Dictionary<string, object?>
            {
                ["segmentId"] = leg.Id,
                ["ended"] = true,
            }
        );
        CallToolResult kind = await owner.CallToolAsync(
            "set_stay_kind",
            new Dictionary<string, object?>
            {
                ["segmentId"] = stay.Id,
                ["kind"] = "Anchor",
            }
        );

        Assert.NotEqual(true, ended.IsError);
        Assert.NotEqual(true, kind.IsError);
    }

    [Fact]
    public async Task SetLegEndAndTheFailureNoticeForwardToTheApisForAnOwnerOnly()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        (Segment stay, Segment leg) = await SeedSegmentsAsync(server);
        await using McpClient owner = await ConnectAsync(server, "owner");

        JsonNode ended = JsonOf(
            await owner.CallToolAsync(
                "set_leg_end",
                new Dictionary<string, object?>
                {
                    ["segmentId"] = leg.Id,
                    ["ended"] = true,
                }
            )
        );
        Assert.True(ended["ended"]!.GetValue<bool>());
        Assert.NotEmpty(CallerAudit(server));
        Assert.All(CallerAudit(server), entry =>
            Assert.Equal(TestMcpTokens.Oid, entry.Actor)
        );
        int written = CallerAudit(server).Count;

        // No answer for ended, and a Stay is not a Leg: the API's refusals.
        CallToolResult noAnswer = await owner.CallToolAsync(
            "set_leg_end",
            new Dictionary<string, object?>
            {
                ["segmentId"] = leg.Id,
                ["ended"] = null,
            }
        );
        Assert.True(noAnswer.IsError);
        Assert.Equal(written, CallerAudit(server).Count);

        // A refused call is not audited and marks nothing.
        int beforeRefusal = CallerAudit(server).Count;
        CallToolResult notALeg = await owner.CallToolAsync(
            "set_leg_end",
            new Dictionary<string, object?>
            {
                ["segmentId"] = stay.Id,
                ["ended"] = true,
            }
        );
        Assert.True(notALeg.IsError);
        Assert.Equal(beforeRefusal, CallerAudit(server).Count);
        Segment storedStay = (
            await Api<ISegmentStore>(server)
                .ListAsync(Vessels.Nasha, new SegmentRange(), default)
        ).Value.Single(segment => segment.Id == stay.Id);
        Assert.Null(storedStay.OwnerEndAt);

        // The notice of a failed Reprocess: the API's own answer.
        CallToolResult cleared = await owner.CallToolAsync(
            "set_process_failure_acknowledged",
            new Dictionary<string, object?> { ["at"] = _at.ToString("O") }
        );
        Result direct = await Api<ProcessApi>(server)
            .AcknowledgeFailureAsync(
                PrincipalOf("owner"),
                new ProcessAcknowledgeRequest(_at),
                default
            );
        Assert.Equal(direct.IsFailure, cleared.IsError == true);

        await using McpClient editor = await ConnectAsync(server, "editor");
        foreach (
            string tool in new[]
            {
                "set_stay_kind",
                "set_leg_end",
                "set_process_failure_acknowledged",
            }
        )
        {
            await Assert.ThrowsAsync<McpProtocolException>(() =>
                editor.CallToolAsync(tool, _arguments[tool]).AsTask()
            );
        }
    }
}
