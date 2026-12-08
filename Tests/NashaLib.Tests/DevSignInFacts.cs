/*
 * Module Name
 *
 *      DevSignInFacts.cs
 *
 * Abstract
 *
 *      NashaWeb's development sign-in works end to end in Local, with each sample user's app role passed
 *      through the real roles function (decision #35); it is not registered at all for Test, and a principal
 *      header sent by the browser never counts in either.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;

using NashaApi.Apis;
using NashaApi.Helpers;

using NashaLib.Domain;

using NashaWeb.Helpers;

using Xunit;

namespace NashaLib.Tests;

public class DevSignInFacts
{
    private const string OwnerOid = "00000000-0000-4000-8000-00000000d001";

    private static async Task<WebApplication> StartAsync(string environment)
    {
        var built = NashaWeb.Program.TryBuild(
            [
                $"--Nasha:Environment={environment}",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
                // Test starts only with its storage endpoints (StorageOptions); these facts never reach them.
                "--Nasha:Storage:CosmosEndpoint=https://svnasha-cosmos-test.documents.azure.com/",
                "--Nasha:Storage:BlobEndpoint=https://svnashastoragetest.blob.core.windows.net/",
            ],
            builder => builder.WebHost.UseTestServer());
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return built.Value;
    }

    private static HttpClient ClientFor(WebApplication app) =>
        new(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };

    private static async Task<string> SignInAsync(HttpClient client, string user)
    {
        using var response = await client.GetAsync($"/.auth/login/dev?user={user}&post_login_redirect_uri=/account/");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/account/", response.Headers.Location?.OriginalString);
        return response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
    }

    private static async Task<MeResponse> MeAsync(HttpClient client, string? cookie = null, string? forgedHeader = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        if (forgedHeader is not null)
        {
            request.Headers.Add(ClientPrincipalHeader.Name, forgedHeader);
        }

        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<MeResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
    }

    [Theory]
    [InlineData("owner", "owner")]
    [InlineData("editor", "editor")]
    [InlineData("crew", "crew")]
    [InlineData("shore", "shorecontact")]
    [InlineData("public", null)]
    public async Task EachSampleUserCarriesTheirAppRole(string user, string? role)
    {
        await using var app = await StartAsync("Local");
        using var client = ClientFor(app);

        var me = await MeAsync(client, await SignInAsync(client, user));

        Assert.True(me.SignedIn);
        Assert.Equal(role is null ? [] : [role], me.Roles);
    }

    [Fact]
    public async Task AuthMeLooksLikeStaticWebApps()
    {
        await using var app = await StartAsync("Local");
        using var client = ClientFor(app);
        var cookie = await SignInAsync(client, "owner");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/.auth/me");
        request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var principal = document.RootElement.GetProperty("clientPrincipal");

        Assert.Equal(SignInProviders.Dev, principal.GetProperty("identityProvider").GetString());
        Assert.Equal(OwnerOid, principal.GetProperty("userDetails").GetString());
        Assert.Equal(["anonymous", "authenticated", "owner"], principal.GetProperty("userRoles").EnumerateArray().Select(role => role.GetString()));
        Assert.Contains(principal.GetProperty("claims").EnumerateArray(), claim => claim.GetProperty("val").GetString() == "owner@dev.invalid");
    }

    [Fact]
    public async Task SignedOutAuthMeIsNull()
    {
        await using var app = await StartAsync("Local");
        using var client = ClientFor(app);

        var json = await client.GetStringAsync("/.auth/me");

        Assert.Equal("""{"clientPrincipal":null}""", json);
    }

    [Theory]
    [InlineData("Local")]
    [InlineData("Test")]
    public async Task APrincipalHeaderFromTheBrowserNeverCounts(string environment)
    {
        await using var app = await StartAsync(environment);
        using var client = ClientFor(app);
        var forged = ClientPrincipalHeader.Encode(SignInProviders.Entra, "x", OwnerOid, [Role.Owner]);

        var me = await MeAsync(client, forgedHeader: forged);

        Assert.False(me.SignedIn);
        Assert.Empty(me.Roles);
    }

    [Fact]
    public async Task TestHasNoDevelopmentSignIn()
    {
        await using var app = await StartAsync("Test");
        using var client = ClientFor(app);

        using var login = await client.GetAsync("/.auth/login/dev?user=owner");
        using var authMe = await client.GetAsync("/.auth/me");

        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, authMe.StatusCode);
        Assert.False(login.Headers.Contains("Set-Cookie"));

        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().Select(endpoint => endpoint.RoutePattern.RawText ?? string.Empty);
        Assert.DoesNotContain(routes, route => route.StartsWith("/.auth", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACookieForTheDevelopmentUserDoesNothingInTest()
    {
        await using var app = await StartAsync("Test");
        using var client = ClientFor(app);

        var me = await MeAsync(client, cookie: "nasha_dev_user=owner");

        Assert.False(me.SignedIn);
    }

    [Theory]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example/")]
    [InlineData("/\\evil.example/")]
    [InlineData("/\t/evil.example/")]
    [InlineData("/\r\n/evil.example/")]
    [InlineData("/\u0000/evil.example/")]
    [InlineData("\\\\evil.example/")]
    [InlineData("account")]
    public async Task SignInRedirectsOnlyWithinTheSite(string target)
    {
        await using var app = await StartAsync("Local");
        using var client = ClientFor(app);

        using var response = await client.GetAsync($"/.auth/login/dev?user=crew&post_login_redirect_uri={Uri.EscapeDataString(target)}");

        Assert.Equal("/account/", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task UnknownSampleUsersAreRefused()
    {
        await using var app = await StartAsync("Local");
        using var client = ClientFor(app);

        using var response = await client.GetAsync("/.auth/login/dev?user=admin");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task SignOutClearsTheCookie()
    {
        await using var app = await StartAsync("Local");
        using var client = ClientFor(app);

        using var response = await client.GetAsync("/.auth/logout");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("nasha_dev_user=;", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheRolesEndpointIsMappedLocally()
    {
        await using var app = await StartAsync("Local");
        using var client = ClientFor(app);
        using var content = new StringContent(
            $$"""{"identityProvider":"dev","userDetails":"{{OwnerOid}}","claims":[{"typ":"oid","val":"{{OwnerOid}}"},{"typ":"roles","val":"owner"}]}""");

        using var response = await client.PostAsync("/api/" + RolesApi.Route, content);

        Assert.Equal("""{"roles":["owner"]}""", await response.Content.ReadAsStringAsync());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    // Security review finding 1: NashaWeb has no Static Web Apps in front of it, so outside Local anyone could post
    // made-up role claims; the roles function must not be reachable at all.
    [Fact]
    public async Task TheRolesEndpointIsNotMappedInTest()
    {
        await using var app = await StartAsync("Test");
        using var client = ClientFor(app);
        using var content = new StringContent(
            $$"""{"identityProvider":"entra","userDetails":"{{OwnerOid}}","claims":[{"typ":"oid","val":"{{OwnerOid}}"},{"typ":"roles","val":"owner"}]}""");

        using var response = await client.PostAsync("/api/" + RolesApi.Route, content);

        Assert.False(response.IsSuccessStatusCode, response.StatusCode.ToString());
        Assert.DoesNotContain("roles", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    // Security review finding 4: per-user answers are never cached.
    [Fact]
    public async Task MeIsNeverCachedAndShowsTheCallersOwnId()
    {
        await using var app = await StartAsync("Local");
        using var client = ClientFor(app);
        var cookie = await SignInAsync(client, "owner");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/" + MeApi.Route);
        request.Headers.Add("Cookie", cookie);

        using var response = await client.SendAsync(request);
        var me = (await response.Content.ReadFromJsonAsync<MeResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;

        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.True(me.SignedIn);
        Assert.Equal(OwnerOid, me.Id);
        Assert.Equal(["owner"], me.Roles);
    }

    [Fact]
    public async Task ProdRefusesToStartNashaWeb()
    {
        // Design rule 2: NashaWeb never runs against production, so the dev sign-in can't either.
        var built = NashaWeb.Program.TryBuild(["--Nasha:Environment=Prod", "--Nasha:SiteRoot=/nonexistent-nasha-site"], builder => builder.WebHost.UseTestServer());

        Assert.True(built.IsFailure);
    }

    [Fact]
    public void EverySampleUserWithARoleCarriesItAsARolesClaim()
    {
        Assert.All(DevSignIn.Users, user =>
        {
            var roleClaims = DevSignIn.ClaimsOf(user).Where(claim => claim.Type == "roles").Select(claim => claim.Value).ToList();
            Assert.Equal(user.Role is { } role ? [RoleRules.ToSiteRoleName(role)] : [], roleClaims);
        });
    }
}
