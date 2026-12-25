/*
 * Module Name
 *
 *      DevSignInFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      NashaWeb's development sign-in works end to end in Local, with each
 *      sample user's app role passed through the real roles function; it is not
 *      registered at all for Test, and a principal header sent by the browser
 *      never counts in either.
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
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.People;
using NashaWeb.Helpers;
using Xunit;

namespace NashaLib.Tests;

public class DevSignInFacts
{
    private const string OwnerOid = "00000000-0000-4000-8000-00000000d001";

    private static async Task<WebApplication> StartAsync(string environment)
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                $"--Nasha:Environment={environment}",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
                // Test starts only with its storage endpoints (StorageOptions);
                // these facts never reach them.
                "--Nasha:Storage:CosmosEndpoint=https://svnasha-cosmos-test.documents.azure.com/",
                "--Nasha:Storage:BlobEndpoint=https://svnashastoragetest.blob.core.windows.net/",
                "--Nasha:SecretStore:VaultName=svnasha-kv",
            ],
            builder => builder.WebHost.UseTestServer()
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return built.Value;
    }

    private static HttpClient ClientFor(WebApplication app) =>
        new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };

    private static async Task<string> SignInAsync(
        HttpClient client,
        string user
    )
    {
        using HttpResponseMessage response = await client.GetAsync(
            $"/.auth/login/dev?user={user}&post_login_redirect_uri=/account/"
        );
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/account/", response.Headers.Location?.OriginalString);
        return response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
    }

    private static async Task<MeResponse> MeAsync(
        HttpClient client,
        string? cookie = null,
        string? forgedHeader = null
    )
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/me");
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        if (forgedHeader is not null)
        {
            request.Headers.Add(ClientPrincipalHeader.Name, forgedHeader);
        }

        using HttpResponseMessage response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (
            await response.Content.ReadFromJsonAsync<MeResponse>(
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            )
        )!;
    }

    [Theory]
    [InlineData("owner", "owner")]
    [InlineData("editor", "editor")]
    [InlineData("crew", "crew")]
    [InlineData("lookout", "lookout")]
    [InlineData("public", "guest")]
    public async Task EachSampleUserCarriesTheirAppRole(
        string user,
        string role
    )
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        MeResponse me = await MeAsync(client, await SignInAsync(client, user));

        Assert.True(me.SignedIn);
        Assert.Equal([role], me.Roles);
    }

    [Fact]
    public async Task AuthMeLooksLikeStaticWebApps()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);
        string cookie = await SignInAsync(client, "owner");

        using HttpRequestMessage request = new(HttpMethod.Get, "/.auth/me");
        request.Headers.Add("Cookie", cookie);
        using HttpResponseMessage response = await client.SendAsync(request);
        using JsonDocument document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync()
        );
        JsonElement principal = document.RootElement.GetProperty(
            "clientPrincipal"
        );

        Assert.Equal(
            SignInProviders.Dev,
            principal.GetProperty("identityProvider").GetString()
        );
        Assert.Equal(
            OwnerOid,
            principal.GetProperty("userDetails").GetString()
        );
        Assert.Equal(
            ["anonymous", "authenticated", "owner"],
            principal
                .GetProperty("userRoles")
                .EnumerateArray()
                .Select(role => role.GetString())
        );
        Assert.Contains(
            principal.GetProperty("claims").EnumerateArray(),
            claim => claim.GetProperty("val").GetString() == "owner@dev.invalid"
        );
    }

    [Fact]
    public async Task SignedOutAuthMeIsNull()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        string json = await client.GetStringAsync("/.auth/me");

        Assert.Equal("""{"clientPrincipal":null}""", json);
    }

    [Theory]
    [InlineData("Local")]
    [InlineData("Test")]
    public async Task APrincipalHeaderFromTheBrowserNeverCounts(
        string environment
    )
    {
        await using WebApplication app = await StartAsync(environment);
        using HttpClient client = ClientFor(app);
        string forged = ClientPrincipalHeader.Encode(
            SignInProviders.Entra,
            "x",
            OwnerOid,
            [Role.Owner]
        );

        MeResponse me = await MeAsync(client, forgedHeader: forged);

        Assert.False(me.SignedIn);
        Assert.Empty(me.Roles);
    }

    [Fact]
    public async Task TestHasNoDevelopmentSignIn()
    {
        await using WebApplication app = await StartAsync("Test");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage login = await client.GetAsync(
            "/.auth/login/dev?user=owner"
        );
        using HttpResponseMessage authMe = await client.GetAsync("/.auth/me");

        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, authMe.StatusCode);
        Assert.False(login.Headers.Contains("Set-Cookie"));

        IEnumerable<string> routes = ((IEndpointRouteBuilder)app)
            .DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText ?? string.Empty);
        Assert.DoesNotContain(routes, route =>
            route.StartsWith("/.auth", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task ACookieForTheDevelopmentUserDoesNothingInTest()
    {
        await using WebApplication app = await StartAsync("Test");
        using HttpClient client = ClientFor(app);

        MeResponse me = await MeAsync(client, cookie: "nasha_dev_user=owner");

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
    [InlineData("javascript:alert(1)")]
    public async Task SignInRedirectsOnlyWithinTheSite(string target)
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage response = await client.GetAsync(
            $"/.auth/login/dev?user=crew&post_login_redirect_uri={Uri.EscapeDataString(target)}"
        );

        Assert.Equal("/account/", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task TheChooserListsTheSampleUsersAndCarriesTheSafeReturnPath()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage response = await client.GetAsync(
            "/.auth/login/entra?post_login_redirect_uri=/logbook/"
        );
        string html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "text/html",
            response.Content.Headers.ContentType?.MediaType
        );
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        Assert.Contains("<h1>Development sign-in</h1>", html);
        Assert.Contains("Local only, not real sign-in", html);
        Assert.Contains("action=\"/.auth/login/dev\"", html);
        foreach (string user in new[] { "owner", "editor", "crew", "lookout" })
        {
            Assert.Contains(
                $"name=\"user\" id=\"user-{user}\" value=\"{user}\"",
                html
            );
        }

        Assert.Contains("name=\"name\"", html);
        Assert.Contains(
            "name=\"post_login_redirect_uri\" value=\"/logbook/\"",
            html
        );
    }

    [Theory]
    [InlineData("\"><script>alert(1)</script>")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("https://evil.example")]
    [InlineData("javascript:alert(1)")]
    public async Task TheChooserNeverEchoesAnUnsafeReturnPath(string target)
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage response = await client.GetAsync(
            $"/.auth/login/entra?post_login_redirect_uri={Uri.EscapeDataString(target)}"
        );
        string html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("name=\"post_login_redirect_uri\" value=\"/\"", html);
        Assert.DoesNotContain("evil", html);
        Assert.DoesNotContain("<script>", html);
    }

    [Fact]
    public async Task TestHasNoChooser()
    {
        await using WebApplication app = await StartAsync("Test");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage response = await client.GetAsync(
            "/.auth/login/entra?post_login_redirect_uri=/"
        );

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task TheChooserFormLeavesYouSignedInOnTheReturnPath()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage login = await client.GetAsync(
            "/.auth/login/dev?user=editor&name=Navin&post_login_redirect_uri=/logbook/"
        );
        string cookies = string.Join(
            "; ",
            login
                .Headers.GetValues("Set-Cookie")
                .Select(cookie => cookie.Split(';')[0])
        );
        using HttpRequestMessage request = new(HttpMethod.Get, "/.auth/me");
        request.Headers.Add("Cookie", cookies);
        using HttpResponseMessage me = await client.SendAsync(request);

        Assert.Equal("/logbook/", login.Headers.Location?.OriginalString);
        Assert.Contains(
            "\"authenticated\"",
            await me.Content.ReadAsStringAsync()
        );
    }

    [Theory]
    [InlineData("/", "/")]
    [InlineData("/logbook/project/?id=a1", "/logbook/project/?id=a1")]
    [InlineData("/x/?", "/x/")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("https://evil.example", "/")]
    [InlineData("javascript:alert(1)", "/")]
    [InlineData("/a#frag", "/")]
    [InlineData("/a\nb", "/")]
    public async Task SignOutRedirectsToASafePath(
        string target,
        string expected
    )
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage response = await client.GetAsync(
            $"/.auth/logout?post_logout_redirect_uri={Uri.EscapeDataString(target)}"
        );

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task SignOutWithoutATargetGoesHome()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage response = await client.GetAsync(
            "/.auth/logout"
        );

        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task UnknownSampleUsersAreRefused()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage response = await client.GetAsync(
            "/.auth/login/dev?user=admin"
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task SignOutClearsTheCookie()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage response = await client.GetAsync(
            "/.auth/logout"
        );

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie =>
            cookie.StartsWith("nasha_dev_user=;", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task TheRolesEndpointIsMappedLocally()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);
        using StringContent content = new(
            $$"""{"identityProvider":"dev","userDetails":"{{OwnerOid}}","claims":[{"typ":"oid","val":"{{OwnerOid}}"},{"typ":"roles","val":"owner"}]}"""
        );

        using HttpResponseMessage response = await client.PostAsync(
            "/api/" + RolesApi.Route,
            content
        );

        Assert.Equal(
            """{"roles":["owner"]}""",
            await response.Content.ReadAsStringAsync()
        );
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    // Security review finding 1: NashaWeb has no Static Web Apps in front of
    // it, so outside Local anyone could post made-up role claims; the roles
    // function must not be reachable at all.
    [Fact]
    public async Task TheRolesEndpointIsNotMappedInTest()
    {
        await using WebApplication app = await StartAsync("Test");
        using HttpClient client = ClientFor(app);
        using StringContent content = new(
            $$"""{"identityProvider":"entra","userDetails":"{{OwnerOid}}","claims":[{"typ":"oid","val":"{{OwnerOid}}"},{"typ":"roles","val":"owner"}]}"""
        );

        using HttpResponseMessage response = await client.PostAsync(
            "/api/" + RolesApi.Route,
            content
        );

        Assert.False(
            response.IsSuccessStatusCode,
            response.StatusCode.ToString()
        );
        Assert.DoesNotContain(
            "roles",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal
        );
    }

    // Security review finding 4: per-user answers are never cached.
    [Fact]
    public async Task MeIsNeverCachedAndShowsTheCallersOwnId()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);
        string cookie = await SignInAsync(client, "owner");
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            "/api/" + MeApi.Route
        );
        request.Headers.Add("Cookie", cookie);

        using HttpResponseMessage response = await client.SendAsync(request);
        MeResponse me = (
            await response.Content.ReadFromJsonAsync<MeResponse>(
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            )
        )!;

        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.True(me.SignedIn);
        Assert.Equal(OwnerOid, me.Id);
        Assert.Equal(["owner"], me.Roles);
    }

    [Fact]
    public async Task ProdRefusesToStartNashaWeb()
    {
        // Design rule 2: NashaWeb never runs against production, so the dev
        // sign-in can't either.
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Prod",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
            ],
            builder => builder.WebHost.UseTestServer()
        );

        Assert.True(built.IsFailure);
    }

    private static async Task<string> SignInNamedAsync(
        HttpClient client,
        string user,
        string? name
    )
    {
        string query = name is null
            ? string.Empty
            : "&name=" + Uri.EscapeDataString(name);
        using HttpResponseMessage response = await client.GetAsync(
            $"/.auth/login/dev?user={user}{query}"
        );
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        // Both cookies travel back, as a browser would send them.
        return string.Join(
            "; ",
            response
                .Headers.GetValues("Set-Cookie")
                .Select(cookie => cookie.Split(';')[0])
                .Where(cookie => !cookie.EndsWith('='))
        );
    }

    private static async Task<JsonElement> AuthMeAsync(
        HttpClient client,
        string cookie
    )
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/.auth/me");
        request.Headers.Add("Cookie", cookie);
        using HttpResponseMessage response = await client.SendAsync(request);
        return JsonDocument
            .Parse(await response.Content.ReadAsStringAsync())
            .RootElement.GetProperty("clientPrincipal");
    }

    private static string? ClaimOf(JsonElement principal, string type) =>
        principal
            .GetProperty("claims")
            .EnumerateArray()
            .Where(claim => claim.GetProperty("typ").GetString() == type)
            .Select(claim => claim.GetProperty("val").GetString())
            .SingleOrDefault();

    private static async Task<PortalPerson> PersonAsync(
        WebApplication app,
        string objectId
    ) =>
        (
            await app
                .Services.GetRequiredService<IPeopleDirectory>()
                .ListAsync(default)
        ).Single(person => person.ObjectId == objectId);

    [Fact]
    public async Task ANameBecomesTheDisplayNameButNotTheIdentity()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        JsonElement principal = await AuthMeAsync(
            client,
            await SignInNamedAsync(client, "owner", "  Navin  ")
        );

        Assert.Equal("Navin", ClaimOf(principal, "name"));
        Assert.Equal(OwnerOid, ClaimOf(principal, "oid"));
        Assert.Equal("owner@dev.invalid", ClaimOf(principal, "email"));
        Assert.Equal("owner", ClaimOf(principal, "roles"));
        Assert.Equal(
            OwnerOid,
            principal.GetProperty("userDetails").GetString()
        );
        PortalPerson person = await PersonAsync(app, OwnerOid);
        Assert.Equal("Navin", person.DisplayName);
        Assert.Equal(["owner"], person.Roles);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task NoNameOrAWhitespaceOnlyNameKeepsTheSampleName(
        string? name
    )
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        JsonElement principal = await AuthMeAsync(
            client,
            await SignInNamedAsync(client, "owner", name)
        );

        Assert.Equal("Dev Owner", ClaimOf(principal, "name"));
        Assert.Equal(
            "Dev Owner",
            (await PersonAsync(app, OwnerOid)).DisplayName
        );
    }

    [Fact]
    public async Task SigningInAgainWithAnotherNameUpdatesThePersonAndNoNameRestoresTheSampleName()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        await AuthMeAsync(
            client,
            await SignInNamedAsync(client, "owner", "Navin")
        );
        Assert.Equal("Navin", (await PersonAsync(app, OwnerOid)).DisplayName);
        await AuthMeAsync(
            client,
            await SignInNamedAsync(client, "owner", "Shannon")
        );
        Assert.Equal("Shannon", (await PersonAsync(app, OwnerOid)).DisplayName);
        await AuthMeAsync(
            client,
            await SignInNamedAsync(client, "owner", null)
        );

        Assert.Equal(
            "Dev Owner",
            (await PersonAsync(app, OwnerOid)).DisplayName
        );
    }

    [Theory]
    [InlineData("Navin")]
    [InlineData("Mary-Jane O'Neil Jr.")]
    [InlineData("Zoë Müller")]
    [InlineData("\u0928\u0935\u0940\u0928 \u092A\u093E\u0908")]
    [InlineData("\u7530\u4E2D \u592A\u90CE")]
    public async Task NamesInAnyScriptAreAccepted(string name)
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        JsonElement principal = await AuthMeAsync(
            client,
            await SignInNamedAsync(client, "crew", name)
        );

        Assert.Equal(name, ClaimOf(principal, "name"));
    }

    [Fact]
    public async Task TheNameLengthLimitIsSixtyCharacters()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        JsonElement principal = await AuthMeAsync(
            client,
            await SignInNamedAsync(client, "crew", new string('a', 60))
        );
        using HttpResponseMessage tooLong = await client.GetAsync(
            $"/.auth/login/dev?user=crew&name={new string('a', 61)}"
        );

        Assert.Equal(new string('a', 60), ClaimOf(principal, "name"));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Contains(
            "1 to 60",
            await tooLong.Content.ReadAsStringAsync(),
            StringComparison.Ordinal
        );
        Assert.False(tooLong.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData("Navin\"")]
    [InlineData("a;b")]
    [InlineData("a,b")]
    [InlineData("a\nb")]
    [InlineData("a\r\nSet-Cookie: x=1")]
    [InlineData("a\tb")]
    [InlineData("a\u0000b")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("{\"typ\":\"roles\",\"val\":\"owner\"}")]
    [InlineData("Navin1")]
    [InlineData("Navin_")]
    [InlineData("Navin@example.com")]
    [InlineData("a\u00A0b")]
    [InlineData("a\\b")]
    [InlineData("a\u200Bb")]
    public async Task AnInvalidNameIsRefusedAndNeverCleanedUp(string name)
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage response = await client.GetAsync(
            $"/.auth/login/dev?user=editor&name={Uri.EscapeDataString(name)}"
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Contains(
            "name",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ARepeatedNameParameterIsRefused()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage response = await client.GetAsync(
            "/.auth/login/dev?user=editor&name=A&name=B"
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AForgedNameCookieCannotInjectClaims()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);
        string forged = Uri.EscapeDataString(
            "x\",\"roles\":[\"owner\"],\"a\":\""
        );

        JsonElement principal = await AuthMeAsync(
            client,
            $"{DevSignIn.CookieName}=crew; {DevSignIn.NameCookieName}={forged}"
        );

        Assert.Equal("Dev Crew", ClaimOf(principal, "name"));
        Assert.Equal("crew", ClaimOf(principal, "roles"));
    }

    [Fact]
    public async Task AnUnknownExtraParameterIsIgnoredAndTheNameIsIgnoredWithoutAUser()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        JsonElement principal = await AuthMeAsync(
            client,
            await SignInNamedAsync(client, "crew", "Sam")
        );
        using HttpResponseMessage extra = await client.GetAsync(
            "/.auth/login/dev?user=crew&colour=blue"
        );
        using HttpResponseMessage noUser = await client.GetAsync(
            "/.auth/login/dev?name=%3Cscript%3E"
        );

        Assert.Equal("Sam", ClaimOf(principal, "name"));
        Assert.Equal(HttpStatusCode.Redirect, extra.StatusCode);
        Assert.Equal(HttpStatusCode.OK, noUser.StatusCode);
        Assert.False(noUser.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task TestIgnoresTheNameBecauseThereIsNoDevelopmentSignIn()
    {
        await using WebApplication app = await StartAsync("Test");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage login = await client.GetAsync(
            "/.auth/login/dev?user=owner&name=Navin"
        );
        MeResponse me = await MeAsync(
            client,
            cookie: $"{DevSignIn.CookieName}=owner; {DevSignIn.NameCookieName}=Navin"
        );

        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
        Assert.False(login.Headers.Contains("Set-Cookie"));
        Assert.False(me.SignedIn);
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("  ", null, true)]
    [InlineData(" Navin ", "Navin", true)]
    [InlineData("a b", "a b", true)]
    [InlineData("a\u00A0b", null, false)]
    public void TryNormalizeNameFollowsTheRules(
        string? raw,
        string? expected,
        bool valid
    )
    {
        Assert.Equal(
            valid,
            DevSignIn.TryNormalizeName(raw, out string? name, out string? error)
        );
        Assert.Equal(expected, name);
        Assert.Equal(valid, error is null);
    }

    [Fact]
    public void EverySampleUserWithARoleCarriesItAsARolesClaim()
    {
        Assert.All(DevSignIn.Users, user =>
        {
            List<string> roleClaims = DevSignIn
                .ClaimsOf(user)
                .Where(claim => claim.Type == "roles")
                .Select(claim => claim.Value)
                .ToList();
            Assert.Equal(
                user.Role is { } role ? [RoleRules.ToSiteRoleName(role)] : [],
                roleClaims
            );
        });
    }

    // ---- The email parameter (export design section 5.2)

    private static async Task<string> SignInAsEmailAsync(
        HttpClient client,
        string user,
        string email
    )
    {
        using HttpResponseMessage response = await client.GetAsync(
            $"/.auth/login/dev?user={user}&email={Uri.EscapeDataString(email)}"
        );
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return string.Join(
            "; ",
            response
                .Headers.GetValues("Set-Cookie")
                .Select(cookie => cookie.Split(';')[0])
                .Where(cookie => !cookie.EndsWith('='))
        );
    }

    [Fact]
    public async Task AnEmailSignsInAsTheRolesUserWithAnIdentityDerivedFromIt()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);
        string expected = DevSignIn
            .ObjectIdFromEmail("anna@example.org")
            .ToString("D");

        JsonElement principal = await AuthMeAsync(
            client,
            await SignInAsEmailAsync(client, "crew", "Anna@Example.org")
        );
        JsonElement again = await AuthMeAsync(
            client,
            await SignInAsEmailAsync(client, "crew", "anna@example.org")
        );

        Assert.Equal("anna@example.org", ClaimOf(principal, "email"));
        Assert.Equal(expected, ClaimOf(principal, "oid"));
        Assert.Equal("crew", ClaimOf(principal, "roles"));
        Assert.Equal(expected, ClaimOf(again, "oid"));
        Assert.Equal(
            expected,
            principal.GetProperty("userDetails").GetString()
        );
        PortalPerson person = await PersonAsync(app, expected);
        Assert.Equal(["crew"], person.Roles);
        Assert.Equal("anna@example.org", person.Email);
    }

    [Fact]
    public async Task TheApiSeesTheDerivedPersonSignedIn()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        MeResponse me = await MeAsync(
            client,
            await SignInAsEmailAsync(client, "editor", "ben@example.org")
        );

        Assert.True(me.SignedIn);
        Assert.Equal(["editor"], me.Roles);
    }

    [Fact]
    public void TheDerivedIdentityIsStableDistinctAndNotASampleOne()
    {
        Guid anna = DevSignIn.ObjectIdFromEmail("anna@example.org");
        Guid ben = DevSignIn.ObjectIdFromEmail("ben@example.org");

        Assert.Equal(anna, DevSignIn.ObjectIdFromEmail("anna@example.org"));
        Assert.NotEqual(anna, ben);
        Assert.DoesNotContain(DevSignIn.Users, user =>
            user.ObjectId == anna || user.ObjectId == ben
        );
        // Shaped like a name-based (version 5) id.
        Assert.Equal('5', anna.ToString("D")[14]);
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("", null, true)]
    [InlineData("   ", null, true)]
    [InlineData(" Anna@Example.ORG ", "anna@example.org", true)]
    [InlineData("a.b+c@sub.example.org", "a.b+c@sub.example.org", true)]
    [InlineData("anna", null, false)]
    [InlineData("anna@example", null, false)]
    [InlineData("anna@@example.org", null, false)]
    [InlineData("a b@example.org", null, false)]
    [InlineData("Anna <a@example.org>", null, false)]
    [InlineData("a@example.org;b@example.org", null, false)]
    [InlineData("a@example.org\nSet-Cookie: x=1", null, false)]
    public void AnEmailIsAPlainAddressInLowerCase(
        string? raw,
        string? expected,
        bool valid
    )
    {
        Assert.Equal(
            valid,
            DevSignIn.TryNormalizeEmail(
                raw,
                out string? email,
                out string? error
            )
        );
        Assert.Equal(expected, email);
        Assert.Equal(valid, error is null);
    }

    [Fact]
    public void TheEmailLengthLimitIsTwoHundredFiftyFourCharacters()
    {
        string atLimit = new string('a', 254 - 12) + "@example.org";
        string over = "a" + atLimit;

        Assert.True(DevSignIn.TryNormalizeEmail(atLimit, out _, out _));
        Assert.False(DevSignIn.TryNormalizeEmail(over, out _, out _));
    }

    [Theory]
    [InlineData("anna")]
    [InlineData("a@b")]
    [InlineData("a@example.org,b@example.org")]
    public async Task AnInvalidEmailIsRefusedAndSetsNoCookie(string email)
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage response = await client.GetAsync(
            $"/.auth/login/dev?user=crew&email={Uri.EscapeDataString(email)}"
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Contains(
            "email",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task SigningInAgainWithoutAnEmailRestoresTheSampleUser()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);
        await AuthMeAsync(
            client,
            await SignInAsEmailAsync(client, "crew", "anna@example.org")
        );

        JsonElement principal = await AuthMeAsync(
            client,
            await SignInAsync(client, "crew")
        );

        Assert.Equal("crew@dev.invalid", ClaimOf(principal, "email"));
        Assert.Equal(
            "00000000-0000-4000-8000-00000000d003",
            ClaimOf(principal, "oid")
        );
    }

    [Theory]
    [InlineData("Test")]
    public async Task TheEmailParameterIsRefusedOutsideLocal(string environment)
    {
        await using WebApplication app = await StartAsync(environment);
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage login = await client.GetAsync(
            "/.auth/login/dev?user=owner&email=anna%40example.org"
        );
        MeResponse me = await MeAsync(
            client,
            cookie: "nasha_dev_user=owner; nasha_dev_email=anna%40example.org"
        );

        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
        Assert.False(login.Headers.Contains("Set-Cookie"));
        Assert.False(me.SignedIn);
    }

    [Fact]
    public async Task SigningOutClearsTheEmailCookie()
    {
        await using WebApplication app = await StartAsync("Local");
        using HttpClient client = ClientFor(app);

        using HttpResponseMessage response = await client.GetAsync(
            "/.auth/logout"
        );

        Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie =>
            cookie.StartsWith("nasha_dev_email=;", StringComparison.Ordinal)
        );
    }
}
