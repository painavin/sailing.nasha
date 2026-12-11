// The segments route (D0): private to Crew and up through the API, NashaWeb and the Functions trigger; never anonymous.
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging.Testing;

using NashaApi.Apis;
using NashaApi.Helpers;

using NashaLib.Common;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

public sealed class SegmentsApiFacts
{
    private static readonly SegmentOptions _options = new() { BoatTimeZone = "UTC" };

    private static readonly DateTimeOffset _now = SyntheticTrack.Origin.AddDays(2);

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly InMemorySegmentStore _segments = new();

    private readonly FakeLogger<SegmentsApi> _logger = new();

    private SegmentsApi Api => new(_segments, _gpsFixes, new TestOptionsMonitor<SegmentOptions>(_options), new RoleGuard(), new FixedTimeProvider(_now), _logger);

    private async Task SeedAsync(string vessel = Vessels.Nasha)
    {
        var track = new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320);
        var gpsFixes = track.GpsFixes.Select(gpsFix => gpsFix with { VesselId = vessel }).ToList();
        await _gpsFixes.WriteAsync(gpsFixes, CancellationToken.None);
        var split = new LegStaySplitter().Split(vessel, gpsFixes, _options);
        await _segments.UpsertAsync(vessel, split.Segments, CancellationToken.None);
    }

    [Theory]
    [MemberData(nameof(TrackingApiFacts.Callers), MemberType = typeof(TrackingApiFacts))]
    public async Task OnlyCrewAndUpSeeSegmentsAndTheSimulatedBoatNeedsAnEditor(LogbookCaller caller, string vessel, bool allowed)
    {
        await SeedAsync(vessel);

        var result = await Api.GetSegmentsAsync(LogbookApiFixture.As(caller), new SegmentsQuery { Vessel = vessel }, CancellationToken.None);

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        }
    }

    [Fact]
    public async Task ASegmentListHasKnotsNauticalMilesAndATrackOnLegsOnly()
    {
        await SeedAsync();

        var result = await Api.GetSegmentsAsync(LogbookApiFixture.Crew, new SegmentsQuery(), CancellationToken.None);

        var list = result.Value.Segments;
        Assert.Equal(["Stay", "Leg", "Stay"], list.Select(segment => segment.Kind));
        var leg = list[1];
        Assert.InRange(leg.DistanceNm, 9, 11);
        Assert.InRange(leg.MaxSogKn, 4.9, 5.1);
        Assert.NotNull(leg.Track);
        Assert.Equal(leg.Track!.Geometry.Coordinates.Count, leg.Track.Times.Count);
        Assert.Equal("LineString", leg.Track.Geometry.Type);
        Assert.Null(leg.Centre);
        Assert.Null(list[0].Track);
        Assert.NotNull(list[0].Centre);
        Assert.True(list[2].Open);
        Assert.DoesNotContain(_logger.Collector.GetSnapshot(), record => record.Message.Contains("1.0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheRangeSelectsOverlappingSegmentsAndABadOneIs400()
    {
        await SeedAsync();

        var onlyEnd = await Api.GetSegmentsAsync(
            LogbookApiFixture.Crew,
            new SegmentsQuery { From = SyntheticTrack.Origin.AddHours(5).ToString("o"), Until = SyntheticTrack.Origin.AddHours(9).ToString("o") },
            CancellationToken.None);
        var bad = await Api.GetSegmentsAsync(LogbookApiFixture.Crew, new SegmentsQuery { From = "yesterday-ish" }, CancellationToken.None);
        var tooWide = await Api.GetSegmentsAsync(
            LogbookApiFixture.Crew, new SegmentsQuery { From = "2020-01-01T00:00:00Z", Until = "2022-01-01T00:00:00Z" }, CancellationToken.None);

        Assert.Equal(["Stay"], onlyEnd.Value.Segments.Select(segment => segment.Kind));
        Assert.Equal(ErrorKind.Validation, bad.Error!.Kind);
        Assert.Equal(ErrorKind.Validation, tooWide.Error!.Kind);
    }

    [Fact]
    public async Task TheLimitsAreSettings()
    {
        await SeedAsync();
        var tight = new SegmentsApi(
            _segments, _gpsFixes, new TestOptionsMonitor<SegmentOptions>(new SegmentOptions { BoatTimeZone = "UTC", ApiRangeDays = 1, ApiMaxRangeDays = 2 }),
            new RoleGuard(), new FixedTimeProvider(_now), _logger);

        var defaultRange = await tight.GetSegmentsAsync(LogbookApiFixture.Crew, new SegmentsQuery(), CancellationToken.None);
        var tooWide = await tight.GetSegmentsAsync(
            LogbookApiFixture.Crew, new SegmentsQuery { From = "2030-01-01T00:00:00Z", Until = "2030-01-05T00:00:00Z" }, CancellationToken.None);

        // One day back from "now" (two days after the origin) starts at the origin's day plus one: only the last stay overlaps.
        Assert.Equal(["Stay"], defaultRange.Value.Segments.Select(segment => segment.Kind));
        Assert.Equal(ErrorKind.Validation, tooWide.Error!.Kind);
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFound()
    {
        var result = await Api.GetSegmentsAsync(LogbookApiFixture.Crew, new SegmentsQuery { Vessel = "atlantis" }, CancellationToken.None);

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }
}

public sealed class SegmentsHostFacts
{
    private const string Route = "/api/tracking/segments";

    private static async Task<WebApplication> StartAsync()
    {
        var built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder => builder.WebHost.UseTestServer());
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return built.Value;
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("public", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.OK)]
    [InlineData("crew", HttpStatusCode.OK)]
    [InlineData("editor", HttpStatusCode.OK)]
    [InlineData("owner", HttpStatusCode.OK)]
    public async Task SegmentsAreNoStoreAndNeverAnonymous(string? devUser, HttpStatusCode expected)
    {
        await using var app = await StartAsync();
        using var client = new HttpClient(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };
        if (devUser is not null)
        {
            client.DefaultRequestHeaders.Add("Cookie", $"nasha_dev_user={devUser}");
        }

        using var response = await client.GetAsync(Route);

        Assert.Equal(expected, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore, "Cache-Control: no-store");
        if (expected == HttpStatusCode.OK)
        {
            Assert.Empty((await response.Content.ReadFromJsonAsync<SegmentListResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web)))!.Segments);
        }
        else
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous, 401)]
    [InlineData(LogbookCaller.Guest, 403)]
    [InlineData(LogbookCaller.Lookout, 200)]
    [InlineData(LogbookCaller.Crew, 200)]
    public async Task TheTriggerReadsThePrincipal(LogbookCaller caller, int expected)
    {
        var api = new SegmentsApi(
            new InMemorySegmentStore(),
            new InMemoryGpsFixStore(),
            new TestOptionsMonitor<SegmentOptions>(new SegmentOptions { BoatTimeZone = "UTC" }),
            new RoleGuard(),
            new FixedTimeProvider(new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero)),
            new FakeLogger<SegmentsApi>());
        var context = new DefaultHttpContext();
        var principal = LogbookApiFixture.As(caller);
        if (principal.User is { } user)
        {
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(SignInProviders.Entra, user.Value, user.Value, principal.Roles);
        }

        var reader = new PrincipalReader(Microsoft.Extensions.Options.Options.Create(new NashaOptions { Environment = NashaEnvironment.Prod }));

        var result = await new NashaFn.Apis.Http.GetSegments(reader, api).Run(context.Request, CancellationToken.None);

        Assert.Equal(expected, Assert.IsAssignableFrom<Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult>(result).StatusCode ?? 200);
        Assert.Equal(PerUserResponse.CacheControl, context.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public void TheStaticWebAppConfigGatesTheRouteToCrewLookoutEditorAndOwner()
    {
        var root = AppContext.BaseDirectory;
        var directory = new System.IO.DirectoryInfo(root);
        while (directory is not null && !System.IO.File.Exists(System.IO.Path.Combine(directory.FullName, "Nasha.sln")))
        {
            directory = directory.Parent;
        }

        var config = JsonDocument.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(directory!.FullName, "Webs", "NashaSite", "public", "staticwebapp.config.json")));
        var rule = config.RootElement.GetProperty("routes").EnumerateArray().First(route => route.GetProperty("route").GetString() == Route);

        Assert.Equal(["crew", "lookout", "editor", "owner"], rule.GetProperty("allowedRoles").EnumerateArray().Select(role => role.GetString()));
    }
}
