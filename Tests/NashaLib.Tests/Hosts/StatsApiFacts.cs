/*
 * Module Name
 *
 *      StatsApiFacts.cs
 *
 * Abstract
 *
 *      GET /api/stats/lifetime (L9, S3): the public shape, zeros before the first run, anonymous access, the cache
 *      header on both hosts, and no per-GPS-fix data anywhere in the answer. Sample numbers only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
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

    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private static readonly DateTimeOffset _since = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly string[] _publicFields =
        ["milesSailed", "passages", "nightsAtAnchor", "nightsOnMooring", "nightsInMarina", "countriesVisited", "since", "sources"];

    private static CancellationToken None => CancellationToken.None;

    private static readonly DateTimeOffset _now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static StatsApi Api(ILifetimeStatsStore store, int delayHours = 24, FakeTimeProvider? time = null, FakeLogger<StatsApi>? logger = null) => new(
        store,
        new TestOptionsMonitor<LifetimeStatsOptions>(new LifetimeStatsOptions()),
        new TestOptionsMonitor<PublicTrackingOptions>(new PublicTrackingOptions { DelayMinutes = delayHours * 60 }),
        new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
        time ?? new FakeTimeProvider(_now),
        TestRateLimiter.New(),
        logger ?? new FakeLogger<StatsApi>());

    private static Task<Result<LifetimeStatsResponse>> GetAsync(StatsApi api, string? address = "203.0.113.7") => api.GetLifetimeAsync(address, None);

    private static async Task<InMemoryLifetimeStatsStore> StoreWithAsync(LifetimeStats stats)
    {
        var store = new InMemoryLifetimeStatsStore();
        await store.UpsertAsync(Vessels.Nasha, stats, None);
        return store;
    }

    private static LifetimeStats Sample() =>
        LifetimeStatsStoreContract.Stats(321.5) with { Passages = 4, NightsAtAnchor = 5, NightsOnMooring = 6, NightsInMarina = 7, CountriesVisited = 3 };

    [Fact]
    public async Task TheStoredRecordIsReturnedAsTheCountersAndTheStart()
    {
        var response = (await GetAsync(Api(await StoreWithAsync(Sample())))).Value;

        Assert.Equal((321.5, 4, 5, 6, 7, 3), (response.MilesSailed, response.Passages, response.NightsAtAnchor, response.NightsOnMooring, response.NightsInMarina, response.CountriesVisited));
        Assert.Equal(_since, response.Since);
        Assert.Equal("published-passages-1", response.Sources["milesSailed"]);
        Assert.Equal("pending", response.Sources["countriesVisited"]);
    }

    [Fact]
    public async Task WithNoRecordItIsAllZerosAllPendingNeverAnError()
    {
        var result = await GetAsync(Api(new InMemoryLifetimeStatsStore()));

        Assert.True(result.IsSuccess);
        var response = result.Value;
        Assert.Equal(0, response.MilesSailed + response.Passages + response.NightsAtAnchor + response.NightsOnMooring + response.NightsInMarina + response.CountriesVisited);
        Assert.Equal(_since, response.Since);
        Assert.Equal(6, response.Sources.Count);
        Assert.All(response.Sources.Values, source => Assert.Equal("pending", source));
    }

    [Fact]
    public async Task TheJsonHasExactlyThePublicFieldsAndNoPerGpsFixData()
    {
        var response = (await GetAsync(Api(await StoreWithAsync(Sample())))).Value;

        var json = JsonSerializer.SerializeToNode(response, _web)!.AsObject();

        Assert.Equal(_publicFields.Order(), json.Select(property => property.Key).Order());
        var text = json.ToJsonString();
        Assert.DoesNotContain("latitude", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("longitude", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("computedAt", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(typeof(LifetimeStatsResponse).GetProperties().Length, _publicFields.Length);
    }

    [Fact]
    public async Task NoTimeFinerThanADayIsEverServed()
    {
        // A record whose own times are precise (as an old one would be) still yields no cutoff or computed-at field.
        var precise = Sample() with { ComputedThrough = _since.AddDays(100).AddHours(7).AddMinutes(13), ComputedAt = _since.AddDays(101).AddSeconds(5) };
        var response = (await GetAsync(Api(await StoreWithAsync(precise)))).Value;

        var json = JsonSerializer.SerializeToNode(response, _web)!.AsObject();

        Assert.False(json.ContainsKey("computedThrough"));
        Assert.False(json.ContainsKey("computedAt"));
        Assert.Equal(TimeSpan.Zero, response.Since.TimeOfDay);
        Assert.DoesNotContain("T07:13", json.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARecordExactlyAtTheDelayCutoffIsServedAndOneMillisecondNewerIsNot()
    {
        var cutoff = _now - TimeSpan.FromHours(24);
        var logger = new FakeLogger<StatsApi>();

        var atCutoff = (await GetAsync(Api(await StoreWithAsync(Sample() with { ComputedThrough = cutoff }), logger: logger))).Value;
        var newer = (await GetAsync(Api(await StoreWithAsync(Sample() with { ComputedThrough = cutoff.AddMilliseconds(1) }), logger: logger))).Value;

        Assert.Equal(321.5, atCutoff.MilesSailed);
        Assert.Equal(0, newer.MilesSailed + newer.Passages + newer.NightsAtAnchor + newer.NightsOnMooring + newer.NightsInMarina + newer.CountriesVisited);
        Assert.All(newer.Sources.Values, source => Assert.Equal("pending", source));
        Assert.Equal(_since, newer.Since);
    }

    [Fact]
    public async Task ARaisedDelayStopsAServedRecordAndLogsAFixedWarningWithNoData()
    {
        var logger = new FakeLogger<StatsApi>();
        var store = await StoreWithAsync(Sample() with { ComputedThrough = _now.AddHours(-30) });

        var served = (await GetAsync(Api(store, delayHours: 24, logger: logger))).Value;
        var blocked = (await GetAsync(Api(store, delayHours: 48, logger: logger))).Value;

        Assert.Equal((321.5, 0.0), (served.MilesSailed, blocked.MilesSailed));
        var warning = Assert.Single(logger.Collector.GetSnapshot(), record => record.Level == LogLevel.Warning);
        Assert.DoesNotContain("321", warning.Message, StringComparison.Ordinal);
        Assert.Equal("The stored lifetime stats are newer than the public delay allows; serving the pending form until they are recomputed.", warning.Message);
    }

    [Fact]
    public async Task TheQueryStringNeverChangesTheAnswerTheCacheHeaderOrTheLimitKey()
    {
        var built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder => builder.WebHost.UseTestServer());
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using var app = built.Value;
        await app.StartAsync();
        using var client = new HttpClient(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };

        using var plain = await client.GetAsync(Route);
        using var queried = await client.GetAsync(Route + "?since=2000-01-01&delay=0&vessel=other&x=" + new string('a', 200));

        Assert.Equal(await plain.Content.ReadAsStringAsync(), await queried.Content.ReadAsStringAsync());
        Assert.Equal(plain.Headers.CacheControl?.ToString(), queried.Headers.CacheControl?.ToString());
        Assert.DoesNotContain(typeof(StatsApi).GetMethod(nameof(StatsApi.GetLifetimeAsync))!.GetParameters(), parameter => parameter.ParameterType == typeof(IQueryCollection));
    }

    [Fact]
    public async Task OneAddressIsLimitedPerMinuteAndOthersAreNotAndTheWindowReopens()
    {
        var time = new FakeTimeProvider(_now);
        var api = Api(new InMemoryLifetimeStatsStore(), time: time);

        for (var callIdx = 0; callIdx < StatsApi.RateLimitPerMinute; callIdx++)
        {
            Assert.True((await GetAsync(api, "198.51.100.1")).IsSuccess);
        }

        var limited = await GetAsync(api, "198.51.100.1");
        Assert.Equal(ErrorKind.RateLimited, limited.Error!.Kind);
        Assert.Equal("Too many requests; try again in a minute.", limited.Error.Message);
        Assert.True((await GetAsync(api, "198.51.100.2")).IsSuccess);

        time.Advance(RateLimitPolicies.PublicStats.Window);

        Assert.True((await GetAsync(api, "198.51.100.1")).IsSuccess);
    }

    [Fact]
    public async Task ALimitedAnswerIsNeverMarkedPublicCacheOnEitherHost()
    {
        var api = Api(new InMemoryLifetimeStatsStore());
        for (var callIdx = 0; callIdx < StatsApi.RateLimitPerMinute; callIdx++)
        {
            await GetAsync(api, "198.51.100.9");
        }

        var context = new DefaultHttpContext();
        context.Request.Headers[ClientAddress.ForwardedFor] = "198.51.100.9";
        var result = await new NashaFn.Apis.Http.GetLifetimeStats(api).Run(context.Request, None);

        Assert.IsNotType<OkObjectResult>(result);
        Assert.NotEqual(StatsApi.CacheControl, context.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public void ItCannotReadTheGpsFixesBecauseItIsNeverGivenTheGpsFixStore()
    {
        Assert.DoesNotContain(
            typeof(StatsApi).GetConstructors().Single().GetParameters(),
            parameter => parameter.ParameterType.IsAssignableTo(typeof(IGpsFixStore)));
    }

    [Fact]
    public async Task ARunningHostAnswersAnonymousCallersWithZerosAndAPublicCacheHeader()
    {
        var built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder => builder.WebHost.UseTestServer());
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using var app = built.Value;
        await app.StartAsync();
        using var client = new HttpClient(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };

        using var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("public, max-age=3600", response.Headers.CacheControl?.ToString());
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(_publicFields.Order(), body.Select(property => property.Key).Order());
        Assert.Null(body["computedThrough"]);
        Assert.Null(body["computedAt"]);
        Assert.Equal(0, (double)body["milesSailed"]!);
    }

    [Fact]
    public async Task TheFunctionsTriggerIsAnonymousOnTheSameRouteAndMarksTheAnswerPublic()
    {
        var run = typeof(NashaFn.Apis.Http.GetLifetimeStats).GetMethod(nameof(NashaFn.Apis.Http.GetLifetimeStats.Run))!;
        var trigger = run.GetParameters().Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>()).OfType<HttpTriggerAttribute>().Single();
        var context = new DefaultHttpContext();

        var result = await new NashaFn.Apis.Http.GetLifetimeStats(Api(await StoreWithAsync(Sample()))).Run(context.Request, None);

        Assert.Equal(StatsRoutes.Lifetime, trigger.Route);
        Assert.Equal(AuthorizationLevel.Anonymous, trigger.AuthLevel);
        Assert.Equal(["get"], trigger.Methods!);
        Assert.Equal(nameof(NashaFn.Apis.Http.GetLifetimeStats), run.GetCustomAttribute<FunctionAttribute>()!.Name);
        Assert.IsType<LifetimeStatsResponse>(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal(StatsApi.CacheControl, context.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public void TheRouteIsPublicInTheStaticWebAppConfigAndTheOtherApiRoutesStayNoStore()
    {
        var config = JsonNode.Parse(File.ReadAllText(SiteFiles.ResolveSiteRoot("../../Webs/NashaSite/public/staticwebapp.config.json")))!;
        var routes = config["routes"]!.AsArray().Select(route => (Route: (string)route!["route"]!, Cache: (string?)route["headers"]?["Cache-Control"])).ToList();

        var statsIdx = routes.FindIndex(route => route.Route == "/api/stats/lifetime");
        var apiIdx = routes.FindIndex(route => route.Route == "/api/*");

        Assert.True(statsIdx >= 0 && statsIdx < apiIdx, "the specific route must come before /api/*");
        Assert.Equal(StatsApi.CacheControl, routes[statsIdx].Cache);
        Assert.Equal("no-store", routes[apiIdx].Cache);
    }
}
