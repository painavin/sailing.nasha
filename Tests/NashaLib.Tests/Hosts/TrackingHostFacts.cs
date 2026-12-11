/*
 * Module Name
 *
 *      TrackingHostFacts.cs
 *
 * Abstract
 *
 *      The tracks route through NashaWeb over HTTP (no-store, problem details, Crew and up) and through the Functions
 *      trigger with the same query names. Sample ocean data only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class TrackingHostFacts
{
    private const string Tracks = "/api/tracking/tracks";

    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private static async Task<WebApplication> StartAsync()
    {
        var built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder => builder.WebHost.UseTestServer());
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

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("public", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.OK)]
    [InlineData("crew", HttpStatusCode.OK)]
    [InlineData("editor", HttpStatusCode.OK)]
    [InlineData("owner", HttpStatusCode.OK)]
    public async Task TracksAreNoStoreAndRefusalsAreProblemDetails(string? devUser, HttpStatusCode expected)
    {
        await using var app = await StartAsync();
        using var client = ClientFor(app, devUser);

        using var response = await client.GetAsync(Tracks);

        Assert.Equal(expected, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore, "Cache-Control: no-store");
        if (expected != HttpStatusCode.OK)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("public", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.NotFound)]
    [InlineData("crew", HttpStatusCode.NotFound)]
    public async Task TheLatestFixIsNoStoreAndRefusalsAreProblemDetails(string? devUser, HttpStatusCode expected)
    {
        await using var app = await StartAsync();
        using var client = ClientFor(app, devUser);

        using var response = await client.GetAsync("/api/tracking/latest");

        Assert.Equal(expected, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore, "Cache-Control: no-store");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous, 401)]
    [InlineData(LogbookCaller.Guest, 403)]
    [InlineData(LogbookCaller.Lookout, 200)]
    [InlineData(LogbookCaller.Crew, 200)]
    public async Task TheLatestFixTriggerReadsThePrincipal(LogbookCaller caller, int expected)
    {
        var store = new InMemoryFixStore();
        await store.WriteAsync(
            [new PositionFix(Vessels.Nasha, "sample", FixSourceKind.Import, "a", new DateTimeOffset(2026, 1, 1, 6, 0, 0, TimeSpan.Zero), 1.0, -30.0, true)],
            CancellationToken.None);
        var api = new TrackingApi(
            store, new RoleGuard(), new FixedTimeProvider(new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero)), new FakeLogger<TrackingApi>());
        var context = new DefaultHttpContext();
        var principal = LogbookApiFixture.As(caller);
        if (principal.User is { } user)
        {
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(SignInProviders.Entra, user.Value, user.Value, principal.Roles);
        }

        var reader = new PrincipalReader(Microsoft.Extensions.Options.Options.Create(new NashaOptions { Environment = NashaEnvironment.Prod }));

        var result = await new NashaFn.Apis.Http.GetLatestFix(reader, api).Run(context.Request, CancellationToken.None);

        Assert.Equal(expected, Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode ?? 200);
        Assert.Equal(PerUserResponse.CacheControl, context.Response.Headers.CacheControl.ToString());
        if (expected == 200)
        {
            Assert.IsType<LatestFixResponse>(Assert.IsType<OkObjectResult>(result).Value);
        }
    }

    [Fact]
    public async Task ABadQueryIsA400AndTheQueryNamesReachTheApi()
    {
        await using var app = await StartAsync();
        using var client = ClientFor(app, "crew");

        using var bad = await client.GetAsync($"{Tracks}?maxGapHours=0");
        var ok = await client.GetFromJsonAsync<TrackCollectionResponse>(
            $"{Tracks}?from=2026-01-01T00:00:00Z&until=2026-01-02T00:00:00Z&maxGapHours=3", _web);

        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("application/problem+json", bad.Content.Headers.ContentType?.MediaType);
        Assert.Equal("FeatureCollection", ok!.Type);
        Assert.Empty(ok.Features);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous, 401)]
    [InlineData(LogbookCaller.Guest, 403)]
    [InlineData(LogbookCaller.Lookout, 200)]
    [InlineData(LogbookCaller.Crew, 200)]
    public async Task TheFunctionsTriggerReadsThePrincipalAndTheQuery(LogbookCaller caller, int expected)
    {
        var store = new InMemoryFixStore();
        await store.WriteAsync(
            [
                new PositionFix(Vessels.Nasha, "sample", FixSourceKind.Import, "a", new DateTimeOffset(2026, 1, 1, 6, 0, 0, TimeSpan.Zero), 1.0, -30.0, true),
                new PositionFix(Vessels.Nasha, "sample", FixSourceKind.Import, "b", new DateTimeOffset(2026, 1, 1, 7, 0, 0, TimeSpan.Zero), 1.1, -30.0, true),
            ],
            CancellationToken.None);
        var api = new TrackingApi(
            store, new RoleGuard(), new FixedTimeProvider(new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero)), new FakeLogger<TrackingApi>());
        var context = new DefaultHttpContext();
        var principal = LogbookApiFixture.As(caller);
        if (principal.User is { } user)
        {
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(SignInProviders.Entra, user.Value, user.Value, principal.Roles);
        }

        context.Request.QueryString = new QueryString("?from=2026-01-01T00:00:00Z&until=2026-01-02T00:00:00Z");
        var reader = new PrincipalReader(Microsoft.Extensions.Options.Options.Create(new NashaOptions { Environment = NashaEnvironment.Prod }));

        var result = await new NashaFn.Apis.Http.GetTracks(reader, api).Run(context.Request, CancellationToken.None);

        Assert.Equal(expected, Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode ?? 200);
        Assert.Equal(PerUserResponse.CacheControl, context.Response.Headers.CacheControl.ToString());
        if (expected == 200)
        {
            var collection = Assert.IsType<TrackCollectionResponse>(Assert.IsType<OkObjectResult>(result).Value);
            Assert.Single(collection.Features);
        }
    }
}
