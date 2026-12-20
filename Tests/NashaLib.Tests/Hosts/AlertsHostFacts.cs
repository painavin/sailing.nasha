/*
 * Module Name
 *
 *      AlertsHostFacts.cs
 *
 *      The alarm channel routes on both hosts: NashaWeb through its test server
 *      and NashaFn's triggers called with a DefaultHttpContext. Who gets in,
 *      the role checked before any body is read, the body limits, and that
 *      nothing is ever cached.
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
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
using NashaFn.Apis.Http;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public sealed class AlertsHostFacts
{
    private static readonly string _person = AlertFixture.Id(
        LogbookApiFixture.ShoreId
    );

    private static string Json(int padding) =>
        $"{{\"email\":\"a@example.com\",\"rand\":\"x\",\"token\":\"x\",\"padding\":\"{new string('x', padding)}\"}}";

    // One row per route: method, address, who may call it (self: the four
    // working roles; owner: the Owner alone), the body limit (0: no body) and
    // whether it needs JSON.
    public sealed record Route(
        string Method,
        string Path,
        bool OwnerOnly,
        int BodyLimit
    );

    public static readonly Route[] Routes =
    [
        new("GET", "/api/alerts/pushover/me", false, 0),
        new(
            "POST",
            "/api/alerts/pushover/subscribe",
            false,
            AlertsRoutes.MaxEmptyBodyBytes
        ),
        new(
            "POST",
            "/api/alerts/pushover/unsubscribe",
            false,
            AlertsRoutes.MaxEmptyBodyBytes
        ),
        new(
            "POST",
            "/api/alerts/pushover/return",
            false,
            AlertsRoutes.MaxReturnBytes
        ),
        new("GET", $"/api/alerts/people", true, 0),
        new(
            "PUT",
            $"/api/alerts/people/{_person}/email",
            true,
            AlertsRoutes.MaxEmailBytes
        ),
        new(
            "DELETE",
            $"/api/alerts/people/{_person}/email",
            true,
            AlertsRoutes.MaxEmptyBodyBytes
        ),
        new(
            "DELETE",
            $"/api/alerts/people/{_person}/pushover",
            true,
            AlertsRoutes.MaxEmptyBodyBytes
        ),
        new(
            "POST",
            "/api/alerts/check-subscribers",
            true,
            AlertsRoutes.MaxEmptyBodyBytes
        ),
        new("GET", "/api/alerts/pushover-token", true, 0),
        new(
            "PUT",
            "/api/alerts/pushover-token",
            true,
            AlertsRoutes.MaxTokenBytes
        ),
    ];

    public static TheoryData<int> RouteIndexes()
    {
        TheoryData<int> data = [];
        for (int routeIdx = 0; routeIdx < Routes.Length; routeIdx++)
        {
            data.Add(routeIdx);
        }

        return data;
    }

    private static async Task<WebApplication> StartAsync()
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

    private static HttpRequestMessage Request(Route route, string? body = null)
    {
        HttpRequestMessage request = new(
            new HttpMethod(route.Method),
            route.Path
        );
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

    // ---- NashaWeb

    [Theory]
    [MemberData(nameof(RouteIndexes))]
    public async Task NashaWebEveryRouteIsRoleCheckedAndNeverCached(
        int routeIdx
    )
    {
        Route route = Routes[routeIdx];
        await using WebApplication app = await StartAsync();

        foreach (
            (string? devUser, bool allowed) in new (string?, bool)[]
            {
                (null, false),
                ("public", false),
                ("crew", !route.OwnerOnly),
                ("lookout", !route.OwnerOnly),
                ("editor", !route.OwnerOnly),
                ("owner", true),
            }
        )
        {
            using HttpClient client = ClientFor(app, devUser);
            using HttpResponseMessage response = await client.SendAsync(
                Request(
                    route,
                    route.BodyLimit > AlertsRoutes.MaxEmptyBodyBytes
                    || route.Method == "PUT"
                        ? "{}"
                        : null
                )
            );

            Assert.True(
                response.Headers.CacheControl?.NoStore,
                $"{route.Method} {route.Path} as {devUser}"
            );
            if (allowed)
            {
                Assert.NotEqual(
                    HttpStatusCode.Unauthorized,
                    response.StatusCode
                );
                Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
            }
            else
            {
                Assert.Equal(
                    devUser is null
                        ? HttpStatusCode.Unauthorized
                        : HttpStatusCode.Forbidden,
                    response.StatusCode
                );
            }
        }
    }

    [Theory]
    [MemberData(nameof(RouteIndexes))]
    public async Task NashaWebTheRoleIsCheckedBeforeTheBodyIsReadAndAnOversizedBodyIs413ForAnAllowedCaller(
        int routeIdx
    )
    {
        Route route = Routes[routeIdx];
        if (route.BodyLimit == 0)
        {
            return;
        }

        await using WebApplication app = await StartAsync();
        string big = Json(route.BodyLimit + 10);
        string allowedUser = route.OwnerOnly ? "owner" : "crew";
        string refusedUser = route.OwnerOnly ? "editor" : "public";

        using HttpResponseMessage refused = await ClientFor(app, refusedUser)
            .SendAsync(Request(route, big));
        using HttpResponseMessage anonymous = await ClientFor(app, null)
            .SendAsync(Request(route, big));
        using HttpResponseMessage allowed = await ClientFor(app, allowedUser)
            .SendAsync(Request(route, big));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, allowed.StatusCode);
    }

    [Theory]
    [InlineData("owner", "PUT", "/api/alerts/pushover-token")]
    [InlineData("crew", "POST", "/api/alerts/pushover/return")]
    public async Task NashaWebAChunkedBodyOverTheLimitIsRefusedToo(
        string devUser,
        string method,
        string path
    )
    {
        await using WebApplication app = await StartAsync();
        Route route = Array.Find(Routes, candidate =>
            candidate.Path == path && candidate.Method == method
        )!;
        using HttpRequestMessage request = new(new HttpMethod(method), path)
        {
            Content = new StreamContent(
                new MemoryStream(
                    Encoding.UTF8.GetBytes(Json(route.BodyLimit + 10))
                )
            ),
        };
        request.Content.Headers.ContentType =
            new System.Net.Http.Headers.MediaTypeHeaderValue(
                "application/json"
            );

        using HttpResponseMessage response = await ClientFor(app, devUser)
            .SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Theory]
    [InlineData("owner", "PUT", "/api/alerts/pushover-token")]
    [InlineData("crew", "POST", "/api/alerts/pushover/return")]
    public async Task NashaWebABodyThatIsNotJsonIsUnsupported(
        string devUser,
        string method,
        string path
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpRequestMessage request = new(new HttpMethod(method), path)
        {
            Content = new StringContent("hello", Encoding.UTF8, "text/plain"),
        };

        using HttpResponseMessage response = await ClientFor(app, devUser)
            .SendAsync(request);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task NashaWebTheTokenIsNeverAnsweredBackOnEitherCall()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");
        string token = new('Q', 30);

        using HttpResponseMessage put = await owner.PutAsync(
            "/api/alerts/pushover-token",
            new StringContent(
                $"{{\"token\":\"{token}\"}}",
                Encoding.UTF8,
                "application/json"
            )
        );
        using HttpResponseMessage get = await owner.GetAsync(
            "/api/alerts/pushover-token"
        );

        Assert.DoesNotContain(
            token,
            await put.Content.ReadAsStringAsync(),
            StringComparison.Ordinal
        );
        string answer = await get.Content.ReadAsStringAsync();
        Assert.DoesNotContain(token, answer, StringComparison.Ordinal);
        Assert.Contains("\"set\"", answer, StringComparison.Ordinal);
    }

    // ---- NashaFn triggers

    private static DefaultHttpContext Context(
        string method,
        Role? role,
        string? body = null,
        long? declaredLength = null
    )
    {
        DefaultHttpContext context = new();
        if (role is { } held)
        {
            string id = ApiHarness.Key(ApiHarness.OwnerId).Value;
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(
                    SignInProviders.Entra,
                    id,
                    id,
                    [held]
                );
        }

        context.Request.Method = method;
        if (body is not null)
        {
            context.Request.ContentType = "application/json";
            context.Request.Body = new MemoryStream(
                Encoding.UTF8.GetBytes(body)
            );
            context.Request.ContentLength = declaredLength
                ?? Encoding.UTF8.GetByteCount(body);
        }

        return context;
    }

    private static int? StatusOf(IActionResult result) =>
        (result as ObjectResult)?.StatusCode
        ?? (result as StatusCodeResult)?.StatusCode
        ?? (result as OkObjectResult)?.StatusCode;

    private static async Task<IActionResult> RunAsync(
        int routeIdx,
        AlertFixture fixture,
        ApiHarness harness,
        HttpRequest request
    )
    {
        PrincipalReader reader = harness.Get<PrincipalReader>();
        CrossSiteCheck crossSite = harness.Get<CrossSiteCheck>();
        CancellationToken none = CancellationToken.None;
        return routeIdx switch
        {
            0 => await new GetPushoverStatus(reader, fixture.Api).Run(
                request,
                none
            ),
            1 => await new SubscribePushover(
                reader,
                crossSite,
                fixture.Api
            ).Run(request, none),
            2 => await new UnsubscribePushover(
                reader,
                crossSite,
                fixture.Api
            ).Run(request, none),
            3 => await new ReturnFromPushover(reader, fixture.Api).Run(
                request,
                none
            ),
            4 => await new ListAlertPeople(reader, fixture.Api).Run(
                request,
                none
            ),
            5 => await new SetAlertEmail(reader, fixture.Api).Run(
                request,
                _person,
                none
            ),
            6 => await new ClearAlertEmail(reader, crossSite, fixture.Api).Run(
                request,
                _person,
                none
            ),
            7 => await new RemovePushoverSubscriber(
                reader,
                crossSite,
                fixture.Api
            ).Run(request, _person, none),
            8 => await new CheckPushoverSubscribers(
                reader,
                crossSite,
                fixture.Api
            ).Run(request, none),
            9 => await new GetPushoverToken(reader, fixture.Api).Run(
                request,
                none
            ),
            10 => await new SetPushoverToken(reader, fixture.Api).Run(
                request,
                none
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(routeIdx)),
        };
    }

    [Theory]
    [MemberData(nameof(RouteIndexes))]
    public async Task NashaFnEveryTriggerIsRoleCheckedAndNeverCached(
        int routeIdx
    )
    {
        Route route = Routes[routeIdx];
        using ApiHarness harness = new();
        AlertFixture fixture = new();
        await fixture.SeedAsync();

        foreach (
            (Role? role, bool allowed) in new (Role?, bool)[]
            {
                (null, false),
                (Role.Guest, false),
                (Role.Crew, !route.OwnerOnly),
                (Role.Lookout, !route.OwnerOnly),
                (Role.Editor, !route.OwnerOnly),
                (Role.Owner, true),
            }
        )
        {
            DefaultHttpContext context = Context(
                route.Method,
                role,
                route.Method == "PUT"
                || route.Path.EndsWith("/return", StringComparison.Ordinal)
                    ? "{}"
                    : null
            );

            IActionResult result = await RunAsync(
                routeIdx,
                fixture,
                harness,
                context.Request
            );

            Assert.Equal(
                "no-store",
                context.Response.Headers.CacheControl.ToString()
            );
            if (allowed)
            {
                Assert.NotEqual(401, StatusOf(result));
                Assert.NotEqual(403, StatusOf(result));
            }
            else
            {
                Assert.Equal(role is null ? 401 : 403, StatusOf(result));
            }
        }
    }

    [Theory]
    [MemberData(nameof(RouteIndexes))]
    public async Task NashaFnTheRoleIsCheckedBeforeTheBodyAndAnOversizedBodyIs413ForAnAllowedCaller(
        int routeIdx
    )
    {
        Route route = Routes[routeIdx];
        if (route.BodyLimit == 0)
        {
            return;
        }

        using ApiHarness harness = new();
        AlertFixture fixture = new();
        await fixture.SeedAsync();
        bool hasBody =
            route.BodyLimit > AlertsRoutes.MaxEmptyBodyBytes
            || route.Method == "PUT";
        string big = hasBody
            ? Json(route.BodyLimit + 10)
            : new string('x', route.BodyLimit + 10);
        Role refused = route.OwnerOnly ? Role.Editor : Role.Guest;
        Role allowed = route.OwnerOnly ? Role.Owner : Role.Crew;

        IActionResult asRefused = await RunAsync(
            routeIdx,
            fixture,
            harness,
            Context(route.Method, refused, big).Request
        );
        IActionResult asAnonymous = await RunAsync(
            routeIdx,
            fixture,
            harness,
            Context(route.Method, null, big).Request
        );
        IActionResult asAllowed = await RunAsync(
            routeIdx,
            fixture,
            harness,
            Context(route.Method, allowed, big).Request
        );

        Assert.Equal(403, StatusOf(asRefused));
        Assert.Equal(401, StatusOf(asAnonymous));
        Assert.Equal(413, StatusOf(asAllowed));
    }
}
