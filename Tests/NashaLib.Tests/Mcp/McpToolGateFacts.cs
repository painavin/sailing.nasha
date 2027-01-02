/*
 * Module Name
 *
 *      McpToolGateFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 7
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The role gate on the connector's tools: every tool declares its
 *      roles, each role sees and may call exactly its tools (Public
 *      included), a refused call looks like an unknown tool, and every call
 *      is audited.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaApi.Mcp;
using NashaLib.Common;
using Xunit;
using Role = NashaLib.Common.Role;

namespace NashaLib.Tests;

public class McpToolGateFacts
{
    private const string Scope = "mcp.access";

    // Tool -> the lowest role, as the design says (mcp-connector section 3).
    private static readonly Dictionary<string, Role> _minimum = new()
    {
        ["get_lifetime_stats"] = Role.Public,
        ["list_public_passages"] = Role.Public,
        ["list_posts"] = Role.Public,
        ["get_post"] = Role.Public,
        ["whoami"] = Role.Public,
        ["get_site_info"] = Role.Public,
        ["get_readings"] = Role.Public,
        ["list_timelapse_years"] = Role.Public,
        ["get_timelapse_year"] = Role.Public,
        ["get_latest_gps_fix"] = Role.Crew,
        ["list_track_segments"] = Role.Crew,
        ["list_projects"] = Role.Crew,
        ["get_project"] = Role.Crew,
        ["list_project_notes"] = Role.Crew,
        ["get_attachment_download"] = Role.Crew,
        ["get_logbook_dashboard"] = Role.Crew,
        ["search_logbook"] = Role.Crew,
        ["list_spares"] = Role.Crew,
        ["list_settings"] = Role.Editor,
        ["list_people"] = Role.Editor,
        ["get_alert_status"] = Role.Crew,
        ["list_alert_people"] = Role.Owner,
        ["get_visit_stats"] = Role.Owner,
        ["list_latest_visits"] = Role.Owner,
        ["search_audit_log"] = Role.Owner,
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
        ["delete_attachment"] = Role.Editor,
        // Test-only, in TestMcpHosts.cs: the tools above Public are the Owner-only visit tools and this one.
        ["test_crew"] = Role.Crew,
    };

    // The arguments a tool cannot be called without.
    private static readonly Dictionary<
        string,
        Dictionary<string, object?>
    > _arguments = new()
    {
        ["get_post"] = new() { ["postId"] = "pub-1" },
        ["get_timelapse_year"] = new() { ["year"] = 2031 },
        ["get_project"] = new() { ["projectId"] = "none" },
        ["list_project_notes"] = new() { ["projectId"] = "none" },
        ["get_attachment_download"] = new()
        {
            ["projectId"] = "none",
            ["noteId"] = "none",
            ["attachmentId"] = "none",
        },
        ["search_logbook"] = new() { ["q"] = "winch" },
        ["list_latest_visits"] = new() { ["before"] = "2031-06-01T00:00:00Z" },
        // The write tools: arguments that name nothing that exists, so the
        // API refuses or writes to a throwaway store.
        ["create_note"] = new() { ["projectId"] = "none", ["text"] = "t" },
        ["create_task"] = new()
        {
            ["projectId"] = "none",
            ["name"] = "t",
            ["status"] = "ToDo",
        },
        ["create_spare"] = new()
        {
            ["name"] = "Gate spare",
            ["category"] = "Engines",
            ["onHand"] = 1,
            ["minimum"] = 1,
        },
        ["create_project"] = new()
        {
            ["title"] = "Gate project",
            ["category"] = "Rigging",
            ["priority"] = "Normal",
            ["status"] = "Planned",
        },
        ["create_reading"] = new()
        {
            ["seriesId"] = "none",
            ["value"] = 1,
            ["at"] = "2031-06-01T00:00:00Z",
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
        ["create_attachment"] = new()
        {
            ["projectId"] = "none",
            ["noteId"] = "none",
            ["kind"] = "Photo",
            ["fileName"] = "a.jpg",
            ["contentType"] = "image/jpeg",
            ["sizeBytes"] = 10,
            ["isMoney"] = false,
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
            ["caption"] = "x",
        },
        ["delete_attachment"] = new()
        {
            ["projectId"] = "none",
            ["noteId"] = "none",
            ["attachmentId"] = "none",
        },
        ["set_process_failure_acknowledged"] = new()
        {
            ["at"] = "2031-06-01T00:00:00Z",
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
            ["seriesId"] = "none",
            ["name"] = "t",
            ["unit"] = "h",
        },
        ["update_latest_reading"] = new()
        {
            ["seriesId"] = "none",
            ["value"] = 1,
        },
        ["set_stay_kind"] = new()
        {
            ["segmentId"] = "none",
            ["kind"] = "Marina",
        },
        ["set_leg_end"] = new() { ["segmentId"] = "none", ["ended"] = true },
    };

    // Tools whose API refuses or finds nothing for some callers.
    private static readonly HashSet<string> _apiMayRefuse =
    [
        "get_latest_gps_fix",
        "list_track_segments",
        "get_timelapse_year",
        "get_project",
        "list_project_notes",
        "get_attachment_download",
        "list_projects",
        "get_logbook_dashboard",
        "search_logbook",
        "list_settings",
        "list_people",
        "get_alert_status",
        "list_alert_people",
        "get_readings",
        "create_note",
        "create_task",
        "create_reading",
        "update_task",
        "update_note",
        "update_spare",
        "update_spare_stock",
        "set_process_failure_acknowledged",
        "update_project",
        "update_reading_series",
        "update_latest_reading",
        "set_stay_kind",
        "set_leg_end",
        "create_attachment",
        "complete_attachment_upload",
        "update_attachment",
        "delete_attachment",
    ];

    // The role names a token carries: none is the Public caller.
    public static TheoryData<string, string> Callers()
    {
        TheoryData<string, string> data = [];
        foreach (string host in new[] { "web", "fn" })
        {
            foreach (
                string role in new[]
                {
                    "",
                    "crew",
                    "lookout",
                    "editor",
                    "owner",
                }
            )
            {
                data.Add(host, role);
            }
        }

        return data;
    }

    private static string[] RolesOf(string role) =>
        role.Length == 0 ? [] : [role];

    private static Role LevelOf(string role) =>
        role.Length == 0 ? Role.Public
        : RoleRules.TryParseSiteRoleName(role, out Role parsed) ? parsed
        : Role.Public;

    private static IEnumerable<string> ExpectedTools(string role) =>
        _minimum
            .Where(pair =>
                RoleRules.Satisfies(
                    new HashSet<Role> { LevelOf(role) },
                    pair.Value
                )
            )
            .Select(pair => pair.Key);

    [Fact]
    public void EveryToolMethodDeclaresItsRoles()
    {
        List<MethodInfo> tools = typeof(McpToolGate)
            .Assembly.GetTypes()
            .Where(type =>
                type.GetCustomAttribute<McpServerToolTypeAttribute>()
                    is not null
            )
            .SelectMany(type =>
                type.GetMethods(
                    BindingFlags.Public
                        | BindingFlags.NonPublic
                        | BindingFlags.Instance
                        | BindingFlags.Static
                )
            )
            .Where(method =>
                method.GetCustomAttribute<McpServerToolAttribute>() is not null
            )
            .ToList();

        Assert.NotEmpty(tools);
        List<string> missing = tools
            .Where(method =>
                method.GetCustomAttribute<McpToolAccessAttribute>() is null
            )
            .Select(method => $"{method.DeclaringType?.Name}.{method.Name}")
            .ToList();
        Assert.Empty(missing);

        // The matrix below names every tool, so a new tool must be added.
        Assert.Equal(
            _minimum.Keys.Where(name => name != "test_crew").Order(),
            tools
                .Select(method =>
                    method.GetCustomAttribute<McpServerToolAttribute>()!.Name!
                )
                .Order()
        );
        foreach (MethodInfo method in tools)
        {
            McpToolAccessAttribute access =
                method.GetCustomAttribute<McpToolAccessAttribute>()!;
            string name = method
                .GetCustomAttribute<McpServerToolAttribute>()!
                .Name!;
            Assert.Equal(_minimum[name], access.MinimumRole);
            Assert.Equal(McpToolAreas.Connector, access.Area);
        }
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task EachRoleSeesAndMayCallExactlyItsTools(
        string host,
        string role
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await server.ConnectAsync(
            TestMcpTokens.Bearer(
                new McpTokenRequest { Scope = Scope, Roles = RolesOf(role) }
            )
        );
        string[] expected = ExpectedTools(role).ToArray();

        IList<McpClientTool> listed = await client.ListToolsAsync();
        Assert.Equal(
            expected.Order(),
            listed.Select(tool => tool.Name).Order()
        );

        foreach (string tool in _minimum.Keys)
        {
            if (expected.Contains(tool))
            {
                // The gate let it through; the API may still refuse the
                // caller, which is a tool error and not an exception.
                CallToolResult result = await client.CallToolAsync(
                    tool,
                    _arguments.GetValueOrDefault(tool)
                );
                Assert.NotEmpty(result.Content);
                if (!_apiMayRefuse.Contains(tool))
                {
                    Assert.True(result.IsError != true, tool);
                }
            }
            else
            {
                McpException refused =
                    await Assert.ThrowsAsync<McpProtocolException>(() =>
                        client.CallToolAsync(tool).AsTask()
                    );
                McpException unknown =
                    await Assert.ThrowsAsync<McpProtocolException>(() =>
                        client.CallToolAsync("no_such_tool").AsTask()
                    );
                // No hint that the tool exists: the same words and code.
                Assert.Equal(
                    unknown.Message.Replace("no_such_tool", tool),
                    refused.Message
                );
                Assert.Equal(
                    ((McpProtocolException)unknown).ErrorCode,
                    ((McpProtocolException)refused).ErrorCode
                );
            }
        }
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task APublicCallerCannotSeeOrCallACrewOnlyTool(
        string host,
        string role
    )
    {
        if (role.Length != 0)
        {
            return;
        }

        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await server.ConnectAsync(
            TestMcpTokens.Bearer(
                new McpTokenRequest { Scope = Scope, Roles = null }
            )
        );

        IList<McpClientTool> listed = await client.ListToolsAsync();

        Assert.DoesNotContain(listed, tool => tool.Name == "test_crew");
        await Assert.ThrowsAsync<McpProtocolException>(() =>
            client.CallToolAsync("test_crew").AsTask()
        );
    }

    [Theory]
    [InlineData("web")]
    [InlineData("fn")]
    public async Task WhoAmIGivesTheSignedInIdAndRolesOnly(string host)
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await server.ConnectAsync(
            TestMcpTokens.Bearer(
                new McpTokenRequest
                {
                    Scope = Scope,
                    Roles = ["editor", "crew"],
                }
            )
        );

        CallToolResult result = await client.CallToolAsync("whoami");

        string text = Assert
            .IsType<TextContentBlock>(Assert.Single(result.Content))
            .Text;
        Assert.Equal(
            """{"signedIn":true,"id":"5b3a0c1e-0000-4000-8000-00000000b0a7","roles":["crew","editor"]}""",
            text
        );
        Assert.DoesNotContain(
            TestMcpTokens.TenantId,
            text,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("mcp.access", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("web")]
    [InlineData("fn")]
    public async Task WhoAmINamesGuestForAPersonWithNoRole(string host)
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = null })
        );

        CallToolResult result = await client.CallToolAsync("whoami");

        string text = Assert
            .IsType<TextContentBlock>(Assert.Single(result.Content))
            .Text;
        Assert.Contains("\"signedIn\":true", text, StringComparison.Ordinal);
        Assert.Contains("\"roles\":[", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("web")]
    [InlineData("fn")]
    public async Task EveryCallIsAuditedWithWhoRoleToolScopeAndOutcome(
        string host
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = null })
        );

        await client.CallToolAsync("whoami");
        await client.CallToolAsync("test_crew").AsTask().ContinueWith(_ => { });
        await client.ListToolsAsync();

        // Listing is not a call; the refused call is audited too.
        Assert.Equal(2, server.Audit.Count);
        AuditEntry ok = server.Audit[0];
        Assert.Equal("5b3a0c1e-0000-4000-8000-00000000b0a7", ok.Actor);
        Assert.Equal(AuditActions.McpToolCall, ok.Action);
        Assert.Equal("whoami", ok.TargetId);
        Assert.Equal(
            ["outcome:ok", "role:Public", "scope:mcp.access"],
            ok.ChangedFields
        );
        AuditEntry refused = server.Audit[1];
        Assert.Equal("test_crew", refused.TargetId);
        Assert.Contains("outcome:refused", refused.ChangedFields);
    }
}
