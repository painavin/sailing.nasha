/*
 * Module Name
 *
 *      McpReadToolFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md sections 2, 4 and 7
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
        ["latest_gps_fix"] = Role.Crew,
        ["track_segments"] = Role.Crew,
        ["list_projects"] = Role.Crew,
        ["get_project"] = Role.Crew,
        ["list_project_notes"] = Role.Crew,
        ["logbook_dashboard"] = Role.Crew,
        ["logbook_search"] = Role.Crew,
        ["logbook_settings"] = Role.Crew,
        ["list_spares"] = Role.Crew,
        ["visit_stats"] = Role.Owner,
        ["latest_visits"] = Role.Owner,
    };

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

        await AssertSameForEveryRoleAsync(server, "site_info", null, async _ =>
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
            "readings",
            new() { ["limit"] = "5" },
            principal => Expected(principal, null)
        );
        // A series the caller cannot read is the API's not found.
        await AssertSameForEveryRoleAsync(
            server,
            "readings",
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
            "timelapse_years",
            null,
            async principal =>
                McpToolResults.From(
                    await Api<TimelapseApi>(server)
                        .GetYearsAsync(principal, Key, default)
                )
        );
        await AssertSameForEveryRoleAsync(
            server,
            "timelapse_year",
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
            "latest_gps_fix",
            null,
            async principal =>
                McpToolResults.From(
                    await Api<TrackingApi>(server)
                        .GetLatestAsync(principal, null, default)
                )
        );
        await AssertSameForEveryRoleAsync(
            server,
            "track_segments",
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
        foreach (string tool in new[] { "latest_gps_fix", "track_segments" })
        {
            await Assert.ThrowsAsync<McpProtocolException>(() =>
                guest.CallToolAsync(tool).AsTask()
            );
        }

        await using McpClient crew = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = ["crew"] })
        );
        CallToolResult seen = await crew.CallToolAsync("latest_gps_fix");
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
            "logbook_dashboard",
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
            "logbook_search",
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
        await AssertSameForEveryRoleAsync(
            server,
            "logbook_settings",
            null,
            async principal =>
                McpToolResults.From(
                    await logbook.GetSettingsAsync(
                        principal,
                        Vessels.Nasha,
                        default
                    )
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
    public async Task VisitToolsAreOwnerOnlyAndHiddenBelow()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        VisitStatsApi api = Api<VisitStatsApi>(server);
        string before = TestMcpTokens.Now.ToString("O");

        await using McpClient owner = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = ["owner"] })
        );
        CallToolResult stats = await owner.CallToolAsync("visit_stats");
        CallToolResult statsApi = McpToolResults.From(
            await api.GetAsync(PrincipalOf("owner"), default)
        );
        Assert.Equal(statsApi.IsError == true, stats.IsError == true);
        Assert.Equal(TextOf(statsApi), TextOf(stats));

        CallToolResult latest = await owner.CallToolAsync(
            "latest_visits",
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
        Assert.DoesNotContain(listed, tool => tool.Name == "visit_stats");
        Assert.DoesNotContain(listed, tool => tool.Name == "latest_visits");
        await Assert.ThrowsAsync<McpProtocolException>(() =>
            editor.CallToolAsync("visit_stats").AsTask()
        );
    }

    [Fact]
    public async Task ReadToolsKeyTheRateLimitOnTheCaller()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("web");
        await using McpClient client = await server.ConnectAsync(
            TestMcpTokens.Bearer(new McpTokenRequest { Roles = null })
        );

        await client.CallToolAsync("site_info");
        await client.CallToolAsync("readings");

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
