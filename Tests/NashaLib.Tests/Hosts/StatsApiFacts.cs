/*
 * Module Name
 *
 *      StatsApiFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/gps-fix-privacy.md section 8
 *
 * Abstract
 *
 *      GET /api/stats/lifetime: the public shape, zeros before the first run,
 *      anonymous access, the cache header on both hosts, and no per-GPS-fix
 *      data anywhere in the answer. Sample numbers only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Tracking;
using NashaWeb.Helpers;
using Xunit;

namespace NashaLib.Tests;

public class StatsApiFacts
{
    private const string Route = "/api/stats/lifetime";

    private static readonly JsonSerializerOptions _web = new(
        JsonSerializerDefaults.Web
    );

    private static readonly DateTimeOffset _since = new(
        2025,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly string[] _publicFields =
    [
        "milesSailed",
        "passages",
        "nightsAtAnchor",
        "nightsOnMooring",
        "nightsInMarina",
        "nightsOnPassage",
        "daysSailed",
        "countriesVisited",
        "since",
    ];

    private static CancellationToken None => CancellationToken.None;

    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        10,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static StatsApi Api(
        ILifetimeStatsStore store,
        FakeTimeProvider? time = null
    ) =>
        new(
            store,
            new TestOptionsMonitor<LifetimeStatsOptions>(
                new LifetimeStatsOptions()
            ),
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            time ?? new FakeTimeProvider(_now),
            TestRateLimiter.New()
        );

    private static Task<Result<LifetimeStatsResponse>> GetAsync(
        StatsApi api,
        string? address = "203.0.113.7"
    ) => api.GetLifetimeAsync(address, None);

    private static async Task<InMemoryLifetimeStatsStore> StoreWithAsync(
        LifetimeStats stats
    )
    {
        InMemoryLifetimeStatsStore store = new();
        await store.UpsertAsync(Vessels.Nasha, stats, None);
        return store;
    }

    private static LifetimeStats Sample() =>
        LifetimeStatsStoreContract.Stats(321.5) with
        {
            Passages = 4,
            NightsAtAnchor = 5,
            NightsOnMooring = 6,
            NightsInMarina = 7,
            CountriesVisited = 3,
        };

    [Fact]
    public async Task TheStoredRecordIsReturnedAsTheCountersAndTheStart()
    {
        LifetimeStatsResponse response = (
            await GetAsync(Api(await StoreWithAsync(Sample())))
        ).Value;

        Assert.Equal(
            (321.5, 4, 5, 6, 7, 3),
            (
                response.MilesSailed,
                response.Passages,
                response.NightsAtAnchor,
                response.NightsOnMooring,
                response.NightsInMarina,
                response.CountriesVisited
            )
        );
        Assert.Equal(_since, response.Since);
    }

    [Fact]
    public async Task WithNoRecordItIsAllZerosNeverAnError()
    {
        Result<LifetimeStatsResponse> result = await GetAsync(
            Api(new InMemoryLifetimeStatsStore())
        );

        Assert.True(result.IsSuccess);
        LifetimeStatsResponse response = result.Value;
        Assert.Equal(
            0,
            response.MilesSailed
                + response.Passages
                + response.NightsAtAnchor
                + response.NightsOnMooring
                + response.NightsInMarina
                + response.NightsOnPassage
                + response.DaysSailed
                + response.CountriesVisited
        );
        Assert.Equal(_since, response.Since);
    }

    [Fact]
    public async Task TheJsonHasExactlyThePublicFieldsAndNoPerGpsFixData()
    {
        LifetimeStatsResponse response = (
            await GetAsync(Api(await StoreWithAsync(Sample())))
        ).Value;

        JsonObject json = JsonSerializer
            .SerializeToNode(response, _web)!
            .AsObject();

        Assert.Equal(
            _publicFields.Order(),
            json.Select(property => property.Key).Order()
        );
        string text = json.ToJsonString();
        Assert.DoesNotContain(
            "latitude",
            text,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(
            "longitude",
            text,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(
            "computedAt",
            text,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(
            "sources",
            text,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(
            "version",
            text,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Equal(
            typeof(LifetimeStatsResponse).GetProperties().Length,
            _publicFields.Length
        );
    }

    [Fact]
    public void NeitherTheAnswerNorTheStoredRecordCarriesAVersionOrASource()
    {
        string[] names =
        [
            .. typeof(LifetimeStatsResponse)
                .GetProperties()
                .Concat(typeof(LifetimeStats).GetProperties())
                .Select(property => property.Name),
        ];

        Assert.DoesNotContain(names, name =>
            name.Contains("Version", StringComparison.Ordinal)
            || name.Contains("Source", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task NoTimeFinerThanADayIsEverServed()
    {
        // A record whose own times are precise (as an old one would be) still
        // yields no cutoff or computed-at field.
        LifetimeStats precise = Sample() with
        {
            ComputedAt = _since.AddDays(101).AddSeconds(5),
        };
        LifetimeStatsResponse response = (
            await GetAsync(Api(await StoreWithAsync(precise)))
        ).Value;

        JsonObject json = JsonSerializer
            .SerializeToNode(response, _web)!
            .AsObject();

        Assert.False(json.ContainsKey("computedAt"));
        Assert.Equal(TimeSpan.Zero, response.Since.TimeOfDay);
        Assert.DoesNotContain(
            "T07:13",
            json.ToJsonString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AStoredRecordIsServedAtOnceWhateverTheDelayAndAlwaysLive()
    {
        // The miles are live: nothing holds a stored record back, however
        // recent it is.
        LifetimeStats recent = Sample() with
        {
            ComputedAt = _now.AddMinutes(-1),
        };

        LifetimeStatsResponse response = (
            await GetAsync(Api(await StoreWithAsync(recent)))
        ).Value;

        Assert.Equal(321.5, response.MilesSailed);
    }

    [Fact]
    public async Task TheQueryStringNeverChangesTheAnswerTheCacheHeaderOrTheLimitKey()
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
            ],
            builder => builder.WebHost.UseTestServer()
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using WebApplication app = built.Value;
        await app.StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };

        using HttpResponseMessage plain = await client.GetAsync(Route);
        using HttpResponseMessage queried = await client.GetAsync(
            Route
                + "?since=2000-01-01&delay=0&vessel=other&x="
                + new string('a', 200)
        );

        Assert.Equal(
            await plain.Content.ReadAsStringAsync(),
            await queried.Content.ReadAsStringAsync()
        );
        Assert.Equal(
            plain.Headers.CacheControl?.ToString(),
            queried.Headers.CacheControl?.ToString()
        );
        Assert.DoesNotContain(
            typeof(StatsApi)
                .GetMethod(nameof(StatsApi.GetLifetimeAsync))!
                .GetParameters(),
            parameter => parameter.ParameterType == typeof(IQueryCollection)
        );
    }

    [Fact]
    public async Task OneAddressIsLimitedPerMinuteAndOthersAreNotAndTheWindowReopens()
    {
        FakeTimeProvider time = new(_now);
        StatsApi api = Api(new InMemoryLifetimeStatsStore(), time: time);

        for (int callIdx = 0; callIdx < StatsApi.RateLimitPerMinute; callIdx++)
        {
            Assert.True((await GetAsync(api, "198.51.100.1")).IsSuccess);
        }

        Result<LifetimeStatsResponse> limited = await GetAsync(
            api,
            "198.51.100.1"
        );
        Assert.Equal(ErrorKind.RateLimited, limited.Error!.Kind);
        Assert.Equal(
            "Too many requests; try again in a minute.",
            limited.Error.Message
        );
        Assert.True((await GetAsync(api, "198.51.100.2")).IsSuccess);

        time.Advance(RateLimitPolicies.PublicStats.Window);

        Assert.True((await GetAsync(api, "198.51.100.1")).IsSuccess);
    }

    [Fact]
    public async Task ALimitedAnswerIsNeverMarkedPublicCacheOnEitherHost()
    {
        StatsApi api = Api(new InMemoryLifetimeStatsStore());
        for (int callIdx = 0; callIdx < StatsApi.RateLimitPerMinute; callIdx++)
        {
            await GetAsync(api, "198.51.100.9");
        }

        DefaultHttpContext context = new();
        context.Request.Headers[ClientAddress.ForwardedFor] = "198.51.100.9";
        IActionResult result = await new NashaFn.Apis.Http.GetLifetimeStats(
            api
        ).Run(context.Request, None);

        Assert.IsNotType<OkObjectResult>(result);
        Assert.NotEqual(
            StatsApi.CacheControl,
            context.Response.Headers.CacheControl.ToString()
        );
    }

    [Fact]
    public void ItCannotReadTheGpsFixesBecauseItIsNeverGivenTheGpsFixStore()
    {
        Assert.DoesNotContain(
            typeof(StatsApi).GetConstructors().Single().GetParameters(),
            parameter =>
                parameter.ParameterType.IsAssignableTo(typeof(IGpsFixStore))
        );
    }

    [Fact]
    public async Task ARunningHostAnswersAnonymousCallersWithZerosAndAPublicCacheHeader()
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
            ],
            builder => builder.WebHost.UseTestServer()
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using WebApplication app = built.Value;
        await app.StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };

        using HttpResponseMessage response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "public, max-age=60",
            response.Headers.CacheControl?.ToString()
        );
        JsonObject body = (
            await response.Content.ReadFromJsonAsync<JsonObject>()
        )!;
        Assert.Equal(
            _publicFields.Order(),
            body.Select(property => property.Key).Order()
        );
        Assert.Null(body["computedThrough"]);
        Assert.Null(body["computedAt"]);
        Assert.Equal(0, (double)body["milesSailed"]!);
    }

    [Fact]
    public async Task TheFunctionsTriggerIsAnonymousOnTheSameRouteAndMarksTheAnswerPublic()
    {
        MethodInfo run = typeof(NashaFn.Apis.Http.GetLifetimeStats).GetMethod(
            nameof(NashaFn.Apis.Http.GetLifetimeStats.Run)
        )!;
        HttpTriggerAttribute trigger = run.GetParameters()
            .Select(parameter =>
                parameter.GetCustomAttribute<HttpTriggerAttribute>()
            )
            .OfType<HttpTriggerAttribute>()
            .Single();
        DefaultHttpContext context = new();

        IActionResult result = await new NashaFn.Apis.Http.GetLifetimeStats(
            Api(await StoreWithAsync(Sample()))
        ).Run(context.Request, None);

        Assert.Equal(StatsRoutes.Lifetime, trigger.Route);
        Assert.Equal(AuthorizationLevel.Anonymous, trigger.AuthLevel);
        Assert.Equal(["get"], trigger.Methods!);
        Assert.Equal(
            nameof(NashaFn.Apis.Http.GetLifetimeStats),
            run.GetCustomAttribute<FunctionAttribute>()!.Name
        );
        Assert.IsType<LifetimeStatsResponse>(
            Assert.IsType<OkObjectResult>(result).Value
        );
        Assert.Equal(
            StatsApi.CacheControl,
            context.Response.Headers.CacheControl.ToString()
        );
    }

    [Fact]
    public void TheRouteIsPublicInTheStaticWebAppConfigAndTheOtherApiRoutesStayNoStore()
    {
        JsonNode config = JsonNode.Parse(
            File.ReadAllText(
                SiteFiles.ResolveSiteRoot(
                    "../../Webs/NashaSite/public/staticwebapp.config.json"
                )
            )
        )!;
        List<(string Route, string? Cache)> routes = config["routes"]!
            .AsArray()
            .Select(route =>
                (
                    Route: (string)route!["route"]!,
                    Cache: (string?)route["headers"]?["Cache-Control"]
                )
            )
            .ToList();

        int statsIdx = routes.FindIndex(route =>
            route.Route == "/api/stats/lifetime"
        );
        int apiIdx = routes.FindIndex(route => route.Route == "/api/*");

        Assert.True(
            statsIdx >= 0 && statsIdx < apiIdx,
            "the specific route must come before /api/*"
        );
        Assert.Equal(StatsApi.CacheControl, routes[statsIdx].Cache);
        Assert.Equal("no-store", routes[apiIdx].Cache);
    }
}
