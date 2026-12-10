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
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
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
using Microsoft.Extensions.Options;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaFn.Apis.Http;
using NashaLib.Common;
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

        public List<(DateTimeOffset? Starts, DateTimeOffset Expires)> KeyRequests { get; } = [];

        public override Task<Response<UserDelegationKey>> GetUserDelegationKeyAsync(
            DateTimeOffset? startsOn, DateTimeOffset expiresOn, CancellationToken cancellationToken = default)
        {
            KeyRequests.Add((startsOn, expiresOn));
            var key = BlobsModelFactory.UserDelegationKey(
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

    private static (BasemapApi Api, FakeService Service, FixedTimeProvider Clock) Make(
        NashaEnvironment environment = NashaEnvironment.Prod, BasemapTokenOptions? tokenOptions = null)
    {
        var service = new FakeService();
        var clock = new FixedTimeProvider(_start);
        var api = new BasemapApi(
            new Lazy<BlobServiceClient>(service),
            Options.Create(tokenOptions ?? new BasemapTokenOptions()),
            Options.Create(new NashaOptions { Environment = environment }),
            clock);
        return (api, service, clock);
    }

    private static System.Collections.Specialized.NameValueCollection Query(string token) => HttpUtility.ParseQueryString(token);

    [Fact]
    public async Task TheTokenIsAReadOnlyContainerSasForTheBasemapContainer()
    {
        var (api, service, _) = Make();

        var result = await api.GetTokenAsync("203.0.113.9", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("https://svnashatest.blob.core.windows.net/basemap", result.Value.BaseUrl);
        var query = Query(result.Value.Token);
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
        var (api, _, _) = Make();

        var token = (await api.GetTokenAsync("203.0.113.9", CancellationToken.None)).Value.Token;

        var query = Query(token);
        foreach (var forbidden in "wldacxtfmeoip")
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
        var (api, service, clock) = Make();

        var first = (await api.GetTokenAsync("a", CancellationToken.None)).Value;
        clock.Now = _start.AddMinutes(44);
        var reused = (await api.GetTokenAsync("a", CancellationToken.None)).Value;
        clock.Now = _start.AddMinutes(45);
        var onTheMargin = (await api.GetTokenAsync("a", CancellationToken.None)).Value;
        clock.Now = _start.AddMinutes(46);
        var renewed = (await api.GetTokenAsync("a", CancellationToken.None)).Value;

        Assert.Equal(first, reused);
        Assert.Equal(first, onTheMargin);
        Assert.NotEqual(first.Token, renewed.Token);
        Assert.Equal(_start.AddMinutes(46).AddHours(1), renewed.ExpiresAt);
        Assert.Equal(2, service.KeyRequests.Count);
    }

    [Fact]
    public async Task AClockJumpBackwardsKeepsTheCachedTokenAndAJumpPastExpiryRenews()
    {
        var (api, service, clock) = Make();
        var first = (await api.GetTokenAsync("a", CancellationToken.None)).Value;

        clock.Now = _start.AddHours(-3);
        var back = (await api.GetTokenAsync("a", CancellationToken.None)).Value;
        clock.Now = _start.AddHours(5);
        var late = (await api.GetTokenAsync("a", CancellationToken.None)).Value;

        Assert.Equal(first, back);
        Assert.NotEqual(first.Token, late.Token);
        Assert.Equal(2, service.KeyRequests.Count);
    }

    [Fact]
    public async Task ConcurrentCallsShareOneKeyRequest()
    {
        var (api, service, _) = Make();

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(callIdx => api.GetTokenAsync($"10.0.0.{callIdx}", CancellationToken.None)));

        Assert.All(results, result => Assert.True(result.IsSuccess));
        Assert.Single(service.KeyRequests);
        Assert.Single(results.Select(result => result.Value.Token).Distinct());
    }

    [Fact]
    public async Task LocalReturnsTheSameOriginPathWithAnEmptyTokenAndTouchesNoKey()
    {
        var (api, service, _) = Make(NashaEnvironment.Local);

        var result = await api.GetTokenAsync(null, CancellationToken.None);

        Assert.Equal(new BasemapTokenResponse("/basemap", string.Empty, _start.AddHours(1)), result.Value);
        Assert.Empty(service.KeyRequests);
    }

    [Fact]
    public async Task TheLifetimeAndContainerComeFromOptions()
    {
        var (api, _, _) = Make(tokenOptions: new BasemapTokenOptions { ContainerName = "maps", TokenLifetimeMinutes = 30, RenewalMarginMinutes = 5 });

        var result = (await api.GetTokenAsync("a", CancellationToken.None)).Value;

        Assert.EndsWith("/maps", result.BaseUrl, StringComparison.Ordinal);
        Assert.Equal(_start.AddMinutes(30), result.ExpiresAt);
    }

    [Fact]
    public async Task OneCallerOverTheLimitIsRateLimitedAndOthersAreNot()
    {
        var (api, _, clock) = Make(tokenOptions: new BasemapTokenOptions { RateLimitPerMinute = 3 });

        for (var callIdx = 0; callIdx < 3; callIdx++)
        {
            Assert.True((await api.GetTokenAsync("198.51.100.1", CancellationToken.None)).IsSuccess);
        }

        var refused = await api.GetTokenAsync("198.51.100.1", CancellationToken.None);
        var other = await api.GetTokenAsync("198.51.100.2", CancellationToken.None);
        clock.Now = _start.AddSeconds(61);
        var afterWindow = await api.GetTokenAsync("198.51.100.1", CancellationToken.None);

        Assert.Equal(ErrorKind.RateLimited, refused.Error!.Kind);
        Assert.True(other.IsSuccess);
        Assert.True(afterWindow.IsSuccess);
    }

    [Fact]
    public async Task CallersWithNoAddressShareOneBucketAndTheTableIsBounded()
    {
        var (api, _, _) = Make(tokenOptions: new BasemapTokenOptions { RateLimitPerMinute = 2 });

        Assert.True((await api.GetTokenAsync(null, CancellationToken.None)).IsSuccess);
        Assert.True((await api.GetTokenAsync("", CancellationToken.None)).IsSuccess);
        Assert.True((await api.GetTokenAsync(null, CancellationToken.None)).IsFailure);

        var (flooded, _, _) = Make();
        for (var callerIdx = 0; callerIdx < BasemapApi.MaxTrackedCallers; callerIdx++)
        {
            await flooded.GetTokenAsync($"caller-{callerIdx}", CancellationToken.None);
        }

        Assert.Equal(ErrorKind.RateLimited, (await flooded.GetTokenAsync("one-more", CancellationToken.None)).Error!.Kind);
    }

    [Fact]
    public void RateLimitedIsA429Problem()
    {
        var problem = ApiProblems.ToProblemDetails(Error.RateLimited("slow down"), signedIn: false);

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
        var options = new BasemapTokenOptions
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
    public void TheFirstForwardedEntryIsTheCallerAndAJunkHeaderFallsBackToTheSocket()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[ClientAddress.ForwardedFor] = "203.0.113.9, 10.0.0.1";
        Assert.Equal("203.0.113.9", ClientAddress.From(context.Request));

        var junk = new DefaultHttpContext();
        junk.Request.Headers[ClientAddress.ForwardedFor] = "junk";
        junk.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.7");
        Assert.Equal("192.0.2.7", ClientAddress.From(junk.Request));
    }

    [Fact]
    public async Task NashaWebAnswersAnonymouslyWithNoStoreAndTheSameShapeAsTheTrigger()
    {
        var built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder => builder.WebHost.UseTestServer());
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using var app = built.Value;
        await app.StartAsync();
        using var client = new HttpClient(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };

        using var response = await client.GetAsync("/api/" + BasemapApi.Route);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(["baseUrl", "expiresAt", "token"], body.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal("/basemap", body.GetProperty("baseUrl").GetString());
        Assert.Equal(string.Empty, body.GetProperty("token").GetString());
    }

    [Fact]
    public void TheTriggerIsAnonymousGetOnTheSameRouteAsNashaWeb()
    {
        var run = typeof(GetBasemapToken).GetMethod(nameof(GetBasemapToken.Run))!;
        var trigger = run.GetParameters().Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>()).OfType<HttpTriggerAttribute>().Single();

        Assert.Equal(BasemapApi.Route, trigger.Route);
        Assert.Equal(AuthorizationLevel.Anonymous, trigger.AuthLevel);
        Assert.Equal(["get"], trigger.Methods!);
        Assert.Equal(nameof(GetBasemapToken), run.GetCustomAttribute<FunctionAttribute>()!.Name);
    }

    [Fact]
    public async Task TheTriggerAnswers200ThenA429ProblemWhenTheCallerIsOverTheLimit()
    {
        var (api, _, _) = Make(tokenOptions: new BasemapTokenOptions { RateLimitPerMinute = 1 });
        var trigger = new GetBasemapToken(api);

        var first = await RunTriggerAsync(trigger);
        var second = await RunTriggerAsync(trigger);

        Assert.Equal(200, Assert.IsType<OkObjectResult>(first.Result).StatusCode);
        Assert.Equal(429, Assert.IsType<ObjectResult>(second.Result).StatusCode);
        Assert.Equal("no-store", first.Context.Response.Headers.CacheControl.ToString());
    }

    private static async Task<(IActionResult Result, HttpContext Context)> RunTriggerAsync(GetBasemapToken trigger)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[ClientAddress.ForwardedFor] = "203.0.113.50";
        return (await trigger.Run(context.Request, CancellationToken.None), context);
    }
}
