/*
 * Module Name
 *
 *      ReadingsApiFacts.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 4
 *      docs/architecture/readings/readings.md section 5
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The readings API: the role matrix with literal expectations for every
 *      route and caller, the public answer holding no feed, key, Owner-only
 *      series or history, the cache decision per role, the series rules and
 *      limits, the delete refused while a job follows the series, the audit
 *      entries, and the rate limits.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Readings;
using Xunit;

namespace NashaLib.Tests;

internal sealed class FakeReadingsUsage : IReadingsUsage
{
    public int Users { get; set; }

    public Task<int> CountUsersAsync(
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    ) => Task.FromResult(Users);
}

internal sealed class ReadingsApiFixture
{
    public const string Port = "m-aaaaaaaa";

    public const string Secret = "m-bbbbbbbb";

    public const string FeedPath = "propulsion.port.runTime";

    public static readonly Guid OwnerId = new(
        "dddddddd-0000-4000-8000-000000000001"
    );

    public ReadingsApiFixture()
    {
        Store = new InMemoryReadingsStore(Clock);
        ReadingsWriter writer = new(
            Clock,
            new TestOptionsMonitor<ReadingsOptions>(new ReadingsOptions())
        );
        ReadingsRecorder recorder = new(
            Store,
            writer,
            new TestOptionsMonitor<ReadingsOptions>(new ReadingsOptions())
        );
        Feed = new ReadingsFeed(Store, recorder, Audit, Clock);
        Recorder = recorder;
        Api = new ReadingsApi(
            Store,
            recorder,
            Feed,
            Usage,
            Audit,
            new RoleGuard(),
            Limiter,
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            Clock,
            new FakeLogger<ReadingsApi>()
        );
    }

    public FixedTimeProvider Clock { get; } = new(ReadingFixtures.Now);

    public IReadingsStore Store { get; }

    public ReadingsRecorder Recorder { get; }

    public ReadingsFeed Feed { get; }

    public InMemoryAuditLog Audit { get; } = new();

    public FakeReadingsUsage Usage { get; } = new();

    public RateLimiter Limiter { get; } = TestRateLimiter.New();

    public ReadingsApi Api { get; }

    public static NashaPrincipal As(LogbookCaller caller) =>
        caller switch
        {
            LogbookCaller.Anonymous => NashaPrincipal.Anonymous,
            LogbookCaller.Guest => ApiHarness.SignedIn(Id(5)),
            LogbookCaller.Lookout => ApiHarness.SignedIn(Id(4), Role.Lookout),
            LogbookCaller.Crew => ApiHarness.SignedIn(Id(3), Role.Crew),
            LogbookCaller.Editor => ApiHarness.SignedIn(Id(2), Role.Editor),
            LogbookCaller.Owner => ApiHarness.SignedIn(OwnerId, Role.Owner),
            _ => throw new ArgumentOutOfRangeException(nameof(caller)),
        };

    private static Guid Id(int number) =>
        new($"dddddddd-0000-4000-8000-00000000000{number}");

    public const string CrewOnly = "m-ffffffff";

    public const string EditorOnly = "m-eeeeeeee";

    public const string LookoutOnly = "m-llllllll";

    // One series for each audience; the Public one has a feed. Every one has
    // a reading of 412.
    public async Task SeedAsync()
    {
        (string Id, string Name, SeriesAudience Audience, int Age)[] all =
        [
            (Port, "Port engine hours", SeriesAudience.Public, 30),
            (CrewOnly, "Crew counter", SeriesAudience.Crew, 20),
            (LookoutOnly, "Lookout counter", SeriesAudience.Lookout, 15),
            (EditorOnly, "Editor counter", SeriesAudience.Editor, 10),
            (Secret, "Hidden counter", SeriesAudience.Owner, 0),
        ];
        foreach (
            (string id, string name, SeriesAudience audience, int age) in all
        )
        {
            await Store.CreateSeriesAsync(
                ReadingFixtures.Series() with
                {
                    Id = id,
                    Name = name,
                    Audience = audience,
                    CreatedAt = ReadingFixtures.Now.AddDays(-age),
                    Feed =
                        id == Port
                            ? new SeriesFeed(FeedPath, 0.000277778, 0)
                            : null,
                },
                CancellationToken.None
            );
            await Recorder.AddAsync(
                Vessels.Nasha,
                id,
                ReadingFixtures.Manual(412, ReadingFixtures.Now.AddDays(-1)),
                CancellationToken.None
            );
        }
    }

    public Task<Result<ReadingsReadResult>> GetAsync(
        NashaPrincipal principal,
        string? series = null,
        string? address = "203.0.113.7",
        string? limit = null,
        string? cursor = null
    ) =>
        Api.GetAsync(
            principal,
            new ReadingsGetQuery(series, null, null, cursor, limit, address),
            CancellationToken.None
        );

    public static SeriesRequest Request(
        string name = "Generator hours",
        string unit = "h",
        SeriesAudience? audience = null,
        FeedRequest? feed = null
    ) =>
        new(name, unit, feed)
        {
            Kind = SeriesKind.Counter,
            Audience = audience,
        };

    public Task<Result<SeriesWriteResult>> SaveAsync(
        NashaPrincipal principal,
        string seriesId,
        SeriesRequest? request,
        string vessel = Vessels.Nasha
    ) =>
        Api.SaveSeriesAsync(
            principal,
            new SaveSeriesCommand(vessel, seriesId, request),
            CancellationToken.None
        );

    public Task<Result<SeriesResponse>> AddAsync(
        NashaPrincipal principal,
        string seriesId,
        double value,
        bool acceptLower = false,
        string vessel = Vessels.Nasha,
        DateTimeOffset? at = null
    ) =>
        Api.AddReadingAsync(
            principal,
            new AddReadingCommand(
                vessel,
                seriesId,
                new AddReadingRequest(
                    value,
                    at ?? ReadingFixtures.Now,
                    acceptLower
                )
            ),
            CancellationToken.None
        );

    public Task<Result<SeriesResponse>> CorrectAsync(
        NashaPrincipal principal,
        string seriesId,
        double value,
        string vessel = Vessels.Nasha
    ) =>
        Api.CorrectLatestAsync(
            principal,
            new CorrectLatestCommand(
                vessel,
                seriesId,
                new CorrectLatestRequest(value)
            ),
            CancellationToken.None
        );

    public Task<Result> DeleteAsync(
        NashaPrincipal principal,
        string seriesId,
        string vessel = Vessels.Nasha
    ) =>
        Api.DeleteSeriesAsync(
            principal,
            vessel,
            seriesId,
            CancellationToken.None
        );
}

public sealed class ReadingsApiFacts
{
    // The literal matrix: who may do each write on the real boat. True means
    // the call goes through; false means a Forbidden (401 when not signed in,
    // 403 when signed in).
    [Theory]
    [InlineData(LogbookCaller.Anonymous, false, false, false)]
    [InlineData(LogbookCaller.Guest, false, false, false)]
    [InlineData(LogbookCaller.Lookout, false, false, false)]
    [InlineData(LogbookCaller.Crew, false, false, false)]
    [InlineData(LogbookCaller.Editor, false, true, true)]
    [InlineData(LogbookCaller.Owner, true, true, true)]
    public async Task EachWriteRouteIsOpenToExactlyItsRoles(
        LogbookCaller caller,
        bool manageSeries,
        bool addReading,
        bool correctLatest
    )
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal who = ReadingsApiFixture.As(caller);

        Result<SeriesWriteResult> save = await fixture.SaveAsync(
            who,
            "m-cccccccc",
            ReadingsApiFixture.Request()
        );
        Result<SeriesWriteResult> change = await fixture.SaveAsync(
            who,
            ReadingsApiFixture.Port,
            ReadingsApiFixture.Request("Renamed")
        );
        Result add = await fixture.AddAsync(who, ReadingsApiFixture.Port, 413);
        Result correct = await fixture.CorrectAsync(
            who,
            ReadingsApiFixture.Port,
            411
        );
        Result remove = await fixture.DeleteAsync(who, ReadingsApiFixture.Port);

        Assert.Equal(manageSeries, save.IsSuccess);
        Assert.Equal(manageSeries, change.IsSuccess);
        Assert.Equal(addReading, add.IsSuccess);
        Assert.Equal(correctLatest, correct.IsSuccess);
        Assert.Equal(manageSeries, remove.IsSuccess);
        foreach (
            (bool allowed, Result result) in new[]
            {
                (manageSeries, (Result)save),
                (manageSeries, change),
                (addReading, add),
                (correctLatest, correct),
                (manageSeries, remove),
            }
        )
        {
            if (!allowed)
            {
                Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
                Assert.Equal(
                    caller == LogbookCaller.Anonymous ? 401 : 403,
                    ApiProblems.StatusCodeFor(
                        result.Error!,
                        caller != LogbookCaller.Anonymous
                    )
                );
            }
        }
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous, false)]
    [InlineData(LogbookCaller.Guest, false)]
    [InlineData(LogbookCaller.Lookout, false)]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task OnTheSimulatedVesselEveryWriteNeedsAnEditor(
        LogbookCaller caller,
        bool allowed
    )
    {
        ReadingsApiFixture fixture = new();
        NashaPrincipal owner = ReadingsApiFixture.As(LogbookCaller.Owner);
        await fixture.SaveAsync(
            owner,
            "m-simsimsi",
            ReadingsApiFixture.Request(),
            Vessels.Sim
        );
        NashaPrincipal who = ReadingsApiFixture.As(caller);

        Result add = await fixture.AddAsync(
            who,
            "m-simsimsi",
            5,
            vessel: Vessels.Sim
        );

        Assert.Equal(allowed, add.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(ErrorKind.Forbidden, add.Error?.Kind);
        }
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundForTheOwnerToo()
    {
        ReadingsApiFixture fixture = new();
        NashaPrincipal owner = ReadingsApiFixture.As(LogbookCaller.Owner);

        Result save = await fixture.SaveAsync(
            owner,
            "m-cccccccc",
            ReadingsApiFixture.Request(),
            "nosuch"
        );
        Result add = await fixture.AddAsync(
            owner,
            "m-cccccccc",
            1,
            vessel: "nosuch"
        );

        Assert.Equal(ErrorKind.NotFound, save.Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, add.Error?.Kind);
    }

    [Theory]
    [InlineData("m-zzzzzzzz")]
    [InlineData("nonsense")]
    [InlineData("m-AAAAAAAA")]
    [InlineData("m-aaaaaaa")]
    public async Task ASeriesThatDoesNotExistOrIsNamedBadlyIsNotFound(
        string seriesId
    )
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal owner = ReadingsApiFixture.As(LogbookCaller.Owner);

        Assert.Equal(
            ErrorKind.NotFound,
            (await fixture.AddAsync(owner, seriesId, 1)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await fixture.CorrectAsync(owner, seriesId, 1)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await fixture.DeleteAsync(owner, seriesId)).Error?.Kind
        );
    }

    [Theory]
    [InlineData(LogbookCaller.Crew, false, false, false)]
    [InlineData(LogbookCaller.Lookout, true, false, false)]
    [InlineData(LogbookCaller.Editor, true, true, false)]
    [InlineData(LogbookCaller.Owner, true, true, true)]
    public async Task ASeriesAboveTheCallersLevelDoesNotExistOnAnyRoute(
        LogbookCaller caller,
        bool lookoutSeries,
        bool editorSeries,
        bool ownerSeries
    )
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal who = ReadingsApiFixture.As(caller);
        bool writes = caller is LogbookCaller.Editor or LogbookCaller.Owner;

        foreach (
            (string id, bool visible) in new[]
            {
                (ReadingsApiFixture.CrewOnly, true),
                (ReadingsApiFixture.LookoutOnly, lookoutSeries),
                (ReadingsApiFixture.EditorOnly, editorSeries),
                (ReadingsApiFixture.Secret, ownerSeries),
            }
        )
        {
            Result<ReadingsReadResult> history = await fixture.GetAsync(
                who,
                id
            );
            Assert.Equal(visible, history.IsSuccess);
            if (!visible)
            {
                Assert.Equal(ErrorKind.NotFound, history.Error?.Kind);
            }

            // Only an Editor or the Owner writes; for them a series above
            // their level does not exist either.
            Result<SeriesResponse> add = await fixture.AddAsync(who, id, 500);
            Assert.Equal(writes && visible, add.IsSuccess);
            Assert.Equal(
                writes
                    ? (visible ? null : ErrorKind.NotFound)
                    : ErrorKind.Forbidden,
                add.Error?.Kind
            );
        }

        Result<SeriesResponse> correct = await fixture.CorrectAsync(
            who,
            ReadingsApiFixture.Secret,
            1
        );
        Assert.Equal(
            writes
                ? (ownerSeries ? null : ErrorKind.NotFound)
                : ErrorKind.Forbidden,
            correct.Error?.Kind
        );
    }

    // ---- the one GET

    [Theory]
    [InlineData(LogbookCaller.Anonymous, true)]
    [InlineData(LogbookCaller.Guest, false)]
    public async Task APublicAnswerHoldsOnlyPublicSeriesWithNoFeedKeyAudienceOrHistory(
        LogbookCaller caller,
        bool cacheable
    )
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();

        // Asking for a series' history changes nothing for these callers.
        ReadingsReadResult result = (
            await fixture.GetAsync(
                ReadingsApiFixture.As(caller),
                ReadingsApiFixture.Port
            )
        ).Value;
        string json = JsonSerializer.Serialize(
            result.Body,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        Assert.Equal(cacheable, result.Cacheable);
        SeriesResponse only = Assert.Single(result.Body.Series);
        Assert.Equal(ReadingsApiFixture.Port, only.Id);
        Assert.Equal(412, only.Value);
        Assert.Null(only.Feed);
        Assert.Null(only.Key);
        Assert.Null(only.Audience);
        Assert.Null(result.Body.History);
        Assert.Null(result.Body.SeenPaths);
        Assert.DoesNotContain("feed", json);
        Assert.DoesNotContain("propulsion", json);
        Assert.DoesNotContain("key", json);
        Assert.DoesNotContain("audience", json);
        Assert.DoesNotContain("Crew counter", json);
        Assert.DoesNotContain("Editor counter", json);
        Assert.DoesNotContain("history", json);
        Assert.DoesNotContain("Hidden", json);
        Assert.DoesNotContain(ReadingsApiFixture.Secret, json);
    }

    [Theory]
    [InlineData(LogbookCaller.Crew, 2)]
    [InlineData(LogbookCaller.Lookout, 3)]
    [InlineData(LogbookCaller.Editor, 4)]
    public async Task EachLevelSeesThePublicAndEverythingBelowItWithTheFeed(
        LogbookCaller caller,
        int count
    )
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();

        ReadingsReadResult result = (
            await fixture.GetAsync(ReadingsApiFixture.As(caller))
        ).Value;

        Assert.False(result.Cacheable);
        Assert.Equal(count, result.Body.Series.Count);
        Assert.DoesNotContain(result.Body.Series, series =>
            series.Id == ReadingsApiFixture.Secret
        );
        SeriesResponse port = result.Body.Series.Single(series =>
            series.Id == ReadingsApiFixture.Port
        );
        Assert.Equal(ReadingsApiFixture.FeedPath, port.Feed?.Path);
        Assert.Equal(SeriesAudience.Public, port.Audience);
        Assert.Null(result.Body.SeenPaths);
    }

    [Fact]
    public async Task TheOwnerSeesEverySeriesAndTheSeenPaths()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        await fixture.Store.UpdateMetaAsync(
            Vessels.Nasha,
            meta =>
                meta with
                {
                    Seen =
                    [
                        new SeenPath("environment.wind", ReadingFixtures.Now),
                    ],
                },
            CancellationToken.None
        );

        ReadingsReadResult result = (
            await fixture.GetAsync(ReadingsApiFixture.As(LogbookCaller.Owner))
        ).Value;

        Assert.False(result.Cacheable);
        Assert.Equal(
            [
                ReadingsApiFixture.Port,
                ReadingsApiFixture.CrewOnly,
                ReadingsApiFixture.LookoutOnly,
                ReadingsApiFixture.EditorOnly,
                ReadingsApiFixture.Secret,
            ],
            result.Body.Series.Select(series => series.Id)
        );
        Assert.Equal(["environment.wind"], result.Body.SeenPaths);
    }

    [Fact]
    public async Task CrewGetTheHistoryNewestFirstWithACursor()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal editor = ReadingsApiFixture.As(LogbookCaller.Editor);
        for (int step = 1; step <= 4; step++)
        {
            await fixture.AddAsync(
                editor,
                ReadingsApiFixture.Port,
                412 + step,
                at: ReadingFixtures.Now.AddHours(-step).AddMinutes(-30)
            );
        }

        ReadingsReadResult first = (
            await fixture.GetAsync(editor, ReadingsApiFixture.Port, limit: "2")
        ).Value;
        ReadingsReadResult second = (
            await fixture.GetAsync(
                editor,
                ReadingsApiFixture.Port,
                limit: "2",
                cursor: first.Body.History!.NextCursor
            )
        ).Value;

        Assert.Equal(ReadingsApiFixture.Port, first.Body.History!.SeriesId);
        Assert.Equal(2, first.Body.History.Items.Count);
        Assert.NotNull(first.Body.History.NextCursor);
        Assert.True(
            first.Body.History.Items[0].At > first.Body.History.Items[1].At
        );
        Assert.True(
            first.Body.History.Items[1].At > second.Body.History!.Items[0].At
        );
    }

    [Theory]
    [InlineData("0")]
    [InlineData("501")]
    [InlineData("many")]
    public async Task ABadLimitOrCursorIsAValidationError(string limit)
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal crew = ReadingsApiFixture.As(LogbookCaller.Crew);

        Result<ReadingsReadResult> badLimit = await fixture.GetAsync(
            crew,
            ReadingsApiFixture.Port,
            limit: limit
        );
        Result<ReadingsReadResult> badCursor = await fixture.GetAsync(
            crew,
            ReadingsApiFixture.Port,
            cursor: "junk"
        );

        Assert.Equal(ErrorKind.Validation, badLimit.Error?.Kind);
        Assert.Equal(ErrorKind.Validation, badCursor.Error?.Kind);
    }

    [Fact]
    public async Task TheLargestAllowedLimitIsAccepted()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();

        Result<ReadingsReadResult> result = await fixture.GetAsync(
            ReadingsApiFixture.As(LogbookCaller.Crew),
            ReadingsApiFixture.Port,
            limit: "500"
        );

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task ThePublicAnswerIsLimitedPerAddressButCrewAreNot()
    {
        ReadingsApiFixture fixture = new();
        int limit = SiteOptions.DefaultPublicRateLimitPerMinute;
        for (int call = 0; call < limit; call++)
        {
            Assert.True(
                (
                    await fixture.GetAsync(
                        NashaPrincipal.Anonymous,
                        address: "198.51.100.1"
                    )
                ).IsSuccess
            );
        }

        Result<ReadingsReadResult> limited = await fixture.GetAsync(
            NashaPrincipal.Anonymous,
            address: "198.51.100.1"
        );
        Result<ReadingsReadResult> other = await fixture.GetAsync(
            NashaPrincipal.Anonymous,
            address: "198.51.100.2"
        );
        Result<ReadingsReadResult> crew = await fixture.GetAsync(
            ReadingsApiFixture.As(LogbookCaller.Crew),
            address: "198.51.100.1"
        );
        fixture.Clock.Advance(RateLimitPolicies.PublicReadings.Window);
        Result<ReadingsReadResult> later = await fixture.GetAsync(
            NashaPrincipal.Anonymous,
            address: "198.51.100.1"
        );

        Assert.Equal(ErrorKind.RateLimited, limited.Error?.Kind);
        Assert.True(other.IsSuccess);
        Assert.True(crew.IsSuccess);
        Assert.True(later.IsSuccess);
    }

    [Fact]
    public void TheCacheHeaderIsPublicOnlyForTheCacheableAnswer()
    {
        DefaultHttpContext cacheable = new();
        DefaultHttpContext signedIn = new();

        ReadingsApi.MarkCache(cacheable.Response, true);
        ReadingsApi.MarkCache(signedIn.Response, false);

        Assert.Equal(
            "public, max-age=60",
            cacheable.Response.Headers.CacheControl.ToString()
        );
        Assert.Equal(
            "private, no-store",
            signedIn.Response.Headers.CacheControl.ToString()
        );
    }

    // ---- series

    [Fact]
    public async Task TheOwnerMakesAThenChangesASeriesAndTheFeedRaisesTheVersion()
    {
        ReadingsApiFixture fixture = new();
        NashaPrincipal owner = ReadingsApiFixture.As(LogbookCaller.Owner);

        SeriesWriteResult made = (
            await fixture.SaveAsync(
                owner,
                "m-cccccccc",
                ReadingsApiFixture.Request(
                    feed: new FeedRequest(" generator.runTime ", 1, 0)
                )
            )
        ).Value;
        int afterMake = (
            await fixture.Store.GetMetaAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        ).RecordedPathsVersion;
        SeriesWriteResult renamed = (
            await fixture.SaveAsync(
                owner,
                "m-cccccccc",
                ReadingsApiFixture.Request(
                    "Generator",
                    feed: new FeedRequest("generator.runTime", 1, 0)
                )
            )
        ).Value;
        int afterRename = (
            await fixture.Store.GetMetaAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        ).RecordedPathsVersion;
        await fixture.SaveAsync(
            owner,
            "m-cccccccc",
            ReadingsApiFixture.Request("Generator", feed: null)
        );
        int afterDrop = (
            await fixture.Store.GetMetaAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        ).RecordedPathsVersion;

        Assert.True(made.Created);
        Assert.False(renamed.Created);
        Assert.Equal("generator.runTime", made.Series.Feed?.Path);
        Assert.Equal(2, afterMake);
        Assert.Equal(2, afterRename);
        Assert.Equal(3, afterDrop);
        Assert.Equal(
            ["series.save", "series.save", "series.save"],
            fixture.Audit.Entries.Select(entry => entry.Action)
        );
        Assert.Equal(["name"], fixture.Audit.Entries[1].ChangedFields);
    }

    [Fact]
    public async Task ARenameKeepsTheLatestAndTheReadings()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal owner = ReadingsApiFixture.As(LogbookCaller.Owner);

        await fixture.SaveAsync(
            owner,
            ReadingsApiFixture.Port,
            ReadingsApiFixture.Request("Starboard hours")
        );

        ReadingSeries kept = (
            await fixture.Store.GetSeriesAsync(
                Vessels.Nasha,
                ReadingsApiFixture.Port,
                CancellationToken.None
            )
        )!;
        Assert.Equal("Starboard hours", kept.Name);
        Assert.Equal(412, kept.Latest?.Value);
        Assert.Null(kept.Feed);
    }

    [Theory]
    [InlineData(60, 10, true)]
    [InlineData(61, 10, false)]
    [InlineData(1, 10, true)]
    [InlineData(0, 10, false)]
    [InlineData(10, 11, false)]
    public async Task TheNameAndUnitLengthsAreHeldOnTheLimit(
        int nameLength,
        int unitLength,
        bool accepted
    )
    {
        ReadingsApiFixture fixture = new();

        Result<SeriesWriteResult> result = await fixture.SaveAsync(
            ReadingsApiFixture.As(LogbookCaller.Owner),
            "m-cccccccc",
            ReadingsApiFixture.Request(
                new string('n', nameLength),
                new string('u', unitLength)
            )
        );

        Assert.Equal(accepted, result.IsSuccess);
    }

    [Fact]
    public async Task ANameIsUniqueAmongTheVesselsSeriesIgnoringCase()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal owner = ReadingsApiFixture.As(LogbookCaller.Owner);

        Result<SeriesWriteResult> clash = await fixture.SaveAsync(
            owner,
            "m-cccccccc",
            ReadingsApiFixture.Request("PORT ENGINE HOURS")
        );
        Result<SeriesWriteResult> itself = await fixture.SaveAsync(
            owner,
            ReadingsApiFixture.Port,
            ReadingsApiFixture.Request("PORT ENGINE HOURS")
        );

        Assert.Contains("name", clash.Error!.FieldErrors!.Keys);
        Assert.True(itself.IsSuccess);
    }

    [Fact]
    public async Task AVesselCanHaveFiftySeriesAndNotFiftyOne()
    {
        ReadingsApiFixture fixture = new();
        NashaPrincipal owner = ReadingsApiFixture.As(LogbookCaller.Owner);
        for (int number = 0; number < ReadingLimits.MaxSeries; number++)
        {
            Result<SeriesWriteResult> made = await fixture.SaveAsync(
                owner,
                $"m-{number:D8}",
                ReadingsApiFixture.Request($"Meter {number}")
            );
            Assert.True(made.IsSuccess);
        }

        Result<SeriesWriteResult> over = await fixture.SaveAsync(
            owner,
            "m-99999999",
            ReadingsApiFixture.Request("One more")
        );
        Result<SeriesWriteResult> change = await fixture.SaveAsync(
            owner,
            "m-00000001",
            ReadingsApiFixture.Request("Meter one")
        );

        Assert.Equal(ErrorKind.Validation, over.Error?.Kind);
        Assert.True(change.IsSuccess);
    }

    [Fact]
    public async Task TheKindOfASeriesNeverChanges()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();

        Result<SeriesWriteResult> change = await fixture.SaveAsync(
            ReadingsApiFixture.As(LogbookCaller.Owner),
            ReadingsApiFixture.Port,
            ReadingsApiFixture.Request() with
            {
                Kind = SeriesKind.Event,
            }
        );

        Assert.Contains("kind", change.Error!.FieldErrors!.Keys);
    }

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(0, 0, false)]
    [InlineData(double.NaN, 0, false)]
    [InlineData(1, double.PositiveInfinity, false)]
    [InlineData(-273.15, 0, true)]
    public async Task AFeedNeedsAScaleOtherThanZeroAndFiniteNumbers(
        double scale,
        double offset,
        bool accepted
    )
    {
        ReadingsApiFixture fixture = new();

        Result<SeriesWriteResult> result = await fixture.SaveAsync(
            ReadingsApiFixture.As(LogbookCaller.Owner),
            "m-cccccccc",
            ReadingsApiFixture.Request(
                feed: new FeedRequest("a.b", scale, offset)
            )
        );

        Assert.Equal(accepted, result.IsSuccess);
    }

    [Fact]
    public async Task TwoSeriesCannotReadTheSamePath()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();

        Result<SeriesWriteResult> result = await fixture.SaveAsync(
            ReadingsApiFixture.As(LogbookCaller.Owner),
            "m-cccccccc",
            ReadingsApiFixture.Request(
                feed: new FeedRequest(ReadingsApiFixture.FeedPath, 1, 0)
            )
        );

        Assert.Contains("feed.path", result.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task AFeedPathAtTheLengthLimitIsAcceptedAndOneMoreIsNot()
    {
        ReadingsApiFixture fixture = new();
        NashaPrincipal owner = ReadingsApiFixture.As(LogbookCaller.Owner);

        Result<SeriesWriteResult> on = await fixture.SaveAsync(
            owner,
            "m-cccccccc",
            ReadingsApiFixture.Request(
                feed: new FeedRequest(
                    new string('p', ReadingLimits.MaxPathLength),
                    1,
                    0
                )
            )
        );
        Result<SeriesWriteResult> over = await fixture.SaveAsync(
            owner,
            "m-dddddddd",
            ReadingsApiFixture.Request(
                "Other",
                feed: new FeedRequest(
                    new string('q', ReadingLimits.MaxPathLength + 1),
                    1,
                    0
                )
            )
        );

        Assert.True(on.IsSuccess);
        Assert.Contains("feed.path", over.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public async Task AMissingBodyIsAValidationError()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal owner = ReadingsApiFixture.As(LogbookCaller.Owner);

        Assert.Equal(
            ErrorKind.Validation,
            (await fixture.SaveAsync(owner, "m-cccccccc", null)).Error?.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await fixture.Api.AddReadingAsync(
                    owner,
                    new AddReadingCommand(
                        Vessels.Nasha,
                        ReadingsApiFixture.Port,
                        null
                    ),
                    CancellationToken.None
                )
            )
                .Error
                ?.Kind
        );
    }

    // ---- delete

    [Fact]
    public async Task ASeriesThatAJobFollowsCannotBeDeletedAndNothingIsRemoved()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        fixture.Usage.Users = 2;

        Result refused = await fixture.DeleteAsync(
            ReadingsApiFixture.As(LogbookCaller.Owner),
            ReadingsApiFixture.Port
        );

        Assert.Equal(ErrorKind.Busy, refused.Error?.Kind);
        Assert.Contains("2", refused.Error!.Message);
        Assert.Equal(409, ApiProblems.StatusCodeFor(refused.Error, true));
        Assert.NotNull(
            await fixture.Store.GetSeriesAsync(
                Vessels.Nasha,
                ReadingsApiFixture.Port,
                CancellationToken.None
            )
        );
        Assert.DoesNotContain(fixture.Audit.Entries, entry =>
            entry.Action == "series.remove"
        );
    }

    [Fact]
    public async Task ADeleteRemovesTheSeriesItsReadingsAndRaisesTheVersionWhenFed()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal owner = ReadingsApiFixture.As(LogbookCaller.Owner);

        Result removed = await fixture.DeleteAsync(
            owner,
            ReadingsApiFixture.Port
        );
        Result again = await fixture.DeleteAsync(
            owner,
            ReadingsApiFixture.Port
        );

        Assert.True(removed.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, again.Error?.Kind);
        Assert.Empty(
            (
                await fixture.Store.ListReadingsAsync(
                    new ReadingsQuery(Vessels.Nasha, ReadingsApiFixture.Port),
                    CancellationToken.None
                )
            ).Items
        );
        Assert.Equal(
            2,
            (
                await fixture.Store.GetMetaAsync(
                    Vessels.Nasha,
                    CancellationToken.None
                )
            ).RecordedPathsVersion
        );
        Assert.Equal("series.remove", fixture.Audit.Entries.Single().Action);
    }

    // ---- readings

    [Fact]
    public async Task AnEditorAddsAReadingAndItIsAudited()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();

        SeriesResponse added = (
            await fixture.AddAsync(
                ReadingsApiFixture.As(LogbookCaller.Editor),
                ReadingsApiFixture.Port,
                415.5
            )
        ).Value;

        Assert.Equal(415.5, added.Value);
        Assert.Equal(ReadingSource.Manual, added.Source);
        AuditEntry entry = fixture.Audit.Entries.Single();
        Assert.Equal("reading.add", entry.Action);
        Assert.Equal(ReadingsApiFixture.Port, entry.TargetId);
        Assert.Equal(["value", "at"], entry.ChangedFields);
    }

    [Fact]
    public async Task ALowerReadingNeedsAcceptLowerAndTheAuditSaysSo()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal editor = ReadingsApiFixture.As(LogbookCaller.Editor);

        Result<SeriesResponse> refused = await fixture.AddAsync(
            editor,
            ReadingsApiFixture.Port,
            12
        );
        Result<SeriesResponse> accepted = await fixture.AddAsync(
            editor,
            ReadingsApiFixture.Port,
            12,
            acceptLower: true
        );

        Assert.Contains(
            ReadingsWriter.AcceptLowerField,
            refused.Error!.FieldErrors!.Keys
        );
        Assert.Equal(12, accepted.Value.Value);
        Assert.Contains(
            "acceptLower",
            fixture.Audit.Entries.Single().ChangedFields
        );
    }

    [Fact]
    public async Task ATimeFiveMinutesAheadIsAcceptedAndOneSecondMoreIsNot()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal editor = ReadingsApiFixture.As(LogbookCaller.Editor);

        Result<SeriesResponse> on = await fixture.AddAsync(
            editor,
            ReadingsApiFixture.Port,
            420,
            at: ReadingFixtures.Now.AddMinutes(5)
        );
        Result<SeriesResponse> over = await fixture.AddAsync(
            editor,
            ReadingsApiFixture.Port,
            421,
            at: ReadingFixtures.Now.AddMinutes(5).AddSeconds(1)
        );

        Assert.True(on.IsSuccess);
        Assert.Equal(ErrorKind.Validation, over.Error?.Kind);
    }

    [Fact]
    public async Task ARepeatedDoubleClickWritesTheReadingOnce()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal editor = ReadingsApiFixture.As(LogbookCaller.Editor);

        await fixture.AddAsync(editor, ReadingsApiFixture.Port, 420);
        await fixture.AddAsync(editor, ReadingsApiFixture.Port, 420);

        ReadingPage page = await fixture.Store.ListReadingsAsync(
            new ReadingsQuery(Vessels.Nasha, ReadingsApiFixture.Port),
            CancellationToken.None
        );
        Assert.Equal(2, page.Items.Count);
    }

    [Fact]
    public async Task AnEditorCorrectsAManualLatestAndTheAuditHoldsOldAndNew()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();

        SeriesResponse corrected = (
            await fixture.CorrectAsync(
                ReadingsApiFixture.As(LogbookCaller.Editor),
                ReadingsApiFixture.Port,
                410.25
            )
        ).Value;

        Assert.Equal(410.25, corrected.Value);
        AuditEntry entry = fixture.Audit.Entries.Single();
        Assert.Equal("reading.correct", entry.Action);
        Assert.Equal(
            ["value", "value.old=412", "value.new=410.25"],
            entry.ChangedFields
        );
    }

    [Fact]
    public async Task OnlyTheOwnerCorrectsAReadingFromTheBoat()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        await fixture.Recorder.AddAsync(
            Vessels.Nasha,
            ReadingsApiFixture.Port,
            ReadingFixtures.Push(413, ReadingFixtures.Now.AddMinutes(-1)),
            CancellationToken.None
        );

        Result<SeriesResponse> editor = await fixture.CorrectAsync(
            ReadingsApiFixture.As(LogbookCaller.Editor),
            ReadingsApiFixture.Port,
            1
        );
        Result<SeriesResponse> owner = await fixture.CorrectAsync(
            ReadingsApiFixture.As(LogbookCaller.Owner),
            ReadingsApiFixture.Port,
            1
        );

        Assert.Equal(ErrorKind.Forbidden, editor.Error?.Kind);
        Assert.Equal(1, owner.Value.Value);
    }

    [Fact]
    public async Task WritesAreLimitedPerPerson()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal editor = ReadingsApiFixture.As(LogbookCaller.Editor);
        for (int call = 0; call < ReadingsApi.WritesPerMinute; call++)
        {
            Assert.True(
                (
                    await fixture.AddAsync(
                        editor,
                        ReadingsApiFixture.Port,
                        500,
                        at: ReadingFixtures.Now.AddSeconds(call)
                    )
                ).IsSuccess
            );
        }

        Result<SeriesResponse> limited = await fixture.AddAsync(
            editor,
            ReadingsApiFixture.Port,
            501
        );

        Assert.Equal(ErrorKind.RateLimited, limited.Error?.Kind);
    }

    [Fact]
    public async Task ANewSeriesIsForCrewUntilTheOwnerChoosesAndAChangeIsAudited()
    {
        ReadingsApiFixture fixture = new();
        NashaPrincipal owner = ReadingsApiFixture.As(LogbookCaller.Owner);

        SeriesResponse made = (
            await fixture.SaveAsync(
                owner,
                "m-cccccccc",
                ReadingsApiFixture.Request()
            )
        )
            .Value
            .Series;
        ReadingsReadResult beforePublic = (
            await fixture.GetAsync(NashaPrincipal.Anonymous)
        ).Value;
        SeriesResponse changed = (
            await fixture.SaveAsync(
                owner,
                "m-cccccccc",
                ReadingsApiFixture.Request(audience: SeriesAudience.Public)
            )
        )
            .Value
            .Series;
        ReadingsReadResult afterPublic = (
            await fixture.GetAsync(NashaPrincipal.Anonymous)
        ).Value;
        SeriesResponse kept = (
            await fixture.SaveAsync(
                owner,
                "m-cccccccc",
                ReadingsApiFixture.Request("Renamed")
            )
        )
            .Value
            .Series;

        Assert.Equal(SeriesAudience.Crew, made.Audience);
        Assert.Empty(beforePublic.Body.Series);
        Assert.Equal(SeriesAudience.Public, changed.Audience);
        Assert.Single(afterPublic.Body.Series);
        Assert.Equal(SeriesAudience.Public, kept.Audience);
        Assert.Equal(["audience"], fixture.Audit.Entries[1].ChangedFields);
    }

    [Fact]
    public async Task ALookoutReadsWhatCrewReadsAndCannotWrite()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal lookout = ReadingsApiFixture.As(LogbookCaller.Lookout);

        ReadingsReadResult result = (await fixture.GetAsync(lookout)).Value;
        Result<SeriesResponse> add = await fixture.AddAsync(
            lookout,
            ReadingsApiFixture.Port,
            500
        );

        Assert.Equal(
            [
                ReadingsApiFixture.Port,
                ReadingsApiFixture.CrewOnly,
                ReadingsApiFixture.LookoutOnly,
            ],
            result.Body.Series.Select(series => series.Id)
        );
        Assert.False(result.Cacheable);
        Assert.Equal(ErrorKind.Forbidden, add.Error?.Kind);
    }

    [Theory]
    [InlineData("kind", "{\"name\":\"X\",\"unit\":\"h\",\"kind\":99}")]
    [InlineData("kind", "{\"name\":\"X\",\"unit\":\"h\",\"kind\":0}")]
    [InlineData("category", "{\"name\":\"X\",\"unit\":\"h\",\"category\":99}")]
    [InlineData("audience", "{\"name\":\"X\",\"unit\":\"h\",\"audience\":99}")]
    [InlineData("audience", "{\"name\":\"X\",\"unit\":\"h\",\"audience\":0}")]
    public async Task ANumericEnumValueThatIsNotDefinedIsA400OnItsField(
        string field,
        string json
    )
    {
        ReadingsApiFixture fixture = new();
        SeriesRequest request = JsonSerializer.Deserialize<SeriesRequest>(
            json,
            JsonSerializerOptions.Web
        )!;

        Result<SeriesWriteResult> result = await fixture.SaveAsync(
            ReadingsApiFixture.As(LogbookCaller.Owner),
            "m-cccccccc",
            request
        );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Equal([field], result.Error!.FieldErrors!.Keys);
        Assert.Empty(
            await fixture.Store.ListSeriesAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        );
    }

    [Fact]
    public async Task ADefinedNumericEnumValueIsStillAccepted()
    {
        ReadingsApiFixture fixture = new();
        SeriesRequest request = JsonSerializer.Deserialize<SeriesRequest>(
            "{\"name\":\"X\",\"unit\":\"h\",\"audience\":4}",
            JsonSerializerOptions.Web
        )!;

        Result<SeriesWriteResult> result = await fixture.SaveAsync(
            ReadingsApiFixture.As(LogbookCaller.Owner),
            "m-cccccccc",
            request
        );

        Assert.Equal(SeriesAudience.Editor, result.Value.Series.Audience);
    }

    [Fact]
    public async Task ACreateAuditsTheCategoryAndTheAudienceNotOwnerOnly()
    {
        ReadingsApiFixture fixture = new();

        await fixture.SaveAsync(
            ReadingsApiFixture.As(LogbookCaller.Owner),
            "m-cccccccc",
            ReadingsApiFixture.Request()
        );

        Assert.Equal(
            ["name", "kind", "unit", "category", "audience"],
            fixture.Audit.Entries.Single().ChangedFields
        );
    }

    [Fact]
    public async Task AManualCounterAtTheLatestsSecondWithAnotherValueIsA409()
    {
        ReadingsApiFixture fixture = new();
        await fixture.SeedAsync();
        NashaPrincipal editor = ReadingsApiFixture.As(LogbookCaller.Editor);
        DateTimeOffset at = ReadingFixtures.Now.AddMinutes(-3);
        await fixture.AddAsync(editor, ReadingsApiFixture.Port, 500, at: at);

        Result<SeriesResponse> other = await fixture.AddAsync(
            editor,
            ReadingsApiFixture.Port,
            501,
            at: at
        );
        Result<SeriesResponse> same = await fixture.AddAsync(
            editor,
            ReadingsApiFixture.Port,
            500,
            at: at
        );

        Assert.Equal(ErrorKind.Busy, other.Error?.Kind);
        Assert.Equal(
            StatusCodes.Status409Conflict,
            ApiProblems.StatusCodeFor(other.Error!, signedIn: true)
        );
        Assert.Contains("use the edit icon", other.Error!.Message);
        Assert.True(same.IsSuccess);
        Assert.Equal(500, same.Value.Value);
    }
}
