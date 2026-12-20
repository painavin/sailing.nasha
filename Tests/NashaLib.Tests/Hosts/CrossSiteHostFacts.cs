/*
 * Module Name
 *
 *      CrossSiteHostFacts.cs
 *
 *      The cross-site check on NashaWeb's real routes, through its test
 *      server: a cross-site request is a fixed 403 for every caller, changes
 *      nothing, and a same-origin Owner is served as before.
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 6
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public sealed class CrossSiteHostFacts
{
    private static readonly string _person = AlertFixture.Id(
        LogbookApiFixture.ShoreId
    );

    private sealed record Route(string Method, string Path, string? Body);

    private static readonly Route[] _routes =
    [
        new("POST", "/api/alerts/pushover/subscribe", null),
        new("POST", "/api/alerts/pushover/unsubscribe", null),
        new("DELETE", $"/api/alerts/people/{_person}/email", null),
        new("DELETE", $"/api/alerts/people/{_person}/pushover", null),
        new("POST", "/api/alerts/check-subscribers", null),
        new(
            "POST",
            "/api/vessels/nasha/projects/p/notes/n/attachments/a/upload",
            null
        ),
        new(
            "POST",
            "/api/vessels/nasha/projects/p/notes/n/attachments/a/complete",
            null
        ),
        new("POST", "/api/vessels/v/posts/p/media/m/complete", null),
        new("POST", "/api/visits", Beacon),
    ];

    private const string Beacon =
        """{"kind":"open","visitId":"abc12345-def","path":"/our-story/"}""";

    public static TheoryData<int> RouteIndexes()
    {
        TheoryData<int> data = [];
        for (int routeIdx = 0; routeIdx < _routes.Length; routeIdx++)
        {
            data.Add(routeIdx);
        }

        return data;
    }

    private static async Task<(
        WebApplication App,
        AlertFixture Fixture
    )> StartAsync()
    {
        AlertFixture fixture = new();
        await fixture.SeedAsync();
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
            ],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Services.AddSingleton(fixture.Api);
            }
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return (built.Value, fixture);
    }

    private static HttpRequestMessage Request(
        Route route,
        string? fetchSite,
        string? origin
    )
    {
        HttpRequestMessage request = new(
            new HttpMethod(route.Method),
            route.Path
        );
        if (route.Body is not null)
        {
            request.Content = new StringContent(
                route.Body,
                Encoding.UTF8,
                "application/json"
            );
        }

        if (fetchSite is not null)
        {
            request.Headers.Add("Sec-Fetch-Site", fetchSite);
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return request;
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
    [MemberData(nameof(RouteIndexes))]
    public async Task ACrossSiteRequestIsAFixed403ForEveryCallerAndChangesNothing(
        int routeIdx
    )
    {
        Route route = _routes[routeIdx];
        (WebApplication app, AlertFixture fixture) = await StartAsync();
        await using WebApplication running = app;
        int audited = fixture.Audit.Entries.Count;

        // The logbook's own access middleware answers a non-member first
        // (read-only), so only the Owner reaches the check on those routes.
        string?[] callers = route.Path.Contains("/projects/")
            ? ["owner"]
            : [null, "public", "owner"];
        foreach (string? devUser in callers)
        {
            foreach (
                (string? fetchSite, string? origin) in new (string?, string?)[]
                {
                    ("cross-site", null),
                    (null, "https://evil.example"),
                    (null, "null"),
                }
            )
            {
                using HttpClient client = ClientFor(app, devUser);
                using HttpResponseMessage response = await client.SendAsync(
                    Request(route, fetchSite, origin)
                );

                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
                string body = await response.Content.ReadAsStringAsync();
                Assert.Contains(
                    "cross-site request refused",
                    body,
                    StringComparison.Ordinal
                );
                Assert.True(response.Headers.CacheControl?.NoStore);
            }
        }

        Assert.Equal(audited, fixture.Audit.Entries.Count);
        Assert.Empty(fixture.Pushover.Validated);
    }

    [Theory]
    [MemberData(nameof(RouteIndexes))]
    public async Task ASameOriginRequestMeetsTheRoleCheckAsBefore(int routeIdx)
    {
        Route route = _routes[routeIdx];
        (WebApplication app, AlertFixture fixture) = await StartAsync();
        await using WebApplication running = app;
        Assert.NotNull(fixture);

        foreach (
            (string? fetchSite, string? origin) in new (string?, string?)[]
            {
                ("same-origin", null),
                ("none", null),
                (null, "http://localhost"),
                (null, null),
            }
        )
        {
            using HttpClient anonymous = ClientFor(app, null);
            using HttpResponseMessage response = await anonymous.SendAsync(
                Request(route, fetchSite, origin)
            );

            // A non-member of a vessel's logbook is answered 404, not 401.
            HttpStatusCode[] expected = route.Path switch
            {
                "/api/visits" => [HttpStatusCode.NoContent],
                string path when path.Contains("/vessels/") =>
                [
                    HttpStatusCode.Unauthorized,
                    HttpStatusCode.NotFound,
                ],
                _ => [HttpStatusCode.Unauthorized],
            };
            Assert.Contains(response.StatusCode, expected);
        }
    }

    [Fact]
    public async Task AnOwnerFromTheSameOriginIsNotRefusedOnTheSubscribeRoute()
    {
        (WebApplication app, AlertFixture _) = await StartAsync();
        await using WebApplication running = app;
        using HttpClient owner = ClientFor(app, "owner");

        using HttpResponseMessage response = await owner.SendAsync(
            Request(_routes[0], "same-origin", null)
        );

        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
