/*
 * Module Name
 *
 *      TrackingHostFacts.cs
 *
 * Abstract
 *
 *      The latest-GPS-fix route through NashaWeb over HTTP (no-store, problem
 *      details, Crew and up) and through the Functions trigger, and that the
 *      old tracks route is gone. Sample ocean data only.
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
    private const string RemovedTracks = "/api/tracking/tracks";

    private static readonly JsonSerializerOptions _web = new(
        JsonSerializerDefaults.Web
    );

    private static async Task<WebApplication> StartAsync()
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
            ],
            builder => builder.WebHost.UseTestServer()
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

    [Theory]
    [InlineData(null)]
    [InlineData("crew")]
    [InlineData("owner")]
    public async Task TheOldTracksRouteIsGone(string? devUser)
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage response = await client.GetAsync(
            RemovedTracks
        );

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("public", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.NotFound)]
    [InlineData("crew", HttpStatusCode.NotFound)]
    public async Task TheLatestGpsFixIsNoStoreAndRefusalsAreProblemDetails(
        string? devUser,
        HttpStatusCode expected
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage response = await client.GetAsync(
            "/api/tracking/latest"
        );

        Assert.Equal(expected, response.StatusCode);
        Assert.True(
            response.Headers.CacheControl?.NoStore,
            "Cache-Control: no-store"
        );
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType
        );
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous, 401)]
    [InlineData(LogbookCaller.Guest, 403)]
    [InlineData(LogbookCaller.Lookout, 200)]
    [InlineData(LogbookCaller.Crew, 200)]
    public async Task TheLatestGpsFixTriggerReadsThePrincipal(
        LogbookCaller caller,
        int expected
    )
    {
        InMemoryGpsFixStore store = new();
        await store.WriteAsync(
            [
                new GpsFix(
                    Vessels.Nasha,
                    "sample",
                    GpsFixSourceKind.Import,
                    "a",
                    new DateTimeOffset(2026, 1, 1, 6, 0, 0, TimeSpan.Zero),
                    1.0,
                    -30.0,
                    true
                ),
            ],
            CancellationToken.None
        );
        TrackingApi api = new(
            store,
            new RoleGuard(),
            new FakeLogger<TrackingApi>()
        );
        DefaultHttpContext context = new();
        NashaPrincipal principal = LogbookApiFixture.As(caller);
        if (principal.User is { } user)
        {
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(
                    SignInProviders.Entra,
                    user.Value,
                    user.Value,
                    principal.Roles
                );
        }

        PrincipalReader reader = new(
            Microsoft.Extensions.Options.Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            )
        );

        IActionResult result = await new NashaFn.Apis.Http.GetLatestGpsFix(
            reader,
            api
        ).Run(context.Request, CancellationToken.None);

        Assert.Equal(
            expected,
            Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode
                ?? 200
        );
        Assert.Equal(
            PerUserResponse.CacheControl,
            context.Response.Headers.CacheControl.ToString()
        );
        if (expected == 200)
        {
            Assert.IsType<LatestGpsFixResponse>(
                Assert.IsType<OkObjectResult>(result).Value
            );
        }
    }
}
