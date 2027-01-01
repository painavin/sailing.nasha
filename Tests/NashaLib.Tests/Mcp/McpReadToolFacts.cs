/*
 * Module Name
 *
 *      McpReadToolFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md sections 2, 4 and 7
 *      docs/architecture/settings/settings.md section 4
 *      docs/architecture/tracking/gps-fix-privacy.md
 *
 * Abstract
 *
 *      Each read tool answers exactly what its API class answers for the same
 *      person, for each role; a refused caller gets the API's refusal only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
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
using NashaLib.Notify;
using NashaLib.People;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;
using Role = NashaLib.Common.Role;

namespace NashaLib.Tests;

public class McpReadToolFacts
{
    private static readonly string[] _roles =
    [
        "",
        "crew",
        "lookout",
        "editor",
        "owner",
    ];

    // The lowest role the gate lets see each tool; the rest are Public.
    private static readonly Dictionary<string, Role> _minimum = new()
    {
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
    };

    private static readonly string[] _readPrefixes =
    [
        "get_",
        "list_",
        "search_",
    ];

    private static NashaPrincipal PrincipalOf(string role)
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

    private static string TextOf(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    // Calls the tool for each role and compares it with what the API class
    // answers for the same principal, as the tool would send it.
    private static async Task AssertSameForEveryRoleAsync(
        McpTestHost server,
        string tool,
        Dictionary<string, object?>? arguments,
        Func<NashaPrincipal, Task<CallToolResult>> expected
    )
    {
        foreach (string role in _roles)
        {
            await using McpClient client = await server.ConnectAsync(
                TestMcpTokens.Bearer(
                    new McpTokenRequest
                    {
                        Roles = role.Length == 0 ? null : [role],
                    }
                )
            );

            Role minimum = _minimum.GetValueOrDefault(tool, Role.Public);
            RoleRules.TryParseSiteRoleName(role, out Role held);
            if (minimum > (role.Length == 0 ? Role.Public : held))
            {
                // Below the gate: not listed, and a call is "Unknown tool".
                Assert.DoesNotContain(await client.ListToolsAsync(), listed =>
                    listed.Name == tool
                );
                await Assert.ThrowsAsync<McpProtocolException>(() =>
                    client.CallToolAsync(tool, arguments).AsTask()
                );
                continue;
            }

            CallToolResult actual = await client.CallToolAsync(tool, arguments);
            CallToolResult api = await expected(PrincipalOf(role));

            Assert.Equal(api.IsError == true, actual.IsError == true);
            Assert.Equal(TextOf(api), TextOf(actual));
        }
    }

    private static T Api<T>(McpTestHost server)
        where T : notnull => server.Services.GetRequiredService<T>();

    private static string? Key => TestMcpTokens.Oid;

    [Fact]
    public async Task SiteInfoAnswersWhatTheApiAnswers()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");

        await AssertSameForEveryRoleAsync(
            server,
            "get_site_info",
            null,
            async _ =>
                McpToolResults.From(
                    await Api<PublicSiteApi>(server).GetAsync(Key, default)
                )
        );
    }

    [Fact]
    public async Task ReadingsAnswersWhatTheApiAnswersForEachRole()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");

        async Task<CallToolResult> Expected(
            NashaPrincipal principal,
            string? series
        )
        {
            Result<ReadingsReadResult> result = await Api<ReadingsApi>(server)
                .GetAsync(
                    principal,
                    new ReadingsGetQuery(series, null, null, null, "5", Key),
                    default
                );
            return result.IsFailure
                ? McpToolResults.Failed(result.Error)
                : McpToolResults.Json(result.Value.Body);
        }

        await AssertSameForEveryRoleAsync(
            server,
            "get_readings",
            new() { ["limit"] = "5" },
            principal => Expected(principal, null)
        );
        // A series the caller cannot read is the API's not found.
        await AssertSameForEveryRoleAsync(
            server,
            "get_readings",
            new() { ["series"] = "no-such-series", ["limit"] = "5" },
            principal => Expected(principal, "no-such-series")
        );
    }

    [Fact]
    public async Task TimelapseAnswersWhatTheApiAnswersForEachRole()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");

        await AssertSameForEveryRoleAsync(
            server,
            "list_timelapse_years",
            null,
            async principal =>
                McpToolResults.From(
                    await Api<TimelapseApi>(server)
                        .GetYearsAsync(principal, Key, default)
                )
        );
        await AssertSameForEveryRoleAsync(
            server,
            "get_timelapse_year",
            new() { ["year"] = 2031 },
            async principal =>
                McpToolResults.From(
                    await Api<TimelapseApi>(server)
                        .GetYearAsync(principal, 2031, Key, default)
                )
        );
    }

    [Fact]
    public async Task ThePositionIsNeverGivenBelowCrewAndIsTheApisAbove()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        Result<GpsFixWriteCounts> written = await Api<IGpsFixStore>(server)
            .WriteAsync(
                [
                    new GpsFix(
                        Vessels.Nasha,
                        "sample",
                        GpsFixSourceKind.Import,
                        "mcp-test-1",
                        TestMcpTokens.Now.AddHours(-1),
                        26.1,
                        -80.1,
                        true
                    ),
                ],
                CancellationToken.None
            );
        Assert.True(written.IsSuccess);

        await AssertSameForEveryRoleAsync(
            server,
            "get_latest_gps_fix",
            null,
            async principal =>
                McpToolResults.From(
                    await Api<TrackingApi>(server)
                        .GetLatestAsync(principal, null, default)
                )
        );
        await AssertSameForEveryRoleAsync(
            server,
            "list_track_segments",
            null,
            async principal =>
                McpToolResults.From(
                    await Api<SegmentsApi>(server)
                        .GetSegmentsAsync(
                            principal,
                            new SegmentsQuery(),
                            default
                        )
                )
        );

        // The explicit rule: a caller below Crew never sees the tools.
        await using McpClient guest = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = null })
        );
        foreach (
            string tool in new[] { "get_latest_gps_fix", "list_track_segments" }
        )
        {
            await Assert.ThrowsAsync<McpProtocolException>(() =>
                guest.CallToolAsync(tool).AsTask()
            );
        }

        await using McpClient crew = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = ["crew"] })
        );
        CallToolResult seen = await crew.CallToolAsync("get_latest_gps_fix");
        Assert.True(seen.IsError != true);
        Assert.Contains("26.1", TextOf(seen), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LogbookToolsAnswerWhatTheApiAnswersForEachRole()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        LogbookApi logbook = Api<LogbookApi>(server);
        Result<ProjectResponse> created = await logbook.CreateProjectAsync(
            PrincipalOf("owner"),
            new CreateProjectCommand(
                Vessels.Nasha,
                new ProjectRequest(
                    "Winch",
                    null,
                    "Rigging",
                    ProjectPriority.Normal,
                    ProjectStatus.Planned,
                    null,
                    null,
                    null,
                    null,
                    null
                )
            ),
            default
        );
        Assert.True(created.IsSuccess);
        string id = created.Value.Id;
        ProjectRef project = new(Vessels.Nasha, id);

        await AssertSameForEveryRoleAsync(
            server,
            "list_projects",
            new() { ["limit"] = "5" },
            async principal =>
                McpToolResults.From(
                    await logbook.ListProjectsAsync(
                        principal,
                        new ListProjectsQuery(Vessels.Nasha) { Limit = "5" },
                        default
                    )
                )
        );
        await AssertSameForEveryRoleAsync(
            server,
            "list_projects",
            new() { ["kind"] = "Maintenance" },
            async principal =>
                McpToolResults.From(
                    await logbook.ListProjectsAsync(
                        principal,
                        new ListProjectsQuery(Vessels.Nasha)
                        {
                            Kind = "Maintenance",
                        },
                        default
                    )
                )
        );
        await AssertSameForEveryRoleAsync(
            server,
            "get_project",
            new() { ["projectId"] = id },
            async principal =>
                McpToolResults.From(
                    await logbook.GetProjectAsync(principal, project, default)
                )
        );
        await AssertSameForEveryRoleAsync(
            server,
            "list_project_notes",
            new() { ["projectId"] = id },
            async principal =>
                McpToolResults.From(
                    await logbook.ListNotesAsync(principal, project, default)
                )
        );
        await AssertSameForEveryRoleAsync(
            server,
            "get_logbook_dashboard",
            new() { ["kind"] = "Maintenance" },
            async principal =>
                McpToolResults.From(
                    await logbook.GetDashboardAsync(
                        principal,
                        Vessels.Nasha,
                        "Maintenance",
                        default
                    )
                )
        );
        await AssertSameForEveryRoleAsync(
            server,
            "search_logbook",
            new() { ["q"] = "winch" },
            async principal =>
                McpToolResults.From(
                    await logbook.SearchAsync(
                        principal,
                        new SearchLogbookQuery(Vessels.Nasha, "winch"),
                        default
                    )
                )
        );
    }

    [Fact]
    public async Task ListSettingsAnswersWhatTheApiAnswersForEachRole()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        SettingsApi settings = Api<SettingsApi>(server);

        await AssertSameForEveryRoleAsync(
            server,
            "list_settings",
            null,
            async principal =>
                McpToolResults.From(
                    McpSettingsTools.Hidden(
                        await settings.ListAsync(principal, default)
                    )
                )
        );
    }

    [Theory]
    [InlineData("editor")]
    [InlineData("owner")]
    public async Task ListSettingsKeepsTheRowsOfTheCallersRoleAndNoSensitiveValue(
        string role
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = [role] })
        );

        CallToolResult result = await client.CallToolAsync("list_settings");

        Assert.True(result.IsError != true);
        SettingsResponse? answer = JsonSerializer.Deserialize<SettingsResponse>(
            TextOf(result),
            JsonSerializerOptions.Web
        );
        Assert.NotNull(answer);
        Role held = role == "owner" ? Role.Owner : Role.Editor;
        HashSet<string> readable = SettingsCatalog
            .All.Where(definition =>
                RoleRules.Satisfies(
                    new HashSet<Role> { held },
                    definition.ReadRole
                )
            )
            .Select(definition => definition.Key)
            .ToHashSet();
        // Exactly the rows the settings page lists for this role.
        Assert.Equal(
            readable.Order(),
            answer.Settings.Select(setting => setting.Key).Order()
        );
        List<SettingView> sensitive = answer
            .Settings.Where(setting => setting.Sensitive)
            .ToList();
        Assert.Equal(role == "owner", sensitive.Count > 0);
        Assert.All(sensitive, setting =>
        {
            Assert.Null(setting.Value);
            Assert.Null(setting.Default);
        });
    }

    [Fact]
    public void HiddenDropsTheValueAndDefaultOfASensitiveRowOnly()
    {
        static SettingView Row(string key, bool sensitive) =>
            new(
                key,
                "general",
                "Site",
                key,
                "",
                "text",
                "setting",
                JsonValue.Create("kept"),
                JsonValue.Create("dflt"),
                false,
                "etag",
                null,
                null,
                null,
                null,
                0,
                false,
                0,
                "none",
                true,
                sensitive,
                false,
                false,
                "none",
                []
            );

        Result<SettingsResponse> listed = new SettingsResponse(
            [],
            [Row("plain", false), Row("secret", true)]
        );

        SettingsResponse hidden = McpSettingsTools.Hidden(listed).Value;

        Assert.Equal("kept", hidden.Settings[0].Value!.GetValue<string>());
        Assert.Equal("dflt", hidden.Settings[0].Default!.GetValue<string>());
        Assert.Null(hidden.Settings[1].Value);
        Assert.Null(hidden.Settings[1].Default);
        Assert.Equal("secret", hidden.Settings[1].Key);
    }

    [Fact]
    public async Task AlertToolsAnswerWhatTheApiAnswersForEachRole()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        AlertsApi alerts = Api<AlertsApi>(server);

        await AssertSameForEveryRoleAsync(
            server,
            "get_alert_status",
            null,
            async principal =>
                McpToolResults.From(
                    await alerts.GetStatusAsync(principal, default)
                )
        );
        await AssertSameForEveryRoleAsync(
            server,
            "list_alert_people",
            null,
            async principal =>
                McpToolResults.From(
                    McpAlertTools.Hidden(
                        await alerts.ListPeopleAsync(principal, default)
                    )
                )
        );
    }

    [Fact]
    public async Task ListPeopleAnswersWhatTheApiAnswersForEachRole()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        SettingsApi settings = Api<SettingsApi>(server);

        await AssertSameForEveryRoleAsync(
            server,
            "list_people",
            null,
            async principal =>
                McpToolResults.From(
                    await settings.PeopleAsync(
                        principal,
                        null,
                        null,
                        null,
                        null,
                        default
                    )
                )
        );
        // A bad role is the API's validation error, passed on.
        await AssertSameForEveryRoleAsync(
            server,
            "list_people",
            new() { ["role"] = "admiral" },
            async principal =>
                McpToolResults.From(
                    await settings.PeopleAsync(
                        principal,
                        "admiral",
                        null,
                        null,
                        null,
                        default
                    )
                )
        );
    }

    [Fact]
    public void HiddenAlertPeopleNeverCarryAPersonId()
    {
        Result<AlertPeopleResponse> listed = new AlertPeopleResponse([
            new AlertPersonView(
                "oid-1",
                "Sam",
                ["crew"],
                new AlertPushoverView(true, null),
                "s•••@example.com",
                true,
                1,
                true
            ),
        ]);

        AlertPersonView person = Assert.Single(
            McpAlertTools.Hidden(listed).Value.People
        );

        Assert.Equal("", person.PersonId);
        Assert.Equal("Sam", person.Name);
        Assert.Equal("s•••@example.com", person.Email);
    }

    [Fact]
    public async Task NoToolSubscribesSendsChecksOrTouchesATokenOrEmail()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = ["owner"] })
        );

        IList<McpClientTool> listed = await client.ListToolsAsync();

        // Every alerts tool is a read; none can send or change anything.
        Assert.Equal(
            ["get_alert_status", "list_alert_people"],
            listed
                .Select(tool => tool.Name)
                .Where(name => name.Contains("alert", StringComparison.Ordinal))
                .Order()
        );
        Assert.DoesNotContain(listed, tool =>
            tool.Name.Contains("token", StringComparison.Ordinal)
            || tool.Name.Contains("subscri", StringComparison.Ordinal)
            || tool.Name.Contains("email", StringComparison.Ordinal)
            || tool.Name.StartsWith("send", StringComparison.Ordinal)
            || tool.Name.StartsWith("check", StringComparison.Ordinal)
        );
        // The naming rule: reads are get_, list_ or search_, writes are
        // create_, update_ or set_; whoami is the one exception.
        Assert.All(listed, tool =>
            Assert.True(
                tool.Name is "whoami" or "test_crew"
                    || _readPrefixes.Any(prefix =>
                        tool.Name.StartsWith(prefix, StringComparison.Ordinal)
                    )
                    || McpWriteToolFacts.Names.Contains(tool.Name),
                tool.Name
            )
        );
    }

    [Fact]
    public async Task ListSparesAnswersWhatTheApiAnswersForEachRole()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        InventoryApi inventory = Api<InventoryApi>(server);
        Result<SpareResponse> created = await inventory.CreateAsync(
            PrincipalOf("owner"),
            Vessels.Nasha,
            new CreateSpareRequest("Impeller", "Engines", 1, 2),
            default
        );
        Assert.True(created.IsSuccess);

        await AssertSameForEveryRoleAsync(
            server,
            "list_spares",
            null,
            async principal =>
                McpToolResults.From(
                    await inventory.ListAsync(
                        principal,
                        Vessels.Nasha,
                        null,
                        null,
                        default
                    )
                )
        );
        await AssertSameForEveryRoleAsync(
            server,
            "list_spares",
            new() { ["view"] = "LowStock", ["q"] = "impeller" },
            async principal =>
                McpToolResults.From(
                    await inventory.ListAsync(
                        principal,
                        Vessels.Nasha,
                        "LowStock",
                        "impeller",
                        default
                    )
                )
        );

        await using McpClient crew = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = ["crew"] })
        );
        CallToolResult seen = await crew.CallToolAsync("list_spares");
        Assert.True(seen.IsError != true);
        Assert.Contains("Impeller", TextOf(seen), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListSparesRefusalsAndOtherVesselsAreErrors()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        InventoryApi inventory = Api<InventoryApi>(server);
        await using McpClient owner = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = ["owner"] })
        );

        // A bad view is the API's own refusal, sent as an error result.
        CallToolResult badView = await owner.CallToolAsync(
            "list_spares",
            new Dictionary<string, object?> { ["view"] = "Nonsense" }
        );
        CallToolResult badViewApi = McpToolResults.From(
            await inventory.ListAsync(
                PrincipalOf("owner"),
                Vessels.Nasha,
                "Nonsense",
                null,
                default
            )
        );
        Assert.True(badView.IsError);
        Assert.Equal(TextOf(badViewApi), TextOf(badView));

        // Another vessel's id is not guessable: same answer as for no vessel.
        CallToolResult other = await owner.CallToolAsync(
            "list_spares",
            new Dictionary<string, object?> { ["vesselId"] = "other-boat" }
        );
        CallToolResult otherApi = McpToolResults.From(
            await inventory.ListAsync(
                PrincipalOf("owner"),
                "other-boat",
                null,
                null,
                default
            )
        );
        Assert.True(other.IsError);
        Assert.Equal(TextOf(otherApi), TextOf(other));
    }

    [Fact]
    public async Task AuditSearchIsOwnerOnlyHiddenBelowAndAnswersWhatTheApiAnswers()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        IAuditLog log = Api<IAuditLog>(server);
        for (int entryIdx = 0; entryIdx < 3; entryIdx++)
        {
            await log.AppendAsync(
                new AuditEntry(
                    TestMcpTokens.Now.AddMinutes(-entryIdx),
                    TestMcpTokens.Oid,
                    Vessels.Nasha,
                    AuditActions.ProjectUpdate,
                    "project",
                    $"p{entryIdx}",
                    ["status"]
                ),
                default
            );
        }

        // The gate audits each call as an mcp-tool, so ask for projects only.
        Dictionary<string, object?> arguments = new()
        {
            ["targetType"] = "project",
            ["pageSize"] = "2",
        };
        AuditSearchApi api = Api<AuditSearchApi>(server);
        await AssertSameForEveryRoleAsync(
            server,
            "search_audit_log",
            arguments,
            async principal =>
                McpToolResults.From(
                    await api.SearchAsync(
                        principal,
                        new AuditSearchRequest
                        {
                            TargetType = "project",
                            PageSize = "2",
                        },
                        default
                    )
                )
        );

        await using McpClient owner = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = ["owner"] })
        );
        IList<McpClientTool> listed = await owner.ListToolsAsync();
        McpClientTool tool = Assert.Single(listed, listed =>
            listed.Name == "search_audit_log"
        );
        Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
        CallToolResult bad = await owner.CallToolAsync(
            "search_audit_log",
            new Dictionary<string, object?> { ["cursor"] = "garbage" }
        );
        Assert.True(bad.IsError);

        await using McpClient editor = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = ["editor"] })
        );
        Assert.DoesNotContain(await editor.ListToolsAsync(), listed =>
            listed.Name == "search_audit_log"
        );
        await Assert.ThrowsAsync<McpProtocolException>(() =>
            editor.CallToolAsync("search_audit_log").AsTask()
        );
    }

    [Fact]
    public async Task VisitToolsAreOwnerOnlyAndHiddenBelow()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        VisitStatsApi api = Api<VisitStatsApi>(server);
        string before = TestMcpTokens.Now.ToString("O");

        await using McpClient owner = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = ["owner"] })
        );
        CallToolResult stats = await owner.CallToolAsync("get_visit_stats");
        CallToolResult statsApi = McpToolResults.From(
            await api.GetAsync(PrincipalOf("owner"), default)
        );
        Assert.Equal(statsApi.IsError == true, stats.IsError == true);
        Assert.Equal(TextOf(statsApi), TextOf(stats));

        CallToolResult latest = await owner.CallToolAsync(
            "list_latest_visits",
            new Dictionary<string, object?> { ["before"] = before }
        );
        CallToolResult latestApi = McpToolResults.From(
            await api.GetLatestAsync(PrincipalOf("owner"), before, default)
        );
        Assert.Equal(latestApi.IsError == true, latest.IsError == true);
        Assert.Equal(TextOf(latestApi), TextOf(latest));

        // Below Owner the tools are not listed and a call is "Unknown tool".
        await using McpClient editor = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = ["editor"] })
        );
        IList<McpClientTool> listed = await editor.ListToolsAsync();
        Assert.DoesNotContain(listed, tool => tool.Name == "get_visit_stats");
        Assert.DoesNotContain(listed, tool =>
            tool.Name == "list_latest_visits"
        );
        await Assert.ThrowsAsync<McpProtocolException>(() =>
            editor.CallToolAsync("get_visit_stats").AsTask()
        );
    }

    [Fact]
    public async Task ReadToolsKeyTheRateLimitOnTheCaller()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = null })
        );

        await client.CallToolAsync("get_site_info");
        await client.CallToolAsync("get_readings");

        List<string?> keys = server
            .Limiter.Calls.Where(call =>
                call.Policy == RateLimitPolicies.PublicSite.Name
                || call.Policy == RateLimitPolicies.PublicReadings.Name
            )
            .Select(call => call.Key)
            .ToList();
        Assert.Equal([TestMcpTokens.Oid, TestMcpTokens.Oid], keys);
    }
}
