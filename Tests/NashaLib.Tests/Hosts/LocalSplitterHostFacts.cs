/*
 * Module Name
 *
 *      LocalSplitterHostFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      Facts about the local-only splitter analyzer routes: they exist only in
 *      Development on Local data, only for loopback callers, read the database
 *      read-only, and answer the page. Positions are made up.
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
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NashaLib.Common;
using NashaLib.Tracking;
using NashaWeb.Local;
using Xunit;

namespace NashaLib.Tests;

// Lets a test choose the caller's address: header X-Test-Remote holds an
// address, or "none" for no address at all.
internal sealed class RemoteAddressFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(
        Action<IApplicationBuilder> next
    ) =>
        app =>
        {
            app.Use(
                async (context, nextMiddleware) =>
                {
                    if (
                        context.Request.Headers.TryGetValue(
                            "X-Test-Remote",
                            out Microsoft.Extensions.Primitives.StringValues remote
                        )
                    )
                    {
                        context.Connection.RemoteIpAddress =
                            remote.ToString() == "none"
                                ? null
                                : IPAddress.Parse(remote.ToString());
                    }

                    await nextMiddleware(context);
                }
            );
            next(app);
        };
}

public sealed class LocalSplitterHostFacts : IDisposable
{
    private static readonly SplitRules _rules = new(
        new SegmentOptions(),
        "UTC"
    );

    private readonly TempSqliteFile _file = new();

    public void Dispose() => _file.Dispose();

    // A departure after a night at anchor, then an arrival and a second night:
    // 2 Stays and a Leg.
    private static List<GpsFix> Track() =>
        new SyntheticTrack().Start().Stay(1260).Sail(180).Stay(1260).GpsFixes;

    private async Task<List<Segment>> SeedAsync(
        List<GpsFix> gpsFixes,
        Func<Segment, Segment>? doctor = null
    )
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = "Local",
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.Provider)}"
                    ] = "Sqlite",
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.SqlitePath)}"
                    ] = _file.DatabasePath,
                }
            )
            .Build();
        await using ServiceProvider services = new ServiceCollection()
            .AddSingleton<INashaConsole>(
                new FakeConsole(isInputInteractive: false)
            )
            .AddNashaLib(configuration)
            .AddNashaStorage(configuration)
            .BuildServiceProvider();
        Result<GpsFixWriteCounts> written = await services
            .GetRequiredService<IGpsFixStore>()
            .WriteAsync(gpsFixes, CancellationToken.None);
        Assert.True(written.IsSuccess, written.Error?.Message);
        List<Segment> segments =
        [
            .. new LegStaySplitter()
                .Split(Vessels.Nasha, gpsFixes, _rules)
                .Segments.Select(segment => doctor?.Invoke(segment) ?? segment),
        ];
        Result<SegmentWriteCounts> stored = await services
            .GetRequiredService<ISegmentStore>()
            .UpsertAsync(Vessels.Nasha, segments, CancellationToken.None);
        Assert.True(stored.IsSuccess, stored.Error?.Message);
        return segments;
    }

    private async Task<WebApplication> StartAsync(
        string? environment = "Development",
        string? databasePath = null,
        bool local = true
    )
    {
        List<string> args =
        [
            $"--Nasha:Environment={(local ? "Local" : "Test")}",
            "--Nasha:SiteRoot=/nonexistent-nasha-site",
            "--Nasha:Storage:Provider=Sqlite",
            $"--Nasha:Storage:SqlitePath={databasePath ?? _file.DatabasePath}",
        ];
        if (environment is not null)
        {
            args.Add($"--environment={environment}");
        }

        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [.. args],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Services.AddSingleton<
                    IStartupFilter,
                    RemoteAddressFilter
                >();
            }
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        WebApplication app = built.Value;
        await app.StartAsync();
        return app;
    }

    private static async Task<(
        HttpStatusCode Status,
        JsonElement Body
    )> GetAsync(
        WebApplication app,
        string path,
        string remote = "127.0.0.1",
        string? host = null
    )
    {
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        request.Headers.Add("X-Test-Remote", remote);
        if (host is not null)
        {
            request.Headers.Host = host;
        }

        using HttpResponseMessage response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        JsonElement body =
            text.StartsWith('{') || text.StartsWith('[')
                ? JsonDocument.Parse(text).RootElement.Clone()
                : default;
        return (response.StatusCode, body);
    }

    // Every row of every table, in key order: a write by anything shows as a
    // different hash (the file's own bytes also change when SQLite
    // checkpoints).
    private static string Hash(string path)
    {
        using Microsoft.Data.Sqlite.SqliteConnection connection = new(
            $"Data Source={path};Mode=ReadOnly;Pooling=False"
        );
        connection.Open();
        using IncrementalHash hash = IncrementalHash.CreateHash(
            HashAlgorithmName.SHA256
        );
        foreach (
            string query in new[]
            {
                "SELECT vessel_id, id, body FROM gps_fixes ORDER BY vessel_id, day, id",
                "SELECT vessel_id, id, etag, body FROM documents ORDER BY vessel_id, id",
                "SELECT entry_id, at, action FROM audit_log ORDER BY seq",
            }
        )
        {
            using Microsoft.Data.Sqlite.SqliteCommand command =
                connection.CreateCommand();
            command.CommandText = query;
            using Microsoft.Data.Sqlite.SqliteDataReader reader =
                command.ExecuteReader();
            while (reader.Read())
            {
                for (
                    int columnIdx = 0;
                    columnIdx < reader.FieldCount;
                    columnIdx++
                )
                {
                    hash.AppendData(
                        System.Text.Encoding.UTF8.GetBytes(
                            reader.GetValue(columnIdx).ToString()
                                ?? string.Empty
                        )
                    );
                }
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string Window(
        IReadOnlyList<GpsFix> gpsFixes,
        string extra = ""
    ) =>
        $"/local/splitter/api/window?from={gpsFixes[0].Time.ToUnixTimeMilliseconds()}&to={gpsFixes[^1].Time.ToUnixTimeMilliseconds() + 1}{extra}";

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData(null)]
    public async Task TheRoutesAreNotThereOutsideDevelopment(
        string? environment
    )
    {
        await SeedAsync(Track());
        await using WebApplication app = await StartAsync(environment);

        foreach (
            string path in new[]
            {
                "/local/splitter/",
                "/local/splitter/api/overview",
                "/local/splitter/api/window?segment=x",
                "/local/splitter/api/prefix?k=1",
                "/local/splitter/api/prefixes",
            }
        )
        {
            Assert.Equal(
                HttpStatusCode.NotFound,
                (await GetAsync(app, path)).Status
            );
        }

        Assert.False(
            LocalSplitterEndpoints.IsEnabled(app.Environment, isLocalData: true)
        );
    }

    [Fact]
    public void TheRoutesNeedDevelopmentAndLocalDataTogether()
    {
        Microsoft.Extensions.Hosting.IHostEnvironment development =
            new Microsoft.Extensions.Hosting.Internal.HostingEnvironment
            {
                EnvironmentName = "Development",
            };

        Assert.True(
            LocalSplitterEndpoints.IsEnabled(development, isLocalData: true)
        );
        Assert.False(
            LocalSplitterEndpoints.IsEnabled(development, isLocalData: false)
        );
    }

    [Theory]
    [InlineData("203.0.113.9", null)]
    [InlineData("10.0.0.5", null)]
    [InlineData("none", null)]
    [InlineData("127.0.0.1", "evil.example")]
    [InlineData("127.0.0.1", "203.0.113.9")]
    public async Task ARequestNotFromLoopbackOrWithAForeignHostNameIs404(
        string remote,
        string? host
    )
    {
        await SeedAsync(Track());
        await using WebApplication app = await StartAsync();

        Assert.Equal(
            HttpStatusCode.NotFound,
            (
                await GetAsync(
                    app,
                    "/local/splitter/api/overview",
                    remote,
                    host
                )
            ).Status
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await GetAsync(app, "/local/splitter/", remote, host)).Status
        );
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    public async Task LoopbackAddressesAreServed(string remote)
    {
        await SeedAsync(Track());
        await using WebApplication app = await StartAsync();

        Assert.Equal(
            HttpStatusCode.OK,
            (await GetAsync(app, "/local/splitter/api/overview", remote)).Status
        );
    }

    [Fact]
    public async Task TheOverviewGivesTheRangeCountsSettingsAndStoredSegments()
    {
        List<GpsFix> gpsFixes = Track();
        List<Segment> stored = await SeedAsync(gpsFixes);
        await using WebApplication app = await StartAsync();

        (HttpStatusCode status, JsonElement body) = await GetAsync(
            app,
            "/local/splitter/api/overview"
        );

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            gpsFixes.Count,
            body.GetProperty("gpsFixCount").GetInt32()
        );
        Assert.Equal(
            gpsFixes[0].Time,
            body.GetProperty("firstGpsFix").GetDateTimeOffset()
        );
        Assert.Equal(
            gpsFixes[^1].Time,
            body.GetProperty("lastGpsFix").GetDateTimeOffset()
        );
        JsonElement segments = body.GetProperty("segments");
        Assert.Equal(
            stored.Select(segment => segment.Id),
            segments
                .EnumerateArray()
                .Select(segment => segment.GetProperty("id").GetString())
        );
        Assert.Equal(
            ["Stay", "Leg", "Stay"],
            segments
                .EnumerateArray()
                .Select(segment => segment.GetProperty("kind").GetString())
        );
        JsonElement thresholds = body.GetProperty("thresholds");
        Assert.Equal(
            new SegmentOptions().StayDiameterM,
            thresholds.GetProperty("stayDiameterM").GetDouble()
        );
        Assert.Empty(thresholds.GetProperty("overridden").EnumerateArray());
    }

    [Fact]
    public async Task AWindowByTimeGivesTheGpsFixesTheTraceTheSegmentsAndAnEmptyDiffWhenNothingChanged()
    {
        List<GpsFix> gpsFixes = Track();
        await SeedAsync(gpsFixes);
        await using WebApplication app = await StartAsync();

        (HttpStatusCode status, JsonElement body) = await GetAsync(
            app,
            Window(gpsFixes)
        );

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            gpsFixes.Count,
            body.GetProperty("gpsFixes").GetArrayLength()
        );
        Assert.Equal(
            0,
            body.GetProperty("gpsFixes")[0].GetProperty("idx").GetInt32()
        );
        Assert.Equal(
            gpsFixes.Count,
            body.GetProperty("counts").GetProperty("accepted").GetInt32()
        );
        string[] types =
        [
            .. body.GetProperty("events")
                .EnumerateArray()
                .Select(item => item.GetProperty("type").GetString()!)
                .Distinct(),
        ];
        Assert.All(
            new[]
            {
                "clean",
                "label",
                "stayAttempt",
                "segment",
                "stopRun",
                "backdate",
            },
            type => Assert.Contains(type, types)
        );
        JsonElement segments = body.GetProperty("segments");
        Assert.Equal(3, segments.GetArrayLength());
        Assert.Equal(0, segments[0].GetProperty("firstIdx").GetInt32());
        Assert.True(segments[2].GetProperty("open").GetBoolean());
        Assert.Equal(
            gpsFixes.Count - 1,
            segments[2].GetProperty("lastIdx").GetInt32()
        );
        Assert.Equal(
            0,
            body.GetProperty("diff").GetProperty("changes").GetArrayLength()
        );
        Assert.Equal(
            3,
            body.GetProperty("diff").GetProperty("unchanged").GetInt32()
        );
    }

    [Fact]
    public async Task TheDiffNamesTheSegmentThatMovedAndByHowMuch()
    {
        List<GpsFix> gpsFixes = Track();
        await SeedAsync(gpsFixes, segment =>
            segment.Kind == SegmentKind.Leg
                ? segment with
                {
                    End = segment.End.AddMinutes(-10),
                }
                : segment
        );
        await using WebApplication app = await StartAsync();

        (HttpStatusCode _, JsonElement body) = await GetAsync(
            app,
            Window(gpsFixes)
        );

        JsonElement change = Assert
            .Single(
                body.GetProperty("diff").GetProperty("changes").EnumerateArray()
            )
            .GetProperty("change");
        Assert.Equal("EndMoved", change.GetProperty("change").GetString());
        Assert.Equal("Leg", change.GetProperty("kind").GetString());
        Assert.Equal(600, change.GetProperty("endMovedSeconds").GetDouble());
        Assert.Equal(
            2,
            body.GetProperty("diff").GetProperty("unchanged").GetInt32()
        );
    }

    [Fact]
    public async Task AWindowByAStoredSegmentTakesItsNeighboursAsContext()
    {
        List<GpsFix> gpsFixes = Track();
        List<Segment> stored = await SeedAsync(gpsFixes);
        await using WebApplication app = await StartAsync();
        string leg = stored
            .Single(segment => segment.Kind == SegmentKind.Leg)
            .Id;

        (HttpStatusCode _, JsonElement withContext) = await GetAsync(
            app,
            $"/local/splitter/api/window?segment={Uri.EscapeDataString(leg)}"
        );
        (HttpStatusCode _, JsonElement alone) = await GetAsync(
            app,
            $"/local/splitter/api/window?segment={Uri.EscapeDataString(leg)}&context=0"
        );

        Assert.Equal(
            gpsFixes.Count,
            withContext.GetProperty("gpsFixes").GetArrayLength()
        );
        Assert.Equal(
            leg,
            withContext
                .GetProperty("window")
                .GetProperty("segmentId")
                .GetString()
        );
        Assert.True(
            alone.GetProperty("gpsFixes").GetArrayLength() < gpsFixes.Count / 2
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (
                await GetAsync(app, "/local/splitter/api/window?segment=nope")
            ).Status
        );
    }

    [Fact]
    public async Task ThresholdOverridesRunOnACopyAreShownAsDiffsAndAreNeverSaved()
    {
        // A one hour Leg of about a dozen GPS fixes stays a Leg under the
        // settings and is dropped when the least is 20.
        List<GpsFix> gpsFixes = new SyntheticTrack()
            .Start()
            .Stay(1260)
            .Sail(60)
            .Stay(1260)
            .GpsFixes;
        await SeedAsync(gpsFixes);
        await using WebApplication app = await StartAsync();
        string before = Hash(_file.DatabasePath);

        (HttpStatusCode status, JsonElement body) = await GetAsync(
            app,
            Window(gpsFixes, "&minLegGpsFixes=20")
        );

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            20,
            body.GetProperty("thresholds")
                .GetProperty("minLegGpsFixes")
                .GetInt32()
        );
        Assert.Equal(
            ["minLegGpsFixes"],
            body.GetProperty("thresholds")
                .GetProperty("overridden")
                .EnumerateArray()
                .Select(item => item.GetString())
        );
        Assert.True(
            body.GetProperty("counts").GetProperty("droppedLegs").GetInt32() > 0
        );
        Assert.True(
            body.GetProperty("diff").GetProperty("changes").GetArrayLength() > 0
        );
        (HttpStatusCode _, JsonElement overview) = await GetAsync(
            app,
            "/local/splitter/api/overview"
        );
        Assert.Equal(
            new SegmentOptions().MinLegGpsFixes,
            overview
                .GetProperty("thresholds")
                .GetProperty("minLegGpsFixes")
                .GetInt32()
        );
        Assert.Equal(before, Hash(_file.DatabasePath));
    }

    [Theory]
    [InlineData("movingSpeedKn=99")]
    [InlineData("movingSpeedKn=fast")]
    [InlineData("stayDiameterM=1")]
    [InlineData("minLegGpsFixes=1")]
    [InlineData("context=9")]
    public async Task AnOverrideOutOfRangeOrNotANumberIsA400(string query)
    {
        List<GpsFix> gpsFixes = Track();
        await SeedAsync(gpsFixes);
        await using WebApplication app = await StartAsync();

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await GetAsync(app, Window(gpsFixes, $"&{query}"))).Status
        );
    }

    [Theory]
    [InlineData("/local/splitter/api/window")]
    [InlineData("/local/splitter/api/window?from=2030-01-01T00:00:00Z")]
    [InlineData(
        "/local/splitter/api/window?from=2030-01-02T00:00:00Z&to=2030-01-01T00:00:00Z"
    )]
    [InlineData("/local/splitter/api/window?from=yesterday&to=today")]
    [InlineData("/local/splitter/api/prefix?segment=x&k=abc")]
    public async Task AWindowThatIsMissingOrBackwardsIsA400(string path)
    {
        await SeedAsync(Track());
        await using WebApplication app = await StartAsync();

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await GetAsync(app, path)).Status
        );
    }

    [Fact]
    public async Task APrefixIsTheRealSplitterRunOnTheFirstKAcceptedGpsFixes()
    {
        List<GpsFix> gpsFixes = Track();
        await SeedAsync(gpsFixes);
        await using WebApplication app = await StartAsync();
        int k = gpsFixes.Count - 40;

        (HttpStatusCode status, JsonElement body) = await GetAsync(
            app,
            Window(gpsFixes, $"&k={k}")
                .Replace("/api/window", "/api/prefix", StringComparison.Ordinal)
        );

        LegStaySplit direct = new LegStaySplitter().Split(
            Vessels.Nasha,
            gpsFixes.Take(k).ToList(),
            _rules
        );
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(k, body.GetProperty("k").GetInt32());
        Assert.Equal(
            direct.Segments.Select(segment => segment.Id),
            body.GetProperty("segments")
                .EnumerateArray()
                .Select(segment => segment.GetProperty("id").GetString())
        );
        Assert.Equal(
            direct.Segments.Select(segment => segment.End),
            body.GetProperty("segments")
                .EnumerateArray()
                .Select(segment =>
                    segment.GetProperty("end").GetDateTimeOffset()
                )
        );
        Assert.Equal(
            direct.Segments[^1].Kind.ToString(),
            body.GetProperty("openSegment").GetProperty("kind").GetString()
        );
    }

    [Fact]
    public async Task APrefixShowsWhereALiveRunDiffersFromTheFinalOneAndTheFinalPrefixDoesNot()
    {
        // The Leg's start counts back once MovingMinutes of motion are
        // confirmed, so a prefix that ends inside that span still has the Stay
        // open.
        List<GpsFix> gpsFixes = Track();
        await SeedAsync(gpsFixes);
        await using WebApplication app = await StartAsync();
        Segment leg = new LegStaySplitter()
            .Split(Vessels.Nasha, gpsFixes, _rules)
            .Segments.Single(segment => segment.Kind == SegmentKind.Leg);
        int legStartIdx = gpsFixes.FindIndex(gpsFix =>
            gpsFix.Time == leg.Start
        );

        (HttpStatusCode _, JsonElement early) = await GetAsync(
            app,
            Window(gpsFixes, $"&k={legStartIdx + 2}")
                .Replace("/api/window", "/api/prefix", StringComparison.Ordinal)
        );
        (HttpStatusCode _, JsonElement all) = await GetAsync(
            app,
            Window(gpsFixes, $"&k={gpsFixes.Count}")
                .Replace("/api/window", "/api/prefix", StringComparison.Ordinal)
        );

        Assert.True(early.GetProperty("differsFromFinal").GetArrayLength() > 0);
        Assert.Equal(0, all.GetProperty("differsFromFinal").GetArrayLength());
    }

    [Fact]
    public async Task PrefixesGiveOneSummaryPerStepAndRefuseTooManyAndABadK()
    {
        List<GpsFix> gpsFixes = Track();
        await SeedAsync(gpsFixes);
        await using WebApplication app = await StartAsync();
        string window = Window(gpsFixes)
            .Replace("/api/window", "/api/prefixes", StringComparison.Ordinal);

        (HttpStatusCode status, JsonElement body) = await GetAsync(
            app,
            $"{window}&fromK=50&toK=450&step=100"
        );

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            [50, 150, 250, 350, 450],
            body.GetProperty("prefixes")
                .EnumerateArray()
                .Select(item => item.GetProperty("k").GetInt32())
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await GetAsync(app, $"{window}&fromK=1&toK=5000&step=1")).Status
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await GetAsync(app, $"{window}&fromK=0&toK=5&step=1")).Status
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await GetAsync(
                    app,
                    Window(gpsFixes, "&k=0")
                        .Replace(
                            "/api/window",
                            "/api/prefix",
                            StringComparison.Ordinal
                        )
                )
            ).Status
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await GetAsync(
                    app,
                    Window(gpsFixes, $"&k={gpsFixes.Count + 1}")
                        .Replace(
                            "/api/window",
                            "/api/prefix",
                            StringComparison.Ordinal
                        )
                )
            ).Status
        );
    }

    [Fact]
    public async Task AWindowOfMoreGpsFixesThanTheCapIsRefusedBeforeItIsRead()
    {
        List<GpsFix> gpsFixes = new SyntheticTrack()
            .Start()
            .Stay(SplitterWindows.MaxWindowGpsFixes + 5, stepMinutes: 1)
            .GpsFixes;
        await SeedAsync(gpsFixes);
        await using WebApplication app = await StartAsync();

        (HttpStatusCode status, JsonElement body) = await GetAsync(
            app,
            Window(gpsFixes)
        );

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains(
            "Narrow it",
            body.GetProperty("errors").GetProperty("window")[0].GetString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheDatabaseContentIsIdenticalAfterTheRequests()
    {
        await SeedAsync(Track());
        await using (WebApplication app = await StartAsync())
        {
            string before = Hash(_file.DatabasePath);
            List<GpsFix> gpsFixes = Track();

            await GetAsync(app, "/local/splitter/api/overview");
            await GetAsync(app, Window(gpsFixes));
            await GetAsync(
                app,
                Window(gpsFixes, "&k=100")
                    .Replace(
                        "/api/window",
                        "/api/prefix",
                        StringComparison.Ordinal
                    )
            );

            Assert.Equal(before, Hash(_file.DatabasePath));
        }
    }

    [Fact]
    public async Task ADatabaseWithNothingInItGivesAnEmptyOverviewAnd()
    {
        // The store may create an empty file, as NashaWeb already does at
        // start-up: the overview then says there is nothing.
        string empty = Path.Combine(_file.Folder, "empty", "nasha.db");
        await using WebApplication app = await StartAsync(databasePath: empty);

        (HttpStatusCode status, JsonElement body) = await GetAsync(
            app,
            "/local/splitter/api/overview"
        );

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, body.GetProperty("gpsFixCount").GetInt32());
        Assert.Equal(
            JsonValueKind.Null,
            body.GetProperty("firstGpsFix").ValueKind
        );
        Assert.Equal(0, body.GetProperty("segments").GetArrayLength());
    }

    [Fact]
    public async Task ThePageIsServedWhenBuiltAndNothingOutsideItsFolderIs()
    {
        await SeedAsync(Track());
        await using WebApplication app = await StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };

        // The built page is not in the repository: served when `pnpm build` has
        // run in ui/, else a 404 that says how to build it.
        HttpStatusCode page = File.Exists(
            Path.Combine(
                AppContext.BaseDirectory,
                "Local",
                "page",
                "index.html"
            )
        )
            ? HttpStatusCode.OK
            : HttpStatusCode.NotFound;
        foreach (
            (string path, HttpStatusCode expected) in new[]
            {
                ("/local/splitter/", page),
                ("/local/splitter/index.html", page),
                ("/local/splitter/missing.js", HttpStatusCode.NotFound),
                (
                    "/local/splitter/..%2f..%2fappsettings.json",
                    HttpStatusCode.NotFound
                ),
                (
                    "/local/splitter/%2e%2e/%2e%2e/appsettings.json",
                    HttpStatusCode.NotFound
                ),
            }
        )
        {
            using HttpRequestMessage request = new(HttpMethod.Get, path);
            request.Headers.Add("X-Test-Remote", "127.0.0.1");
            using HttpResponseMessage response = await client.SendAsync(
                request
            );
            Assert.Equal(expected, response.StatusCode);
        }
    }

    [Fact]
    public async Task TheAnswersAreNeverCached()
    {
        await SeedAsync(Track());
        await using WebApplication app = await StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            "/local/splitter/api/overview"
        );
        request.Headers.Add("X-Test-Remote", "127.0.0.1");

        using HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }
}
