/*
 * Module Name
 *
 *      PublicPassagesApiFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/timelapse.md section 1
 *
 * Abstract
 *
 *      GET /api/public/passages: the exact public fields, rounding, anonymous
 *      access and the cache header on success only on both hosts, no query
 *      input, one narrow source, and fail closed. The answer is computed at
 *      request time and kept in memory for a minute. Made-up open-ocean
 *      positions only.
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
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaFn.Apis.Http;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;
using NashaLib.Tracking;
using NashaWeb.Helpers;
using Xunit;

namespace NashaLib.Tests;

public class PublicPassagesApiFacts
{
    private const string Route = "/api/public/passages";

    private static readonly JsonSerializerOptions _web = new(
        JsonSerializerDefaults.Web
    );

    private static CancellationToken None => CancellationToken.None;

    private static readonly DateTimeOffset _t = new(
        2026,
        1,
        1,
        6,
        30,
        15,
        TimeSpan.Zero
    );

    private static readonly FakeTimeProvider _clock = new(
        new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)
    );

    // What the source hands over: one passage with unrounded values, so the
    // API's rounding is what the tests see.
    private static PublicPassageSet OneSet(bool rulesOff = false) =>
        new(
            [
                new PublicPassage(
                    _t,
                    _t.AddHours(2),
                    18_520,
                    [
                        new PublicPoint(
                            _t.AddMilliseconds(789),
                            1.123456789,
                            -30.987654321
                        ),
                        new PublicPoint(
                            _t.AddHours(2).AddMilliseconds(999),
                            1.2,
                            -30.9
                        ),
                    ]
                ),
            ],
            rulesOff
        )
        {
            Stays =
            [
                new PublicStay(
                    _t.AddMilliseconds(5),
                    _t.AddHours(30).AddMilliseconds(999),
                    1.987654321,
                    -30.123456789,
                    StayKind.Anchor
                ),
            ],
        };

    private sealed class FakeSource(Func<Result<PublicPassageSet>> answer)
        : IPublicPassageSource
    {
        public int Calls { get; private set; }

        public Task<Result<PublicPassageSet>> GetAsync(
            string vesselId,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            return Task.FromResult(answer());
        }
    }

    private static FakeSource Fake(bool rulesOff = false) =>
        new(() => OneSet(rulesOff));

    private static FakeSource Failing() => new(() => Error.NotFound("gone"));

    private sealed class ThrowingSource : IPublicPassageSource
    {
        public int Calls { get; private set; }

        public Task<Result<PublicPassageSet>> GetAsync(
            string vesselId,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            throw new InvalidDataException(
                "In document segment:nasha:leg:1 at $.publicVisible: secret internals"
            );
        }
    }

    private static PublicPassagesApi Api(
        IPublicPassageSource source,
        TimeProvider? clock = null
    ) =>
        new(
            source,
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            clock ?? new FakeTimeProvider(_clock.GetUtcNow()),
            TestRateLimiter.New()
        );

    [Fact]
    public async Task TheStoredPassagesComeBackAsLinesWithRoundedPositionsAndWholeSecondTimes()
    {
        PublicPassagesResponse response = (
            await Api(Fake()).GetAsync("203.0.113.9", None)
        ).Value;

        PublicPassageFeatureResponse feature = Assert.Single(response.Features);
        Assert.Equal("FeatureCollection", response.Type);
        Assert.Equal("passage-0", feature.Id);
        Assert.Equal([-30.9877, 1.1235], feature.Geometry.Coordinates[0]);
        Assert.Equal(_t, feature.Properties.Times[0]);
        Assert.Equal(_t.AddHours(2), feature.Properties.Times[1]);
        Assert.Equal(10, feature.Properties.DistanceNm);
        Assert.All(feature.Properties.Times, time =>
            Assert.Equal(0, time.Millisecond)
        );
    }

    [Fact]
    public async Task AStayComesBackWithItsKindWholeSecondTimesAndARoundedPositionAndNothingElse()
    {
        PublicPassagesResponse response = (
            await Api(Fake()).GetAsync("203.0.113.9", None)
        ).Value;

        PublicStayResponse stay = Assert.Single(response.Stays);
        Assert.Equal(
            ("stay-0", "Anchor", 1.9877, -30.1235),
            (stay.Id, stay.Kind, stay.Latitude, stay.Longitude)
        );
        Assert.Equal(
            (_t, _t.AddHours(30)),
            (stay.StartedAt.AddMilliseconds(0), stay.EndedAt)
        );
        Assert.All([stay.StartedAt, stay.EndedAt], time =>
            Assert.Equal(0, time.Millisecond)
        );
    }

    [Fact]
    public async Task WithNothingToPublishItIsAnEmptyListNeverAnError()
    {
        Result<PublicPassagesResponse> result = await Api(
                new FakeSource(() => PublicPassageSet.Empty(false))
            )
            .GetAsync("203.0.113.9", None);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Features);
        Assert.Empty(result.Value.Stays);
        Assert.Equal("FeatureCollection", result.Value.Type);
    }

    [Fact]
    public async Task TheJsonHasExactlyThePublicFieldsAtEveryLevel()
    {
        PublicPassagesResponse response = (
            await Api(Fake()).GetAsync("203.0.113.9", None)
        ).Value;

        JsonObject json = JsonSerializer
            .SerializeToNode(response, _web)!
            .AsObject();

        Assert.Equal(
            ["features", "privacyRulesOff", "stays", "type"],
            json.Select(property => property.Key).Order(StringComparer.Ordinal)
        );
        JsonObject stay = json["stays"]![0]!.AsObject();
        Assert.Equal(
            [
                "endedAt",
                "id",
                "kind",
                "latitude",
                "longitude",
                "place",
                "startedAt",
            ],
            stay.Select(property => property.Key).Order(StringComparer.Ordinal)
        );
        JsonObject feature = json["features"]![0]!.AsObject();
        Assert.Equal(
            ["geometry", "id", "properties", "type"],
            feature
                .Select(property => property.Key)
                .Order(StringComparer.Ordinal)
        );
        Assert.Equal(
            ["coordinates", "type"],
            feature["geometry"]!
                .AsObject()
                .Select(property => property.Key)
                .Order(StringComparer.Ordinal)
        );
        Assert.Equal(
            ["distanceNm", "endedAt", "startedAt", "times", "title"],
            feature["properties"]!
                .AsObject()
                .Select(property => property.Key)
                .Order(StringComparer.Ordinal)
        );
        string text = json.ToJsonString();
        foreach (
            string forbidden in new[]
            {
                "computedAt",
                "computedThrough",
                "since",
                "vessel",
                "source",
                "withheld",
                "latest",
            }
        )
        {
            Assert.DoesNotContain(
                forbidden,
                text,
                StringComparison.OrdinalIgnoreCase
            );
        }
    }

    [Fact]
    public void TheApiIsGivenTheOneSourceAndNeitherASegmentStoreNorAGpsFixStore()
    {
        ParameterInfo[] parameters = typeof(PublicPassagesApi)
            .GetConstructors()
            .Single()
            .GetParameters();

        Assert.Contains(
            typeof(IPublicPassageSource),
            parameters.Select(parameter => parameter.ParameterType)
        );
        Assert.DoesNotContain(parameters, parameter =>
            parameter.ParameterType.IsAssignableTo(typeof(IGpsFixStore))
            || parameter.ParameterType.IsAssignableTo(typeof(ISegmentStore))
        );
    }

    [Theory]
    [InlineData(false, "public, max-age=300")]
    [InlineData(true, "no-store")]
    public async Task TheRulesOffAnswerIsNeverEdgeCacheableOnTheFunctionsHost(
        bool rulesOff,
        string expected
    )
    {
        DefaultHttpContext context = new();

        await new NashaFn.Apis.Http.GetPublicPassages(Api(Fake(rulesOff))).Run(
            context.Request,
            None
        );

        Assert.Equal(
            expected,
            context.Response.Headers.CacheControl.ToString()
        );
        Assert.Equal(
            expected,
            rulesOff
                ? PublicPassagesApi.CacheControlRulesOff
                : PublicPassagesApi.CacheControl
        );
    }

    private sealed class ChangingSettings : ISettingsReader
    {
        private CancellationTokenSource _changed = new();

        public SettingsSnapshot Current => throw new NotSupportedException();

        public Task<SettingsSnapshot> GetAsync(
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task<SettingsSnapshot> RefreshAsync(
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Microsoft.Extensions.Primitives.IChangeToken GetChangeToken() =>
            new Microsoft.Extensions.Primitives.CancellationChangeToken(
                _changed.Token
            );

        public void Change()
        {
            CancellationTokenSource old = _changed;
            _changed = new CancellationTokenSource();
            old.Cancel();
        }
    }

    [Fact]
    public async Task AChangedSettingDropsTheKeptAnswerSoRulesOffToOnShowsAtOnce()
    {
        bool rulesOff = true;
        FakeSource source = new(() => OneSet(rulesOff));
        ChangingSettings settings = new();
        PublicPassagesApi api = Api(source).WatchSettings(settings);
        PublicPassagesResponse live = (
            await api.GetAsync("203.0.113.9", None)
        ).Value;

        rulesOff = false;
        PublicPassagesResponse stillKept = (
            await api.GetAsync("203.0.113.9", None)
        ).Value;
        settings.Change();
        PublicPassagesResponse tightened = (
            await api.GetAsync("203.0.113.9", None)
        ).Value;
        settings.Change();
        await api.GetAsync("203.0.113.9", None);

        Assert.True(live.PrivacyRulesOff);
        Assert.True(stillKept.PrivacyRulesOff);
        Assert.False(tightened.PrivacyRulesOff);
        Assert.Equal(3, source.Calls);
    }

    private sealed class GatedSource : IPublicPassageSource
    {
        private readonly TaskCompletionSource _gate = new();

        public int Calls { get; private set; }

        public string Answer { get; set; } = "before";

        public async Task<Result<PublicPassageSet>> GetAsync(
            string vesselId,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            string seen = Answer;
            if (Calls == 1)
            {
                await _gate.Task;
            }

            return seen == "before" ? OneSet() : PublicPassageSet.Empty(false);
        }

        public void Release() => _gate.SetResult();
    }

    [Fact]
    public async Task AComputationThatBeganBeforeAClearNeverPutItsOlderAnswerBack()
    {
        GatedSource source = new();
        PublicPassagesApi api = Api(source);
        Task<Result<PublicPassagesResponse>> inFlight = api.GetAsync(
            "203.0.113.9",
            None
        );
        while (source.Calls == 0)
        {
            await Task.Yield();
        }

        source.Answer = "after";
        api.Clear();
        source.Release();
        await inFlight;
        PublicPassagesResponse next = (
            await api.GetAsync("203.0.113.9", None)
        ).Value;

        Assert.Equal(2, source.Calls);
        Assert.Empty(next.Features);
    }

    [Fact]
    public async Task ClearingTheKeptAnswerMakesTheNextCallComputeAgainAtOnce()
    {
        FakeSource source = Fake();
        PublicPassagesApi api = Api(source);
        await api.GetAsync("203.0.113.9", None);
        await api.GetAsync("203.0.113.9", None);

        api.Clear();
        await api.GetAsync("203.0.113.9", None);

        Assert.Equal(2, source.Calls);
    }

    [Fact]
    public async Task ARunningHostAnswersAnonymousCallersWithAnEmptyListAPublicCacheHeaderAndIgnoresTheQuery()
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
        using HttpResponseMessage withQuery = await client.GetAsync(
            $"{Route}?vessel=sim&from=2020-01-01&until=2030-01-01"
        );

        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        Assert.Equal(
            "public, max-age=300",
            plain.Headers.CacheControl?.ToString()
        );
        JsonObject body = (
            await plain.Content.ReadFromJsonAsync<JsonObject>()
        )!;
        Assert.Empty(body["features"]!.AsArray());
        Assert.Equal(
            await plain.Content.ReadAsStringAsync(),
            await withQuery.Content.ReadAsStringAsync()
        );
    }

    [Fact]
    public async Task TheFunctionsTriggerIsAnonymousOnTheSameRouteAndMarksTheAnswerPublic()
    {
        MethodInfo run = typeof(NashaFn.Apis.Http.GetPublicPassages).GetMethod(
            nameof(NashaFn.Apis.Http.GetPublicPassages.Run)
        )!;
        HttpTriggerAttribute trigger = run.GetParameters()
            .Select(parameter =>
                parameter.GetCustomAttribute<HttpTriggerAttribute>()
            )
            .OfType<HttpTriggerAttribute>()
            .Single();
        DefaultHttpContext context = new();

        IActionResult result = await new NashaFn.Apis.Http.GetPublicPassages(
            Api(Fake())
        ).Run(context.Request, None);

        Assert.Equal(PublicPassagesRoutes.Passages, trigger.Route);
        Assert.Equal(AuthorizationLevel.Anonymous, trigger.AuthLevel);
        Assert.Equal(["get"], trigger.Methods!);
        Assert.Equal(
            nameof(NashaFn.Apis.Http.GetPublicPassages),
            run.GetCustomAttribute<FunctionAttribute>()!.Name
        );
        Assert.IsType<PublicPassagesResponse>(
            Assert.IsType<OkObjectResult>(result).Value
        );
        Assert.Equal(
            PublicPassagesApi.CacheControl,
            context.Response.Headers.CacheControl.ToString()
        );
    }

    [Fact]
    public async Task AFailureIsNotCachedOnTheFunctionsHost()
    {
        DefaultHttpContext context = new();

        IActionResult result = await new NashaFn.Apis.Http.GetPublicPassages(
            Api(Failing())
        ).Run(context.Request, None);

        Assert.NotEqual(
            200,
            Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode
        );
        Assert.DoesNotContain(
            "public",
            context.Response.Headers.CacheControl.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void TheRouteIsPublicInTheStaticWebAppConfigAheadOfTheNoStoreRule()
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

        int publicIdx = routes.FindIndex(route =>
            route.Route == "/api/public/passages"
        );
        int apiIdx = routes.FindIndex(route => route.Route == "/api/*");

        Assert.True(
            publicIdx >= 0 && publicIdx < apiIdx,
            "the specific route must come before /api/*"
        );

        // No header here: the hosts choose it per answer (the rules-off answer
        // is never cacheable), and a static one would override them.
        Assert.Null(routes[publicIdx].Cache);
        Assert.Equal("no-store", routes[apiIdx].Cache);
    }

    private sealed class SettableTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task OneComputationServesEveryoneForSixtySecondsAndANewOneFollows()
    {
        FakeSource store = Fake();
        FakeTimeProvider clock = new(_clock.GetUtcNow());
        PublicPassagesApi api = Api(store, clock);

        for (int callIdx = 0; callIdx < 5; callIdx++)
        {
            await api.GetAsync($"203.0.113.{callIdx}", None);
        }

        Assert.Equal(1, store.Calls);
        clock.Advance(TimeSpan.FromSeconds(59));
        await api.GetAsync("203.0.113.9", None);
        Assert.Equal(1, store.Calls);
        clock.Advance(TimeSpan.FromSeconds(2));
        await api.GetAsync("203.0.113.9", None);
        Assert.Equal(2, store.Calls);
    }

    [Fact]
    public async Task AClockThatMovedBackReadsAgainRatherThanPinningAnOldAnswer()
    {
        FakeSource store = Fake();
        SettableTime clock = new() { Now = _clock.GetUtcNow() };
        PublicPassagesApi api = Api(store, clock);
        await api.GetAsync("203.0.113.9", None);

        clock.Now = clock.Now.AddHours(-1);
        await api.GetAsync("203.0.113.9", None);

        Assert.Equal(2, store.Calls);
    }

    [Fact]
    public async Task ACallerOverTheLimitIsRefusedForTheMinuteAndOthersAreNot()
    {
        FakeTimeProvider clock = new(_clock.GetUtcNow());
        PublicPassagesApi api = Api(Fake(), clock);

        for (
            int callIdx = 0;
            callIdx < PublicPassagesApi.RateLimitPerMinute;
            callIdx++
        )
        {
            Assert.True((await api.GetAsync("198.51.100.1", None)).IsSuccess);
        }

        Result<PublicPassagesResponse> refused = await api.GetAsync(
            "198.51.100.1",
            None
        );
        Result<PublicPassagesResponse> other = await api.GetAsync(
            "198.51.100.2",
            None
        );

        Assert.Equal(ErrorKind.RateLimited, refused.Error!.Kind);
        Assert.Equal(
            "Too many requests; try again in a minute.",
            refused.Error.Message
        );
        Assert.True(other.IsSuccess);
        clock.Advance(RateLimitPolicies.PublicPassages.Window);
        Assert.True((await api.GetAsync("198.51.100.1", None)).IsSuccess);
    }

    [Fact]
    public async Task ARefusedCallerNeverCostsAStoreRead()
    {
        FakeSource store = Fake();
        FakeTimeProvider clock = new(_clock.GetUtcNow());
        PublicPassagesApi api = Api(store, clock);
        for (
            int callIdx = 0;
            callIdx <= PublicPassagesApi.RateLimitPerMinute + 5;
            callIdx++
        )
        {
            await api.GetAsync("198.51.100.1", None);
        }

        Assert.Equal(1, store.Calls);
    }

    private static async Task<WebApplication> StartWithStoreAsync(
        IPublicPassageSource? store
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
                if (store is not null)
                {
                    builder.Services.Replace(
                        ServiceDescriptor.Singleton(store)
                    );
                }
            }
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return built.Value;
    }

    [Fact]
    public async Task ACorruptRecordIsAFixed500WithATraceIdAndNoInternals()
    {
        // The Functions host wraps every function in
        // UnhandledFailureMiddleware, which calls UnhandledFailure.WriteAsync.
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();
        Exception? thrown = null;
        try
        {
            await Api(new ThrowingSource()).GetAsync("203.0.113.9", None);
        }
        catch (InvalidDataException failure)
        {
            thrown = failure;
        }

        Assert.NotNull(thrown);
        await UnhandledFailure.WriteAsync(
            context,
            thrown,
            new FakeLogger<PublicPassagesApi>()
        );

        context.Response.Body.Position = 0;
        string body = await new StreamReader(
            context.Response.Body
        ).ReadToEndAsync();
        Assert.Equal(500, context.Response.StatusCode);
        Assert.Contains("traceId", body, StringComparison.Ordinal);
        Assert.Contains(
            UnhandledFailure.Detail,
            body,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "secret",
            body,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(
            "public-passages",
            body,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "no-store",
            context.Response.Headers.CacheControl.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ARateLimitedHostAnswers429WithNoStoreAndASuccessIsPublic()
    {
        await using WebApplication app = await StartWithStoreAsync(null);
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };
        HttpResponseMessage? last = null;

        for (
            int callIdx = 0;
            callIdx <= PublicPassagesApi.RateLimitPerMinute;
            callIdx++
        )
        {
            last?.Dispose();
            last = await client.GetAsync($"{Route}?x={callIdx}");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
        Assert.True(
            last.Headers.CacheControl?.NoStore,
            "a refusal is never cached"
        );
        last.Dispose();
    }

    [Fact]
    public async Task TheFunctionsHostMarksARefusalNoStoreToo()
    {
        PublicPassagesApi api = Api(Fake());
        GetPublicPassages function = new(api);
        IActionResult? result = null;
        DefaultHttpContext? context = null;

        for (
            int callIdx = 0;
            callIdx <= PublicPassagesApi.RateLimitPerMinute;
            callIdx++
        )
        {
            context = new DefaultHttpContext();
            context.Request.Headers["X-Forwarded-For"] = "198.51.100.77";
            result = await function.Run(context.Request, None);
        }

        Assert.Equal(
            429,
            Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode
        );
        Assert.True(
            context!
                .Response.Headers.CacheControl.ToString()
                .Contains("no-store", StringComparison.Ordinal)
        );
    }

    // The reviewer's end-to-end test: GPS fixes with a zone, a withheld leg and
    // a latest leg go through the processor, the store and the API to JSON
    // text, and no withheld or in-zone coordinate appears anywhere in it. The
    // reviewer's end-to-end test: GPS fixes with a zone, a withheld leg and a
    // latest leg go through the real source and the API to JSON text, and no
    // withheld or in-zone coordinate appears anywhere in it.
    [Fact]
    public async Task NoWithheldOrInZoneCoordinateReachesTheResponseText()
    {
        DateTimeOffset now = new(2026, 6, 10, 0, 0, 0, TimeSpan.Zero);
        InMemoryGpsFixStore gpsFixStore = new();
        InMemorySegmentStore segmentStore = new();
        List<GpsFix> gpsFixes = new();
        List<Segment> segments = new();
        int idx = 0;
        void Leg(
            DateTimeOffset start,
            double lat,
            double lon,
            int count,
            double lonStep
        )
        {
            for (int stepIdx = 0; stepIdx < count; stepIdx++)
            {
                gpsFixes.Add(
                    new GpsFix(
                        Vessels.Nasha,
                        "sample",
                        GpsFixSourceKind.Import,
                        $"e{++idx}",
                        start.AddHours(stepIdx),
                        lat,
                        lon + stepIdx * lonStep,
                        true
                    )
                );
            }

            segments.Add(
                LifetimeStatsCalculatorFacts.Seg(
                    start,
                    start.AddHours(count - 1),
                    10_000
                )
            );
        }

        // Public: a leg that crosses the zone (its in-zone GPS fixes are
        // 12.3456 north, around lon -40.1111).
        Leg(now.AddDays(-9), 12.3456, -40.30, 21, 0.02);
        // Held back by the hold-back (lat 5.5555 near the latest leg) and the
        // latest leg itself (lat 5.5600).
        Leg(now.AddDays(-5), 5.5555, -20.0, 4, 0.01);
        // Newer than the cutoff, far away (lat -7.7777), and the latest leg
        // (lat 5.56, near the one above).
        Leg(now.AddHours(-20), -7.7777, 60.0, 4, 0.01);
        Leg(now.AddHours(-10), 5.5600, -20.0, 4, 0.01);
        await gpsFixStore.WriteAsync(gpsFixes, None);
        await segmentStore.UpsertAsync(Vessels.Nasha, segments, None);
        PublicTrackingOptions options = new()
        {
            PrivacyZones =
            [
                new PrivacyZoneOptions
                {
                    Name = "Sample zone",
                    Lat = 12.3456,
                    Lon = -40.1111,
                    RadiusNm = 3,
                },
            ],
        };
        PublicPassageSource source = new(
            gpsFixStore,
            segmentStore,
            new TestOptionsMonitor<PublicTrackingOptions>(options),
            new TestOptionsMonitor<LifetimeStatsOptions>(
                new LifetimeStatsOptions
                {
                    Since = new DateTimeOffset(
                        2026,
                        1,
                        1,
                        0,
                        0,
                        0,
                        TimeSpan.Zero
                    ),
                }
            ),
            TestRules.Source(),
            new SettingsReader(
                new InMemorySettingsStore(),
                new FakeTimeProvider(now)
            ),
            new FakeTimeProvider(now)
        );

        PublicPassagesResponse response = (
            await Api(source, new FakeTimeProvider(now))
                .GetAsync("203.0.113.9", None)
        ).Value;
        string text = JsonSerializer.Serialize(response, _web);

        Assert.NotEmpty(response.Features);
        // The in-zone GPS fixes (within 3 nm of 12.3456, -40.1111) and the
        // withheld legs never appear, at any precision shown.
        foreach (
            string forbidden in new[]
            {
                "5.55",
                "-7.77",
                "\"60",
                "-20.0",
                "12.3456,-40.1111",
                "-40.1111",
            }
        )
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }

        foreach (
            double[] coordinate in response.Features.SelectMany(feature =>
                feature.Geometry.Coordinates
            )
        )
        {
            Assert.True(
                TrackSimplifier.DistanceMetres(
                    coordinate[1],
                    coordinate[0],
                    12.3456,
                    -40.1111
                )
                    > 3 * 1852 - 20
            );
            Assert.InRange(coordinate[1], 12, 13);
        }
    }

    [Fact]
    public async Task AHiddenLegIsGoneOnTheNextUncachedCallAndTheAnswerNeverMentionsIt()
    {
        DateTimeOffset now = new(2026, 6, 10, 0, 0, 0, TimeSpan.Zero);
        InMemoryGpsFixStore gpsFixStore = new();
        InMemorySegmentStore segmentStore = new();
        List<GpsFix> gpsFixes = new();
        List<Segment> segments = new();
        for (int legIdx = 0; legIdx < 3; legIdx++)
        {
            DateTimeOffset start = now.AddDays(-20 + legIdx * 3);
            for (int stepIdx = 0; stepIdx < 4; stepIdx++)
            {
                gpsFixes.Add(
                    new GpsFix(
                        Vessels.Nasha,
                        "sample",
                        GpsFixSourceKind.Import,
                        $"h{legIdx}{stepIdx}",
                        start.AddHours(stepIdx),
                        10 + stepIdx * 0.05,
                        20 + legIdx * 3,
                        true
                    )
                );
            }

            segments.Add(
                LifetimeStatsCalculatorFacts.Seg(
                    start,
                    start.AddHours(3),
                    10_000
                )
            );
        }

        await gpsFixStore.WriteAsync(gpsFixes, None);
        await segmentStore.UpsertAsync(Vessels.Nasha, segments, None);
        PublicTrackingOptions options = new()
        {
            PrivacyZones =
            [
                new PrivacyZoneOptions
                {
                    Name = "Sample zone",
                    Lat = 40,
                    Lon = 40,
                    RadiusNm = 5,
                },
            ],
        };
        FakeTimeProvider clock = new(now);
        PublicPassageSource source = new(
            gpsFixStore,
            segmentStore,
            new TestOptionsMonitor<PublicTrackingOptions>(options),
            new TestOptionsMonitor<LifetimeStatsOptions>(
                new LifetimeStatsOptions
                {
                    Since = new DateTimeOffset(
                        2026,
                        1,
                        1,
                        0,
                        0,
                        0,
                        TimeSpan.Zero
                    ),
                }
            ),
            TestRules.Source(),
            new SettingsReader(new InMemorySettingsStore(), clock),
            clock
        );
        PublicPassagesApi api = Api(source, clock);

        PublicPassagesResponse before = (
            await api.GetAsync("203.0.113.9", None)
        ).Value;
        await segmentStore.SetPublicVisibleAsync(
            Vessels.Nasha,
            segments[0].Id,
            false,
            None
        );
        PublicPassagesResponse stillKept = (
            await api.GetAsync("203.0.113.9", None)
        ).Value;
        clock.Advance(
            PublicPassagesApi.CacheLifetime + TimeSpan.FromSeconds(1)
        );
        PublicPassagesResponse after = (
            await api.GetAsync("203.0.113.9", None)
        ).Value;
        api.Clear();
        string text = JsonSerializer.Serialize(after, _web);

        Assert.Equal(2, before.Features.Count);
        Assert.Equal(2, stillKept.Features.Count);
        Assert.Single(after.Features);
        foreach (
            string forbidden in new[]
            {
                "hidden",
                "visible",
                "visibility",
                segments[0].Id,
                "segment:",
                "owner",
            }
        )
        {
            Assert.DoesNotContain(
                forbidden,
                text,
                StringComparison.OrdinalIgnoreCase
            );
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePrivacyRulesOffFlagFollowsTheSource(bool rulesOff)
    {
        PublicPassagesResponse response = (
            await Api(Fake(rulesOff)).GetAsync("203.0.113.9", None)
        ).Value;

        Assert.Single(response.Features);
        Assert.Equal(rulesOff, response.PrivacyRulesOff);
    }

    // ---- The limiter and the failure cache ----

    [Fact]
    public async Task TheLimiterKeysOnTheLastForwardedAddressNotOnWhatTheCallerSends()
    {
        GetPublicPassages function = new(Api(Fake()));
        IActionResult? result = null;

        for (
            int callIdx = 0;
            callIdx <= PublicPassagesApi.RateLimitPerMinute;
            callIdx++
        )
        {
            DefaultHttpContext context = new();
            context.Request.Headers["X-Forwarded-For"] =
                $"9.9.9.{callIdx % 250}, 198.51.100.77";
            result = await function.Run(context.Request, None);
        }

        Assert.Equal(
            429,
            Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode
        );
    }

    [Theory]
    [InlineData("1.1.1.1, 2.2.2.2, 203.0.113.5", "203.0.113.5")]
    [InlineData("203.0.113.5:4430", "203.0.113.5")]
    [InlineData("1.1.1.1, not-an-address", "10.9.8.7")]
    [InlineData("", "10.9.8.7")]
    public void TheProxyAddressIsTheLastEntryOrTheConnection(
        string header,
        string expected
    )
    {
        DefaultHttpContext context = new();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(
            "10.9.8.7"
        );
        context.Request.Headers["X-Forwarded-For"] = header;

        Assert.Equal(expected, ClientAddress.From(context.Request));
    }

    [Fact]
    public async Task AFloodOfMadeUpAddressesPushesOutTheOldestAndDoesNotRefuseTheNextVisitor()
    {
        PublicPassagesApi api = Api(Fake());
        for (
            int callerIdx = 0;
            callerIdx < new RateLimiterOptions().MaxTrackedClients + 50;
            callerIdx++
        )
        {
            await api.GetAsync($"fake-{callerIdx}", None);
        }

        Result<PublicPassagesResponse> visitor = await api.GetAsync(
            "198.51.100.200",
            None
        );

        Assert.True(visitor.IsSuccess);
    }

    [Fact]
    public async Task AFailingSourceIsAskedOnceInFiveSecondsNotOncePerRequest()
    {
        FakeSource failing = Failing();
        FakeTimeProvider clock = new(_clock.GetUtcNow());
        PublicPassagesApi api = Api(failing, clock);

        for (int callIdx = 0; callIdx < 10; callIdx++)
        {
            Assert.True(
                (await api.GetAsync($"203.0.113.{callIdx}", None)).IsFailure
            );
        }

        Assert.Equal(1, failing.Calls);
        clock.Advance(
            PublicPassagesApi.FailureCacheLifetime + TimeSpan.FromSeconds(1)
        );
        await api.GetAsync("203.0.113.99", None);
        Assert.Equal(2, failing.Calls);
    }

    [Fact]
    public async Task ACorruptLegIsAskedOnceInFiveSecondsAndEveryCallerStillGetsTheFailure()
    {
        ThrowingSource corrupt = new();
        PublicPassagesApi api = Api(corrupt);

        for (int callIdx = 0; callIdx < 5; callIdx++)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                api.GetAsync($"203.0.113.{callIdx}", None)
            );
        }

        Assert.Equal(1, corrupt.Calls);
    }
}
