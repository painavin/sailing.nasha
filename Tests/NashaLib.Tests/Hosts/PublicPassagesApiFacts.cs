/*
 * Module Name
 *
 *      PublicPassagesApiFacts.cs
 *
 * Abstract
 *
 *      GET /api/public/passages (S3, S9): the exact public fields, rounding, an empty list before the first run, anonymous
 *      access and the cache header on success only on both hosts, no query input, and no way to reach the fixes.
 *      Made-up open-ocean positions only.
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
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Azure.Functions.Worker;
using NashaApi.Apis;
using NashaLib.Common;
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

    private static async Task<InMemoryPublicPassagesStore> StoreWithAsync()
    {
        var store = new InMemoryPublicPassagesStore();
        var passage = new PublicPassage(
            _t,
            _t.AddHours(2),
            18_520,
            [new PublicPoint(_t.AddMilliseconds(789), 1.123456789, -30.987654321), new PublicPoint(_t.AddHours(2).AddMilliseconds(999), 1.2, -30.9)]);
        await store.UpsertAsync(Vessels.Nasha, new PublicPassagesRecord([passage], _t.AddDays(-30), _t, _t.AddMinutes(5)), None);
        return store;
    }

    [Fact]
    public async Task TheStoredPassagesComeBackAsLinesWithRoundedPositionsAndWholeSecondTimes()
    {
        var response = (await new PublicPassagesApi(await StoreWithAsync()).GetAsync(None)).Value;

        var feature = Assert.Single(response.Features);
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
        var result = await new PublicPassagesApi(new InMemoryPublicPassagesStore()).GetAsync(None);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Features);
        Assert.Equal("FeatureCollection", result.Value.Type);
    }

    [Fact]
    public async Task TheJsonHasExactlyThePublicFieldsAtEveryLevel()
    {
        var response = (await new PublicPassagesApi(await StoreWithAsync()).GetAsync(None)).Value;

        var json = JsonSerializer.SerializeToNode(response, _web)!.AsObject();

        Assert.Equal(["features", "type"], json.Select(property => property.Key).Order(StringComparer.Ordinal));
        var feature = json["features"]![0]!.AsObject();
        Assert.Equal(["geometry", "id", "properties", "type"], feature.Select(property => property.Key).Order(StringComparer.Ordinal));
        Assert.Equal(["coordinates", "type"], feature["geometry"]!.AsObject().Select(property => property.Key).Order(StringComparer.Ordinal));
        Assert.Equal(["distanceNm", "endedAt", "startedAt", "times"], feature["properties"]!.AsObject().Select(property => property.Key).Order(StringComparer.Ordinal));
        var text = json.ToJsonString();
        foreach (var forbidden in new[] { "computedAt", "computedThrough", "since", "vessel", "source", "withheld", "latest" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ItCannotReadTheFixesBecauseItIsNeverGivenTheFixStore()
    {
        var parameters = typeof(PublicPassagesApi).GetConstructors().Single().GetParameters();

        Assert.Equal([typeof(IPublicPassagesStore)], parameters.Select(parameter => parameter.ParameterType));
        Assert.DoesNotContain(parameters, parameter => parameter.ParameterType.IsAssignableTo(typeof(IFixStore)));
    }

    [Fact]
    public async Task ARunningHostAnswersAnonymousCallersWithAnEmptyListAPublicCacheHeaderAndIgnoresTheQuery()
    {
        var built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder => builder.WebHost.UseTestServer());
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using var app = built.Value;
        await app.StartAsync();
        using var client = new HttpClient(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };

        using var plain = await client.GetAsync(Route);
        using var withQuery = await client.GetAsync($"{Route}?vessel=sim&from=2020-01-01&until=2030-01-01");

        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        Assert.Equal("public, max-age=300", plain.Headers.CacheControl?.ToString());
        var body = (await plain.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Empty(body["features"]!.AsArray());
        Assert.Equal(await plain.Content.ReadAsStringAsync(), await withQuery.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheFunctionsTriggerIsAnonymousOnTheSameRouteAndMarksTheAnswerPublic()
    {
        var run = typeof(NashaFn.Apis.Http.GetPublicPassages).GetMethod(nameof(NashaFn.Apis.Http.GetPublicPassages.Run))!;
        var trigger = run.GetParameters().Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>()).OfType<HttpTriggerAttribute>().Single();
        var context = new DefaultHttpContext();

        var result = await new NashaFn.Apis.Http.GetPublicPassages(new PublicPassagesApi(await StoreWithAsync())).Run(context.Request, None);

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
        var context = new DefaultHttpContext();

        var result = await new NashaFn.Apis.Http.GetPublicPassages(new PublicPassagesApi(new FailingStore())).Run(context.Request, None);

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
        var config = JsonNode.Parse(File.ReadAllText(SiteFiles.ResolveSiteRoot("../../Webs/NashaSite/public/staticwebapp.config.json")))!;
        var routes = config["routes"]!.AsArray().Select(route => (Route: (string)route!["route"]!, Cache: (string?)route["headers"]?["Cache-Control"])).ToList();

        var publicIdx = routes.FindIndex(route => route.Route == "/api/public/passages");
        var apiIdx = routes.FindIndex(route => route.Route == "/api/*");

        Assert.True(publicIdx >= 0 && publicIdx < apiIdx, "the specific route must come before /api/*");
        Assert.Equal(PublicPassagesApi.CacheControl, routes[publicIdx].Cache);
        Assert.Equal("no-store", routes[apiIdx].Cache);
    }
}
