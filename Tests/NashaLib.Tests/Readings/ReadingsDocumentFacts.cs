/*
 * Module Name
 *
 *      ReadingsDocumentFacts.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 3
 *      docs/architecture/readings/readings.md section 8
 *      docs/architecture/readings/readings.md section 12
 *
 * Abstract
 *
 *      The stored documents (a `ttl` on readings only, dates as epoch
 *      milliseconds), the text of the Cosmos queries, the Bicep container
 *      (default time-to-live on, partition /vesselId, the composite index),
 *      the static web app rule for GET /api/readings and the cache constant,
 *      the options validation, and the interfaces other areas use.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Readings;
using NashaWeb.Helpers;
using Xunit;

namespace NashaLib.Tests;

public sealed class ReadingsDocumentFacts
{
    private static readonly DateTimeOffset _now = ReadingFixtures.Now;

    [Fact]
    public void OnlyAReadingDocumentCarriesATimeToLive()
    {
        Reading reading = new(
            Vessels.Nasha,
            ReadingFixtures.SeriesId,
            1.5,
            _now,
            ReadingSource.Push,
            "a.b"
        );
        ReadingSeries series = ReadingFixtures.Series(3) with
        {
            Feed = new SeriesFeed("a.b", 1, 0),
            LastHistory = new HistoryMark(_now, 3, 1),
        };

        JsonObject readingDoc = ReadingDocumentMapping.ToDocument(
            reading,
            7_776_000
        );
        JsonObject seriesDoc = ReadingDocumentMapping.ToDocument(series);
        JsonObject metaDoc = ReadingDocumentMapping.ToDocument(
            ReadingsMeta.Empty(Vessels.Nasha)
        );

        Assert.Equal(7_776_000, (int?)readingDoc["ttl"]);
        Assert.False(seriesDoc.ContainsKey("ttl"));
        Assert.False(metaDoc.ContainsKey("ttl"));
        Assert.All(
            seriesDoc["latest"]!.AsObject().Select(pair => pair.Key),
            key => Assert.NotEqual("ttl", key)
        );
    }

    [Fact]
    public void TheDocumentsHaveTheEnvelopeAndEpochMilliseconds()
    {
        Reading reading = new(
            Vessels.Nasha,
            ReadingFixtures.SeriesId,
            1.5,
            _now,
            ReadingSource.Manual,
            null
        );

        JsonObject doc = ReadingDocumentMapping.ToDocument(reading, 60);
        JsonObject series = ReadingDocumentMapping.ToDocument(
            ReadingFixtures.Series(3)
        );

        Assert.Equal(
            "reading:m-aaaaaaaa:20261221T120000Z:manual",
            (string?)doc["id"]
        );
        Assert.Equal("reading", (string?)doc["type"]);
        Assert.Equal("nasha", (string?)doc["vesselId"]);
        Assert.Equal(ReadingFixtures.SeriesId, (string?)doc["seriesId"]);
        Assert.Equal(_now.ToUnixTimeMilliseconds(), (long?)doc["at"]);
        Assert.Equal("manual", (string?)doc["source"]);
        Assert.Equal("series:m-aaaaaaaa", (string?)series["id"]);
        Assert.Equal("series", (string?)series["type"]);
        Assert.Equal("counter", (string?)series["kind"]);
        Assert.Equal(
            ReadingFixtures.Series(3),
            ReadingDocumentMapping.ToSeries(series)
        );
        Assert.Equal(reading, ReadingDocumentMapping.ToReading(doc));
    }

    [Fact]
    public void TheHistoryQueryIsFixedTextWithParametersOnly()
    {
        QueryDefinition query = CosmosReadingContainer.BuildQuery(
            new ReadingDocQuery(Vessels.Nasha, ReadingQueryKind.Readings)
            {
                SeriesId = "m-aaaaaaaa'; DROP",
                From = _now.AddDays(-1),
                To = _now,
                AfterAt = _now.AddHours(-1),
                AfterId = "reading:x",
                Limit = 11,
            }
        );

        Assert.Equal(
            "SELECT TOP @limit * FROM c WHERE c.type = @type AND c.seriesId = @series AND c[\"at\"] >= @from AND c[\"at\"] <= @to AND (c[\"at\"] < @afterAt OR (c[\"at\"] = @afterAt AND c.id < @afterId)) ORDER BY c[\"at\"] DESC, c.id DESC",
            query.QueryText
        );
        Assert.DoesNotContain("DROP", query.QueryText);
        Assert.Equal(
            [
                "@limit",
                "@type",
                "@series",
                "@from",
                "@to",
                "@afterAt",
                "@afterId",
            ],
            query.GetQueryParameters().Select(parameter => parameter.Name)
        );
        Assert.Equal(
            "m-aaaaaaaa'; DROP",
            query.GetQueryParameters().Single(p => p.Name == "@series").Value
        );
    }

    [Fact]
    public void TheOtherQueriesAreFixedTextToo()
    {
        QueryDefinition series = CosmosReadingContainer.BuildQuery(
            new ReadingDocQuery(Vessels.Nasha, ReadingQueryKind.Series)
        );
        QueryDefinition ids = CosmosReadingContainer.BuildQuery(
            new ReadingDocQuery(Vessels.Nasha, ReadingQueryKind.ReadingIds)
            {
                SeriesId = "m-aaaaaaaa",
                Limit = 100,
            }
        );
        QueryDefinition plain = CosmosReadingContainer.BuildQuery(
            new ReadingDocQuery(Vessels.Nasha, ReadingQueryKind.Readings)
            {
                SeriesId = "m-aaaaaaaa",
            }
        );

        Assert.Equal("SELECT * FROM c WHERE c.type = @type", series.QueryText);
        Assert.Equal(
            "SELECT TOP @limit c.id FROM c WHERE c.type = @type AND c.seriesId = @series",
            ids.QueryText
        );
        Assert.Equal(
            "SELECT TOP @limit * FROM c WHERE c.type = @type AND c.seriesId = @series ORDER BY c[\"at\"] DESC, c.id DESC",
            plain.QueryText
        );
        Assert.Throws<ArgumentException>(() =>
            CosmosReadingContainer.BuildQuery(
                new ReadingDocQuery(Vessels.Nasha, ReadingQueryKind.Readings)
            )
        );
    }

    private static string Cosmos()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (
            dir is not null
            && !Directory.Exists(Path.Combine(dir.FullName, "Infra", "modules"))
        )
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return File.ReadAllText(
            Path.Combine(dir.FullName, "Infra", "modules", "cosmos.bicep")
        );
    }

    [Fact]
    public void TheReadingsContainerHasTheDefaultTimeToLiveOnAndTheRightKeyAndIndex()
    {
        string bicep = Cosmos();
        string block = bicep[
            bicep.IndexOf("resource readings ", StringComparison.Ordinal)..
        ];
        block = block[..block.IndexOf("\n}\n", StringComparison.Ordinal)];

        Assert.Contains("name: 'readings'", block, StringComparison.Ordinal);
        Assert.Contains("defaultTtl: -1", block, StringComparison.Ordinal);
        Assert.Contains(
            "paths: ['/vesselId']",
            block,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "{ path: '/at', order: 'descending' }",
            block,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "{ path: '/id', order: 'descending' }",
            block,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "output readingsContainerName",
            bicep,
            StringComparison.Ordinal
        );
        Assert.Equal("readings", StorageOptions.ReadingsContainer);
    }

    [Fact]
    public void NoOtherContainerGetsADefaultTimeToLive()
    {
        string bicep = Cosmos();

        Assert.Equal(
            1,
            bicep.Split("defaultTtl", StringSplitOptions.None).Length - 1
        );
    }

    [Fact]
    public void TheStaticWebAppRuleSetsNoHeaderSoTheHostsPerRoleHeaderStands()
    {
        JsonNode config = JsonNode.Parse(
            File.ReadAllText(
                SiteFiles.ResolveSiteRoot(
                    "../../Webs/NashaSite/public/staticwebapp.config.json"
                )
            )
        )!;
        System.Collections.Generic.List<(string Route, string? Cache)> routes =
            config["routes"]!
                .AsArray()
                .Select(route =>
                    (
                        Route: (string)route!["route"]!,
                        Cache: (string?)route["headers"]?["Cache-Control"]
                    )
                )
                .ToList();

        int readingsIdx = routes.FindIndex(route =>
            route.Route == "/api/readings"
        );
        int apiIdx = routes.FindIndex(route => route.Route == "/api/*");

        Assert.True(readingsIdx >= 0 && readingsIdx < apiIdx);
        // A static header would also be put on a signed-in answer.
        Assert.Null(routes[readingsIdx].Cache);
        Assert.Equal("no-store", routes[apiIdx].Cache);
        Assert.Equal("public, max-age=60", ReadingsApi.PublicCacheControl);
        Assert.Equal("private, no-store", ReadingsApi.PrivateCacheControl);
    }

    [Fact]
    public void TheCursorRoundTripsAndRefusesJunk()
    {
        string cursor = ReadingCursor.Encode(_now, "reading:m-aaaaaaaa:x:push");

        Assert.True(
            ReadingCursor.TryDecode(
                cursor,
                out DateTimeOffset at,
                out string id
            )
        );
        Assert.Equal(_now, at);
        Assert.Equal("reading:m-aaaaaaaa:x:push", id);
        Assert.False(ReadingCursor.TryDecode("junk", out _, out _));
        Assert.False(ReadingCursor.TryDecode(null, out _, out _));
        Assert.False(
            ReadingCursor.TryDecode(
                Convert.ToBase64String("12|series:x"u8.ToArray()),
                out _,
                out _
            )
        );
    }

    [Theory]
    [InlineData("m-abc12345", true)]
    [InlineData("m-ABC12345", false)]
    [InlineData("m-abc1234", false)]
    [InlineData("m-abc123456", false)]
    [InlineData("x-abc12345", false)]
    [InlineData("m-abc 2345", false)]
    [InlineData(null, false)]
    public void ASeriesIdIsMAndEightLettersOrDigits(string? id, bool valid)
    {
        Assert.Equal(valid, ReadingIds.IsSeriesId(id));
    }

    [Fact]
    public void TheOptionsDefaultsAreTheDocumentedOnesAndAreValid()
    {
        ReadingsOptions options = new();

        Assert.Equal(90, options.RetainDays);
        Assert.Equal(7_776_000, options.RetainSeconds);
        Assert.Equal(TimeSpan.FromMinutes(1), options.LatestInterval);
        Assert.Equal(TimeSpan.FromHours(1), options.HistoryInterval);
        Assert.True(
            new ReadingsOptionsValidator().Validate(null, options).Succeeded
        );
    }

    [Theory]
    [InlineData(0, 60, 60, false)]
    [InlineData(1, 60, 60, true)]
    [InlineData(365, 60, 60, true)]
    [InlineData(366, 60, 60, false)]
    [InlineData(90, 0, 60, false)]
    [InlineData(90, 1, 60, true)]
    [InlineData(90, 3600, 60, true)]
    [InlineData(90, 3601, 60, false)]
    [InlineData(90, 60, 0, false)]
    [InlineData(90, 60, 1440, true)]
    [InlineData(90, 60, 1441, false)]
    public void TheOptionsAreHeldToTheirRangesOnTheEdge(
        int days,
        int latestSeconds,
        int historyMinutes,
        bool valid
    )
    {
        ValidateOptionsResult result = new ReadingsOptionsValidator().Validate(
            null,
            new ReadingsOptions
            {
                RetainDays = days,
                LatestIntervalSeconds = latestSeconds,
                HistoryIntervalMinutes = historyMinutes,
            }
        );

        Assert.Equal(valid, result.Succeeded);
    }

    [Fact]
    public async Task TheDefaultUsageAnswerIsNotUsedAndTheReaderGivesTheLatest()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();

        int users = await new NotUsedReadingsUsage().CountUsersAsync(
            Vessels.Nasha,
            ReadingsApiFixture.Port,
            CancellationToken.None
        );
        LatestReading? latest = await new ReadingsReader(
            fixture.Store
        ).GetLatestAsync(
            Vessels.Nasha,
            ReadingsApiFixture.Port,
            CancellationToken.None
        );

        Assert.Equal(0, users);
        Assert.Equal(412, latest?.Value);
        Assert.Null(
            await new ReadingsReader(fixture.Store).GetLatestAsync(
                Vessels.Nasha,
                "m-zzzzzzzz",
                CancellationToken.None
            )
        );
    }

    [Fact]
    public void TheRegistrationGivesTheLogbooksUsageAnswerAndTheReader()
    {
        using ApiHarness harness = new();

        Assert.IsType<LogbookReadingsUsage>(harness.Get<IReadingsUsage>());
        Assert.IsType<ReadingsReader>(harness.Get<IReadingsReader>());
        Assert.NotNull(harness.Get<ReadingsFeed>());
    }
}
