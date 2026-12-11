/*
 * Module Name
 *
 *      PublicPassagesApiFacts.cs
 *
 * Abstract
 *
 *      GET /api/public/passages (S3, S9): the exact public fields, rounding, an empty list before the first run, anonymous
 *      access and the cache header on success only on both hosts, no query input, and no way to reach the GPS fixes.
 *      Made-up open-ocean positions only.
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

    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private static CancellationToken None => CancellationToken.None;

    private static readonly DateTimeOffset _t = new(2026, 1, 1, 6, 30, 15, TimeSpan.Zero);

    private static readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));

    private sealed class Monitor(PublicTrackingOptions current) : IOptionsMonitor<PublicTrackingOptions>
    {
        public PublicTrackingOptions Current { get; set; } = current;

        public PublicTrackingOptions CurrentValue => Current;

        public PublicTrackingOptions Get(string? name) => Current;

        public IDisposable? OnChange(Action<PublicTrackingOptions, string?> listener) => null;
    }

    private static readonly string _version = TestRules.DefaultVersion;

    // The stamp of a record built from no segments, with the default splitter version.
    private static PublicPassagesStamp Stamp(PublicTrackingOptions options) => PublicPassagesStamp.Of(options, new PublicPassagesStampInputs(_version, SegmentSetFingerprint.Of([]), HiddenPassages.Fingerprint([])));

    private static PublicPassagesApi ApiOver(
        IPublicPassagesStore store, IOptionsMonitor<PublicTrackingOptions> settings, ISegmentStore? segments = null, string? version = null, TimeProvider? clock = null, FakeLogger<PublicPassagesApi>? logger = null, IPassageVisibilityStore? visibility = null) =>
        new(
            store,
            settings,
            TestRules.Source(version is null ? new SegmentOptions() : new SegmentOptions { GapHours = 2 }),
            new SegmentSetFingerprint(segments ?? new InMemorySegmentStore()),
            visibility ?? new InMemoryPassageVisibilityStore(),
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            clock ?? new FakeTimeProvider(_clock.GetUtcNow()),
            TestRateLimiter.New(),
            logger ?? new FakeLogger<PublicPassagesApi>());

    private static PublicPassagesApi Api(
        IPublicPassagesStore store, TimeProvider? clock = null, FakeLogger<PublicPassagesApi>? logger = null, PublicTrackingOptions? options = null) =>
        ApiOver(store, new Monitor(options ?? new PublicTrackingOptions()), clock: clock, logger: logger);

    private static async Task<InMemoryPublicPassagesStore> StoreWithAsync()
    {
        InMemoryPublicPassagesStore store = new();
        PublicPassage passage = new(
            _t,
            _t.AddHours(2),
            18_520,
            [new PublicPoint(_t.AddMilliseconds(789), 1.123456789, -30.987654321), new PublicPoint(_t.AddHours(2).AddMilliseconds(999), 1.2, -30.9)]);
        await store.UpsertAsync(Vessels.Nasha, new PublicPassagesRecord([passage], _t.AddDays(-30), _t, _t.AddMinutes(5)) { Stamp = Stamp(new PublicTrackingOptions()) }, None);
        return store;
    }

    [Fact]
    public async Task TheStoredPassagesComeBackAsLinesWithRoundedPositionsAndWholeSecondTimes()
    {
        PublicPassagesResponse response = (await Api(await StoreWithAsync()).GetAsync("203.0.113.9", None)).Value;

        PublicPassageFeatureResponse feature = Assert.Single(response.Features);
        Assert.Equal("FeatureCollection", response.Type);
        Assert.Equal("passage-0", feature.Id);
        Assert.Equal([-30.9877, 1.1235], feature.Geometry.Coordinates[0]);
        Assert.Equal(_t, feature.Properties.Times[0]);
        Assert.Equal(_t.AddHours(2), feature.Properties.Times[1]);
        Assert.Equal(10, feature.Properties.DistanceNm);
        Assert.All(feature.Properties.Times, time => Assert.Equal(0, time.Millisecond));
    }

    [Fact]
    public async Task WithNoRecordItIsAnEmptyListNeverAnError()
    {
        Result<PublicPassagesResponse> result = await Api(new InMemoryPublicPassagesStore()).GetAsync("203.0.113.9", None);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Features);
        Assert.Equal("FeatureCollection", result.Value.Type);
    }

    [Fact]
    public async Task TheJsonHasExactlyThePublicFieldsAtEveryLevel()
    {
        PublicPassagesResponse response = (await Api(await StoreWithAsync()).GetAsync("203.0.113.9", None)).Value;

        JsonObject json = JsonSerializer.SerializeToNode(response, _web)!.AsObject();

        Assert.Equal(["features", "privacyRulesOff", "type"], json.Select(property => property.Key).Order(StringComparer.Ordinal));
        JsonObject feature = json["features"]![0]!.AsObject();
        Assert.Equal(["geometry", "id", "properties", "type"], feature.Select(property => property.Key).Order(StringComparer.Ordinal));
        Assert.Equal(["coordinates", "type"], feature["geometry"]!.AsObject().Select(property => property.Key).Order(StringComparer.Ordinal));
        Assert.Equal(["distanceNm", "endedAt", "startedAt", "times"], feature["properties"]!.AsObject().Select(property => property.Key).Order(StringComparer.Ordinal));
        string text = json.ToJsonString();
        foreach (string forbidden in new[] { "computedAt", "computedThrough", "since", "vessel", "source", "withheld", "latest" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ItCannotReadTheGpsFixesBecauseItIsNeverGivenTheGpsFixStore()
    {
        ParameterInfo[] parameters = typeof(PublicPassagesApi).GetConstructors().Single().GetParameters();

        Assert.Contains(typeof(IPublicPassagesStore), parameters.Select(parameter => parameter.ParameterType));
        Assert.DoesNotContain(parameters, parameter => parameter.ParameterType.IsAssignableTo(typeof(IGpsFixStore)));
    }

    [Fact]
    public async Task ARunningHostAnswersAnonymousCallersWithAnEmptyListAPublicCacheHeaderAndIgnoresTheQuery()
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder => builder.WebHost.UseTestServer());
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using WebApplication app = built.Value;
        await app.StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };

        using HttpResponseMessage plain = await client.GetAsync(Route);
        using HttpResponseMessage withQuery = await client.GetAsync($"{Route}?vessel=sim&from=2020-01-01&until=2030-01-01");

        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        Assert.Equal("public, max-age=300", plain.Headers.CacheControl?.ToString());
        JsonObject body = (await plain.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Empty(body["features"]!.AsArray());
        Assert.Equal(await plain.Content.ReadAsStringAsync(), await withQuery.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheFunctionsTriggerIsAnonymousOnTheSameRouteAndMarksTheAnswerPublic()
    {
        MethodInfo run = typeof(NashaFn.Apis.Http.GetPublicPassages).GetMethod(nameof(NashaFn.Apis.Http.GetPublicPassages.Run))!;
        HttpTriggerAttribute trigger = run.GetParameters().Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>()).OfType<HttpTriggerAttribute>().Single();
        DefaultHttpContext context = new();

        IActionResult result = await new NashaFn.Apis.Http.GetPublicPassages(Api(await StoreWithAsync())).Run(context.Request, None);

        Assert.Equal(PublicPassagesRoutes.Passages, trigger.Route);
        Assert.Equal(AuthorizationLevel.Anonymous, trigger.AuthLevel);
        Assert.Equal(["get"], trigger.Methods!);
        Assert.Equal(nameof(NashaFn.Apis.Http.GetPublicPassages), run.GetCustomAttribute<FunctionAttribute>()!.Name);
        Assert.IsType<PublicPassagesResponse>(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal(PublicPassagesApi.CacheControl, context.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task AFailureIsNotCachedOnTheFunctionsHost()
    {
        DefaultHttpContext context = new();

        IActionResult result = await new NashaFn.Apis.Http.GetPublicPassages(Api(new FailingStore())).Run(context.Request, None);

        Assert.NotEqual(200, Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode);
        Assert.DoesNotContain("public", context.Response.Headers.CacheControl.ToString(), StringComparison.Ordinal);
    }

    private sealed class FailingStore : IPublicPassagesStore
    {
        public Task<Result<PublicPassagesRecord?>> GetAsync(string vesselId, CancellationToken cancellationToken) =>
            Task.FromResult<Result<PublicPassagesRecord?>>(Error.NotFound("gone"));

        public Task<Result> UpsertAsync(string vesselId, PublicPassagesRecord record, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());
    }

    [Fact]
    public void TheRouteIsPublicInTheStaticWebAppConfigAheadOfTheNoStoreRule()
    {
        JsonNode config = JsonNode.Parse(File.ReadAllText(SiteFiles.ResolveSiteRoot("../../Webs/NashaSite/public/staticwebapp.config.json")))!;
        List<(string Route, string? Cache)> routes = config["routes"]!.AsArray().Select(route => (Route: (string)route!["route"]!, Cache: (string?)route["headers"]?["Cache-Control"])).ToList();

        int publicIdx = routes.FindIndex(route => route.Route == "/api/public/passages");
        int apiIdx = routes.FindIndex(route => route.Route == "/api/*");

        Assert.True(publicIdx >= 0 && publicIdx < apiIdx, "the specific route must come before /api/*");
        Assert.Equal(PublicPassagesApi.CacheControl, routes[publicIdx].Cache);
        Assert.Equal("no-store", routes[apiIdx].Cache);
    }

    private sealed class SettableTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class CountingStore(IPublicPassagesStore inner) : IPublicPassagesStore
    {
        public int Reads { get; private set; }

        public Task<Result<PublicPassagesRecord?>> GetAsync(string vesselId, CancellationToken cancellationToken)
        {
            Reads++;
            return inner.GetAsync(vesselId, cancellationToken);
        }

        public Task<Result> UpsertAsync(string vesselId, PublicPassagesRecord record, CancellationToken cancellationToken) =>
            inner.UpsertAsync(vesselId, record, cancellationToken);
    }

    [Fact]
    public async Task OneReadServesEveryoneForSixtySecondsAndANewOneFollows()
    {
        CountingStore store = new(await StoreWithAsync());
        FakeTimeProvider clock = new(_clock.GetUtcNow());
        PublicPassagesApi api = Api(store, clock);

        for (int callIdx = 0; callIdx < 5; callIdx++)
        {
            await api.GetAsync($"203.0.113.{callIdx}", None);
        }

        Assert.Equal(1, store.Reads);
        clock.Advance(TimeSpan.FromSeconds(59));
        await api.GetAsync("203.0.113.9", None);
        Assert.Equal(1, store.Reads);
        clock.Advance(TimeSpan.FromSeconds(2));
        await api.GetAsync("203.0.113.9", None);
        Assert.Equal(2, store.Reads);
    }

    [Fact]
    public async Task AClockThatMovedBackReadsAgainRatherThanPinningAnOldAnswer()
    {
        CountingStore store = new(await StoreWithAsync());
        SettableTime clock = new() { Now = _clock.GetUtcNow() };
        PublicPassagesApi api = Api(store, clock);
        await api.GetAsync("203.0.113.9", None);

        clock.Now = clock.Now.AddHours(-1);
        await api.GetAsync("203.0.113.9", None);

        Assert.Equal(2, store.Reads);
    }

    [Fact]
    public async Task ACallerOverTheLimitIsRefusedForTheMinuteAndOthersAreNot()
    {
        FakeTimeProvider clock = new(_clock.GetUtcNow());
        PublicPassagesApi api = Api(await StoreWithAsync(), clock);

        for (int callIdx = 0; callIdx < PublicPassagesApi.RateLimitPerMinute; callIdx++)
        {
            Assert.True((await api.GetAsync("198.51.100.1", None)).IsSuccess);
        }

        Result<PublicPassagesResponse> refused = await api.GetAsync("198.51.100.1", None);
        Result<PublicPassagesResponse> other = await api.GetAsync("198.51.100.2", None);

        Assert.Equal(ErrorKind.RateLimited, refused.Error!.Kind);
        Assert.Equal("Too many requests; try again in a minute.", refused.Error.Message);
        Assert.True(other.IsSuccess);
        clock.Advance(RateLimitPolicies.PublicPassages.Window);
        Assert.True((await api.GetAsync("198.51.100.1", None)).IsSuccess);
    }

    [Fact]
    public async Task ARefusedCallerNeverCostsAStoreRead()
    {
        CountingStore store = new(await StoreWithAsync());
        FakeTimeProvider clock = new(_clock.GetUtcNow());
        PublicPassagesApi api = Api(store, clock);
        for (int callIdx = 0; callIdx <= PublicPassagesApi.RateLimitPerMinute + 5; callIdx++)
        {
            await api.GetAsync("198.51.100.1", None);
        }

        Assert.Equal(1, store.Reads);
    }

    [Fact]
    public async Task AMissingRecordWarnsWithAFixedMessageAndNoData()
    {
        FakeLogger<PublicPassagesApi> logger = new();

        Result<PublicPassagesResponse> result = await Api(new InMemoryPublicPassagesStore(), logger: logger).GetAsync("203.0.113.9", None);

        Assert.True(result.IsSuccess);
        FakeLogRecord warning = Assert.Single(logger.Collector.GetSnapshot(), record => record.Level == LogLevel.Warning);
        Assert.Contains("No public passages record is stored", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(warning.StructuredState!, pair => pair.Key != "{OriginalFormat}");
    }

    private sealed class CorruptStore : IPublicPassagesStore
    {
        public Task<Result<PublicPassagesRecord?>> GetAsync(string vesselId, CancellationToken cancellationToken) =>
            throw new InvalidDataException("In document public-passages:nasha at $.computedAt: secret internals");

        public Task<Result> UpsertAsync(string vesselId, PublicPassagesRecord record, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());
    }

    private static async Task<WebApplication> StartWithStoreAsync(IPublicPassagesStore? store)
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder =>
            {
                builder.WebHost.UseTestServer();
                if (store is not null)
                {
                    builder.Services.Replace(ServiceDescriptor.Singleton(store));
                }
            });
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return built.Value;
    }

    [Fact]
    public async Task ACorruptRecordIsAFixed500WithATraceIdAndNoInternals()
    {
        // The Functions host wraps every function in UnhandledFailureMiddleware, which calls UnhandledFailure.WriteAsync.
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();
        Exception? thrown = null;
        try
        {
            await Api(new CorruptStore()).GetAsync("203.0.113.9", None);
        }
        catch (InvalidDataException failure)
        {
            thrown = failure;
        }

        Assert.NotNull(thrown);
        await UnhandledFailure.WriteAsync(context, thrown, new FakeLogger<PublicPassagesApi>());

        context.Response.Body.Position = 0;
        string body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.Equal(500, context.Response.StatusCode);
        Assert.Contains("traceId", body, StringComparison.Ordinal);
        Assert.Contains(UnhandledFailure.Detail, body, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("public-passages", body, StringComparison.Ordinal);
        Assert.Contains("no-store", context.Response.Headers.CacheControl.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARateLimitedHostAnswers429WithNoStoreAndASuccessIsPublic()
    {
        await using WebApplication app = await StartWithStoreAsync(null);
        using HttpClient client = new(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };
        HttpResponseMessage? last = null;

        for (int callIdx = 0; callIdx <= PublicPassagesApi.RateLimitPerMinute; callIdx++)
        {
            last?.Dispose();
            last = await client.GetAsync($"{Route}?x={callIdx}");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
        Assert.True(last.Headers.CacheControl?.NoStore, "a refusal is never cached");
        last.Dispose();
    }

    [Fact]
    public async Task TheFunctionsHostMarksARefusalNoStoreToo()
    {
        PublicPassagesApi api = Api(await StoreWithAsync());
        GetPublicPassages function = new(api);
        IActionResult? result = null;
        DefaultHttpContext? context = null;

        for (int callIdx = 0; callIdx <= PublicPassagesApi.RateLimitPerMinute; callIdx++)
        {
            context = new DefaultHttpContext();
            context.Request.Headers["X-Forwarded-For"] = "198.51.100.77";
            result = await function.Run(context.Request, None);
        }

        Assert.Equal(429, Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode);
        Assert.True(context!.Response.Headers.CacheControl.ToString().Contains("no-store", StringComparison.Ordinal));
    }

    // The reviewer's end-to-end test: GPS fixes with a zone, a withheld leg and a latest leg go through the processor, the store
    // and the API to JSON text, and no withheld or in-zone coordinate appears anywhere in it.
    [Fact]
    public async Task NoWithheldOrInZoneCoordinateReachesTheResponseText()
    {
        DateTimeOffset now = new(2026, 6, 10, 0, 0, 0, TimeSpan.Zero);
        InMemoryGpsFixStore gpsFixStore = new();
        InMemorySegmentStore segmentStore = new();
        InMemoryPublicPassagesStore store = new();
        List<GpsFix> gpsFixes = new();
        List<Segment> segments = new();
        int idx = 0;
        void Leg(DateTimeOffset start, double lat, double lon, int count, double lonStep)
        {
            for (int stepIdx = 0; stepIdx < count; stepIdx++)
            {
                gpsFixes.Add(new GpsFix(Vessels.Nasha, "sample", GpsFixSourceKind.Import, $"e{++idx}", start.AddHours(stepIdx), lat, lon + stepIdx * lonStep, true));
            }

            segments.Add(LifetimeStatsCalculatorFacts.Seg(start, start.AddHours(count - 1), 10_000) with { SplitterVersion = _version });
        }

        // Public: a leg that crosses the zone (its in-zone GPS fixes are 12.3456 north, around lon -40.1111).
        Leg(now.AddDays(-9), 12.3456, -40.30, 21, 0.02);
        // Held back by the hold-back (lat 5.5555 near the latest leg) and the latest leg itself (lat 5.5600).
        Leg(now.AddDays(-5), 5.5555, -20.0, 4, 0.01);
        // Newer than the cutoff, far away (lat -7.7777), and the latest leg (lat 5.56, near the one above).
        Leg(now.AddHours(-20), -7.7777, 60.0, 4, 0.01);
        Leg(now.AddHours(-10), 5.5600, -20.0, 4, 0.01);
        await gpsFixStore.WriteAsync(gpsFixes, None);
        await segmentStore.UpsertAsync(Vessels.Nasha, segments, None);
        PublicTrackingOptions options = new()
        {
            PrivacyZones = [new PrivacyZoneOptions { Name = "Sample zone", Lat = 12.3456, Lon = -40.1111, RadiusNm = 3 }],
        };
        PublicPassagesProcessor processor = new(
            gpsFixStore, segmentStore, store, new InMemoryPassageVisibilityStore(), new InMemoryAuditLog(), new TestOptionsMonitor<PublicTrackingOptions>(options),
            new TestOptionsMonitor<LifetimeStatsOptions>(new LifetimeStatsOptions { Since = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) }),
            TestRules.Source(),
            new SettingsReader(new InMemorySettingsStore(), new FakeTimeProvider(now)),
            new FakeTimeProvider(now));
        Result<PublicPassagesRun> run = await processor.RunAsync(Vessels.Nasha, new PublicPassagesRunOptions { Apply = true }, None);
        Assert.True(run.IsSuccess, run.Error?.Message);

        PublicPassagesResponse response = (await ApiOver(store, new Monitor(options), segmentStore).GetAsync("203.0.113.9", None)).Value;
        string text = JsonSerializer.Serialize(response, _web);

        Assert.NotEmpty(response.Features);
        // The in-zone GPS fixes (within 3 nm of 12.3456, -40.1111) and the withheld legs never appear, at any precision shown.
        foreach (string forbidden in new[] { "5.55", "-7.77", "\"60", "-20.0", "12.3456,-40.1111", "-40.1111" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }

        foreach (double[] coordinate in response.Features.SelectMany(feature => feature.Geometry.Coordinates))
        {
            Assert.True(TrackSimplifier.DistanceMetres(coordinate[1], coordinate[0], 12.3456, -40.1111) > 3 * 1852 - 20);
            Assert.InRange(coordinate[1], 12, 13);
        }
    }

    // ---- N4: the stamp ----

    private static async Task<(InMemoryPublicPassagesStore Store, Monitor Settings)> StampedAsync(PublicTrackingOptions? built = null)
    {
        InMemoryPublicPassagesStore store = await StoreWithAsync();
        PublicPassagesRecord record = (await store.GetAsync(Vessels.Nasha, None)).Value! with { Stamp = Stamp(built ?? new PublicTrackingOptions()) };
        await store.UpsertAsync(Vessels.Nasha, record, None);
        return (store, new Monitor(built ?? new PublicTrackingOptions()));
    }

    private static async Task<int> CountAfterAsync(Action<PublicTrackingOptions> change)
    {
        (InMemoryPublicPassagesStore store, Monitor settings) = await StampedAsync();
        PublicPassagesApi api = ApiOver(store, settings);
        Assert.Single((await api.GetAsync("203.0.113.9", None)).Value.Features);

        // A settings change is seen without a restart: a new answer after the cache lifetime.
        PublicTrackingOptions changed = new();
        change(changed);
        settings.Current = changed;
        PublicPassagesApi later = ApiOver(store, settings);
        return (await later.GetAsync("203.0.113.9", None)).Value.Features.Count;
    }

    [Fact]
    public async Task AddingAZoneRaisingTheDelayOrChangingTheHoldBackEmptiesTheAnswerUntilTheRecordIsRebuilt()
    {
        Assert.Equal(0, await CountAfterAsync(options => options.PrivacyZones = [new PrivacyZoneOptions { Name = "Sample zone", Lat = 1, Lon = 2 }]));
        Assert.Equal(0, await CountAfterAsync(options => options.DelayMinutes = 2880));
        Assert.Equal(0, await CountAfterAsync(options => options.HoldBackNm = 10));
        Assert.Equal(0, await CountAfterAsync(options => options.HoldBackNm = 100));
    }

    [Fact]
    public async Task SwitchingTheDelayToOrFromZeroEmptiesTheAnswerUntilTheRecordIsRebuilt()
    {
        Assert.Equal(0, await CountAfterAsync(options => options.DelayMinutes = 0));

        (InMemoryPublicPassagesStore store, Monitor settings) = await StampedAsync(new PublicTrackingOptions { DelayMinutes = 0 });
        Result<PublicPassagesResponse> rulesOff = await ApiOver(store, settings).GetAsync("203.0.113.9", None);
        Assert.True(rulesOff.Value.PrivacyRulesOff);
        Assert.Single(rulesOff.Value.Features);

        settings.Current = new PublicTrackingOptions();
        PublicPassagesResponse back = (await ApiOver(store, settings, clock: new FakeTimeProvider(_clock.GetUtcNow().AddMinutes(5))).GetAsync("203.0.113.9", None)).Value;
        Assert.Empty(back.Features);
        Assert.False(back.PrivacyRulesOff);
    }

    // Zero delay and hold-back, so a stored field that is missing and read as its default would match the current stamp.
    [Theory]
    [InlineData(null, true)]
    [InlineData("delayMinutes", false)]
    [InlineData("holdBackNm", false)]
    [InlineData("zonesHash", false)]
    [InlineData("splitterVersion", false)]
    [InlineData("segmentsHash", false)]
    [InlineData("ruleVersion", false)]
    public async Task AStoredStampThatLacksAFieldIsNeverServedAndNeverReadsAsRulesOff(string? missingField, bool served)
    {
        PublicTrackingOptions options = new() { DelayMinutes = 0, HoldBackNm = 0 };
        FakeLogbookDocuments documents = new();
        CosmosPublicPassagesStore passages = new(documents);
        PublicPassagesRecord source = (await (await StoreWithAsync()).GetAsync(Vessels.Nasha, None)).Value! with { Stamp = Stamp(options) };
        await passages.UpsertAsync(Vessels.Nasha, source, None);
        StoredDocument stored = (await documents.ReadAsync(Vessels.Nasha, "public-passages:nasha", None))!;
        JsonObject edited = (JsonObject)stored.Body.DeepClone();
        if (missingField is not null)
        {
            Assert.True(edited["stamp"]!.AsObject().Remove(missingField));
            await documents.ReplaceAsync(Vessels.Nasha, edited, stored.ETag, None);
        }

        PublicPassagesResponse response = (await ApiOver(passages, new Monitor(options)).GetAsync("203.0.113.9", None)).Value;

        Assert.Equal((served ? 1 : 0, served), (response.Features.Count, response.PrivacyRulesOff));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(55)]
    [InlineData(59)]
    [InlineData(60)]
    [InlineData(1440)]
    public async Task ThePrivacyRulesOffFlagIsFalseOnEveryDelayAboveZero(int delayMinutes)
    {
        PublicTrackingOptions options = new() { DelayMinutes = delayMinutes };
        (InMemoryPublicPassagesStore store, Monitor settings) = await StampedAsync(options);

        PublicPassagesResponse response = (await ApiOver(store, settings).GetAsync("203.0.113.9", None)).Value;

        Assert.Single(response.Features);
        Assert.False(response.PrivacyRulesOff);
    }

    [Fact]
    public async Task ThePrivacyRulesOffFlagIsFalseOnTheDefaultDelay()
    {
        PublicPassagesResponse response = (await Api(await StoreWithAsync()).GetAsync("203.0.113.9", None)).Value;

        Assert.False(response.PrivacyRulesOff);
    }

    [Fact]
    public async Task ARebuiltLogOrAChangedSplitterVersionEmptiesTheAnswerUntilTheRecordIsRebuilt()
    {
        InMemorySegmentStore segments = new();
        Segment leg = LifetimeStatsCalculatorFacts.Seg(_t, _t.AddHours(2), 10_000) with { SplitterVersion = _version };
        await segments.UpsertAsync(Vessels.Nasha, [leg], None);
        (InMemoryPublicPassagesStore store, Monitor settings) = await StampedAsync();
        PublicPassagesRecord record = (await store.GetAsync(Vessels.Nasha, None)).Value! with
        {
            Stamp = PublicPassagesStamp.Of(new PublicTrackingOptions(), new PublicPassagesStampInputs(_version, SegmentSetFingerprint.Of([leg]), HiddenPassages.Fingerprint([]))),
        };
        await store.UpsertAsync(Vessels.Nasha, record, None);

        Result<PublicPassagesResponse> same = await ApiOver(store, settings, segments).GetAsync("203.0.113.9", None);
        // A rebuilt log: the same leg now ends later. Another version: the threshold changed.
        await segments.UpsertAsync(Vessels.Nasha, [leg with { End = leg.End.AddMinutes(1) }], None);
        Result<PublicPassagesResponse> rebuilt = await ApiOver(store, settings, segments).GetAsync("203.0.113.9", None);
        await segments.UpsertAsync(Vessels.Nasha, [leg], None);
        Result<PublicPassagesResponse> otherVersion = await ApiOver(store, settings, segments, version: "other").GetAsync("203.0.113.9", None);

        Assert.Single(same.Value.Features);
        Assert.Empty(rebuilt.Value.Features);
        Assert.Empty(otherVersion.Value.Features);
    }

    [Fact]
    public async Task ARecordBuiltForAnotherHiddenSetIsNeverServedAndTheSameSetIsServed()
    {
        InMemoryPublicPassagesStore store = await StoreWithAsync();
        (_, Monitor settings) = await StampedAsync();
        HiddenPassage hidden = new("segment:nasha:leg:1", _t.AddDays(-5), _t.AddDays(-5).AddHours(3));
        InMemoryPassageVisibilityStore hiddenStore = new();
        await hiddenStore.ApplyAsync(Vessels.Nasha, new PassageVisibilityChange(hidden, false), None);

        Result<PublicPassagesResponse> older = await ApiOver(store, settings, visibility: hiddenStore).GetAsync("203.0.113.9", None);
        PublicPassagesRecord rebuilt = (await store.GetAsync(Vessels.Nasha, None)).Value! with
        {
            Stamp = PublicPassagesStamp.Of(new PublicTrackingOptions(), new PublicPassagesStampInputs(_version, SegmentSetFingerprint.Of([]), HiddenPassages.Fingerprint([hidden]))),
        };
        await store.UpsertAsync(Vessels.Nasha, rebuilt, None);
        Result<PublicPassagesResponse> same = await ApiOver(store, settings, visibility: hiddenStore).GetAsync("203.0.113.9", None);
        await hiddenStore.ApplyAsync(Vessels.Nasha, new PassageVisibilityChange(hidden, true), None);
        Result<PublicPassagesResponse> shownAgain = await ApiOver(store, settings, visibility: hiddenStore).GetAsync("203.0.113.9", None);

        Assert.Empty(older.Value.Features);
        Assert.Single(same.Value.Features);
        Assert.Empty(shownAgain.Value.Features);
    }

    [Fact]
    public async Task TheAnswerNeverMentionsAHiddenPassageItsIdItsTimeOrACount()
    {
        InMemoryPublicPassagesStore store = new();
        HiddenPassage hidden = new("segment:nasha:leg:1234567890123", new DateTimeOffset(2026, 3, 3, 3, 3, 3, TimeSpan.Zero), new DateTimeOffset(2026, 3, 3, 9, 9, 9, TimeSpan.Zero));
        InMemoryPassageVisibilityStore hiddenStore = new();
        await hiddenStore.ApplyAsync(Vessels.Nasha, new PassageVisibilityChange(hidden, false), None);
        PublicPassage passage = new(_t, _t.AddHours(2), 18_520, [new PublicPoint(_t, 1.1, -30.9), new PublicPoint(_t.AddHours(2), 1.2, -30.9)]);
        await store.UpsertAsync(
            Vessels.Nasha,
            new PublicPassagesRecord([passage], _t.AddDays(-30), _t, _t) { Stamp = PublicPassagesStamp.Of(new PublicTrackingOptions(), new PublicPassagesStampInputs(_version, SegmentSetFingerprint.Of([]), HiddenPassages.Fingerprint([hidden]))) },
            None);

        PublicPassagesResponse response = (await ApiOver(store, new Monitor(new PublicTrackingOptions()), visibility: hiddenStore).GetAsync("203.0.113.9", None)).Value;

        string text = JsonSerializer.Serialize(response, _web);
        foreach (string forbidden in new[] { "hidden", "visible", "visibility", "1234567890123", "segment:", "2026-03-03", "owner" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Single(response.Features);
    }

    [Fact]
    public async Task AFailingHiddenSetReadIsAFailureNeverAnAnswerFromTheOldRecord()
    {
        InMemoryPublicPassagesStore store = await StoreWithAsync();

        Result<PublicPassagesResponse> result = await ApiOver(store, new Monitor(new PublicTrackingOptions()), visibility: new FailingVisibilityStore()).GetAsync("203.0.113.9", None);

        Assert.True(result.IsFailure);
    }

    private sealed class FailingVisibilityStore : IPassageVisibilityStore
    {
        public Task<Result<IReadOnlyList<HiddenPassage>>> ListAsync(string vesselId, CancellationToken cancellationToken) =>
            Task.FromResult<Result<IReadOnlyList<HiddenPassage>>>(Error.NotFound("hidden set is down"));

        public Task<Result<bool>> ApplyAsync(string vesselId, PassageVisibilityChange change, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("the public API never writes the hidden set");
    }

    [Fact]
    public async Task AFailingSegmentReadIsAFailureNeverAnAnswerFromTheOldRecord()
    {
        (InMemoryPublicPassagesStore store, Monitor settings) = await StampedAsync();

        Result<PublicPassagesResponse> result = await ApiOver(store, settings, new FailingSegmentStore()).GetAsync("203.0.113.9", None);

        Assert.True(result.IsFailure);
    }

    private sealed class FailingSegmentStore : ISegmentStore
    {
        public Task<Result<IReadOnlyList<Segment>>> ListAsync(string vesselId, SegmentRange range, CancellationToken cancellationToken) =>
            Task.FromResult<Result<IReadOnlyList<Segment>>>(Error.NotFound("segments are down"));

        public Task<Result<SegmentWriteCounts>> UpsertAsync(string vesselId, IReadOnlyList<Segment> segments, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("the public API never writes segments");

        public Task<Result<int>> DeleteAsync(string vesselId, IReadOnlyList<string> ids, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("the public API never deletes segments");

        public Task<Result<int>> DeleteAllAsync(string vesselId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("the public API never deletes segments");
    }

    [Fact]
    public async Task ARenamedOrReorderedZoneListKeepsTheRecordValidAndAMovedOneDoesNot()
    {
        PublicTrackingOptions built = new()
        {
            PrivacyZones = [new PrivacyZoneOptions { Name = "One", Lat = 1, Lon = 2, RadiusNm = 5 }, new PrivacyZoneOptions { Name = "Two", Lat = 3, Lon = 4, RadiusNm = 6 }],
        };
        (InMemoryPublicPassagesStore store, Monitor settings) = await StampedAsync(built);
        PublicPassagesApi api = ApiOver(store, settings);
        Assert.Single((await api.GetAsync("203.0.113.9", None)).Value.Features);

        settings.Current = new PublicTrackingOptions { PrivacyZones = [.. built.PrivacyZones.AsEnumerable().Reverse().Select(zone => new PrivacyZoneOptions { Name = zone.Name + "!", Lat = zone.Lat, Lon = zone.Lon, RadiusNm = zone.RadiusNm })] };
        PublicPassagesApi renamed = ApiOver(store, settings);
        Assert.Single((await renamed.GetAsync("203.0.113.9", None)).Value.Features);

        settings.Current = new PublicTrackingOptions { PrivacyZones = [.. built.PrivacyZones.Select(zone => new PrivacyZoneOptions { Name = zone.Name, Lat = zone.Lat + 0.01, Lon = zone.Lon, RadiusNm = zone.RadiusNm })] };
        PublicPassagesApi moved = ApiOver(store, settings);
        Assert.Empty((await moved.GetAsync("203.0.113.9", None)).Value.Features);
    }

    [Fact]
    public async Task AGrownOrShrunkZoneRadiusEmptiesTheAnswerBecauseTheRadiusIsPartOfTheStamp()
    {
        PublicTrackingOptions built = new() { PrivacyZones = [new PrivacyZoneOptions { Name = "One", Lat = 1, Lon = 2, RadiusNm = 5 }] };
        (InMemoryPublicPassagesStore store, Monitor settings) = await StampedAsync(built);
        Assert.Single((await ApiOver(store, settings).GetAsync("203.0.113.9", None)).Value.Features);

        foreach (double radiusNm in new[] { 5.5, 4.5 })
        {
            settings.Current = new PublicTrackingOptions { PrivacyZones = [new PrivacyZoneOptions { Name = "One", Lat = 1, Lon = 2, RadiusNm = radiusNm }] };
            Assert.Empty((await ApiOver(store, settings).GetAsync("203.0.113.9", None)).Value.Features);
        }
    }

    [Fact]
    public void TheStampCarriesTheRuleVersionSoARecordFromOlderRulesIsNeverEqualToANewOne()
    {
        PublicPassagesStamp stamp = Stamp(new PublicTrackingOptions());

        Assert.Equal(PublicPassagesBuilder.RuleVersion, stamp.RuleVersion);
        Assert.NotEqual(stamp, stamp with { RuleVersion = "public-rules-1" });
        Assert.NotEqual(stamp, stamp with { RuleVersion = null! });
    }

    [Fact]
    public async Task ARecordWithNoStampIsNeverServedAndTheDifferenceIsLoggedWithNoData()
    {
        InMemoryPublicPassagesStore store = new();
        PublicPassagesRecord record = (await (await StoreWithAsync()).GetAsync(Vessels.Nasha, None)).Value! with { Stamp = null };
        await store.UpsertAsync(Vessels.Nasha, record, None);
        FakeLogger<PublicPassagesApi> logger = new();

        Result<PublicPassagesResponse> result = await Api(store, logger: logger).GetAsync("203.0.113.9", None);

        Assert.Empty(result.Value.Features);
        FakeLogRecord warning = Assert.Single(logger.Collector.GetSnapshot(), entry => entry.Level == LogLevel.Warning);
        Assert.Contains("different settings or segments", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(warning.StructuredState!, pair => pair.Key != "{OriginalFormat}");
    }

    // The three reasons for an empty answer each log their own fixed line and no other (no stamp content, no value).
    [Theory]
    [InlineData("absent", "No public passages record is stored")]
    [InlineData("unreadable", "has an unreadable stamp")]
    [InlineData("different", "different settings or segments")]
    public async Task EachReasonForAnEmptyAnswerLogsItsOwnFixedLineAndNoOther(string reason, string expected)
    {
        PublicTrackingOptions options = new();
        FakeLogbookDocuments documents = new();
        CosmosPublicPassagesStore cosmos = new(documents);
        PublicPassagesRecord source = (await (await StoreWithAsync()).GetAsync(Vessels.Nasha, None)).Value! with { Stamp = Stamp(options) };
        if (reason != "absent")
        {
            await cosmos.UpsertAsync(Vessels.Nasha, source, None);
        }

        if (reason == "unreadable")
        {
            StoredDocument stored = (await documents.ReadAsync(Vessels.Nasha, "public-passages:nasha", None))!;
            JsonObject edited = (JsonObject)stored.Body.DeepClone();
            Assert.True(edited["stamp"]!.AsObject().Remove("delayMinutes"));
            await documents.ReplaceAsync(Vessels.Nasha, edited, stored.ETag, None);
        }

        FakeLogger<PublicPassagesApi> logger = new();
        PublicTrackingOptions live = reason == "different" ? new PublicTrackingOptions { DelayMinutes = 90 } : options;

        Result<PublicPassagesResponse> result = await ApiOver(cosmos, new Monitor(live), logger: logger).GetAsync("203.0.113.9", None);

        Assert.Empty(result.Value.Features);
        FakeLogRecord warning = Assert.Single(logger.Collector.GetSnapshot(), entry => entry.Level == LogLevel.Warning);
        Assert.Contains(expected, warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(warning.Message, char.IsDigit);
        Assert.DoesNotContain(source.Stamp!.SegmentsHash, warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(warning.StructuredState!, pair => pair.Key != "{OriginalFormat}");
    }

    [Fact]
    public async Task TheStampIsNeverInTheResponseAndHashesNoZoneValue()
    {
        (InMemoryPublicPassagesStore store, Monitor _) = await StampedAsync(new PublicTrackingOptions { PrivacyZones = [new PrivacyZoneOptions { Name = "Secret name", Lat = 12.5, Lon = 34.5 }] });
        PublicTrackingOptions options = new() { PrivacyZones = [new PrivacyZoneOptions { Name = "Secret name", Lat = 12.5, Lon = 34.5 }] };

        string text = JsonSerializer.Serialize((await Api(store, options: options).GetAsync("203.0.113.9", None)).Value, _web);
        PublicPassagesStamp stamp = Stamp(options);

        Assert.DoesNotContain("stamp", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(stamp.ZonesHash, text, StringComparison.Ordinal);
        Assert.DoesNotContain("12.5", stamp.ZonesHash, StringComparison.Ordinal);
        Assert.Equal(64, stamp.ZonesHash.Length);
    }

    // ---- N3: the limiter and the failure cache ----

    [Fact]
    public async Task TheLimiterKeysOnTheLastForwardedAddressNotOnWhatTheCallerSends()
    {
        GetPublicPassages function = new(Api(await StoreWithAsync()));
        IActionResult? result = null;

        for (int callIdx = 0; callIdx <= PublicPassagesApi.RateLimitPerMinute; callIdx++)
        {
            DefaultHttpContext context = new();
            context.Request.Headers["X-Forwarded-For"] = $"9.9.9.{callIdx % 250}, 198.51.100.77";
            result = await function.Run(context.Request, None);
        }

        Assert.Equal(429, Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode);
    }

    [Theory]
    [InlineData("1.1.1.1, 2.2.2.2, 203.0.113.5", "203.0.113.5")]
    [InlineData("203.0.113.5:4430", "203.0.113.5")]
    [InlineData("1.1.1.1, not-an-address", "10.9.8.7")]
    [InlineData("", "10.9.8.7")]
    public void TheProxyAddressIsTheLastEntryOrTheConnection(string header, string expected)
    {
        DefaultHttpContext context = new();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("10.9.8.7");
        context.Request.Headers["X-Forwarded-For"] = header;

        Assert.Equal(expected, ClientAddress.From(context.Request));
    }

    [Fact]
    public async Task AFloodOfMadeUpAddressesPushesOutTheOldestAndDoesNotRefuseTheNextVisitor()
    {
        PublicPassagesApi api = Api(await StoreWithAsync());
        for (int callerIdx = 0; callerIdx < new RateLimiterOptions().MaxTrackedClients + 50; callerIdx++)
        {
            await api.GetAsync($"fake-{callerIdx}", None);
        }

        Result<PublicPassagesResponse> visitor = await api.GetAsync("198.51.100.200", None);

        Assert.True(visitor.IsSuccess);
    }

    [Fact]
    public async Task AFailingStoreIsReadOnceInFiveSecondsNotOncePerRequest()
    {
        CountingStore failing = new(new FailingStore());
        FakeTimeProvider clock = new(_clock.GetUtcNow());
        PublicPassagesApi api = Api(failing, clock);

        for (int callIdx = 0; callIdx < 10; callIdx++)
        {
            Assert.True((await api.GetAsync($"203.0.113.{callIdx}", None)).IsFailure);
        }

        Assert.Equal(1, failing.Reads);
        clock.Advance(PublicPassagesApi.FailureCacheLifetime + TimeSpan.FromSeconds(1));
        await api.GetAsync("203.0.113.99", None);
        Assert.Equal(2, failing.Reads);
    }

    [Fact]
    public async Task ACorruptRecordIsReadOnceInFiveSecondsAndEveryCallerStillGetsTheFailure()
    {
        CountingStore corrupt = new(new CorruptStore());
        PublicPassagesApi api = Api(corrupt);

        for (int callIdx = 0; callIdx < 5; callIdx++)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => api.GetAsync($"203.0.113.{callIdx}", None));
        }

        Assert.Equal(1, corrupt.Reads);
    }
}
