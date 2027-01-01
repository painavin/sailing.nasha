/*
 * Module Name
 *
 *      McpConnectorFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md sections 1, 2 and 4
 *
 * Abstract
 *
 *      The connector on both hosts: no token or a bad one is a 401 with the
 *      metadata pointer, an empty configuration refuses everything, and each
 *      tool is gated by the caller's roles.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using NashaApi.Mcp;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class McpConnectorFacts
{
    public static TheoryData<string> Hosts => ["web", "fn"];

    public static TheoryData<string, string> BadTokens()
    {
        TheoryData<string, string> data = [];
        foreach (string host in new[] { "web", "fn" })
        {
            foreach (
                string kind in new[]
                {
                    "wrong-audience",
                    "wrong-issuer",
                    "expired",
                    "not-yet-valid",
                    "bad-signature",
                    "no-scope",
                    "not-bearer",
                }
            )
            {
                data.Add(host, kind);
            }
        }

        return data;
    }

    private static string BadToken(string kind) =>
        kind switch
        {
            "wrong-audience" => TestMcpTokens.Bearer(
                new McpTokenRequest { Audience = TestMcpTokens.OtherAudience }
            ),
            "wrong-issuer" => TestMcpTokens.Bearer(
                new McpTokenRequest
                {
                    Issuer = TestMcpTokens.Issuer(TestMcpTokens.OtherTenantId),
                }
            ),
            "expired" => TestMcpTokens.Bearer(
                new McpTokenRequest
                {
                    Expires = TestMcpTokens.Now.AddMinutes(-5),
                    NotBefore = TestMcpTokens.Now.AddHours(-2),
                }
            ),
            "not-yet-valid" => TestMcpTokens.Bearer(
                new McpTokenRequest
                {
                    NotBefore = TestMcpTokens.Now.AddMinutes(30),
                    Expires = TestMcpTokens.Now.AddHours(2),
                }
            ),
            "bad-signature" => TestMcpTokens.Bearer(
                new McpTokenRequest
                {
                    SigningKey = TestMcpTokens.NewKey("entra-test-key"),
                }
            ),
            "no-scope" => TestMcpTokens.Bearer(
                new McpTokenRequest { Scope = null }
            ),
            "not-bearer" => "Basic " + TestMcpTokens.Create(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    [Theory]
    [MemberData(nameof(Hosts))]
    public async Task NoTokenIsA401ThatPointsAtTheMetadata(string host)
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);

        using HttpResponseMessage response = await server.PostInitializeAsync(
            null
        );

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        string challenge = response.Headers.WwwAuthenticate.ToString();
        Assert.Contains(
            $"resource_metadata=\"{McpTestHost.PublicEndpoint}/resource-metadata\"",
            challenge,
            StringComparison.Ordinal
        );
        Assert.Contains(
            $"scope=\"{McpTestHost.PublicEndpoint}/mcp.access\"",
            challenge,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [MemberData(nameof(BadTokens))]
    public async Task ABadTokenIsA401(string host, string kind)
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);

        using HttpResponseMessage response = await server.PostInitializeAsync(
            BadToken(kind)
        );

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Hosts))]
    public async Task AnEmptyConfigurationRefusesEvenAWellSignedToken(
        string host
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync(
            host,
            new McpOptions()
        );

        using HttpResponseMessage response = await server.PostInitializeAsync(
            TestMcpTokens.Bearer()
        );

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Hosts))]
    public async Task TheMetadataDocumentIsPublicAndNamesTheScopes(string host)
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);

        using HttpResponseMessage response = await server.Http.GetAsync(
            "/api/mcp/resource-metadata"
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync()
        );
        JsonElement root = document.RootElement;
        Assert.Equal(
            McpTestHost.PublicEndpoint,
            root.GetProperty("resource").GetString()
        );
        Assert.Equal(
            [$"{McpTestHost.PublicEndpoint}/mcp.access"],
            root.GetProperty("scopes_supported")
                .EnumerateArray()
                .Select(scope => scope.GetString())
        );
        Assert.Equal(
            $"https://login.microsoftonline.com/{TestMcpTokens.TenantId}/oauth21/2026-08",
            root.GetProperty("authorization_servers")[0].GetString()
        );
    }

    [Theory]
    [MemberData(nameof(Hosts))]
    public async Task TheMetadataNamesTheSignInHostWhileTheIssuerStaysOnInstance(
        string host
    )
    {
        McpOptions options = TestMcpTokens.Options();
        options.AuthorizationInstance = "https://svnasha.ciamlogin.com/";
        await using McpTestHost server = await McpTestHost.StartAsync(
            host,
            options
        );

        using HttpResponseMessage response = await server.Http.GetAsync(
            "/api/mcp/resource-metadata"
        );

        using JsonDocument document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync()
        );
        Assert.Equal(
            $"https://svnasha.ciamlogin.com/{TestMcpTokens.TenantId}/oauth21/2026-08",
            document
                .RootElement.GetProperty("authorization_servers")[0]
                .GetString()
        );
        Assert.Equal(
            $"https://login.microsoftonline.com/{TestMcpTokens.TenantId}/v2.0",
            options.Issuer
        );
    }

    [Theory]
    [InlineData("/.well-known/oauth-protected-resource")]
    [InlineData("/.well-known/oauth-protected-resource/api/mcp")]
    public async Task TheStandardWellKnownAddressesServeTheSameMetadata(
        string path
    )
    {
        // NashaWeb maps them; in Azure Static Web Apps rewrites them to
        // /api/mcp/resource-metadata (staticwebapp.config.json).
        await using McpTestHost server = await McpTestHost.StartAsync("web");

        using HttpResponseMessage standard = await server.Http.GetAsync(path);
        using HttpResponseMessage existing = await server.Http.GetAsync(
            "/api/mcp/resource-metadata"
        );

        Assert.Equal(HttpStatusCode.OK, standard.StatusCode);
        Assert.Equal(
            await existing.Content.ReadAsStringAsync(),
            await standard.Content.ReadAsStringAsync()
        );
    }

    [Theory]
    [MemberData(nameof(Hosts))]
    public async Task GetAndDeleteWithoutATokenAreA401ThatPointsAtTheMetadata(
        string host
    )
    {
        await using McpTestHost server = await McpTestHost.StartAsync(host);

        foreach (
            HttpMethod method in new[] { HttpMethod.Get, HttpMethod.Delete }
        )
        {
            using HttpRequestMessage request = new(
                method,
                McpTestHost.Endpoint
            );
            using HttpResponseMessage response = await server.Http.SendAsync(
                request
            );

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Contains(
                $"resource_metadata=\"{McpTestHost.PublicEndpoint}/resource-metadata\"",
                response.Headers.WwwAuthenticate.ToString(),
                StringComparison.Ordinal
            );
        }
    }

    [Fact]
    public async Task TheFunctionsHostOffersNoSessionToDeleteAndNoStreamToOpen()
    {
        await using McpTestHost server = await McpTestHost.StartAsync("fn");
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            McpTestHost.Endpoint
        );
        request.Headers.TryAddWithoutValidation(
            "Authorization",
            TestMcpTokens.Bearer()
        );

        using HttpResponseMessage response = await server.Http.SendAsync(
            request
        );

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    [Fact]
    public void NoScopeClaimMeansNoScopesAndAnUnauthenticatedCallerHasNone()
    {
        ClaimsPrincipal signedIn = new(
            new ClaimsIdentity([new Claim("scp", "mcp.access")], "Entra")
        );

        Assert.Equal(["mcp.access"], McpScopes.Of(signedIn));
        Assert.Empty(McpScopes.Of(new ClaimsPrincipal(new ClaimsIdentity())));
        Assert.Empty(McpScopes.Of(null));
    }
}
