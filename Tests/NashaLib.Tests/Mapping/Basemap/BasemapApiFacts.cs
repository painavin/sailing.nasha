/*
 * Module Name
 *
 *      BasemapApiFacts.cs
 *
 * Abstract
 *
 *      The basemap token: a read-only container SAS, cached and renewed on the injected clock, nothing signed in Local,
 *      a best-effort rate limit, and the same route and answers in NashaWeb and the NashaFn trigger. No Azure is reached:
 *      the user-delegation key comes from a fake service client with a made-up key.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaFn.Apis.Http;
using NashaLib.Common;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class BasemapApiFacts
{
    private static readonly DateTimeOffset _start = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeService : BlobServiceClient
    {
        public FakeService()
            : base(new Uri("https://svnashatest.blob.core.windows.net/"))
        {
        }

        // null means current.json is absent (404).
        public string? CurrentJson { get; set; }

        public int CurrentReads { get; set; }

        public List<(DateTimeOffset? Starts, DateTimeOffset Expires)> KeyRequests { get; } = [];

        public override BlobContainerClient GetBlobContainerClient(string blobContainerName) => new FakeContainer(this, blobContainerName);

        public override Task<Response<UserDelegationKey>> GetUserDelegationKeyAsync(
            DateTimeOffset? startsOn, DateTimeOffset expiresOn, CancellationToken cancellationToken = default)
        {
            KeyRequests.Add((startsOn, expiresOn));
            UserDelegationKey key = BlobsModelFactory.UserDelegationKey(
                "00000000-0000-0000-0000-000000000001",
                "00000000-0000-0000-0000-000000000002",
                startsOn ?? expiresOn,
                expiresOn,
                "b",
                "2024-11-04",
                Convert.ToBase64String(new byte[32]));
            return Task.FromResult(Response.FromValue(key, null!));
        }
    }

    private sealed class FakeContainer(FakeService owner, string name)
        : BlobContainerClient(new Uri($"https://svnashatest.blob.core.windows.net/{name}"))
    {
        public override BlobClient GetBlobClient(string blobName) => new FakeBlob(owner, Uri, blobName);
    }

    private sealed class FakeBlob(FakeService owner, Uri container, string name)
        : BlobClient(new Uri($"{container.AbsoluteUri.TrimEnd('/')}/{name}"))
    {
        public override Task<Response<BlobDownloadResult>> DownloadContentAsync(CancellationToken cancellationToken)
        {
            owner.CurrentReads++;
            if (owner.CurrentJson is not { } json)
            {
                throw new RequestFailedException(404, "missing", "BlobNotFound", null);
            }

            BlobDownloadResult result = BlobsModelFactory.BlobDownloadResult(BinaryData.FromString(json));
            return Task.FromResult(Response.FromValue(result, null!));
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, exception));
    }

    private static (BasemapApi Api, FakeService Service, FixedTimeProvider Clock) Make(
        NashaEnvironment environment = NashaEnvironment.Prod, BasemapTokenOptions? tokenOptions = null, CapturingLogger<BasemapApi>? logger = null, ISettingsStore? settingsStore = null,
        IOptionsMonitor<BasemapTokenOptions>? monitor = null, ISettingsReader? reader = null)
    {
        FakeService service = new();
        FixedTimeProvider clock = new(_start);
        BasemapApi api = new(
            new Lazy<BlobServiceClient>(service),
            monitor ?? new TestOptionsMonitor<BasemapTokenOptions>(tokenOptions ?? new BasemapTokenOptions()),
            Options.Create(new NashaOptions { Environment = environment }),
            reader ?? new SettingsReader(settingsStore ?? new InMemorySettingsStore(), clock),
            clock,
            TestRateLimiter.New(),
            logger ?? new CapturingLogger<BasemapApi>());
        return (api, service, clock);
    }

    // Decision #88: the owner's choice replaces current.json, which stays as the fallback for one release.
    [Fact]
    public async Task TheOwnersChosenFileWinsOverCurrentJsonAndAnEmptyChoiceFallsBackToIt()
    {
        InMemorySettingsStore store = new();
        (BasemapApi? api, FakeService? service, FixedTimeProvider _) = Make(settingsStore: store);
        service.CurrentJson = "{\"tiles\":\"tiles-20261101.pmtiles\"}";

        Assert.Equal("tiles-20261101.pmtiles", (await api.GetTokenAsync("203.0.113.9", CancellationToken.None)).Value.TilesFile);

        await store.UpdateAsync(Vessels.Nasha, SettingDocuments.IdOf("map"), body =>
        {
            body["values"] = new JsonObject { [SettingKeys.BasemapTilesFile] = "tiles-20261209.pmtiles" };
            return Result.Success();
        }, CancellationToken.None);
        (BasemapApi? chosen, FakeService? chosenService, FixedTimeProvider _) = Make(settingsStore: store);
        chosenService.CurrentJson = "{\"tiles\":\"tiles-20261101.pmtiles\"}";

        Assert.Equal("tiles-20261209.pmtiles", (await chosen.GetTokenAsync("203.0.113.9", CancellationToken.None)).Value.TilesFile);
        Assert.Equal(0, chosenService.CurrentReads);
    }

    [Fact]
    public async Task WarmUpSignsTheFirstTokenAndReadsCurrentSoTheFirstCallIsACacheHit()
    {
        (BasemapApi? api, FakeService? service, FixedTimeProvider _) = Make();
        service.CurrentJson = "{\"tiles\":\"tiles-20261209.pmtiles\"}";

        await api.WarmUpAsync(CancellationToken.None);
        Result<BasemapTokenResponse> first = await api.GetTokenAsync("203.0.113.9", CancellationToken.None);

        Assert.Equal("tiles-20261209.pmtiles", first.Value.TilesFile);
        Assert.Single(service.KeyRequests);
        Assert.Equal(1, service.CurrentReads);
    }

    [Fact]
    public async Task WarmUpInLocalDoesNothing()
    {
        (BasemapApi? api, FakeService? service, FixedTimeProvider _) = Make(NashaEnvironment.Local);

        await api.WarmUpAsync(CancellationToken.None);

        Assert.Empty(service.KeyRequests);
        Assert.Equal(0, service.CurrentReads);
    }

    [Fact]
    public async Task TheWarmUpServiceRunsOnceAndLogsAFailureAsAnErrorWithoutThrowing()
    {
        CapturingLogger<BasemapWarmUpService> logger = new();
        (BasemapApi? api, FakeService? service, FixedTimeProvider _) = Make();
        service.CurrentJson = "not json";
        using BasemapWarmUpService failing = new BasemapWarmUpService(api, logger);

        await failing.StartAsync(CancellationToken.None);
        await failing.ExecuteTask!;

        Assert.Equal(LogLevel.Error, Assert.Single(logger.Entries).Level);

        (BasemapApi? okApi, FakeService? okService, FixedTimeProvider _) = Make();
        using BasemapWarmUpService ok = new BasemapWarmUpService(okApi, new CapturingLogger<BasemapWarmUpService>());
        await ok.StartAsync(CancellationToken.None);
        await ok.ExecuteTask!;
        Assert.Single(okService.KeyRequests);
    }

    [Fact]
    public async Task TilesFileIsTheDefaultWhenCurrentIsAbsent()
    {
        (BasemapApi? api, FakeService _, FixedTimeProvider _) = Make();

        Assert.Equal("tiles.pmtiles", (await api.GetTokenAsync("a", CancellationToken.None)).Value.TilesFile);
    }

    [Fact]
    public async Task TilesFileFollowsCurrentAndIsCachedForFiveMinutesWhileTheTokenIsNotResigned()
    {
        (BasemapApi? api, FakeService? service, FixedTimeProvider? clock) = Make();
        service.CurrentJson = "{\"tiles\":\"tiles-20261209.pmtiles\"}";
        BasemapTokenResponse first = (await api.GetTokenAsync("a", CancellationToken.None)).Value;

        service.CurrentJson = "{\"tiles\":\"tiles-20261001.pmtiles\"}";
        clock.Now = _start.AddMinutes(4).AddSeconds(59);
        BasemapTokenResponse cached = (await api.GetTokenAsync("a", CancellationToken.None)).Value;
        clock.Now = _start.AddMinutes(5);
        BasemapTokenResponse rolledBack = (await api.GetTokenAsync("a", CancellationToken.None)).Value;

        Assert.Equal("tiles-20261209.pmtiles", first.TilesFile);
        Assert.Equal("tiles-20261209.pmtiles", cached.TilesFile);
        Assert.Equal("tiles-20261001.pmtiles", rolledBack.TilesFile);
        Assert.Equal(first.Token, rolledBack.Token);
        Assert.Single(service.KeyRequests);
        Assert.Equal(2, service.CurrentReads);
    }

    [Fact]
    public async Task AClockJumpBackwardsRereadsCurrent()
    {
        (BasemapApi? api, FakeService? service, FixedTimeProvider? clock) = Make();
        await api.GetTokenAsync("a", CancellationToken.None);

        clock.Now = _start.AddHours(-1);
        await api.GetTokenAsync("a", CancellationToken.None);

        Assert.Equal(2, service.CurrentReads);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"tiles\":3}")]
    [InlineData("{\"tiles\":\"\"}")]
    [InlineData("{\"tiles\":\"tiles.pmtiles.bak\"}")]
    [InlineData("{\"tiles\":\"../tiles.pmtiles\"}")]
    [InlineData("{\"tiles\":\"a/b.pmtiles\"}")]
    [InlineData("{\"tiles\":\"a\\\\b.pmtiles\"}")]
    [InlineData("{\"tiles\":\"a..b.pmtiles\"}")]
    [InlineData("{\"tiles\":\"x y.pmtiles\"}")]
    [InlineData("{\"tiles\":\".pmtiles\"}")]
    public async Task APresentButInvalidCurrentIsLoggedAndRefusedNeverFallenBackFrom(string json)
    {
        CapturingLogger<BasemapApi> logger = new();
        (BasemapApi? api, FakeService? service, FixedTimeProvider _) = Make(logger: logger);
        service.CurrentJson = json;

        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() => api.GetTokenAsync("a", CancellationToken.None));

        Assert.Contains("current.json", failure.Message, StringComparison.Ordinal);
        Assert.Equal(LogLevel.Error, Assert.Single(logger.Entries).Level);
        Assert.Empty(service.KeyRequests);
    }

    [Theory]
    [InlineData("tiles.pmtiles")]
    [InlineData("tiles-20261209.pmtiles")]
    [InlineData("Tiles_v2.1.pmtiles")]
    public async Task PlainDatedNamesAreAccepted(string name)
    {
        (BasemapApi? api, FakeService? service, FixedTimeProvider _) = Make();
        service.CurrentJson = $"{{\"tiles\":\"{name}\"}}";

        Assert.Equal(name, (await api.GetTokenAsync("a", CancellationToken.None)).Value.TilesFile);
    }

    [Fact]
    public async Task LocalTouchesNoBlobAndAnswersTheDefaultTilesFile()
    {
        (BasemapApi? api, FakeService? service, FixedTimeProvider _) = Make(NashaEnvironment.Local);
        service.CurrentJson = "{\"tiles\":\"tiles-20261209.pmtiles\"}";

        Result<BasemapTokenResponse> result = await api.GetTokenAsync(null, CancellationToken.None);

        Assert.Equal("tiles.pmtiles", result.Value.TilesFile);
        Assert.Equal(0, service.CurrentReads);
    }

    private static System.Collections.Specialized.NameValueCollection Query(string token) => HttpUtility.ParseQueryString(token);

    [Fact]
    public async Task TheTokenIsAReadOnlyContainerSasForTheBasemapContainer()
    {
        (BasemapApi? api, FakeService? service, FixedTimeProvider _) = Make();

        Result<BasemapTokenResponse> result = await api.GetTokenAsync("203.0.113.9", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("https://svnashatest.blob.core.windows.net/basemap", result.Value.BaseUrl);
        NameValueCollection query = Query(result.Value.Token);
        Assert.Equal("c", query["sr"]);
        Assert.Equal("r", query["sp"]);
        Assert.Equal("https", query["spr"]);
        Assert.False(string.IsNullOrEmpty(query["sig"]));
        Assert.Equal(_start.AddHours(1), result.Value.ExpiresAt);
        Assert.Equal(_start.AddMinutes(-5), DateTimeOffset.Parse(query["st"]!, null, System.Globalization.DateTimeStyles.AssumeUniversal));
        Assert.Equal(_start.AddHours(1), DateTimeOffset.Parse(query["se"]!, null, System.Globalization.DateTimeStyles.AssumeUniversal));
        Assert.Equal((_start.AddMinutes(-5), _start.AddHours(1)), Assert.Single(service.KeyRequests));
    }

    [Fact]
    public async Task TheTokenNeverGrantsWriteListDeleteOrCreateAndCarriesNoOtherScope()
    {
        (BasemapApi? api, FakeService _, FixedTimeProvider _) = Make();

        string token = (await api.GetTokenAsync("203.0.113.9", CancellationToken.None)).Value.Token;

        NameValueCollection query = Query(token);
        foreach (char forbidden in "wldacxtfmeoip")
        {
            Assert.DoesNotContain(forbidden, query["sp"]!);
        }

        // No IP range, no blob scope and no response-header overrides: only the container, the dates and the key's identity.
        Assert.Null(query["sip"]);
        Assert.Null(query["rscd"]);
        Assert.Null(query["rsct"]);
        Assert.Null(query["sdd"]);
        Assert.Null(query["si"]);
        Assert.DoesNotContain("svnashatest", token, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheTokenIsReusedUntilLessThanTheMarginRemainsThenRenewed()
    {
        (BasemapApi? api, FakeService? service, FixedTimeProvider? clock) = Make();

        BasemapTokenResponse first = (await api.GetTokenAsync("a", CancellationToken.None)).Value;
        clock.Now = _start.AddMinutes(44);
        BasemapTokenResponse reused = (await api.GetTokenAsync("a", CancellationToken.None)).Value;
        clock.Now = _start.AddMinutes(45);
        BasemapTokenResponse onTheMargin = (await api.GetTokenAsync("a", CancellationToken.None)).Value;
        clock.Now = _start.AddMinutes(46);
        BasemapTokenResponse renewed = (await api.GetTokenAsync("a", CancellationToken.None)).Value;

        Assert.Equal(first, reused);
        Assert.Equal(first, onTheMargin);
        Assert.NotEqual(first.Token, renewed.Token);
        Assert.Equal(_start.AddMinutes(46).AddHours(1), renewed.ExpiresAt);
        Assert.Equal(2, service.KeyRequests.Count);
    }

    [Fact]
    public async Task AClockJumpBackwardsKeepsTheCachedTokenAndAJumpPastExpiryRenews()
    {
        (BasemapApi? api, FakeService? service, FixedTimeProvider? clock) = Make();
        BasemapTokenResponse first = (await api.GetTokenAsync("a", CancellationToken.None)).Value;

        clock.Now = _start.AddHours(-3);
        BasemapTokenResponse back = (await api.GetTokenAsync("a", CancellationToken.None)).Value;
        clock.Now = _start.AddHours(5);
        BasemapTokenResponse late = (await api.GetTokenAsync("a", CancellationToken.None)).Value;

        Assert.Equal(first, back);
        Assert.NotEqual(first.Token, late.Token);
        Assert.Equal(2, service.KeyRequests.Count);
    }

    [Fact]
    public async Task ConcurrentCallsShareOneKeyRequest()
    {
        (BasemapApi? api, FakeService? service, FixedTimeProvider _) = Make();

        Result<BasemapTokenResponse>[] results = await Task.WhenAll(Enumerable.Range(0, 20).Select(callIdx => api.GetTokenAsync($"10.0.0.{callIdx}", CancellationToken.None)));

        Assert.All(results, result => Assert.True(result.IsSuccess));
        Assert.Single(service.KeyRequests);
        Assert.Single(results.Select(result => result.Value.Token).Distinct());
    }

    [Fact]
    public async Task LocalReturnsTheSameOriginPathWithAnEmptyTokenAndTouchesNoKey()
    {
        (BasemapApi? api, FakeService? service, FixedTimeProvider _) = Make(NashaEnvironment.Local);

        Result<BasemapTokenResponse> result = await api.GetTokenAsync(null, CancellationToken.None);

        Assert.Equal(new BasemapTokenResponse("/basemap", string.Empty, _start.AddHours(1), "tiles.pmtiles"), result.Value);
        Assert.Empty(service.KeyRequests);
    }

    [Fact]
    public async Task TheLifetimeAndContainerComeFromOptions()
    {
        (BasemapApi? api, FakeService _, FixedTimeProvider _) = Make(tokenOptions: new BasemapTokenOptions { ContainerName = "maps", TokenLifetimeMinutes = 30, RenewalMarginMinutes = 5 });

        BasemapTokenResponse result = (await api.GetTokenAsync("a", CancellationToken.None)).Value;

        Assert.EndsWith("/maps", result.BaseUrl, StringComparison.Ordinal);
        Assert.Equal(_start.AddMinutes(30), result.ExpiresAt);
    }

    [Fact]
    public async Task OneCallerOverTheLimitIsRateLimitedAndOthersAreNot()
    {
        (BasemapApi? api, FakeService _, FixedTimeProvider? clock) = Make(tokenOptions: new BasemapTokenOptions { RateLimitPerMinute = 3 });

        for (int callIdx = 0; callIdx < 3; callIdx++)
        {
            Assert.True((await api.GetTokenAsync("198.51.100.1", CancellationToken.None)).IsSuccess);
        }

        Result<BasemapTokenResponse> refused = await api.GetTokenAsync("198.51.100.1", CancellationToken.None);
        Result<BasemapTokenResponse> other = await api.GetTokenAsync("198.51.100.2", CancellationToken.None);
        clock.Now = _start.AddSeconds(61);
        Result<BasemapTokenResponse> afterWindow = await api.GetTokenAsync("198.51.100.1", CancellationToken.None);

        Assert.Equal(ErrorKind.RateLimited, refused.Error!.Kind);
        Assert.Equal("Too many map token requests; try again in a minute.", refused.Error.Message);
        Assert.True(other.IsSuccess);
        Assert.True(afterWindow.IsSuccess);
    }

    [Fact]
    public async Task CallersWithNoAddressShareOneBucketAndAFloodDoesNotRefuseTheNextVisitor()
    {
        (BasemapApi? api, FakeService _, FixedTimeProvider _) = Make(tokenOptions: new BasemapTokenOptions { RateLimitPerMinute = 2 });

        Assert.True((await api.GetTokenAsync(null, CancellationToken.None)).IsSuccess);
        Assert.True((await api.GetTokenAsync("", CancellationToken.None)).IsSuccess);
        Assert.True((await api.GetTokenAsync(null, CancellationToken.None)).IsFailure);

        (BasemapApi? flooded, FakeService _, FixedTimeProvider _) = Make();
        for (int callerIdx = 0; callerIdx < new RateLimiterOptions().MaxTrackedClients + 50; callerIdx++)
        {
            await flooded.GetTokenAsync($"caller-{callerIdx}", CancellationToken.None);
        }

        Assert.True((await flooded.GetTokenAsync("one-more", CancellationToken.None)).IsSuccess);
    }

    [Fact]
    public void RateLimitedIsA429Problem()
    {
        ProblemDetails problem = ApiProblems.ToProblemDetails(Error.RateLimited("slow down"), signedIn: false);

        Assert.Equal(429, problem.Status);
        Assert.Equal("slow down", problem.Detail);
    }

    [Theory]
    [InlineData("basemap", 60, 15, 60, true)]
    [InlineData("Basemap", 60, 15, 60, false)]
    [InlineData("ab", 60, 15, 60, false)]
    [InlineData("basemap", 4, 1, 60, false)]
    [InlineData("basemap", 60, 60, 60, false)]
    [InlineData("basemap", 60, 0, 60, false)]
    [InlineData("basemap", 60, 59, 60, true)]
    [InlineData("basemap", 60, 15, 0, false)]
    public void OptionsAreValidatedAtStartup(string container, int lifetime, int margin, int perMinute, bool valid)
    {
        BasemapTokenOptions options = new()
        {
            ContainerName = container,
            TokenLifetimeMinutes = lifetime,
            RenewalMarginMinutes = margin,
            RateLimitPerMinute = perMinute,
        };

        Assert.Equal(valid, new BasemapTokenOptionsValidator().Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("203.0.113.9", "203.0.113.9")]
    [InlineData("203.0.113.9:51234", "203.0.113.9")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("[2001:db8::1]:443", "2001:db8::1")]
    [InlineData("not an address", null)]
    [InlineData("", null)]
    public void TheForwardedAddressIsNormalised(string value, string? expected) =>
        Assert.Equal(expected, ClientAddress.Normalise(value));

    [Fact]
    public void TheLastForwardedEntryIsTheCallerAndAJunkHeaderFallsBackToTheSocket()
    {
        DefaultHttpContext context = new();
        context.Request.Headers[ClientAddress.ForwardedFor] = "10.0.0.1, 203.0.113.9";
        Assert.Equal("203.0.113.9", ClientAddress.From(context.Request));

        DefaultHttpContext junk = new();
        junk.Request.Headers[ClientAddress.ForwardedFor] = "junk";
        junk.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.7");
        Assert.Equal("192.0.2.7", ClientAddress.From(junk.Request));
    }

    [Fact]
    public async Task NashaWebAnswersAnonymouslyWithNoStoreAndTheSameShapeAsTheTrigger()
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder => builder.WebHost.UseTestServer());
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using WebApplication app = built.Value;
        await app.StartAsync();
        using HttpClient client = new HttpClient(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };

        using HttpResponseMessage response = await client.GetAsync("/api/" + BasemapApi.Route);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(["baseUrl", "expiresAt", "tilesFile", "token"], body.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal("/basemap", body.GetProperty("baseUrl").GetString());
        Assert.Equal(string.Empty, body.GetProperty("token").GetString());
    }

    [Fact]
    public void TheTriggerIsAnonymousGetOnTheSameRouteAsNashaWeb()
    {
        MethodInfo run = typeof(GetBasemapToken).GetMethod(nameof(GetBasemapToken.Run))!;
        HttpTriggerAttribute trigger = run.GetParameters().Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>()).OfType<HttpTriggerAttribute>().Single();

        Assert.Equal(BasemapApi.Route, trigger.Route);
        Assert.Equal(AuthorizationLevel.Anonymous, trigger.AuthLevel);
        Assert.Equal(["get"], trigger.Methods!);
        Assert.Equal(nameof(GetBasemapToken), run.GetCustomAttribute<FunctionAttribute>()!.Name);
    }

    [Fact]
    public async Task TheTriggerAnswers200ThenA429ProblemWhenTheCallerIsOverTheLimit()
    {
        (BasemapApi? api, FakeService _, FixedTimeProvider _) = Make(tokenOptions: new BasemapTokenOptions { RateLimitPerMinute = 1 });
        GetBasemapToken trigger = new(api);

        (IActionResult Result, HttpContext Context) first = await RunTriggerAsync(trigger);
        (IActionResult Result, HttpContext Context) second = await RunTriggerAsync(trigger);

        Assert.Equal(200, Assert.IsType<OkObjectResult>(first.Result).StatusCode);
        Assert.Equal(429, Assert.IsType<ObjectResult>(second.Result).StatusCode);
        Assert.Equal("no-store", first.Context.Response.Headers.CacheControl.ToString());
    }

    // Stored token settings (read through IOptionsMonitor, so no restart): lifetime, renewal margin and the per-address limit.
    [Fact]
    public async Task AStoredTokenLifetimeSetsWhenTheNextTokenExpires()
    {
        using SettingsProcess process = new SettingsProcess();
        (BasemapApi? api, FakeService _, FixedTimeProvider _) = Make(monitor: process.Monitor<BasemapTokenOptions>(), reader: process.Reader);
        Assert.Equal(_start.AddMinutes(60), (await api.GetTokenAsync("a", CancellationToken.None)).Value.ExpiresAt);

        await process.SaveAsync("Nasha:Basemap:TokenLifetimeMinutes", System.Text.Json.Nodes.JsonValue.Create(90)!);
        (BasemapApi? renewed, FakeService _, FixedTimeProvider _) = Make(monitor: process.Monitor<BasemapTokenOptions>(), reader: process.Reader);

        Assert.Equal(_start.AddMinutes(90), (await renewed.GetTokenAsync("a", CancellationToken.None)).Value.ExpiresAt);
    }

    [Fact]
    public async Task AStoredRenewalMarginMakesTheCachedTokenRenewEarlier()
    {
        using SettingsProcess process = new SettingsProcess();
        (BasemapApi? api, FakeService? service, FixedTimeProvider? clock) = Make(monitor: process.Monitor<BasemapTokenOptions>(), reader: process.Reader);
        await api.GetTokenAsync("a", CancellationToken.None);
        clock.Now = _start.AddMinutes(40);
        await api.GetTokenAsync("a", CancellationToken.None);
        Assert.Single(service.KeyRequests);

        await process.SaveAsync("Nasha:Basemap:RenewalMarginMinutes", System.Text.Json.Nodes.JsonValue.Create(30)!);
        await api.GetTokenAsync("a", CancellationToken.None);

        Assert.Equal(2, service.KeyRequests.Count);
    }

    [Fact]
    public async Task AStoredRateLimitChangesHowManyCallsOneAddressMakes()
    {
        using SettingsProcess process = new SettingsProcess();
        (BasemapApi? api, FakeService _, FixedTimeProvider _) = Make(monitor: process.Monitor<BasemapTokenOptions>(), reader: process.Reader);
        await process.SaveAsync("Nasha:Basemap:RateLimitPerMinute", System.Text.Json.Nodes.JsonValue.Create(5)!);

        for (int callIdx = 0; callIdx < 5; callIdx++)
        {
            Assert.True((await api.GetTokenAsync("a", CancellationToken.None)).IsSuccess);
        }

        Assert.Equal(ErrorKind.RateLimited, (await api.GetTokenAsync("a", CancellationToken.None)).Error!.Kind);
    }

    private static async Task<(IActionResult Result, HttpContext Context)> RunTriggerAsync(GetBasemapToken trigger)
    {
        DefaultHttpContext context = new();
        context.Request.Headers[ClientAddress.ForwardedFor] = "203.0.113.50";
        return (await trigger.Run(context.Request, CancellationToken.None), context);
    }
}
