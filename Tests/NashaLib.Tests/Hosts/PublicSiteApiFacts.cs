/*
 * Module Name
 *
 *      PublicSiteApiFacts.cs
 *
 * Abstract
 *
 *      GET /api/public/site: only the fixed record, pinned to the catalog's
 *      publishes and wired rows plus the named computed fields; fail closed
 *      when the settings never loaded; an empty text is a real answer;
 *      anonymous on both hosts; rate limit; the kept answer clears on a
 *      settings change; errors are never cached.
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
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaFn.Apis.Http;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class PublicSiteApiFacts
{
    private const string Plans =
        "Heading somewhere warm when the weather allows.";

    private static readonly JsonSerializerOptions _web = new(
        JsonSerializerDefaults.Web
    );

    private static CancellationToken None => CancellationToken.None;

    private sealed class FakeSettings : ISettingsReader
    {
        private CancellationTokenSource _changed = new();

        public Dictionary<string, JsonNode?> Stored { get; } =
            new(StringComparer.Ordinal);

        public bool Loaded { get; set; } = true;

        public int Reads { get; private set; }

        public SettingsSnapshot Current => throw new NotSupportedException();

        public Task<SettingsSnapshot> GetAsync(
            CancellationToken cancellationToken
        )
        {
            Reads++;
            return Loaded
                ? Task.FromResult(
                    new SettingsSnapshot(
                        new Dictionary<string, JsonNode?>(Stored)
                    )
                )
                : throw new InvalidOperationException(
                    "The settings never loaded."
                );
        }

        public Task<SettingsSnapshot> RefreshAsync(
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public IChangeToken GetChangeToken() =>
            new CancellationChangeToken(_changed.Token);

        public void Save(string text)
        {
            Stored["Nasha:General:GeneralPlans"] = JsonValue.Create(text);
            CancellationTokenSource old = _changed;
            _changed = new CancellationTokenSource();
            old.Cancel();
        }
    }

    // The public passages as the public may see them: a set the test chooses,
    // or a failure.
    internal sealed class FakePassages(
        PublicPassageSet? set = null,
        Error? failure = null
    ) : IPublicPassageSource
    {
        public int Reads { get; private set; }

        public PublicPassageSet? Set { get; set; } = set;

        public Error? Failure { get; set; } = failure;

        public Task<Result<PublicPassageSet>> GetAsync(
            string vesselId,
            CancellationToken cancellationToken
        )
        {
            Reads++;
            return Task.FromResult(
                Failure is { } error
                    ? Result.Failure<PublicPassageSet>(error)
                    : Result.Success(Set ?? PublicPassageSet.Empty(false))
            );
        }
    }

    // The region text by latitude, so a test can see which public position it
    // was asked about.
    internal sealed class FakeRegions(Func<double, string?>? rule = null)
        : IRegionNames
    {
        public List<(double Latitude, double Longitude)> Asked { get; } = [];

        public Task<string?> RegionAtAsync(
            double latitude,
            double longitude,
            CancellationToken cancellationToken
        ) => RegionTextAtAsync(latitude, longitude, cancellationToken);

        public Task<string?> RegionTextAtAsync(
            double latitude,
            double longitude,
            CancellationToken cancellationToken
        )
        {
            Asked.Add((latitude, longitude));
            return Task.FromResult(rule?.Invoke(latitude));
        }
    }

    private static PublicPassageSet PassageAt(
        params (double Latitude, double Hours)[] points
    ) =>
        new(
            [
                new PublicPassage(
                    new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2026, 5, 2, 0, 0, 0, TimeSpan.Zero),
                    1000,
                    [
                        .. points.Select(point => new PublicPoint(
                            new DateTimeOffset(
                                2026,
                                5,
                                1,
                                0,
                                0,
                                0,
                                TimeSpan.Zero
                            ).AddHours(point.Hours),
                            point.Latitude,
                            20
                        )),
                    ]
                ),
            ],
            false
        );

    private static PublicSiteApi Api(
        FakeSettings settings,
        FakeTimeProvider? clock = null,
        IPublicPassageSource? passages = null,
        IRegionNames? regions = null
    ) =>
        new PublicSiteApi(
            settings,
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            clock
                ?? new FakeTimeProvider(
                    new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)
                ),
            TestRateLimiter.New(),
            passages ?? new FakePassages(),
            regions ?? new FakeRegions()
        ).WatchSettings();

    [Fact]
    public void TheRecordIsPinnedToTheCatalogRowsThatPublishAndAreWired()
    {
        string[] catalogKeys = SettingsCatalog
            .All.Where(setting => setting.Publishes && setting.Wired)
            .Select(setting => setting.Key)
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] fields = typeof(PublicSiteResponse)
            .GetProperties()
            .Select(property =>
                JsonNamingPolicy.CamelCase.ConvertName(property.Name)
            )
            .Where(name => name != "version")
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            catalogKeys,
            PublicSiteApi.FieldKeys.Values.Order(StringComparer.Ordinal)
        );
        // The record is the catalog-backed fields plus the one named list of
        // computed fields, so nothing else joins unnoticed.
        Assert.Equal(["region"], PublicSiteApi.ComputedFields);
        Assert.Equal(
            PublicSiteApi
                .FieldKeys.Keys.Concat(PublicSiteApi.ComputedFields)
                .Order(StringComparer.Ordinal),
            fields
        );
    }

    [Fact]
    public void TheFourMapSwitchesAreBooleanOffByDefaultInTheBasemapGroupAndPublishedAndWired()
    {
        string[] keys =
        [
            SettingKeys.BasemapGeoNamesPublic,
            SettingKeys.BasemapGeoNamesPrivate,
            SettingKeys.BasemapSeamapPublic,
            SettingKeys.BasemapSeamapPrivate,
        ];

        foreach (string key in keys)
        {
            SettingDefinition row = SettingsCatalog.All.Single(setting =>
                setting.Key == key
            );
            Assert.Equal(
                (SettingType.Bool, "Basemap", true, true, "PublicSiteApi"),
                (row.Type, row.Section, row.Publishes, row.Wired, row.Consumer)
            );
            Assert.False(row.Default!.GetValue<bool>());
            Assert.Contains(
                "display switch only",
                row.Help,
                StringComparison.Ordinal
            );
        }
    }

    [Fact]
    public async Task TheJsonHasExactlyTheTextAndAVersionAndNothingElse()
    {
        FakeSettings settings = new();
        settings.Save(Plans);

        JsonObject json = JsonSerializer
            .SerializeToNode(
                (await Api(settings).GetAsync("203.0.113.9", None)).Value,
                _web
            )!
            .AsObject();

        Assert.Equal(
            [
                "cruisingRegion",
                "generalPlans",
                "geoNamesPrivate",
                "geoNamesPublic",
                "region",
                "seamapPrivate",
                "seamapPublic",
                "version",
            ],
            json.Select(property => property.Key).Order(StringComparer.Ordinal)
        );
        Assert.Equal(Plans, (string?)json["generalPlans"]);
        Assert.Equal(string.Empty, (string?)json["region"]);
        // Never saved: the catalog's default, as every other setting the
        // snapshot serves.
        Assert.Equal(
            SettingsCatalog
                .All.Single(setting =>
                    setting.Key == "Nasha:General:CruisingRegion"
                )
                .Default!.GetValue<string>(),
            (string?)json["cruisingRegion"]
        );
    }

    [Fact]
    public async Task AnEmptyCruisingRegionIsAnsweredEmptyForThePageToShowItsEmptyForm()
    {
        FakeSettings settings = new();
        settings.Stored["Nasha:General:CruisingRegion"] = JsonValue.Create(
            string.Empty
        );

        Assert.Equal(
            string.Empty,
            (await Api(settings).GetAsync("203.0.113.9", None))
                .Value
                .CruisingRegion
        );
    }

    [Fact]
    public async Task TheCruisingRegionIsTheOwnersTextVerbatimAndChangesTheVersion()
    {
        FakeSettings settings = new();
        PublicSiteApi api = Api(settings);
        string before = (await api.GetAsync("203.0.113.9", None)).Value.Version;

        settings.Stored["Nasha:General:CruisingRegion"] = JsonValue.Create(
            "Florida and Bahamas"
        );
        api.Clear();
        PublicSiteResponse after = (
            await api.GetAsync("203.0.113.9", None)
        ).Value;

        Assert.Equal("Florida and Bahamas", after.CruisingRegion);
        Assert.NotEqual(before, after.Version);
        Assert.Equal(string.Empty, after.Region);
    }

    [Fact]
    public void TheCruisingRegionSettingPublishesAndIsWired()
    {
        SettingDefinition row = SettingsCatalog.All.Single(setting =>
            setting.Key == "Nasha:General:CruisingRegion"
        );

        Assert.Equal(
            (true, true, "PublicSiteApi"),
            (row.Publishes, row.Wired, row.Consumer)
        );
        Assert.Equal(
            "Nasha:General:CruisingRegion",
            PublicSiteApi.FieldKeys["cruisingRegion"]
        );
    }

    [Fact]
    public async Task EverySwitchIsOffUntilTheOwnerSavesItAndAMissingValueIsOff()
    {
        FakeSettings settings = new();
        PublicSiteApi api = Api(settings);
        Assert.Equal(
            new[] { false, false, false, false },
            Switches((await api.GetAsync("203.0.113.9", None)).Value)
        );

        settings.Stored[SettingKeys.BasemapSeamapPublic] = JsonValue.Create(
            true
        );
        api.Clear();

        Assert.Equal(
            new[] { false, false, true, false },
            Switches((await api.GetAsync("203.0.113.9", None)).Value)
        );
    }

    private static bool[] Switches(PublicSiteResponse response) =>
        [
            response.GeoNamesPublic,
            response.GeoNamesPrivate,
            response.SeamapPublic,
            response.SeamapPrivate,
        ];

    [Fact]
    public async Task TheVersionChangesWhenASwitchOrTheRegionDoes()
    {
        FakeSettings settings = new();
        FakePassages passages = new(PassageAt((10, 0), (10.5, 1)));
        string region = "First";
        PublicSiteApi api = Api(
            settings,
            passages: passages,
            regions: new FakeRegions(_ => region)
        );
        string plain = (await api.GetAsync("203.0.113.9", None)).Value.Version;

        settings.Stored[SettingKeys.BasemapGeoNamesPublic] = JsonValue.Create(
            true
        );
        api.Clear();
        string switched = (await api.GetAsync("203.0.113.9", None))
            .Value
            .Version;
        region = "Second";
        api.Clear();
        string moved = (await api.GetAsync("203.0.113.9", None)).Value.Version;

        Assert.Equal(3, new[] { plain, switched, moved }.Distinct().Count());
    }

    [Fact]
    public async Task TheRegionIsAskedAtTheLastPublicGpsFixAndNowhereElse()
    {
        FakeRegions regions = new(latitude => $"Region at {latitude}");
        // The newest public point is the one at 10.5, though it is listed
        // first.
        FakePassages passages = new(PassageAt((10.5, 5), (10, 0), (10.2, 3)));

        PublicSiteResponse response = (
            await Api(new FakeSettings(), passages: passages, regions: regions)
                .GetAsync("203.0.113.9", None)
        ).Value;

        Assert.Equal("Region at 10.5", response.Region);
        Assert.Equal([(10.5, 20.0)], regions.Asked);
    }

    [Fact]
    public async Task NoPublicGpsFixOrNoNameGivesAnEmptyRegionAndNothingIsAsked()
    {
        FakeRegions regions = new(_ => null);

        PublicSiteResponse none = (
            await Api(new FakeSettings(), regions: regions)
                .GetAsync("203.0.113.9", None)
        ).Value;
        PublicSiteResponse unnamed = (
            await Api(
                    new FakeSettings(),
                    passages: new FakePassages(PassageAt((10, 0))),
                    regions: regions
                )
                .GetAsync("203.0.113.9", None)
        ).Value;

        Assert.Equal(
            (string.Empty, string.Empty),
            (none.Region, unnamed.Region)
        );
        Assert.Single(regions.Asked);
    }

    [Fact]
    public async Task APublicSourceThatCannotBeReadFailsTheWholeAnswerAndTheRegionIsNeverGuessed()
    {
        FakePassages passages = new(
            failure: Error.Validation("the store is down")
        );
        PublicSiteApi api = Api(new FakeSettings(), passages: passages);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            api.GetAsync("203.0.113.9", None)
        );
        passages.Failure = null;

        Assert.True((await api.GetAsync("203.0.113.9", None)).IsSuccess);
    }

    [Fact]
    public async Task TheRegionRidesTheAnswersOwnCacheSoThePassagesAreReadOncePerWindow()
    {
        FakePassages passages = new(PassageAt((10, 0)));
        FakeTimeProvider clock = new(
            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)
        );
        PublicSiteApi api = Api(
            new FakeSettings(),
            clock,
            passages,
            new FakeRegions(_ => "Somewhere")
        );

        await api.GetAsync("203.0.113.9", None);
        await api.GetAsync("203.0.113.9", None);
        Assert.Equal(1, passages.Reads);

        clock.Advance(PublicSiteApi.CacheLifetime + TimeSpan.FromSeconds(1));
        await api.GetAsync("203.0.113.9", None);
        Assert.Equal(2, passages.Reads);
    }

    [Fact]
    public async Task SettingsThatNeverLoadedFailClosedInsteadOfPublishingTheCatalogDefault()
    {
        FakeSettings settings = new() { Loaded = false };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Api(settings).GetAsync("203.0.113.9", None)
        );
    }

    [Fact]
    public async Task ATextNeverSavedIsEmptyBecauseTheCatalogDefaultIsEmpty()
    {
        PublicSiteResponse response = (
            await Api(new FakeSettings()).GetAsync("203.0.113.9", None)
        ).Value;

        Assert.Equal(string.Empty, response.GeneralPlans);
        Assert.Equal(
            string.Empty,
            (string?)
                SettingsCatalog
                    .All.Single(setting =>
                        setting.Key == "Nasha:General:GeneralPlans"
                    )
                    .Default?.GetValue<string>()
        );
    }

    [Fact]
    public async Task AnEmptySavedTextIsAValidAnswerAndTheVersionFollowsTheText()
    {
        FakeSettings settings = new();
        settings.Save(Plans);
        PublicSiteApi api = Api(settings);
        PublicSiteResponse full = (
            await api.GetAsync("203.0.113.9", None)
        ).Value;

        settings.Save(string.Empty);
        PublicSiteResponse cleared = (
            await api.GetAsync("203.0.113.9", None)
        ).Value;
        settings.Save(Plans);
        PublicSiteResponse again = (
            await api.GetAsync("203.0.113.9", None)
        ).Value;

        Assert.Equal(string.Empty, cleared.GeneralPlans);
        Assert.NotEqual(full.Version, cleared.Version);
        Assert.Equal(full.Version, again.Version);
        Assert.Matches("^[0-9a-f]{8}$", full.Version);
    }

    [Fact]
    public async Task TheAnswerIsKeptForTheCacheLifetimeAndAChangedSettingClearsIt()
    {
        FakeSettings settings = new();
        settings.Save("one");
        FakeTimeProvider clock = new(
            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)
        );
        PublicSiteApi api = Api(settings, clock);

        await api.GetAsync("203.0.113.9", None);
        await api.GetAsync("203.0.113.9", None);
        Assert.Equal(1, settings.Reads);

        settings.Save("two");
        Assert.Equal(
            "two",
            (await api.GetAsync("203.0.113.9", None)).Value.GeneralPlans
        );
        Assert.Equal(2, settings.Reads);

        clock.Advance(PublicSiteApi.CacheLifetime + TimeSpan.FromSeconds(1));
        await api.GetAsync("203.0.113.9", None);
        Assert.Equal(3, settings.Reads);
    }

    [Fact]
    public async Task AFailureIsNeverKeptSoTheNextCallReadsAgain()
    {
        FakeSettings settings = new() { Loaded = false };
        PublicSiteApi api = Api(settings);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            api.GetAsync("203.0.113.9", None)
        );
        settings.Loaded = true;

        Assert.True((await api.GetAsync("203.0.113.9", None)).IsSuccess);
    }

    [Fact]
    public async Task OneAddressIsLimitedAndTheNextMinuteStartsFresh()
    {
        FakeTimeProvider clock = new(
            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)
        );
        PublicSiteApi api = Api(new FakeSettings(), clock);

        for (
            int callIdx = 0;
            callIdx < PublicSiteApi.RateLimitPerMinute;
            callIdx++
        )
        {
            Assert.True((await api.GetAsync("203.0.113.9", None)).IsSuccess);
        }

        Assert.True((await api.GetAsync("203.0.113.9", None)).IsFailure);
        Assert.True((await api.GetAsync("198.51.100.1", None)).IsSuccess);
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True((await api.GetAsync("203.0.113.9", None)).IsSuccess);
    }

    [Fact]
    public async Task TheFunctionsTriggerIsAnonymousMarksSuccessPublicAndAFailureNotCached()
    {
        MethodInfo run = typeof(GetPublicSite).GetMethod(
            nameof(GetPublicSite.Run)
        )!;
        HttpTriggerAttribute trigger = run.GetParameters()
            .Select(parameter =>
                parameter.GetCustomAttribute<HttpTriggerAttribute>()
            )
            .OfType<HttpTriggerAttribute>()
            .Single();
        DefaultHttpContext ok = new();
        DefaultHttpContext limited = new();
        FakeTimeProvider clock = new(
            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)
        );
        PublicSiteApi api = Api(new FakeSettings(), clock);

        IActionResult result = await new GetPublicSite(api).Run(
            ok.Request,
            None
        );
        for (
            int callIdx = 0;
            callIdx < PublicSiteApi.RateLimitPerMinute;
            callIdx++
        )
        {
            await api.GetAsync(null, None);
        }

        IActionResult refused = await new GetPublicSite(api).Run(
            limited.Request,
            None
        );

        Assert.Equal(PublicSiteRoutes.Site, trigger.Route);
        Assert.Equal(AuthorizationLevel.Anonymous, trigger.AuthLevel);
        Assert.Equal(["get"], trigger.Methods!);
        Assert.IsType<PublicSiteResponse>(
            Assert.IsType<OkObjectResult>(result).Value
        );
        Assert.Equal(
            "public, max-age=60",
            ok.Response.Headers.CacheControl.ToString()
        );
        Assert.NotEqual(
            200,
            Assert.IsAssignableFrom<IStatusCodeActionResult>(refused).StatusCode
        );
        Assert.DoesNotContain(
            "public",
            limited.Response.Headers.CacheControl.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task NashaWebServesItAnonymouslyWithAPublicHeaderAndIgnoresTheQuery()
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

        using HttpResponseMessage plain = await client.GetAsync(
            "/api/public/site"
        );
        using HttpResponseMessage withQuery = await client.GetAsync(
            "/api/public/site?key=Nasha:Public:DelayMinutes"
        );

        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        Assert.Equal(
            "public, max-age=60",
            plain.Headers.CacheControl?.ToString()
        );
        JsonObject body = (
            await plain.Content.ReadFromJsonAsync<JsonObject>()
        )!;
        Assert.Equal(
            [
                "cruisingRegion",
                "generalPlans",
                "geoNamesPrivate",
                "geoNamesPublic",
                "region",
                "seamapPrivate",
                "seamapPublic",
                "version",
            ],
            body.Select(property => property.Key).Order(StringComparer.Ordinal)
        );
        Assert.Equal(
            await plain.Content.ReadAsStringAsync(),
            await withQuery.Content.ReadAsStringAsync()
        );
    }

    private sealed class UnreadableSettings : ISettingsReader
    {
        public SettingsSnapshot Current => SettingsSnapshot.Empty;

        public Task<SettingsSnapshot> GetAsync(
            CancellationToken cancellationToken
        ) =>
            throw new InvalidOperationException(
                "secret internals: the store is down"
            );

        public Task<SettingsSnapshot> RefreshAsync(
            CancellationToken cancellationToken
        ) => Task.FromResult(SettingsSnapshot.Empty);

        public IChangeToken GetChangeToken() =>
            new CancellationChangeToken(CancellationToken.None);
    }

    [Fact]
    public async Task NashaWebNeverAnswersWhenTheSettingsCannotBeReadSoKestrelGivesItsOwnBare500()
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
            ],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Services.Replace(
                    ServiceDescriptor.Singleton<ISettingsReader>(
                        new UnreadableSettings()
                    )
                );
            }
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using WebApplication app = built.Value;
        await app.StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };

        // NashaWeb has no exception handler: the throw reaches the server,
        // which writes its bare 500 with no body and no cache header. The test
        // server rethrows it to the caller instead, so the answer itself cannot
        // be read here.
        InvalidOperationException thrown =
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                client.GetAsync("/api/public/site")
            );
        Assert.Contains(
            "store is down",
            thrown.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheFunctionsHostAnswersAFixed500WithATraceIdWhenTheSettingsCannotBeRead()
    {
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();
        PublicSiteApi api = new(
            new UnreadableSettings(),
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            TimeProvider.System,
            TestRateLimiter.New(),
            new FakePassages(),
            new FakeRegions()
        );
        Exception? thrown = null;
        try
        {
            await new GetPublicSite(api).Run(context.Request, None);
        }
        catch (InvalidOperationException failure)
        {
            thrown = failure;
        }

        Assert.NotNull(thrown);
        await UnhandledFailure.WriteAsync(
            context,
            thrown,
            new Microsoft.Extensions.Logging.Testing.FakeLogger<PublicSiteApi>()
        );

        context.Response.Body.Position = 0;
        string body = await new StreamReader(
            context.Response.Body
        ).ReadToEndAsync();
        Assert.Equal(500, context.Response.StatusCode);
        Assert.Contains("traceId", body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "secret",
            body,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Contains(
            "no-store",
            context.Response.Headers.CacheControl.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheFunctionsHostWritesCamelCaseJsonWithExactlyTheFields()
    {
        FakeSettings settings = new();
        settings.Save(Plans);
        DefaultHttpContext context = new();
        context.RequestServices =
            new Microsoft.Extensions.DependencyInjection.ServiceCollection()
                .AddLogging()
                .AddControllers()
                .Services.BuildServiceProvider();
        context.Response.Body = new MemoryStream();

        IActionResult result = await new GetPublicSite(Api(settings)).Run(
            context.Request,
            None
        );
        await result.ExecuteResultAsync(
            new ActionContext(
                context,
                new Microsoft.AspNetCore.Routing.RouteData(),
                new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor()
            )
        );

        context.Response.Body.Position = 0;
        JsonObject body = JsonNode
            .Parse(
                await new StreamReader(context.Response.Body).ReadToEndAsync()
            )!
            .AsObject();
        Assert.Equal(
            [
                "cruisingRegion",
                "generalPlans",
                "geoNamesPrivate",
                "geoNamesPublic",
                "region",
                "seamapPrivate",
                "seamapPublic",
                "version",
            ],
            body.Select(property => property.Key).Order(StringComparer.Ordinal)
        );
        Assert.Equal(Plans, (string?)body["generalPlans"]);
    }

    [Theory]
    [InlineData("HEAD")]
    [InlineData("OPTIONS")]
    [InlineData("POST")]
    public async Task OnlyGetIsAcceptedOnBothHosts(string method)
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

        using HttpResponseMessage response = await client.SendAsync(
            new HttpRequestMessage(new HttpMethod(method), "/api/public/site")
        );

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(
            "public",
            response.Headers.CacheControl?.ToString() ?? string.Empty,
            StringComparison.Ordinal
        );

        // The Functions trigger lists GET alone, so the platform refuses the
        // rest before our code runs.
        HttpTriggerAttribute trigger = typeof(GetPublicSite)
            .GetMethod(nameof(GetPublicSite.Run))!
            .GetParameters()
            .Select(parameter =>
                parameter.GetCustomAttribute<HttpTriggerAttribute>()
            )
            .OfType<HttpTriggerAttribute>()
            .Single();
        Assert.DoesNotContain(
            method,
            trigger.Methods!,
            StringComparer.OrdinalIgnoreCase
        );
    }

    [Fact]
    public void AnEmptyTextIsAcceptedOnSaveAndAnOverlongOneIsNot()
    {
        SettingDefinition setting = SettingsCatalog.All.Single(candidate =>
            candidate.Key == "Nasha:General:GeneralPlans"
        );

        Assert.True(
            SettingValidator
                .Validate(setting, JsonValue.Create(string.Empty), null)
                .IsSuccess
        );
        Assert.True(
            SettingValidator
                .Validate(setting, JsonValue.Create(new string('x', 280)), null)
                .IsSuccess
        );
        Assert.True(
            SettingValidator
                .Validate(setting, JsonValue.Create(new string('x', 281)), null)
                .IsFailure
        );
        Assert.True(
            SettingValidator.Validate(setting, setting.Default, null).IsSuccess
        );
    }

    [Fact]
    public void TheRouteIsPublicInTheStaticWebAppConfigAheadOfTheNoStoreRuleWithNoCacheHeader()
    {
        JsonNode config = JsonNode.Parse(
            File.ReadAllText(
                NashaWeb.Helpers.SiteFiles.ResolveSiteRoot(
                    "../../Webs/NashaSite/public/staticwebapp.config.json"
                )
            )
        )!;
        List<(string Route, string? Cache, string? Methods)> routes = config[
            "routes"
        ]!
            .AsArray()
            .Select(route =>
                (
                    Route: (string)route!["route"]!,
                    Cache: (string?)route["headers"]?["Cache-Control"],
                    Methods: route["methods"]?.ToJsonString()
                )
            )
            .ToList();

        int siteIdx = routes.FindIndex(route =>
            route.Route == "/api/public/site"
        );
        int apiIdx = routes.FindIndex(route => route.Route == "/api/*");

        Assert.True(
            siteIdx >= 0 && siteIdx < apiIdx,
            "the specific route must come before /api/*"
        );
        Assert.Null(routes[siteIdx].Cache);
        Assert.Equal("[\"GET\"]", routes[siteIdx].Methods);
    }
}
