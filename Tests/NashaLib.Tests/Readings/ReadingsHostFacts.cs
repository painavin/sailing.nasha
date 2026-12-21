/*
 * Module Name
 *
 *      ReadingsHostFacts.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 4
 *      docs/architecture/readings/readings.md section 5
 *
 * Abstract
 *
 *      The five routes on a running NashaWeb: the status of every route for
 *      every caller as literal expectations, the cache header per role, and
 *      the public body holding no feed. The NashaFn triggers are checked
 *      against the same route constants.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Azure.Functions.Worker;
using NashaApi.Apis;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public sealed class ReadingsHostFacts
{
    private const string Series =
        "/api/vessels/nasha/readings/series/m-aaaaaaaa";

    private static async Task<WebApplication> StartAsync()
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
            ],
            builder => builder.WebHost.UseTestServer()
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return built.Value;
    }

    private static async Task<string?> SignInAsync(
        HttpClient client,
        string? user
    )
    {
        if (user is null)
        {
            return null;
        }

        using HttpResponseMessage response = await client.GetAsync(
            $"/.auth/login/dev?user={user}"
        );
        return response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        string? cookie,
        HttpMethod method,
        string url,
        string? json = null
    )
    {
        using HttpRequestMessage request = new(method, url);
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        if (json is not null)
        {
            request.Content = new StringContent(
                json,
                Encoding.UTF8,
                "application/json"
            );
        }

        return await client.SendAsync(request);
    }

    private const string SeriesBody =
        "{\"name\":\"Port engine hours\",\"unit\":\"h\",\"audience\":\"Public\",\"kind\":\"Counter\",\"feed\":{\"path\":\"propulsion.port.runTime\",\"scale\":1,\"offset\":0}}";

    private static string ReadingBody(double value, int secondsAgo) =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{{\"value\":{value},\"at\":\"{DateTimeOffset.UtcNow.AddSeconds(-secondsAgo):O}\"}}"
        );

    [Theory]
    [InlineData(null, 401, 401, 401, 401)]
    [InlineData("public", 403, 403, 403, 403)]
    [InlineData("lookout", 403, 403, 403, 403)]
    [InlineData("crew", 403, 403, 403, 403)]
    [InlineData("editor", 403, 200, 200, 403)]
    [InlineData("owner", 200, 200, 200, 204)]
    public async Task EveryRouteAnswersEachCallerAsTheRoleListSays(
        string? user,
        int putSeries,
        int postReading,
        int putLatest,
        int deleteSeries
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };
        string? owner = await SignInAsync(client, "owner");
        using (
            await SendAsync(client, owner, HttpMethod.Put, Series, SeriesBody)
        ) { }
        string? cookie = await SignInAsync(client, user);

        using HttpResponseMessage put = await SendAsync(
            client,
            cookie,
            HttpMethod.Put,
            Series,
            SeriesBody
        );
        using HttpResponseMessage post = await SendAsync(
            client,
            cookie,
            HttpMethod.Post,
            Series + "/readings",
            ReadingBody(412, 100)
        );
        using HttpResponseMessage latest = await SendAsync(
            client,
            cookie,
            HttpMethod.Put,
            Series + "/latest",
            "{\"value\":411}"
        );
        using HttpResponseMessage delete = await SendAsync(
            client,
            cookie,
            HttpMethod.Delete,
            Series
        );

        Assert.Equal(putSeries, (int)put.StatusCode);
        Assert.Equal(postReading, (int)post.StatusCode);
        Assert.Equal(putLatest, (int)latest.StatusCode);
        Assert.Equal(deleteSeries, (int)delete.StatusCode);
    }

    [Theory]
    [InlineData(null, true, false)]
    [InlineData("public", false, false)]
    [InlineData("lookout", false, true)]
    [InlineData("crew", false, true)]
    [InlineData("editor", false, true)]
    [InlineData("owner", false, true)]
    public async Task TheGetAnswersByRoleWithTheCacheHeaderAndBodyOfEach(
        string? user,
        bool publicCache,
        bool sawFeed
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };
        string? owner = await SignInAsync(client, "owner");
        using (
            await SendAsync(client, owner, HttpMethod.Put, Series, SeriesBody)
        ) { }
        using (
            await SendAsync(
                client,
                owner,
                HttpMethod.Post,
                Series + "/readings",
                ReadingBody(412, 100)
            )
        ) { }

        using HttpResponseMessage response = await SendAsync(
            client,
            await SignInAsync(client, user),
            HttpMethod.Get,
            "/api/readings"
        );
        string text = await response.Content.ReadAsStringAsync();
        JsonObject series = (
            JsonNode.Parse(text)!["series"]!.AsArray().Single()!.AsObject()
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        CacheControlHeaderValue cache = response.Headers.CacheControl!;
        Assert.Equal(publicCache, cache.Public);
        Assert.Equal(!publicCache, cache.NoStore);
        Assert.Equal(!publicCache, cache.Private);
        Assert.Equal(
            publicCache ? TimeSpan.FromSeconds(60) : null,
            cache.MaxAge
        );
        Assert.Equal(412, (double)series["value"]!);
        Assert.Equal(sawFeed, series.ContainsKey("feed"));
        Assert.Equal(
            sawFeed,
            text.Contains("propulsion", StringComparison.Ordinal)
        );
        Assert.DoesNotContain("history", text);
    }

    [Fact]
    public async Task ABodyThatIsNotJsonIsRefusedAfterTheRoleCheckNotBefore()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };

        using HttpResponseMessage anonymous = await SendAsync(
            client,
            null,
            HttpMethod.Put,
            Series,
            "not json"
        );
        using HttpResponseMessage owner = await SendAsync(
            client,
            await SignInAsync(client, "owner"),
            HttpMethod.Put,
            Series,
            "not json"
        );

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, owner.StatusCode);
    }

    [Fact]
    public async Task ALowerReadingNeedsConfirmationOverHttp()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };
        string? owner = await SignInAsync(client, "owner");
        using (
            await SendAsync(client, owner, HttpMethod.Put, Series, SeriesBody)
        ) { }
        using (
            await SendAsync(
                client,
                owner,
                HttpMethod.Post,
                Series + "/readings",
                ReadingBody(412, 100)
            )
        ) { }

        using HttpResponseMessage lower = await SendAsync(
            client,
            owner,
            HttpMethod.Post,
            Series + "/readings",
            ReadingBody(10, 10)
        );
        JsonObject problem = JsonNode
            .Parse(await lower.Content.ReadAsStringAsync())!
            .AsObject();

        Assert.Equal(HttpStatusCode.BadRequest, lower.StatusCode);
        Assert.NotNull(problem["errors"]!["acceptLower"]);
    }

    [Fact]
    public void TheFunctionsTriggersAreAnonymousOnTheSameRouteConstants()
    {
        (string Name, string Route, string Method)[] expected =
        [
            (
                nameof(NashaFn.Apis.Http.GetReadings),
                ReadingsRoutes.Readings,
                "get"
            ),
            (
                nameof(NashaFn.Apis.Http.SaveReadingSeries),
                ReadingsRoutes.Series,
                "put"
            ),
            (
                nameof(NashaFn.Apis.Http.DeleteReadingSeries),
                ReadingsRoutes.Series,
                "delete"
            ),
            (
                nameof(NashaFn.Apis.Http.AddReading),
                ReadingsRoutes.SeriesReadings,
                "post"
            ),
            (
                nameof(NashaFn.Apis.Http.CorrectLatestReading),
                ReadingsRoutes.SeriesLatest,
                "put"
            ),
        ];

        foreach ((string name, string route, string method) in expected)
        {
            Type type = typeof(NashaFn.Apis.Http.GetReadings)
                .Assembly.GetTypes()
                .Single(candidate => candidate.Name == name);
            HttpTriggerAttribute trigger = type.GetMethod("Run")!
                .GetParameters()
                .Select(parameter =>
                    parameter.GetCustomAttribute<HttpTriggerAttribute>()
                )
                .OfType<HttpTriggerAttribute>()
                .Single();
            Assert.Equal(route, trigger.Route);
            Assert.Equal(AuthorizationLevel.Anonymous, trigger.AuthLevel);
            Assert.Equal([method], trigger.Methods!);
        }
    }
}
