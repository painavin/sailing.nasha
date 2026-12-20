/*
 * Module Name
 *
 *      SettingsHostFacts.cs
 *
 * Abstract
 *
 *      Tests: settings host.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Host-level facts for the settings API on both hosts (NashaWeb through its
// test server, NashaFn's triggers called with a DefaultHttpContext): who gets
// what, the role check before the body, the size limit, If-Match, and a 412
// body for the Owner only.
using System;
using System.Collections.Generic;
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
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaFn.Apis.Http;
using NashaLib.Common;
using NashaLib.People;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class SettingsHostFacts
{
    private const string Zones = "/api/settings/Nasha:Public:PrivacyZones";

    private const string Delay = "/api/settings/Nasha:Public:DelayMinutes";

    private static readonly PortalPerson[] _people =
    [
        new("00000000-0000-4000-8000-00000000d001", "Dev Owner", ["owner"]),
        new("00000000-0000-4000-8000-00000000d002", "Dev Editor", ["editor"]),
        new("00000000-0000-4000-8000-00000000d003", "Dev Crew", ["crew"]),
    ];

    // A made-up crowd: one owner and the rest guests, each with an email that
    // must never come back.
    private static PortalPerson[] Crowd(int count) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(number => new PortalPerson(
                    $"00000000-0000-4000-8000-{number + 100:D12}",
                    $"Guest Visitor {number:D3}",
                    number == 0 ? ["owner"] : [],
                    $"visitor{number}@example.com"
                )),
        ];

    private static async Task<WebApplication> StartAsync(
        PortalPerson[]? people = null
    )
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
            ],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Services.AddSingleton<IPeopleDirectory>(
                    new FakePeopleDirectory(people ?? _people)
                );
            }
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return built.Value;
    }

    private static HttpClient ClientFor(WebApplication app, string? devUser)
    {
        HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };
        if (devUser is not null)
        {
            client.DefaultRequestHeaders.Add(
                "Cookie",
                $"nasha_dev_user={devUser}"
            );
        }

        return client;
    }

    private static HttpRequestMessage Put(
        string path,
        string json,
        string? ifMatch
    )
    {
        HttpRequestMessage request = new(HttpMethod.Put, path)
        {
            Content = new StringContent(
                json,
                Encoding.UTF8,
                "application/json"
            ),
        };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    private static string Big() =>
        $"{{\"value\":\"{new string('x', SettingsApi.MaxRequestBytes + 10)}\"}}";

    // ---- NashaWeb

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("crew", HttpStatusCode.Forbidden)]
    [InlineData("editor", HttpStatusCode.OK)]
    [InlineData("owner", HttpStatusCode.OK)]
    public async Task NashaWebTheListIsRoleCheckedNoStoreAndFilteredByRole(
        string? devUser,
        HttpStatusCode expected
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage response = await client.GetAsync(
            "/api/settings"
        );

        Assert.Equal(expected, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        if (expected == HttpStatusCode.OK)
        {
            string body = await response.Content.ReadAsStringAsync();
            Assert.Equal(
                devUser == "owner",
                body.Contains(
                    "Nasha:Public:PrivacyZones",
                    StringComparison.Ordinal
                )
            );
            Assert.Equal(
                devUser == "owner",
                body.Contains(
                    "Nasha:Public:DelayMinutes",
                    StringComparison.Ordinal
                )
            );
            Assert.Contains(
                "Nasha:People:RoleList",
                body,
                StringComparison.Ordinal
            );
        }
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("crew", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.Forbidden)]
    [InlineData("public", HttpStatusCode.Forbidden)]
    [InlineData("editor", HttpStatusCode.OK)]
    [InlineData("owner", HttpStatusCode.OK)]
    public async Task NashaWebThePeopleListIsForOwnersAndEditorsOnlyAndIsNeverCached(
        string? devUser,
        HttpStatusCode expected
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        // Garbage in the query must not change which refusal a stranger gets.
        using HttpResponseMessage response = await client.GetAsync(
            "/api/settings/people?role=nonsense&take=abc&after=%21"
        );

        Assert.Equal(
            devUser is "owner" or "editor"
                ? HttpStatusCode.BadRequest
                : expected,
            response.StatusCode
        );
        Assert.True(response.Headers.CacheControl?.NoStore);
        using HttpResponseMessage good = await ClientFor(app, devUser)
            .GetAsync("/api/settings/people");
        Assert.Equal(expected, good.StatusCode);
    }

    [Fact]
    public async Task NashaWebTheQueryReturnsAPageOfNamesOnlyFrom150People()
    {
        await using WebApplication app = await StartAsync(Crowd(150));
        using HttpClient client = ClientFor(app, "owner");

        JsonObject? first = await client.GetFromJsonAsync<JsonObject>(
            "/api/settings/people"
        );
        Assert.Equal(150, first!["total"]!.GetValue<int>());
        Assert.Equal(
            1,
            ((JsonArray)first["groups"]!).Sum(group =>
                ((JsonArray)group!["people"]!).Count
            )
        );

        using HttpResponseMessage page = await client.GetAsync(
            "/api/settings/people?role=guest&take=50&q=VISITOR"
        );
        string body = await page.Content.ReadAsStringAsync();
        JsonNode? guests = Assert.Single(
            (JsonArray)JsonNode.Parse(body)!["groups"]!
        );
        Assert.Equal(50, ((JsonArray)guests!["people"]!).Count);
        Assert.Equal(149, guests["matching"]!.GetValue<int>());
        Assert.DoesNotContain("example.com", body, StringComparison.Ordinal);
        Assert.DoesNotContain("00000000-0000", body, StringComparison.Ordinal);

        using HttpResponseMessage tooMany = await client.GetAsync(
            "/api/settings/people?take=51"
        );
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
    }

    [Theory]
    [InlineData("editor", HttpStatusCode.Forbidden)]
    [InlineData("owner", HttpStatusCode.OK)]
    public async Task NashaWebAnEditorAskingForTheZonesKeyIsRefusedAndTheOwnerGetsThem(
        string devUser,
        HttpStatusCode expected
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage response = await client.GetAsync(Zones);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task NashaWebAMissingIfMatchIsA400AndAnOversizedBodyIsA413()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");

        using HttpResponseMessage missing = await owner.SendAsync(
            Put(Delay, "{\"value\":2160}", ifMatch: null)
        );
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

        using HttpResponseMessage tooBig = await owner.SendAsync(
            Put(Delay, Big(), "\"default\"")
        );
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);

        using HttpRequestMessage chunked = new(HttpMethod.Put, Delay)
        {
            Content = new StreamContent(
                new MemoryStream(Encoding.UTF8.GetBytes(Big()))
            ),
        };
        chunked.Content.Headers.ContentType =
            new System.Net.Http.Headers.MediaTypeHeaderValue(
                "application/json"
            );
        chunked.Headers.TryAddWithoutValidation("If-Match", "\"default\"");
        using HttpResponseMessage chunkedResponse = await owner.SendAsync(
            chunked
        );
        Assert.Equal(
            HttpStatusCode.RequestEntityTooLarge,
            chunkedResponse.StatusCode
        );
    }

    [Fact]
    public async Task NashaWebTheRoleIsCheckedBeforeTheBodyIsRead()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient editor = ClientFor(app, "editor");
        using HttpClient anonymous = ClientFor(app, null);

        using HttpResponseMessage asEditor = await editor.SendAsync(
            Put(Delay, Big(), "\"default\"")
        );
        using HttpResponseMessage asAnonymous = await anonymous.SendAsync(
            Put(Delay, Big(), "\"default\"")
        );

        Assert.Equal(HttpStatusCode.Forbidden, asEditor.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, asAnonymous.StatusCode);
    }

    [Fact]
    public async Task NashaWebAStale412CarriesTheCurrentValueForTheOwnerAndNeverReachesAnEditor()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");
        using HttpClient editor = ClientFor(app, "editor");

        using HttpResponseMessage saved = await owner.SendAsync(
            Put(Delay, "{\"value\":2160}", "\"default\"")
        );
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        using HttpResponseMessage stale = await owner.SendAsync(
            Put(Delay, "{\"value\":2880}", "\"default\"")
        );
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        JsonNode problem = JsonNode.Parse(
            await stale.Content.ReadAsStringAsync()
        )!;
        Assert.Equal(2160, problem["current"]!["value"]!.GetValue<int>());

        using HttpResponseMessage asEditor = await editor.SendAsync(
            Put(Delay, "{\"value\":2880}", "\"default\"")
        );
        Assert.Equal(HttpStatusCode.Forbidden, asEditor.StatusCode);
        Assert.DoesNotContain(
            "current",
            await asEditor.Content.ReadAsStringAsync(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task NashaWebRolesAndSignUpHaveNoWritePath()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");

        foreach (
            string key in new[]
            {
                "Nasha:People:Roles",
                "Nasha:People:RoleList",
                "Nasha:People:SignupWindow",
            }
        )
        {
            using HttpResponseMessage put = await owner.SendAsync(
                Put(
                    $"/api/settings/{key}",
                    "{\"value\":\"x\",\"confirm\":true}",
                    "\"default\""
                )
            );
            Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
            using HttpResponseMessage delete = await owner.SendAsync(
                new HttpRequestMessage(
                    HttpMethod.Delete,
                    $"/api/settings/{key}?confirm=true"
                )
                {
                    Headers = { { "If-Match", "\"default\"" } },
                }
            );
            Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        }
    }

    // ---- NashaFn triggers

    private static DefaultHttpContext Context(
        string? user,
        string method,
        string? body = null,
        string? ifMatch = null,
        string? contentType = "application/json"
    )
    {
        DefaultHttpContext context = new();
        if (user is not null)
        {
            Role[] roles = user switch
            {
                "owner" => new[] { Role.Owner },
                "editor" => [Role.Editor],
                "lookout" => [Role.Lookout],
                "guest" => [Role.Guest],
                _ => new[] { Role.Crew },
            };
            string id = ApiHarness.Key(ApiHarness.OwnerId).Value;
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(
                    SignInProviders.Entra,
                    id,
                    id,
                    roles
                );
        }

        context.Request.Method = method;
        if (body is not null)
        {
            context.Request.ContentType = contentType;
            context.Request.Body = new MemoryStream(
                Encoding.UTF8.GetBytes(body)
            );
        }

        if (ifMatch is not null)
        {
            context.Request.Headers["If-Match"] = ifMatch;
        }

        return context;
    }

    private static int? StatusOf(IActionResult result) =>
        (result as ObjectResult)?.StatusCode
        ?? (result as StatusCodeResult)?.StatusCode;

    [Theory]
    [InlineData(null, 401)]
    [InlineData("crew", 403)]
    [InlineData("editor", 200)]
    [InlineData("owner", 200)]
    public async Task NashaFnTheListIsRoleCheckedAndNoStore(
        string? user,
        int expected
    )
    {
        using ApiHarness harness = new();
        DefaultHttpContext context = Context(user, "GET");

        IActionResult result = await new NashaFn.Apis.Http.ListSettings(
            harness.Get<PrincipalReader>(),
            harness.Get<SettingsApi>()
        ).Run(context.Request, CancellationToken.None);

        Assert.Equal(expected, StatusOf(result));
        Assert.Equal(
            "no-store",
            context.Response.Headers.CacheControl.ToString()
        );
        if (expected == 200 && result is OkObjectResult ok)
        {
            List<string> keys = ((SettingsResponse)ok.Value!)
                .Settings.Select(view => view.Key)
                .ToList();
            Assert.Equal(
                user == "owner",
                keys.Contains(SettingKeys.PublicPrivacyZones)
            );
        }
    }

    [Theory]
    [InlineData(null, 401)]
    [InlineData("crew", 403)]
    [InlineData("lookout", 403)]
    [InlineData("guest", 403)]
    [InlineData("editor", 200)]
    [InlineData("owner", 200)]
    public async Task NashaFnThePeopleListIsForOwnersAndEditorsOnlyAndIsNeverCached(
        string? user,
        int expected
    )
    {
        using ApiHarness harness = new();
        InMemoryPeopleStore store = (InMemoryPeopleStore)
            harness.Get<IPeopleDirectory>();
        foreach (PortalPerson person in Crowd(150))
        {
            store.Put(
                new PersonRecord(
                    person.ObjectId,
                    person.DisplayName,
                    person.Email,
                    person.Roles,
                    DateTimeOffset.UnixEpoch
                )
            );
        }

        DefaultHttpContext context = Context(user, "GET");
        context.Request.QueryString = new QueryString("?role=guest&take=50");
        IActionResult result = await new NashaFn.Apis.Http.ListSettingPeople(
            harness.Get<PrincipalReader>(),
            harness.Get<SettingsApi>()
        ).Run(context.Request, CancellationToken.None);

        Assert.Equal(expected, StatusOf(result));
        Assert.Equal(
            "no-store",
            context.Response.Headers.CacheControl.ToString()
        );
        if (expected == 200)
        {
            PeopleGroupPage guests = Assert.Single(
                ((PeopleList)((OkObjectResult)result).Value!).Groups
            );
            Assert.Equal(50, guests.People.Count);
            Assert.Equal(149, guests.Total);
        }

        DefaultHttpContext garbage = Context(user, "GET");
        garbage.Request.QueryString = new QueryString(
            "?role=nonsense&take=abc"
        );
        IActionResult refused = await new NashaFn.Apis.Http.ListSettingPeople(
            harness.Get<PrincipalReader>(),
            harness.Get<SettingsApi>()
        ).Run(garbage.Request, CancellationToken.None);
        Assert.Equal(
            user is "owner" or "editor" ? 400 : expected,
            StatusOf(refused)
        );
    }

    [Theory]
    [InlineData("editor", 403)]
    [InlineData("owner", 200)]
    public async Task NashaFnAnEditorAskingForTheZonesKeyIsRefused(
        string user,
        int expected
    )
    {
        using ApiHarness harness = new();
        DefaultHttpContext context = Context(user, "GET");

        IActionResult result = await new NashaFn.Apis.Http.GetSetting(
            harness.Get<PrincipalReader>(),
            harness.Get<SettingsApi>()
        ).Run(
            context.Request,
            SettingKeys.PublicPrivacyZones,
            CancellationToken.None
        );

        Assert.Equal(expected, StatusOf(result));
    }

    [Fact]
    public async Task NashaFnAMissingIfMatchIsA400AnOversizedBodyIsA413AndTheRoleComesBeforeTheBody()
    {
        using ApiHarness harness = new();
        SaveSetting save = new(
            harness.Get<PrincipalReader>(),
            harness.Get<SettingsApi>()
        );

        IActionResult missing = await save.Run(
            Context("owner", "PUT", "{\"value\":2160}").Request,
            SettingKeys.PublicDelayMinutes,
            CancellationToken.None
        );
        Assert.Equal(400, StatusOf(missing));

        IActionResult tooBig = await save.Run(
            Context("owner", "PUT", Big(), "\"default\"").Request,
            SettingKeys.PublicDelayMinutes,
            CancellationToken.None
        );
        Assert.Equal(413, StatusOf(tooBig));

        IActionResult editor = await save.Run(
            Context("editor", "PUT", Big(), "\"default\"").Request,
            SettingKeys.PublicDelayMinutes,
            CancellationToken.None
        );
        Assert.Equal(403, StatusOf(editor));
        IActionResult anonymous = await save.Run(
            Context(null, "PUT", Big(), "\"default\"").Request,
            SettingKeys.PublicDelayMinutes,
            CancellationToken.None
        );
        Assert.Equal(401, StatusOf(anonymous));
    }

    [Fact]
    public async Task NashaFnAStale412CarriesTheCurrentValueForTheOwnerOnly()
    {
        using ApiHarness harness = new();
        SaveSetting save = new(
            harness.Get<PrincipalReader>(),
            harness.Get<SettingsApi>()
        );

        IActionResult saved = await save.Run(
            Context("owner", "PUT", "{\"value\":2160}", "\"default\"").Request,
            SettingKeys.PublicDelayMinutes,
            CancellationToken.None
        );
        Assert.Equal(200, StatusOf(saved));

        IActionResult stale = await save.Run(
            Context("owner", "PUT", "{\"value\":2880}", "\"default\"").Request,
            SettingKeys.PublicDelayMinutes,
            CancellationToken.None
        );
        Assert.Equal(412, StatusOf(stale));
        ProblemDetails problem = Assert.IsType<ProblemDetails>(
            ((ObjectResult)stale).Value
        );
        Assert.Equal(
            2160,
            ((SettingView)problem.Extensions["current"]!).Value!.GetValue<int>()
        );

        IActionResult asEditor = await save.Run(
            Context("editor", "PUT", "{\"value\":2880}", "\"default\"").Request,
            SettingKeys.PublicDelayMinutes,
            CancellationToken.None
        );
        Assert.Equal(403, StatusOf(asEditor));
        Assert.DoesNotContain(
            "current",
            ((ProblemDetails)((ObjectResult)asEditor).Value!).Extensions.Keys
        );
    }

    [Theory]
    [InlineData(null, 401)]
    [InlineData("crew", 403)]
    [InlineData("editor", 200)]
    [InlineData("owner", 200)]
    public async Task NashaFnTheChangesListHasTheSameRoleRuleAsNashaWebAndIsNeverCached(
        string? user,
        int expected
    )
    {
        using ApiHarness harness = new();
        DefaultHttpContext context = Context(user, "GET");

        IActionResult result = await new ListSettingChanges(
            harness.Get<PrincipalReader>(),
            harness.Get<SettingsApi>()
        ).Run(context.Request, CancellationToken.None);

        Assert.Equal(expected, StatusOf(result));
        Assert.Equal(
            "no-store",
            context.Response.Headers.CacheControl.ToString()
        );
    }

    // The Functions host answers with the first matching route in function
    // order, so the literal routes must not also match settings/{key}.
    [Theory]
    [InlineData("settings/changes", "ListSettingChanges")]
    [InlineData("settings/people", "ListSettingPeople")]
    [InlineData("settings", "ListSettings")]
    [InlineData("settings/Nasha:Public:PrivacyZones", "GetSetting")]
    [InlineData("settings/Nasha:Public:DelayMinutes", "GetSetting")]
    public void NashaFnEachSettingsGetAddressMatchesExactlyOneFunction(
        string address,
        string expected
    )
    {
        string[] names =
        [
            "ListSettings",
            "ListSettingChanges",
            "ListSettingPeople",
            "GetSetting",
        ];
        List<(string Function, string Template)> routes =
        [
            .. typeof(ListSettings)
                .Assembly.GetTypes()
                .Where(type =>
                    type.Namespace == "NashaFn.Apis.Http"
                    && names.Contains(type.Name)
                )
                .Select(type =>
                    (
                        type.Name,
                        type.GetMethod("Run")!
                            .GetParameters()[0]
                            .GetCustomAttributes(
                                typeof(HttpTriggerAttribute),
                                false
                            )
                            .Cast<HttpTriggerAttribute>()
                            .Single()
                            .Route!
                    )
                ),
        ];
        Assert.Equal(4, routes.Count);
        Assert.Single(routes, route =>
            route.Template == SettingsRoutes.Changes
        );

        ServiceProvider routing = new ServiceCollection()
            .AddRouting()
            .BuildServiceProvider();
        IInlineConstraintResolver resolver =
            routing.GetRequiredService<IInlineConstraintResolver>();
        List<string> matches = [];
        foreach ((string function, string template) in routes)
        {
            RouteTemplate parsed = TemplateParser.Parse(template);
            RouteValueDictionary values = new();
            if (
                !new TemplateMatcher(
                    parsed,
                    new RouteValueDictionary()
                ).TryMatch("/" + address, values)
            )
            {
                continue;
            }

            bool constraintsHold = parsed.Parameters.All(parameter =>
                parameter.InlineConstraints.All(inline =>
                    resolver
                        .ResolveConstraint(inline.Constraint)!
                        .Match(
                            new DefaultHttpContext(),
                            null,
                            parameter.Name!,
                            values,
                            RouteDirection.IncomingRequest
                        )
                )
            );
            if (constraintsHold)
            {
                matches.Add(function);
            }
        }

        Assert.Equal([expected], matches);
    }
}
