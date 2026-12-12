/*
 * Module Name
 *
 *      PublicSiteApiFacts.cs
 *
 * Abstract
 *
 *      GET /api/public/site: only the fixed record, pinned to the catalog's publishes and wired rows; fail closed when the
 *      settings never loaded; an empty text is a real answer; anonymous on both hosts; rate limit; the kept answer
 *      clears on a settings change; errors are never cached.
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
using Xunit;

namespace NashaLib.Tests;


public class PublicSiteApiFacts
{
    private const string Plans = "Heading somewhere warm when the weather allows.";

    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private static CancellationToken None => CancellationToken.None;

    private sealed class FakeSettings : ISettingsReader
    {
        private CancellationTokenSource _changed = new();

        public Dictionary<string, JsonNode?> Stored { get; } = new(StringComparer.Ordinal);

        public bool Loaded { get; set; } = true;

        public int Reads { get; private set; }

        public SettingsSnapshot Current => throw new NotSupportedException();

        public Task<SettingsSnapshot> GetAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return Loaded ? Task.FromResult(new SettingsSnapshot(new Dictionary<string, JsonNode?>(Stored))) : throw new InvalidOperationException("The settings never loaded.");
        }

        public Task<SettingsSnapshot> RefreshAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public IChangeToken GetChangeToken() => new CancellationChangeToken(_changed.Token);

        public void Save(string text)
        {
            Stored["Nasha:General:GeneralPlans"] = JsonValue.Create(text);
            CancellationTokenSource old = _changed;
            _changed = new CancellationTokenSource();
            old.Cancel();
        }
    }

    private static PublicSiteApi Api(FakeSettings settings, FakeTimeProvider? clock = null) =>
        new PublicSiteApi(settings, new TestOptionsMonitor<SiteOptions>(new SiteOptions()), clock ?? new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)), TestRateLimiter.New()).WatchSettings();

    [Fact]
    public void TheRecordIsPinnedToTheCatalogRowsThatPublishAndAreWired()
    {
        string[] catalogKeys = SettingsCatalog.All.Where(setting => setting.Publishes && setting.Wired).Select(setting => setting.Key).Order(StringComparer.Ordinal).ToArray();
        string[] fields = typeof(PublicSiteResponse).GetProperties().Select(property => JsonNamingPolicy.CamelCase.ConvertName(property.Name)).Where(name => name != "version").Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(catalogKeys, PublicSiteApi.FieldKeys.Values.Order(StringComparer.Ordinal));
        Assert.Equal(PublicSiteApi.FieldKeys.Keys.Order(StringComparer.Ordinal), fields);
    }

    [Fact]
    public async Task TheJsonHasExactlyTheTextAndAVersionAndNothingElse()
    {
        FakeSettings settings = new();
        settings.Save(Plans);

        JsonObject json = JsonSerializer.SerializeToNode((await Api(settings).GetAsync("203.0.113.9", None)).Value, _web)!.AsObject();

        Assert.Equal(["generalPlans", "version"], json.Select(property => property.Key).Order(StringComparer.Ordinal));
        Assert.Equal(Plans, (string?)json["generalPlans"]);
    }

    [Fact]
    public async Task SettingsThatNeverLoadedFailClosedInsteadOfPublishingTheCatalogDefault()
    {
        FakeSettings settings = new() { Loaded = false };

        await Assert.ThrowsAsync<InvalidOperationException>(() => Api(settings).GetAsync("203.0.113.9", None));
    }

    [Fact]
    public async Task ATextNeverSavedIsEmptyBecauseTheCatalogDefaultIsEmpty()
    {
        PublicSiteResponse response = (await Api(new FakeSettings()).GetAsync("203.0.113.9", None)).Value;

        Assert.Equal(string.Empty, response.GeneralPlans);
        Assert.Equal(string.Empty, (string?)SettingsCatalog.All.Single(setting => setting.Key == "Nasha:General:GeneralPlans").Default?.GetValue<string>());
    }

    [Fact]
    public async Task AnEmptySavedTextIsAValidAnswerAndTheVersionFollowsTheText()
    {
        FakeSettings settings = new();
        settings.Save(Plans);
        PublicSiteApi api = Api(settings);
        PublicSiteResponse full = (await api.GetAsync("203.0.113.9", None)).Value;

        settings.Save(string.Empty);
        PublicSiteResponse cleared = (await api.GetAsync("203.0.113.9", None)).Value;
        settings.Save(Plans);
        PublicSiteResponse again = (await api.GetAsync("203.0.113.9", None)).Value;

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
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        PublicSiteApi api = Api(settings, clock);

        await api.GetAsync("203.0.113.9", None);
        await api.GetAsync("203.0.113.9", None);
        Assert.Equal(1, settings.Reads);

        settings.Save("two");
        Assert.Equal("two", (await api.GetAsync("203.0.113.9", None)).Value.GeneralPlans);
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

        await Assert.ThrowsAsync<InvalidOperationException>(() => api.GetAsync("203.0.113.9", None));
        settings.Loaded = true;

        Assert.True((await api.GetAsync("203.0.113.9", None)).IsSuccess);
    }

    [Fact]
    public async Task OneAddressIsLimitedAndTheNextMinuteStartsFresh()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        PublicSiteApi api = Api(new FakeSettings(), clock);

        for (int callIdx = 0; callIdx < PublicSiteApi.RateLimitPerMinute; callIdx++)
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
        MethodInfo run = typeof(GetPublicSite).GetMethod(nameof(GetPublicSite.Run))!;
        HttpTriggerAttribute trigger = run.GetParameters().Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>()).OfType<HttpTriggerAttribute>().Single();
        DefaultHttpContext ok = new();
        DefaultHttpContext limited = new();
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        PublicSiteApi api = Api(new FakeSettings(), clock);

        IActionResult result = await new GetPublicSite(api).Run(ok.Request, None);
        for (int callIdx = 0; callIdx < PublicSiteApi.RateLimitPerMinute; callIdx++)
        {
            await api.GetAsync(null, None);
        }

        IActionResult refused = await new GetPublicSite(api).Run(limited.Request, None);

        Assert.Equal(PublicSiteRoutes.Site, trigger.Route);
        Assert.Equal(AuthorizationLevel.Anonymous, trigger.AuthLevel);
        Assert.Equal(["get"], trigger.Methods!);
        Assert.IsType<PublicSiteResponse>(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal("public, max-age=60", ok.Response.Headers.CacheControl.ToString());
        Assert.NotEqual(200, Assert.IsAssignableFrom<IStatusCodeActionResult>(refused).StatusCode);
        Assert.DoesNotContain("public", limited.Response.Headers.CacheControl.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NashaWebServesItAnonymouslyWithAPublicHeaderAndIgnoresTheQuery()
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"], builder => builder.WebHost.UseTestServer());
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using WebApplication app = built.Value;
        await app.StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };

        using HttpResponseMessage plain = await client.GetAsync("/api/public/site");
        using HttpResponseMessage withQuery = await client.GetAsync("/api/public/site?key=Nasha:Public:DelayMinutes");

        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        Assert.Equal("public, max-age=60", plain.Headers.CacheControl?.ToString());
        JsonObject body = (await plain.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(["generalPlans", "version"], body.Select(property => property.Key).Order(StringComparer.Ordinal));
        Assert.Equal(await plain.Content.ReadAsStringAsync(), await withQuery.Content.ReadAsStringAsync());
    }

    private sealed class UnreadableSettings : ISettingsReader
    {
        public SettingsSnapshot Current => SettingsSnapshot.Empty;

        public Task<SettingsSnapshot> GetAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("secret internals: the store is down");

        public Task<SettingsSnapshot> RefreshAsync(CancellationToken cancellationToken) => Task.FromResult(SettingsSnapshot.Empty);

        public IChangeToken GetChangeToken() => new CancellationChangeToken(CancellationToken.None);
    }

    [Fact]
    public async Task NashaWebNeverAnswersWhenTheSettingsCannotBeReadSoKestrelGivesItsOwnBare500()
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Services.Replace(ServiceDescriptor.Singleton<ISettingsReader>(new UnreadableSettings()));
            });
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using WebApplication app = built.Value;
        await app.StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };

        // NashaWeb has no exception handler: the throw reaches the server, which writes its bare 500 with no body and no cache header.
        // The test server rethrows it to the caller instead, so the answer itself cannot be read here.
        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("/api/public/site"));
        Assert.Contains("store is down", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFunctionsHostAnswersAFixed500WithATraceIdWhenTheSettingsCannotBeRead()
    {
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();
        PublicSiteApi api = new(new UnreadableSettings(), new TestOptionsMonitor<SiteOptions>(new SiteOptions()), TimeProvider.System, TestRateLimiter.New());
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
        await UnhandledFailure.WriteAsync(context, thrown, new Microsoft.Extensions.Logging.Testing.FakeLogger<PublicSiteApi>());

        context.Response.Body.Position = 0;
        string body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.Equal(500, context.Response.StatusCode);
        Assert.Contains("traceId", body, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no-store", context.Response.Headers.CacheControl.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFunctionsHostWritesCamelCaseJsonWithExactlyTheTwoFields()
    {
        FakeSettings settings = new();
        settings.Save(Plans);
        DefaultHttpContext context = new();
        context.RequestServices = new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddLogging().AddControllers().Services.BuildServiceProvider();
        context.Response.Body = new MemoryStream();

        IActionResult result = await new GetPublicSite(Api(settings)).Run(context.Request, None);
        await result.ExecuteResultAsync(new ActionContext(context, new Microsoft.AspNetCore.Routing.RouteData(), new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor()));

        context.Response.Body.Position = 0;
        JsonObject body = JsonNode.Parse(await new StreamReader(context.Response.Body).ReadToEndAsync())!.AsObject();
        Assert.Equal(["generalPlans", "version"], body.Select(property => property.Key).Order(StringComparer.Ordinal));
        Assert.Equal(Plans, (string?)body["generalPlans"]);
    }

    [Theory]
    [InlineData("HEAD")]
    [InlineData("OPTIONS")]
    [InlineData("POST")]
    public async Task OnlyGetIsAcceptedOnBothHosts(string method)
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"], builder => builder.WebHost.UseTestServer());
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using WebApplication app = built.Value;
        await app.StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };

        using HttpResponseMessage response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), "/api/public/site"));

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("public", response.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);

        // The Functions trigger lists GET alone, so the platform refuses the rest before our code runs.
        HttpTriggerAttribute trigger = typeof(GetPublicSite).GetMethod(nameof(GetPublicSite.Run))!.GetParameters().Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>()).OfType<HttpTriggerAttribute>().Single();
        Assert.DoesNotContain(method, trigger.Methods!, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void AnEmptyTextIsAcceptedOnSaveAndAnOverlongOneIsNot()
    {
        SettingDefinition setting = SettingsCatalog.All.Single(candidate => candidate.Key == "Nasha:General:GeneralPlans");

        Assert.True(SettingValidator.Validate(setting, JsonValue.Create(string.Empty), null).IsSuccess);
        Assert.True(SettingValidator.Validate(setting, JsonValue.Create(new string('x', 280)), null).IsSuccess);
        Assert.True(SettingValidator.Validate(setting, JsonValue.Create(new string('x', 281)), null).IsFailure);
        Assert.True(SettingValidator.Validate(setting, setting.Default, null).IsSuccess);
    }

    [Fact]
    public void TheRouteIsPublicInTheStaticWebAppConfigAheadOfTheNoStoreRuleWithNoCacheHeader()
    {
        JsonNode config = JsonNode.Parse(File.ReadAllText(NashaWeb.Helpers.SiteFiles.ResolveSiteRoot("../../Webs/NashaSite/public/staticwebapp.config.json")))!;
        List<(string Route, string? Cache, string? Methods)> routes = config["routes"]!.AsArray().Select(route => (Route: (string)route!["route"]!, Cache: (string?)route["headers"]?["Cache-Control"], Methods: route["methods"]?.ToJsonString())).ToList();

        int siteIdx = routes.FindIndex(route => route.Route == "/api/public/site");
        int apiIdx = routes.FindIndex(route => route.Route == "/api/*");

        Assert.True(siteIdx >= 0 && siteIdx < apiIdx, "the specific route must come before /api/*");
        Assert.Null(routes[siteIdx].Cache);
        Assert.Equal("[\"GET\"]", routes[siteIdx].Methods);
    }
}
