/*
 * Module Name
 *
 *      TestMcpHosts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 4
 *
 * Abstract
 *
 *      Connector access tokens signed in memory with a throwaway key, and the
 *      two hosts (NashaWeb and a stand-in for NashaFn's triggers) on a test
 *      server that trusts that key instead of Entra's metadata.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NashaApi;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaApi.Mcp;
using NashaFn.Apis.Http.Mcp;
using NashaLib.Common;
using NashaLib.Content;
using Role = NashaLib.Common.Role;

namespace NashaLib.Tests;

internal sealed record McpTokenRequest
{
    public string? Issuer { get; init; }

    public string Audience { get; init; } = TestMcpTokens.Audience;

    // null leaves the claim out.
    public string? Scope { get; init; } = "mcp.access";

    public DateTimeOffset NotBefore { get; init; } =
        TestMcpTokens.Now.AddMinutes(-5);

    public DateTimeOffset Expires { get; init; } =
        TestMcpTokens.Now.AddMinutes(60);

    public SecurityKey? SigningKey { get; init; }

    // null leaves the claim out; an unassigned person has none.
    public string[]? Roles { get; init; } = ["owner"];

    public string Azp { get; init; } = TestMcpTokens.ClientId;

    public string Oid { get; init; } = TestMcpTokens.Oid;
}

internal static class TestMcpTokens
{
    public const string TenantId = "11111111-2222-4333-8444-555555555555";
    public const string OtherTenantId = "99999999-8888-4777-8666-555555555555";
    public const string Audience = "bbbbbbbb-0000-4000-8000-0000000000b1";
    public const string ClientId = "cccccccc-0000-4000-8000-0000000000c1";
    public const string OtherClientId = "cccccccc-0000-4000-8000-0000000000c2";
    public const string OtherAudience = "bbbbbbbb-0000-4000-8000-0000000000b2";
    public const string Oid = "5b3a0c1e-0000-4000-8000-00000000b0a7";

    // Far from the real date, so a check that read the system clock instead of
    // the injected one would fail.
    public static readonly DateTimeOffset Now = new(
        2031,
        6,
        1,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    public const string PublicBaseUrl = "https://www.svnasha.com";

    public static readonly RsaSecurityKey EntraKey = NewKey("entra-test-key");

    public static string Issuer(string tenantId = TenantId) =>
        $"https://login.microsoftonline.com/{tenantId}/v2.0";

    public static RsaSecurityKey NewKey(string keyId) =>
        new(RSA.Create(2048)) { KeyId = keyId };

    public static McpOptions Options() =>
        new()
        {
            TenantId = TenantId,
            Audience = Audience,
            PublicBaseUrl = PublicBaseUrl,
        };

    public static McpMetadata Metadata()
    {
        OpenIdConnectConfiguration configuration = new() { Issuer = Issuer() };
        configuration.SigningKeys.Add(EntraKey);
        return new McpMetadata(
            new StaticConfigurationManager<OpenIdConnectConfiguration>(
                configuration
            )
        );
    }

    public static string Create(McpTokenRequest? request = null)
    {
        request ??= new McpTokenRequest();
        Dictionary<string, object> claims = new()
        {
            ["oid"] = request.Oid,
            ["azp"] = request.Azp,
            ["tid"] = TenantId,
            ["ver"] = "2.0",
        };
        if (request.Scope is not null)
        {
            claims["scp"] = request.Scope;
        }

        if (request.Roles is not null)
        {
            claims["roles"] = request.Roles;
        }

        SecurityTokenDescriptor descriptor = new()
        {
            Issuer = request.Issuer ?? Issuer(),
            Audience = request.Audience,
            Claims = claims,
            NotBefore = request.NotBefore.UtcDateTime,
            IssuedAt = request.NotBefore.UtcDateTime,
            Expires = request.Expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(
                request.SigningKey ?? EntraKey,
                SecurityAlgorithms.RsaSha256
            ),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    public static string Bearer(McpTokenRequest? request = null) =>
        "Bearer " + Create(request);

    public static McpTokenValidator Validator(
        McpOptions? options = null,
        TimeProvider? time = null
    ) =>
        new(
            Microsoft.Extensions.Options.Options.Create(options ?? Options()),
            Metadata(),
            time ?? new FixedTimeProvider(Now)
        );
}

// One of the two ways the connector is served, started on a test server.
internal sealed class McpTestHost : IAsyncDisposable
{
    public const string Endpoint = "http://localhost/api/mcp";

    // What the metadata names: the public origin, not the request's host.
    public const string PublicEndpoint =
        TestMcpTokens.PublicBaseUrl + "/api/mcp";

    private readonly WebApplication _app;
    private readonly InMemoryAuditLog _audit;

    private McpTestHost(
        WebApplication app,
        InMemoryAuditLog audit,
        RecordingRateLimiter limiter
    )
    {
        Limiter = limiter;
        _app = app;
        _audit = audit;
        Http = new HttpClient(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };
    }

    public HttpClient Http { get; }

    public RecordingRateLimiter Limiter { get; }

    // What the connector wrote to the audit log.
    public IReadOnlyList<AuditEntry> Audit => _audit.Entries;

    public IServiceProvider Services => _app.Services;

    // "web" is NashaWeb itself; "fn" maps NashaFn's trigger methods the way
    // the Functions host calls them.
    public static async Task<McpTestHost> StartAsync(
        string host,
        McpOptions? options = null
    )
    {
        options ??= TestMcpTokens.Options();
        InMemoryAuditLog audit = new();
        RecordingRateLimiter limiter = new();
        void Swap(IServiceCollection services)
        {
            services.Replace(
                ServiceDescriptor.Singleton(TestMcpTokens.Metadata())
            );
            services.Replace(ServiceDescriptor.Singleton<IAuditLog>(audit));
            services.Replace(
                ServiceDescriptor.Singleton<IPostStore>(McpTestPosts.Store())
            );
            services.Replace(
                ServiceDescriptor.Singleton<IRateLimiter>(limiter)
            );
            // The gate's Crew-only case: the real tools are all Public.
            services.AddMcpServer().WithTools<McpTestCrewTool>();
            services.Replace(
                ServiceDescriptor.Singleton<TimeProvider>(
                    new FixedTimeProvider(TestMcpTokens.Now)
                )
            );
        }

        Dictionary<string, string?> settings = new()
        {
            // Pinned so a shell's Nasha__* variables cannot select Azure.
            [NashaOptions.EnvironmentKey] = nameof(NashaEnvironment.Local),
            [$"{McpOptions.SectionName}:TenantId"] = options.TenantId,
            [$"{McpOptions.SectionName}:Audience"] = options.Audience,
            [$"{McpOptions.SectionName}:PublicBaseUrl"] = options.PublicBaseUrl,
            [$"{McpOptions.SectionName}:Instance"] = options.Instance,
            [$"{McpOptions.SectionName}:AuthorizationInstance"] =
                options.AuthorizationInstance,
            [$"{McpOptions.SectionName}:AllowedClients"] =
                options.AllowedClients,
        };

        WebApplication app;
        if (host == "web")
        {
            Result<WebApplication> built = NashaWeb.Program.TryBuild(
                [
                    "--Nasha:Environment=Local",
                    "--Nasha:SiteRoot=/nonexistent-nasha-site",
                ],
                builder =>
                {
                    builder.WebHost.UseTestServer();
                    builder.Configuration.AddInMemoryCollection(settings);
                    Swap(builder.Services);
                }
            );
            app = built.Value;
        }
        else
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Configuration.AddInMemoryCollection(settings);
            builder.Services.AddNashaApi(
                builder.Configuration,
                new ServiceIdentity("nasha-fn-test", "0.0.0")
            );
            builder.Services.AddNashaMcp(builder.Configuration);
            Swap(builder.Services);
            app = builder.Build();
            McpEndpoint endpoint = new(
                app.Services.GetRequiredService<McpHttpHandler>()
            );
            app.Map("/api/mcp", async (HttpContext context) =>
            {
                await endpoint.Run(context.Request, context.RequestAborted);
            });
            app.MapGet("/api/mcp/resource-metadata", (HttpContext context) =>
                Results.Json(
                    (
                        (OkObjectResult)
                            endpoint.McpResourceMetadata(context.Request)
                    ).Value
                )
            );
        }

        await app.StartAsync();
        return new McpTestHost(app, audit, limiter);
    }

    // The SDK's own client, signed in with the given token (or none).
    public async Task<McpClient> ConnectAsync(string? bearer)
    {
        Dictionary<string, string> headers = [];
        if (bearer is not null)
        {
            headers["Authorization"] = bearer;
        }

        HttpClientTransport transport = new(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(Endpoint),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = headers,
            },
            Http,
            ownsHttpClient: false
        );
        return await McpClient.CreateAsync(transport);
    }

    public async Task<HttpResponseMessage> PostInitializeAsync(string? bearer)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, Endpoint)
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""",
                Encoding.UTF8,
                "application/json"
            ),
        };
        request.Headers.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json")
        );
        request.Headers.Accept.Add(
            new MediaTypeWithQualityHeaderValue("text/event-stream")
        );
        if (bearer is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", bearer);
        }

        return await Http.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await _app.DisposeAsync();
    }
}

// Records the key of every call and allows all: what the tools pass as the
// caller's key is the thing under test.
internal sealed class RecordingRateLimiter : IRateLimiter
{
    private readonly List<(string Policy, string? Key)> _calls = [];

    public IReadOnlyList<(string Policy, string? Key)> Calls => _calls;

    public bool TryAcquire(
        RateLimitPolicy policy,
        string? clientKey,
        int limit,
        DateTimeOffset now
    )
    {
        _calls.Add((policy.Name, clientKey));
        return true;
    }
}

[McpServerToolType]
internal sealed class McpTestCrewTool
{
    [
        McpServerTool(Name = "test_crew"),
        McpToolAccess(McpToolAreas.Connector, Role.Crew)
    ]
    public CallToolResult Run() =>
        new() { Content = [new TextContentBlock { Text = "ok" }] };
}

// One post of each audience and state, newest first by PublishedAt.
internal static class McpTestPosts
{
    private static readonly DateTimeOffset _at = new(
        2031,
        5,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    public static readonly string[] Ids =
    [
        "pub-1",
        "pub-2",
        "pub-3",
        "crew-1",
        "editor-1",
        "owner-1",
        "draft-1",
        "unpub-1",
    ];

    public static FakePostStore Store()
    {
        FakePostStore store = new();
        Add(store, "pub-1", PostState.Published, PostAudience.Public, 1);
        Add(store, "pub-2", PostState.Published, PostAudience.Public, 2);
        Add(store, "pub-3", PostState.Published, PostAudience.Public, 3);
        Add(store, "crew-1", PostState.Published, PostAudience.Crew, 4);
        Add(store, "editor-1", PostState.Published, PostAudience.Editor, 5);
        Add(store, "owner-1", PostState.Published, PostAudience.Owner, 6);
        Add(store, "draft-1", PostState.Draft, PostAudience.Public, 7);
        Add(store, "unpub-1", PostState.Unpublished, PostAudience.Public, 8);
        return store;
    }

    private static void Add(
        FakePostStore store,
        string id,
        PostState state,
        PostAudience audience,
        int day
    )
    {
        DateTimeOffset when = _at.AddDays(day);
        store.Put(
            new Post(
                id,
                Vessels.Nasha,
                "journal",
                state,
                $"Body of {id}",
                audience,
                [],
                when,
                "author",
                when,
                "author"
            )
            {
                PublishedAt = state == PostState.Draft ? null : when,
            }
        );
    }
}
