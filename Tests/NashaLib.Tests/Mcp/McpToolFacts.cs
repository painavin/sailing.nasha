/*
 * Module Name
 *
 *      McpToolFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md sections 2, 4 and 7
 *
 * Abstract
 *
 *      Each data tool answers exactly what the API class answers for the
 *      same person, on both hosts, for each role: the tools add no rule.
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
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaApi.Mcp;
using NashaLib.Common;
using Xunit;
using Role = NashaLib.Common.Role;

namespace NashaLib.Tests;

public class McpToolFacts
{
    private static readonly string[] _roles =
    [
        "",
        "crew",
        "lookout",
        "editor",
        "owner",
    ];

    public static TheoryData<string, string> Callers()
    {
        TheoryData<string, string> data = [];
        foreach (string host in new[] { "web", "fn" })
        {
            foreach (string role in _roles)
            {
                data.Add(host, role);
            }
        }

        return data;
    }

    private static string[]? RolesOf(string role) =>
        role.Length == 0 ? null : [role];

    private static Task<McpClient> ConnectAsync(
        McpTestHost server,
        string role,
        string? oid = null
    ) =>
        server.ConnectAsync(
            TestMcpTokens.Bearer(
                new McpTokenRequest
                {
                    Roles = RolesOf(role),
                    Oid = oid ?? TestMcpTokens.Oid,
                }
            )
        );

    // The principal the API would see for this token: what the adapter
    // promises, written out by hand so the test does not use it.
    private static NashaPrincipal PrincipalOf(string role, string? oid = null)
    {
        IdentityKey.TryParse(oid ?? TestMcpTokens.Oid, out IdentityKey? user);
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

    private static async Task<CallToolResult> CallAsync(
        McpClient client,
        string tool,
        Dictionary<string, object?>? arguments = null
    ) => await client.CallToolAsync(tool, arguments);

    // What the route would answer, as the tool's text.
    private static async Task<(bool IsError, string Text)> ExpectedPostsAsync(
        McpTestHost server,
        string role,
        JournalQuery query
    )
    {
        ContentApi api = server.Services.GetRequiredService<ContentApi>();
        NashaPrincipal principal = PrincipalOf(role);
        Result<JournalReadResult> result = await api.ReadJournalAsync(
            principal,
            query with
            {
                CallerAddress = principal.User?.Value,
            },
            default
        );
        return result.IsFailure
            ? (true, TextOf(McpToolResults.Failed(result.Error)))
            : (
                false,
                JsonSerializer.Serialize(
                    result.Value.Page,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)
                )
            );
    }

    private static void AssertSame(
        (bool IsError, string Text) expected,
        CallToolResult actual
    )
    {
        Assert.Equal(expected.IsError, actual.IsError == true);
        Assert.Equal(expected.Text, TextOf(actual));
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task ListPostsAnswersWhatTheApiAnswers(
        string host,
        string role
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await ConnectAsync(server, role);

        CallToolResult all = await CallAsync(client, "list_posts");
        AssertSame(
            await ExpectedPostsAsync(
                server,
                role,
                new JournalQuery(Vessels.Nasha)
            ),
            all
        );

        // Two pages of two, through the API's own cursor.
        CallToolResult first = await CallAsync(
            client,
            "list_posts",
            new() { ["limit"] = 2 }
        );
        AssertSame(
            await ExpectedPostsAsync(
                server,
                role,
                new JournalQuery(Vessels.Nasha) { Limit = "2" }
            ),
            first
        );
        string? cursor = JsonDocument
            .Parse(TextOf(first))
            .RootElement.GetProperty("nextCursor")
            .GetString();
        Assert.NotNull(cursor);
        CallToolResult second = await CallAsync(
            client,
            "list_posts",
            new() { ["limit"] = 2, ["cursor"] = cursor }
        );
        AssertSame(
            await ExpectedPostsAsync(
                server,
                role,
                new JournalQuery(Vessels.Nasha) { Limit = "2", Cursor = cursor }
            ),
            second
        );
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task ListPostsStateIsRefusedBelowEditorAsTheApiRefuses(
        string host,
        string role
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await ConnectAsync(server, role);

        CallToolResult result = await CallAsync(
            client,
            "list_posts",
            new() { ["state"] = "Draft", ["kind"] = "journal" }
        );

        AssertSame(
            await ExpectedPostsAsync(
                server,
                role,
                new JournalQuery(Vessels.Nasha)
                {
                    State = "Draft",
                    Kind = "journal",
                }
            ),
            result
        );
        bool mayManage = role is "editor" or "owner";
        Assert.Equal(!mayManage, result.IsError == true);
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task GetPostAnswersWhatTheApiAnswersForEveryPost(
        string host,
        string role
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await ConnectAsync(server, role);

        foreach (string postId in McpTestPosts.Ids)
        {
            CallToolResult result = await CallAsync(
                client,
                "get_post",
                new() { ["postId"] = postId }
            );
            AssertSame(
                await ExpectedPostsAsync(
                    server,
                    role,
                    new JournalQuery(Vessels.Nasha) { PostId = postId }
                ),
                result
            );
        }
    }

    [Theory]
    [InlineData("web")]
    [InlineData("fn")]
    public async Task AHiddenPostIsNotFoundNeverForbidden(string host)
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await ConnectAsync(server, "");

        CallToolResult result = await CallAsync(
            client,
            "get_post",
            new() { ["postId"] = "owner-1" }
        );

        Assert.True(result.IsError);
        Assert.Equal("The post was not found.", TextOf(result));
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task LifetimeStatsAndPublicPassagesAnswerWhatTheApisAnswer(
        string host,
        string role
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await ConnectAsync(server, role);
        string key = TestMcpTokens.Oid;

        Result<LifetimeStatsResponse> stats = await server
            .Services.GetRequiredService<StatsApi>()
            .GetLifetimeAsync(key, default);
        Result<PublicPassagesResponse> passages = await server
            .Services.GetRequiredService<PublicPassagesApi>()
            .GetAsync(key, default);

        CallToolResult statsResult = await CallAsync(
            client,
            "get_lifetime_stats"
        );
        CallToolResult passagesResult = await CallAsync(
            client,
            "list_public_passages"
        );

        Assert.Equal(
            McpToolResults.From(stats).IsError == true,
            statsResult.IsError == true
        );
        Assert.Equal(TextOf(McpToolResults.From(stats)), TextOf(statsResult));
        Assert.Equal(
            McpToolResults.From(passages).IsError == true,
            passagesResult.IsError == true
        );
        Assert.Equal(
            TextOf(McpToolResults.From(passages)),
            TextOf(passagesResult)
        );
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task WhoAmIIsTheMeResponseOfTheSite(string host, string role)
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await ConnectAsync(server, role);

        CallToolResult result = await CallAsync(client, "whoami");

        MeResponse expected = server
            .Services.GetRequiredService<MeApi>()
            .Get(PrincipalOf(role));
        Assert.True(result.IsError != true);
        Assert.Equal(
            JsonSerializer.Serialize(
                expected,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            ),
            TextOf(result)
        );
        Assert.Contains(
            TestMcpTokens.Oid,
            TextOf(result),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("web")]
    [InlineData("fn")]
    public async Task TwoPeopleDoNotShareARateBucket(string host)
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        const string other = "5b3a0c1e-0000-4000-8000-00000000b0a8";
        await using McpClient one = await ConnectAsync(server, "");
        await using McpClient two = await ConnectAsync(server, "", other);

        await CallAsync(one, "get_lifetime_stats");
        await CallAsync(two, "get_lifetime_stats");
        await CallAsync(one, "list_public_passages");
        await CallAsync(two, "list_public_passages");

        List<(string Policy, string? Key)> calls = server
            .Limiter.Calls.Where(call =>
                call.Policy == RateLimitPolicies.PublicStats.Name
                || call.Policy == RateLimitPolicies.PublicPassages.Name
            )
            .ToList();
        Assert.Equal(
            [TestMcpTokens.Oid, other, TestMcpTokens.Oid, other],
            calls.Select(call => call.Key)
        );
    }

    [Theory]
    [InlineData("web")]
    [InlineData("fn")]
    public async Task AnApiErrorComesBackAsAToolErrorWithItsMessageAndFieldErrors(
        string host
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await ConnectAsync(server, "owner");

        CallToolResult result = await CallAsync(
            client,
            "list_posts",
            new() { ["cursor"] = "not-a-cursor" }
        );

        AssertSame(
            await ExpectedPostsAsync(
                server,
                "owner",
                new JournalQuery(Vessels.Nasha) { Cursor = "not-a-cursor" }
            ),
            result
        );
        Assert.True(result.IsError);
        // The field errors the route's problem body carries come with it.
        Assert.Contains("\"errors\"", TextOf(result), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("web")]
    [InlineData("fn")]
    public async Task ATokenWithoutAValidOidIsAToolErrorNotAnonymous(
        string host
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);
        await using McpClient client = await ConnectAsync(
            server,
            "owner",
            "not-a-guid"
        );

        CallToolResult result = await CallAsync(client, "list_posts");

        Assert.True(result.IsError);
        Assert.DoesNotContain(
            "pub-1",
            TextOf(result),
            StringComparison.Ordinal
        );
    }
}
