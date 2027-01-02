/*
 * Module Name
 *
 *      MoneyHostFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 3
 *      docs/architecture/logbook/money-card.md section 4
 *
 * Abstract
 *
 *      The Money route through NashaWeb over HTTP: the status for each role,
 *      no-store, the 400 for a bad parameter and the answer's shape. The
 *      development sign-in supplies the roles.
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
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public class MoneyHostFacts
{
    private const string Base = "/api/vessels/nasha/money";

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

    [Fact]
    public async Task TheRouteIsMappedOnceAndOnlyForGet()
    {
        await using WebApplication app = await StartAsync();

        RouteEndpoint[] money = app
            .Services.GetRequiredService<EndpointDataSource>()
            .Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint =>
                endpoint.RoutePattern.RawText?.EndsWith(
                    MoneyRoutes.Money,
                    StringComparison.Ordinal
                ) == true
            )
            .ToArray();

        RouteEndpoint only = Assert.Single(money);
        Assert.Equal(
            ["GET"],
            only.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()!.HttpMethods
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("public")]
    [InlineData("lookout")]
    [InlineData("crew")]
    public async Task EveryRoleOutsideEditorAndOwnerGets404(string? user)
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, user);

        foreach (
            string area in new[] { "Projects", "Maintenance", "Inventory" }
        )
        {
            using HttpResponseMessage response = await client.GetAsync(
                $"{Base}?area={area}"
            );

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }
    }

    [Theory]
    [InlineData("editor")]
    [InlineData("owner")]
    public async Task EditorAndOwnerGetTheAnswerAsNoStoreJson(string user)
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, user);

        using HttpResponseMessage response = await client.GetAsync(
            $"{Base}?area=Maintenance&period=all&group=series"
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        JsonElement body = JsonDocument
            .Parse(await response.Content.ReadAsStringAsync())
            .RootElement;
        Assert.Equal("Maintenance", body.GetProperty("area").GetString());
        Assert.Equal("all", body.GetProperty("period").GetString());
        Assert.Equal("Series", body.GetProperty("group").GetString());
        Assert.Equal(0m, body.GetProperty("spent").GetDecimal());
        Assert.Equal(JsonValueKind.Array, body.GetProperty("years").ValueKind);
        Assert.Equal(JsonValueKind.Array, body.GetProperty("rows").ValueKind);
    }

    [Theory]
    [InlineData("?area=Projects&period=lately", "period")]
    [InlineData("?area=Projects&group=series", "group")]
    [InlineData("?area=Boat", "area")]
    [InlineData("", "area")]
    public async Task ABadParameterIsA400NamingIt(string query, string field)
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, "editor");

        using HttpResponseMessage response = await client.GetAsync(
            $"{Base}{query}"
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            $"\"{field}\"",
            await response.Content.ReadAsStringAsync()
        );
    }
}
