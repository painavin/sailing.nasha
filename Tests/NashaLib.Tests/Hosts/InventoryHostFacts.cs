/*
 * Module Name
 *
 *      InventoryHostFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 4
 *      docs/architecture/inventory/inventory.md section 8
 *
 * Abstract
 *
 *      The five inventory routes through NashaWeb over HTTP: the status for
 *      each role, the 404 before the body is bound, no-store and the body
 *      cap. The development sign-in supplies the roles.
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
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public class InventoryHostFacts
{
    private const string Base = "/api/vessels/nasha/inventory";

    private static readonly PortalPerson[] _devPeople =
    [
        new("00000000-0000-4000-8000-00000000d001", "Dev Owner", ["owner"]),
        new("00000000-0000-4000-8000-00000000d002", "Dev Editor", ["editor"]),
        new("00000000-0000-4000-8000-00000000d003", "Dev Crew", ["crew"]),
        new("00000000-0000-4000-8000-00000000d004", "Dev Lookout", ["lookout"]),
    ];

    private static async Task<WebApplication> StartAsync()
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
                    new FakePeopleDirectory(_devPeople)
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

    private static HttpRequestMessage Build(
        HttpMethod method,
        string path,
        string? body
    )
    {
        HttpRequestMessage request = new(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(
                body,
                Encoding.UTF8,
                "application/json"
            );
        }

        return request;
    }

    private const string Create =
        "{\"name\":\"Impeller\",\"category\":\"Engines\","
        + "\"onHand\":2,\"minimum\":1}";

    // The route, method and a body that is valid; ids are unknown, so an
    // allowed caller gets a 404 from the store, never from the role check.
    public static TheoryData<string, string, string?> Routes() =>
        new()
        {
            { "GET", Base, null },
            { "POST", Base, Create },
            { "PUT", $"{Base}/nope", Create },
            { "DELETE", $"{Base}/nope", null },
            { "POST", $"{Base}/nope/use", "{\"delta\":-1}" },
        };

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task APublicOrSignedOutCallerGets404OnEveryRoute(
        string method,
        string path,
        string? body
    )
    {
        await using WebApplication app = await StartAsync();

        foreach (string? user in new string?[] { null, "public" })
        {
            using HttpClient client = ClientFor(app, user);
            using HttpResponseMessage response = await client.SendAsync(
                Build(new HttpMethod(method), path, body)
            );

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }
    }

    [Theory]
    [InlineData("crew")]
    [InlineData("lookout")]
    public async Task CrewAndLookoutReadTheListAndAreRefusedEveryWrite(
        string user
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, user);

        using HttpResponseMessage list = await client.GetAsync(Base);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.True(list.Headers.CacheControl?.NoStore);

        foreach (
            (string method, string path, string? body) in new[]
            {
                ("POST", Base, Create),
                ("PUT", $"{Base}/nope", Create),
                ("DELETE", $"{Base}/nope", null),
                ("POST", $"{Base}/nope/use", "{\"delta\":-1}"),
            }
        )
        {
            using HttpResponseMessage response = await client.SendAsync(
                Build(new HttpMethod(method), path, body)
            );

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("editor")]
    [InlineData("owner")]
    public async Task EditorAndOwnerWriteAndEverythingIsNoStore(string user)
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, user);

        using HttpResponseMessage created = await client.SendAsync(
            Build(HttpMethod.Post, Base, Create)
        );
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.True(created.Headers.CacheControl?.NoStore);
        string json = await created.Content.ReadAsStringAsync();
        string id = System
            .Text.Json.JsonDocument.Parse(json)
            .RootElement.GetProperty("id")
            .GetString()!;

        using HttpResponseMessage used = await client.SendAsync(
            Build(HttpMethod.Post, $"{Base}/{id}/use", "{\"delta\":-1}")
        );
        Assert.Equal(HttpStatusCode.OK, used.StatusCode);
        Assert.True(used.Headers.CacheControl?.NoStore);

        using HttpResponseMessage deleted = await client.DeleteAsync(
            $"{Base}/{id}"
        );
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ABodyIsNotBoundForACallerWithoutTheRole(
        string method,
        string path,
        string? body
    )
    {
        if (body is null)
        {
            return;
        }

        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, "crew");

        using HttpResponseMessage response = await client.SendAsync(
            Build(new HttpMethod(method), path, "{ not json")
        );

        Assert.Equal(
            method == "GET" ? HttpStatusCode.OK : HttpStatusCode.NotFound,
            response.StatusCode
        );
    }

    [Fact]
    public async Task TheListRouteHonoursTheLimitAndTheCursor()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, "owner");
        foreach (string name in new[] { "Anode", "Bilge pump", "Cleat" })
        {
            using HttpResponseMessage created = await client.SendAsync(
                Build(
                    HttpMethod.Post,
                    Base,
                    Create.Replace("Impeller", name, StringComparison.Ordinal)
                )
            );
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        }

        using HttpResponseMessage first = await client.GetAsync(
            $"{Base}?limit=2"
        );
        JsonElement firstPage = JsonDocument
            .Parse(await first.Content.ReadAsStringAsync())
            .RootElement;
        string cursor = firstPage.GetProperty("nextCursor").GetString()!;
        using HttpResponseMessage second = await client.GetAsync(
            $"{Base}?limit=2&cursor={Uri.EscapeDataString(cursor)}"
        );
        JsonElement secondPage = JsonDocument
            .Parse(await second.Content.ReadAsStringAsync())
            .RootElement;

        Assert.Equal(2, firstPage.GetProperty("items").GetArrayLength());
        JsonElement rest = secondPage.GetProperty("items");
        Assert.Equal(1, rest.GetArrayLength());
        Assert.Equal("Cleat", rest[0].GetProperty("name").GetString());
    }

    // Kestrel enforces IRequestSizeLimitMetadata; the test server has no size
    // limit feature, so this checks the metadata.
    [Fact]
    public async Task EveryInventoryEndpointCarriesTheBodyCap()
    {
        await using WebApplication app = await StartAsync();

        List<RouteEndpoint> inventory = ((IEndpointRouteBuilder)app)
            .DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint =>
                endpoint.RoutePattern.RawText?.Contains(
                    "/inventory",
                    StringComparison.Ordinal
                ) == true
            )
            .ToList();

        Assert.Equal(11, inventory.Count);
        Assert.All(inventory, endpoint =>
            Assert.Equal(
                LogbookApi.MaxRequestBytes,
                endpoint
                    .Metadata.GetMetadata<IRequestSizeLimitMetadata>()
                    ?.MaxRequestBodySize
            )
        );
    }
}
