// Host-level facts for the settings API on both hosts (NashaWeb through its test server, NashaFn's triggers called with a
// DefaultHttpContext): who gets what, the role check before the body, the size limit, If-Match, and a 412 body for the Owner only.
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using NashaApi.Apis;
using NashaApi.Helpers;

using NashaLib.Common;
using NashaLib.People;
using NashaLib.Settings;

using Xunit;


namespace NashaLib.Tests;

public sealed class SettingsHostFacts
{
    private const string Zones = "/api/settings/Nasha:Public:PrivacyZones";

    private const string Delay = "/api/settings/Nasha:Public:DelayHours";

    private static readonly PortalPerson[] _people =
    [
        new("00000000-0000-4000-8000-00000000d001", "Dev Owner", ["owner"]),
        new("00000000-0000-4000-8000-00000000d002", "Dev Editor", ["editor"]),
        new("00000000-0000-4000-8000-00000000d003", "Dev Crew", ["crew"]),
    ];

    private static async Task<WebApplication> StartAsync()
    {
        var built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Services.AddSingleton<IPeopleDirectory>(new FakePeopleDirectory(_people));
            });
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return built.Value;
    }

    private static HttpClient ClientFor(WebApplication app, string? devUser)
    {
        var client = new HttpClient(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };
        if (devUser is not null)
        {
            client.DefaultRequestHeaders.Add("Cookie", $"nasha_dev_user={devUser}");
        }

        return client;
    }

    private static HttpRequestMessage Put(string path, string json, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    private static string Big() => $"{{\"value\":\"{new string('x', SettingsApi.MaxRequestBytes + 10)}\"}}";

    // ---- NashaWeb

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("crew", HttpStatusCode.Forbidden)]
    [InlineData("editor", HttpStatusCode.OK)]
    [InlineData("owner", HttpStatusCode.OK)]
    public async Task NashaWebTheListIsRoleCheckedNoStoreAndFilteredByRole(string? devUser, HttpStatusCode expected)
    {
        await using var app = await StartAsync();
        using var client = ClientFor(app, devUser);

        using var response = await client.GetAsync("/api/settings");

        Assert.Equal(expected, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        if (expected == HttpStatusCode.OK)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Equal(devUser == "owner", body.Contains("Nasha:Public:PrivacyZones", StringComparison.Ordinal));
            Assert.Equal(devUser == "owner", body.Contains("Nasha:Public:DelayHours", StringComparison.Ordinal));
            Assert.Contains("Nasha:People:RoleList", body, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("editor", HttpStatusCode.Forbidden)]
    [InlineData("owner", HttpStatusCode.OK)]
    public async Task NashaWebAnEditorAskingForTheZonesKeyIsRefusedAndTheOwnerGetsThem(string devUser, HttpStatusCode expected)
    {
        await using var app = await StartAsync();
        using var client = ClientFor(app, devUser);

        using var response = await client.GetAsync(Zones);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task NashaWebAMissingIfMatchIsA400AndAnOversizedBodyIsA413()
    {
        await using var app = await StartAsync();
        using var owner = ClientFor(app, "owner");

        using var missing = await owner.SendAsync(Put(Delay, "{\"value\":36}", ifMatch: null));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

        using var tooBig = await owner.SendAsync(Put(Delay, Big(), "\"default\""));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);

        using var chunked = new HttpRequestMessage(HttpMethod.Put, Delay) { Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(Big()))) };
        chunked.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        chunked.Headers.TryAddWithoutValidation("If-Match", "\"default\"");
        using var chunkedResponse = await owner.SendAsync(chunked);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, chunkedResponse.StatusCode);
    }

    [Fact]
    public async Task NashaWebTheRoleIsCheckedBeforeTheBodyIsRead()
    {
        await using var app = await StartAsync();
        using var editor = ClientFor(app, "editor");
        using var anonymous = ClientFor(app, null);

        using var asEditor = await editor.SendAsync(Put(Delay, Big(), "\"default\""));
        using var asAnonymous = await anonymous.SendAsync(Put(Delay, Big(), "\"default\""));

        Assert.Equal(HttpStatusCode.Forbidden, asEditor.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, asAnonymous.StatusCode);
    }

    [Fact]
    public async Task NashaWebAStale412CarriesTheCurrentValueForTheOwnerAndNeverReachesAnEditor()
    {
        await using var app = await StartAsync();
        using var owner = ClientFor(app, "owner");
        using var editor = ClientFor(app, "editor");

        using var saved = await owner.SendAsync(Put(Delay, "{\"value\":36}", "\"default\""));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        using var stale = await owner.SendAsync(Put(Delay, "{\"value\":48}", "\"default\""));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        var problem = JsonNode.Parse(await stale.Content.ReadAsStringAsync())!;
        Assert.Equal(36, problem["current"]!["value"]!.GetValue<int>());

        using var asEditor = await editor.SendAsync(Put(Delay, "{\"value\":48}", "\"default\""));
        Assert.Equal(HttpStatusCode.Forbidden, asEditor.StatusCode);
        Assert.DoesNotContain("current", await asEditor.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NashaWebRolesAndSignUpHaveNoWritePath()
    {
        await using var app = await StartAsync();
        using var owner = ClientFor(app, "owner");

        foreach (var key in new[] { "Nasha:People:Roles", "Nasha:People:RoleList", "Nasha:People:SignupWindow" })
        {
            using var put = await owner.SendAsync(Put($"/api/settings/{key}", "{\"value\":\"x\",\"confirm\":true}", "\"default\""));
            Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
            using var delete = await owner.SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"/api/settings/{key}?confirm=true") { Headers = { { "If-Match", "\"default\"" } } });
            Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        }
    }

    // ---- NashaFn triggers

    private static DefaultHttpContext Context(string? user, string method, string? body = null, string? ifMatch = null, string? contentType = "application/json")
    {
        var context = new DefaultHttpContext();
        if (user is not null)
        {
            var roles = new[] { user == "owner" ? Role.Owner : user == "editor" ? Role.Editor : Role.Crew };
            var id = ApiHarness.Key(ApiHarness.OwnerId).Value;
            context.Request.Headers[ClientPrincipalHeader.Name] = ClientPrincipalHeader.Encode(SignInProviders.Entra, id, id, roles);
        }

        context.Request.Method = method;
        if (body is not null)
        {
            context.Request.ContentType = contentType;
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        }

        if (ifMatch is not null)
        {
            context.Request.Headers["If-Match"] = ifMatch;
        }

        return context;
    }

    private static int? StatusOf(IActionResult result) => (result as ObjectResult)?.StatusCode ?? (result as StatusCodeResult)?.StatusCode;

    [Theory]
    [InlineData(null, 401)]
    [InlineData("crew", 403)]
    [InlineData("editor", 200)]
    [InlineData("owner", 200)]
    public async Task NashaFnTheListIsRoleCheckedAndNoStore(string? user, int expected)
    {
        using var harness = new ApiHarness();
        var context = Context(user, "GET");

        var result = await new NashaFn.Apis.Http.ListSettings(harness.Get<PrincipalReader>(), harness.Get<SettingsApi>()).Run(context.Request, CancellationToken.None);

        Assert.Equal(expected, StatusOf(result));
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
        if (expected == 200 && result is OkObjectResult ok)
        {
            var keys = ((SettingsResponse)ok.Value!).Settings.Select(view => view.Key).ToList();
            Assert.Equal(user == "owner", keys.Contains(SettingKeys.PublicPrivacyZones));
        }
    }

    [Theory]
    [InlineData("crew", 403)]
    [InlineData(null, 401)]
    [InlineData("owner", 200)]
    public async Task NashaFnTheTimeZoneListIsForSignedInEditorsAndOwnersAndIsNeverCached(string? user, int expected)
    {
        using var harness = new ApiHarness();
        var context = Context(user, "GET");

        var result = new NashaFn.Apis.Http.ListTimeZoneChoices(harness.Get<PrincipalReader>(), harness.Get<SettingsApi>()).Run(context.Request);

        Assert.Equal(expected, StatusOf(result));
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
        if (expected == 200)
        {
            Assert.Equal(TimeZones.Ids, ((TimeZoneChoicesResponse)((OkObjectResult)result).Value!).TimeZones);
        }
    }

    [Theory]
    [InlineData("editor", 403)]
    [InlineData("owner", 200)]
    public async Task NashaFnAnEditorAskingForTheZonesKeyIsRefused(string user, int expected)
    {
        using var harness = new ApiHarness();
        var context = Context(user, "GET");

        var result = await new NashaFn.Apis.Http.GetSetting(harness.Get<PrincipalReader>(), harness.Get<SettingsApi>()).Run(context.Request, SettingKeys.PublicPrivacyZones, CancellationToken.None);

        Assert.Equal(expected, StatusOf(result));
    }

    [Fact]
    public async Task NashaFnAMissingIfMatchIsA400AnOversizedBodyIsA413AndTheRoleComesBeforeTheBody()
    {
        using var harness = new ApiHarness();
        var save = new NashaFn.Apis.Http.SaveSetting(harness.Get<PrincipalReader>(), harness.Get<SettingsApi>());

        var missing = await save.Run(Context("owner", "PUT", "{\"value\":36}").Request, SettingKeys.PublicDelayHours, CancellationToken.None);
        Assert.Equal(400, StatusOf(missing));

        var tooBig = await save.Run(Context("owner", "PUT", Big(), "\"default\"").Request, SettingKeys.PublicDelayHours, CancellationToken.None);
        Assert.Equal(413, StatusOf(tooBig));

        var editor = await save.Run(Context("editor", "PUT", Big(), "\"default\"").Request, SettingKeys.PublicDelayHours, CancellationToken.None);
        Assert.Equal(403, StatusOf(editor));
        var anonymous = await save.Run(Context(null, "PUT", Big(), "\"default\"").Request, SettingKeys.PublicDelayHours, CancellationToken.None);
        Assert.Equal(401, StatusOf(anonymous));
    }

    [Fact]
    public async Task NashaFnAStale412CarriesTheCurrentValueForTheOwnerOnly()
    {
        using var harness = new ApiHarness();
        var save = new NashaFn.Apis.Http.SaveSetting(harness.Get<PrincipalReader>(), harness.Get<SettingsApi>());

        var saved = await save.Run(Context("owner", "PUT", "{\"value\":36}", "\"default\"").Request, SettingKeys.PublicDelayHours, CancellationToken.None);
        Assert.Equal(200, StatusOf(saved));

        var stale = await save.Run(Context("owner", "PUT", "{\"value\":48}", "\"default\"").Request, SettingKeys.PublicDelayHours, CancellationToken.None);
        Assert.Equal(412, StatusOf(stale));
        var problem = Assert.IsType<ProblemDetails>(((ObjectResult)stale).Value);
        Assert.Equal(36, ((SettingView)problem.Extensions["current"]!).Value!.GetValue<int>());

        var asEditor = await save.Run(Context("editor", "PUT", "{\"value\":48}", "\"default\"").Request, SettingKeys.PublicDelayHours, CancellationToken.None);
        Assert.Equal(403, StatusOf(asEditor));
        Assert.DoesNotContain("current", ((ProblemDetails)((ObjectResult)asEditor).Value!).Extensions.Keys);
    }
}
