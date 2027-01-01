/*
 * Module Name
 *
 *      TimelapseApiFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/timelapse.md section 1
 *
 * Abstract
 *
 *      GET /api/timelapse/years and /years/{year}: the role picks the source on
 *      the server, an anonymous caller never reaches the segments, every public
 *      point is one /api/public/passages returns, no Stay appears for any role,
 *      years are the boat's calendar years, and both hosts route the calls.
 *      Made-up open-ocean positions only.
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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaFn.Apis.Http;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class TimelapseApiFacts
{
    private const string PublicAddress = "203.0.113.9";

    private static CancellationToken None => CancellationToken.None;

    // The made-up crew log is in 2030 and 2031, the made-up public record in
    // 2026 and 2027: a wrong source shows at once.
    private static readonly DateTimeOffset _now = new(
        2032,
        6,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly SplitRules _rules = new(
        new SegmentOptions(),
        "UTC"
    );

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private readonly InMemorySegmentStore _segments = new();

    private readonly MutableSource _public = new();

    private sealed class ThrowingSegmentStore : ISegmentStore
    {
        public Task<Result<IReadOnlyList<Segment>>> ListAsync(
            string vesselId,
            SegmentRange range,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The segments were read.");

        public Task<Result<SegmentWriteCounts>> UpsertAsync(
            string vesselId,
            IReadOnlyList<Segment> segments,
            SegmentUpsertOptions options,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The segments were written.");

        public Task<Result<int>> DeleteAsync(
            string vesselId,
            IReadOnlyList<string> ids,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The segments were deleted.");

        public Task<
            Result<IReadOnlyList<StoredLegVisibility>>
        > ListVisibilityAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The segments were read.");

        public Task<Result<bool>> SetPublicVisibleAsync(
            string vesselId,
            string segmentId,
            bool visible,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The segments were written.");

        public Task<Result<bool>> SetOwnerEndAsync(
            string vesselId,
            string segmentId,
            DateTimeOffset? endedAt,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The segments were written.");

        public Task<Result<bool>> SetStayKindAsync(
            string vesselId,
            string segmentId,
            StayKind kind,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The segments were written.");
    }

    private sealed class ThrowingGpsFixStore : IGpsFixStore
    {
        public Task<Result> CheckReadyAsync(
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The GPS fixes were touched.");

        public Task<Result<GpsFixWriteCounts>> WriteAsync(
            IReadOnlyList<GpsFix> gpsFixes,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The GPS fixes were touched.");

        public Task<Result<IReadOnlyList<GpsFix>>> ReadAsync(
            GpsFixRangeQuery query,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The GPS fixes were touched.");

        public Task<Result<GpsFixTimeBounds?>> TimeBoundsAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The GPS fixes were touched.");

        public Task<Result<int>> CountUpToAsync(
            string vesselId,
            DateTimeOffset end,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The GPS fixes were touched.");

        public Task<Result<IReadOnlyList<GpsFixCount>>> CountAsync(
            string vesselId,
            string? source,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The GPS fixes were touched.");

        public Task<Result<int>> DeleteVesselAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The GPS fixes were touched.");
    }

    // Stands in for the live public source: whatever set a test puts here is
    // what the public passages call serves.
    private sealed class MutableSource : IPublicPassageSource
    {
        public PublicPassageSet Set { get; set; } =
            PublicPassageSet.Empty(false);

        public Task<Result<PublicPassageSet>> GetAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => Task.FromResult(Result.Success(Set));
    }

    private sealed class ThrowingSource : IPublicPassageSource
    {
        public Task<Result<PublicPassageSet>> GetAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The public source was read.");
    }

    private static PublicPassagesApi PublicApi(IPublicPassageSource source) =>
        new(
            source,
            new TestOptionsMonitor<SiteOptions>(new SiteOptions()),
            new FakeTimeProvider(_now),
            TestRateLimiter.New()
        );

    private static SegmentsApi SegmentsOver(
        ISegmentStore segments,
        IGpsFixStore gpsFixes
    ) =>
        new(
            segments,
            gpsFixes,
            new TestOptionsMonitor<SegmentOptions>(_rules.Segments),
            new RoleGuard(),
            new FixedTimeProvider(_now),
            new FakeLogger<SegmentsApi>()
        );

    private static TimelapseApi Over(
        SegmentsApi segments,
        PublicPassagesApi publicApi,
        LogbookOptions? logbook = null
    ) =>
        new(
            segments,
            new PublicPassagesTimelapseLegs(publicApi),
            new TestOptionsMonitor<LogbookOptions>(
                logbook ?? new LogbookOptions()
            ),
            new RoleGuard(),
            new FixedTimeProvider(_now)
        );

    private TimelapseApi? _api;

    private TimelapseApi Api =>
        _api ??= Over(SegmentsOver(_segments, _gpsFixes), PublicApi(_public));

    // Two Legs in 2030 (with a Stay between them) and one in 2031.
    private async Task SeedCrewAsync()
    {
        await SeedTrackAsync(
            TimeSpan.Zero,
            new SyntheticTrack()
                .Start()
                .Stay(840)
                .Sail(120)
                .Stay(1320)
                .Sail(60)
                .Stay(1320),
            "a"
        );
        await SeedTrackAsync(
            TimeSpan.FromDays(366),
            new SyntheticTrack(longitude: -31.0)
                .Start()
                .Stay(840)
                .Sail(90)
                .Stay(840),
            "b"
        );
    }

    private async Task SeedTrackAsync(
        TimeSpan shift,
        SyntheticTrack track,
        string prefix
    )
    {
        List<GpsFix> shifted =
        [
            .. track.GpsFixes.Select(gpsFix =>
                gpsFix with
                {
                    Time = gpsFix.Time + shift,
                    SourceGpsFixId = prefix + gpsFix.SourceGpsFixId,
                }
            ),
        ];
        await _gpsFixes.WriteAsync(shifted, None);
        LegStaySplit split = new LegStaySplitter(FakeZones.Always("UTC")).Split(
            Vessels.Nasha,
            shifted,
            _rules
        );
        await _segments.UpsertAsync(Vessels.Nasha, split.Segments, None);
    }

    private static PublicPoint Point(
        DateTimeOffset time,
        double longitude,
        double latitude
    ) => new(time, longitude, latitude);

    private Task SeedPublicAsync(bool rulesOff = false)
    {
        DateTimeOffset t2026 = new(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset t2027 = new(2027, 2, 1, 10, 0, 0, TimeSpan.Zero);
        _public.Set = new PublicPassageSet(
            [
                new PublicPassage(
                    t2026,
                    t2026.AddHours(2),
                    18_520,
                    [
                        Point(t2026, 10.123456, 20.987654),
                        Point(t2026.AddHours(1), 10.2, 21.0),
                        Point(t2026.AddHours(2), 10.3, 21.1),
                    ]
                ),
                new PublicPassage(
                    t2027,
                    t2027.AddHours(1),
                    9_260,
                    [
                        Point(t2027, 11.0, 22.0),
                        Point(t2027.AddHours(1), 11.1, 22.1),
                    ]
                ),
            ],
            rulesOff
        );
        return Task.CompletedTask;
    }

    public static TheoryData<LogbookCaller, string> Sources() =>
        new()
        {
            { LogbookCaller.Anonymous, TimelapseApi.PublicSource },
            { LogbookCaller.Guest, TimelapseApi.PublicSource },
            { LogbookCaller.Lookout, TimelapseApi.CrewSource },
            { LogbookCaller.Crew, TimelapseApi.CrewSource },
            { LogbookCaller.Editor, TimelapseApi.CrewSource },
            { LogbookCaller.Owner, TimelapseApi.CrewSource },
        };

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task TheRoleAloneDecidesTheSourceAndEachSourceHasItsOwnYears(
        LogbookCaller caller,
        string source
    )
    {
        await SeedCrewAsync();
        await SeedPublicAsync();

        Result<TimelapseYearsResponse> years = await Api.GetYearsAsync(
            LogbookApiFixture.As(caller),
            PublicAddress,
            None
        );

        Assert.Equal(
            source == TimelapseApi.CrewSource ? [2031, 2030] : [2027, 2026],
            years.Value.Years
        );
        Result<TimelapseYearResponse> year = await Api.GetYearAsync(
            LogbookApiFixture.As(caller),
            source == TimelapseApi.CrewSource ? 2030 : 2026,
            PublicAddress,
            None
        );
        Assert.Equal(source, year.Value.Source);
        Assert.Equal(
            source == TimelapseApi.CrewSource ? "America/New_York" : "UTC",
            year.Value.TimeZone
        );
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous, 2030)]
    [InlineData(LogbookCaller.Guest, 2030)]
    [InlineData(LogbookCaller.Crew, 2026)]
    [InlineData(LogbookCaller.Owner, 2026)]
    public async Task AYearOnlyTheOtherSourceHoldsIsNotFound(
        LogbookCaller caller,
        int year
    )
    {
        await SeedCrewAsync();
        await SeedPublicAsync();

        Result<TimelapseYearResponse> result = await Api.GetYearAsync(
            LogbookApiFixture.As(caller),
            year,
            PublicAddress,
            None
        );

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }

    [Theory]
    [InlineData(1969)]
    [InlineData(0)]
    [InlineData(2034)]
    [InlineData(int.MaxValue)]
    public async Task AnImpossibleYearIsNotFoundWithoutReadingAnything(int year)
    {
        TimelapseApi api = Over(
            SegmentsOver(new ThrowingSegmentStore(), new ThrowingGpsFixStore()),
            PublicApi(new ThrowingSource())
        );

        Result<TimelapseYearResponse> result = await api.GetYearAsync(
            LogbookApiFixture.Owner,
            year,
            PublicAddress,
            None
        );

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    public async Task AnAnonymousCallerNeverTouchesTheSegmentsOrTheGpsFixes(
        LogbookCaller caller
    )
    {
        await SeedPublicAsync();
        TimelapseApi api = Over(
            SegmentsOver(new ThrowingSegmentStore(), new ThrowingGpsFixStore()),
            PublicApi(_public)
        );

        Result<TimelapseYearsResponse> years = await api.GetYearsAsync(
            LogbookApiFixture.As(caller),
            PublicAddress,
            None
        );
        Result<TimelapseYearResponse> year = await api.GetYearAsync(
            LogbookApiFixture.As(caller),
            2026,
            PublicAddress,
            None
        );

        Assert.Equal([2027, 2026], years.Value.Years);
        Assert.Equal(TimelapseApi.PublicSource, year.Value.Source);
    }

    // The leak test for the anonymous Timelapse: the property sets are exact, so
    // a new field fails here until it is added on purpose, with its rule.
    [Fact]
    public async Task TheAnonymousTimelapseAnswersHaveExactlyTheirFieldsAndNoBoatZone()
    {
        await SeedCrewAsync();
        await SeedPublicAsync();
        int year = (
            await Api.GetYearsAsync(
                NashaPrincipal.Anonymous,
                PublicAddress,
                None
            )
        )
            .Value
            .Years[0];

        TimelapseYearResponse answer = (
            await Api.GetYearAsync(
                NashaPrincipal.Anonymous,
                year,
                PublicAddress,
                None
            )
        ).Value;

        Assert.Equal("UTC", answer.TimeZone);
        Assert.Equal(TimelapseApi.PublicSource, answer.Source);
        Assert.NotEmpty(answer.Legs);
        Assert.Equal(
            [
                "DistanceNm",
                "Geometry",
                "Legs",
                "PrivacyRulesOff",
                "SailingSeconds",
                "Source",
                "TimeZone",
                "Year",
            ],
            PropertiesOf<TimelapseYearResponse>()
        );
        Assert.Equal(
            ["DistanceNm", "EndedAt", "Id", "StartedAt", "Times"],
            PropertiesOf<TimelapseLegResponse>()
        );
        Assert.Equal(
            ["Coordinates", "Type"],
            PropertiesOf<TimelapseGeometryResponse>()
        );
    }

    private static string[] PropertiesOf<T>() =>
        [
            .. typeof(T)
                .GetProperties()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal),
        ];

    [Fact]
    public async Task EveryPointAnAnonymousCallerGetsIsInThePublicPassagesAnswerAndNothingIsAdded()
    {
        await SeedCrewAsync();
        await SeedPublicAsync();
        PublicPassagesResponse published = (
            await PublicApi(_public).GetAsync(PublicAddress, None)
        ).Value;
        HashSet<(double Lon, double Lat, DateTimeOffset Time)> allowed =
        [
            .. published.Features.SelectMany(feature =>
                feature.Geometry.Coordinates.Select(
                    (pair, pointIdx) =>
                        (pair[0], pair[1], feature.Properties.Times[pointIdx])
                )
            ),
        ];
        int gotten = 0;

        foreach (
            int year in (
                await Api.GetYearsAsync(
                    NashaPrincipal.Anonymous,
                    PublicAddress,
                    None
                )
            )
                .Value
                .Years
        )
        {
            TimelapseYearResponse response = (
                await Api.GetYearAsync(
                    NashaPrincipal.Anonymous,
                    year,
                    PublicAddress,
                    None
                )
            ).Value;
            for (int legIdx = 0; legIdx < response.Legs.Count; legIdx++)
            {
                IReadOnlyList<double[]> line = response.Geometry.Coordinates[
                    legIdx
                ];
                Assert.Equal(line.Count, response.Legs[legIdx].Times.Count);
                for (int pointIdx = 0; pointIdx < line.Count; pointIdx++)
                {
                    Assert.Contains(
                        (
                            line[pointIdx][0],
                            line[pointIdx][1],
                            response.Legs[legIdx].Times[pointIdx]
                        ),
                        allowed
                    );
                    gotten++;
                }
            }
        }

        Assert.Equal(allowed.Count, gotten);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Crew)]
    [InlineData(LogbookCaller.Owner)]
    public async Task NoStayAppearsForAnyRoleAndEveryLegHasOneLine(
        LogbookCaller caller
    )
    {
        await SeedCrewAsync();
        await SeedPublicAsync();
        IReadOnlyList<Segment> stored = (
            await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)
        ).Value;
        Assert.Contains(stored, segment => segment.Kind == SegmentKind.Stay);
        int year = caller == LogbookCaller.Anonymous ? 2026 : 2030;

        TimelapseYearResponse response = (
            await Api.GetYearAsync(
                LogbookApiFixture.As(caller),
                year,
                PublicAddress,
                None
            )
        ).Value;

        Assert.Equal(response.Legs.Count, response.Geometry.Coordinates.Count);
        Assert.All(response.Legs, leg =>
            Assert.DoesNotContain(
                stored.Where(segment => segment.Kind == SegmentKind.Stay),
                stay => stay.Id == leg.Id
            )
        );
        if (caller != LogbookCaller.Anonymous)
        {
            Assert.Equal(2, response.Legs.Count);
            Assert.Equal(
                stored.Count(segment =>
                    segment.Kind == SegmentKind.Leg
                    && segment.Start.Year == 2030
                ),
                response.Legs.Count
            );
        }
    }

    [Fact]
    public async Task ACrewYearHasTheLegsInTimeOrderWithTotalsFromTheirSpans()
    {
        await SeedCrewAsync();

        TimelapseYearResponse response = (
            await Api.GetYearAsync(LogbookApiFixture.Crew, 2030, null, None)
        ).Value;

        Assert.Equal("MultiLineString", response.Geometry.Type);
        Assert.Equal(
            response.Legs.OrderBy(leg => leg.StartedAt).Select(leg => leg.Id),
            response.Legs.Select(leg => leg.Id)
        );
        Assert.Equal(
            response.Legs.Sum(leg =>
                (leg.EndedAt - leg.StartedAt).TotalSeconds
            ),
            response.SailingSeconds,
            0
        );
        Assert.Equal(
            Math.Round(response.Legs.Sum(leg => leg.DistanceNm), 1),
            response.DistanceNm
        );
        Assert.False(response.PrivacyRulesOff);
    }

    [Fact]
    public async Task AYearFollowsTheBoatsCalendarNotUtc()
    {
        // The Leg starts about 03:00 UTC on 1 January, which is the evening of
        // 31 December in New York.
        await SeedTrackAsync(
            new DateTimeOffset(2030, 1, 1, 2, 0, 0, TimeSpan.Zero)
                - SyntheticTrack.Origin,
            new SyntheticTrack().Start().Stay(60).Sail(60).Stay(60),
            "z"
        );

        Result<TimelapseYearsResponse> eastern = await Api.GetYearsAsync(
            LogbookApiFixture.Crew,
            null,
            None
        );
        Result<TimelapseYearsResponse> utc = await Over(
                SegmentsOver(_segments, _gpsFixes),
                PublicApi(_public),
                new LogbookOptions { BoatTimeZone = "UTC" }
            )
            .GetYearsAsync(LogbookApiFixture.Crew, null, None);

        Assert.Equal([2029], eastern.Value.Years);
        Assert.Equal([2030], utc.Value.Years);
        Assert.Single(
            (await Api.GetYearAsync(LogbookApiFixture.Crew, 2029, null, None))
                .Value
                .Legs
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (await Api.GetYearAsync(LogbookApiFixture.Crew, 2030, null, None))
                .Error!
                .Kind
        );
    }

    [Theory]
    [InlineData("America/New_York", 2027, 1, 1, 3, 0, 2027)]
    [InlineData("Pacific/Auckland", 2026, 12, 31, 23, 30, 2026)]
    public async Task APublicLegBelongsToTheUtcYearItStartedInWhateverTheBoatsZoneSays(
        string boatZone,
        int y,
        int mo,
        int d,
        int h,
        int mi,
        int expectedYear
    )
    {
        // New Year is already in the boat's zone for the Auckland Leg and not
        // yet for the New York Leg: the public never sees that.
        DateTimeOffset start = new(y, mo, d, h, mi, 0, TimeSpan.Zero);
        _public.Set = new PublicPassageSet(
            [
                new PublicPassage(
                    start,
                    start.AddHours(2),
                    1852,
                    [
                        Point(start, 10.0, 20.0),
                        Point(start.AddHours(2), 10.1, 20.1),
                    ]
                ),
            ],
            false
        );
        TimelapseApi api = Over(
            SegmentsOver(_segments, _gpsFixes),
            PublicApi(_public),
            new LogbookOptions { BoatTimeZone = boatZone }
        );

        Result<TimelapseYearsResponse> years = await api.GetYearsAsync(
            NashaPrincipal.Anonymous,
            PublicAddress,
            None
        );
        Result<TimelapseYearResponse> year = await api.GetYearAsync(
            NashaPrincipal.Anonymous,
            expectedYear,
            PublicAddress,
            None
        );
        Result<TimelapseYearResponse> other = await api.GetYearAsync(
            NashaPrincipal.Anonymous,
            expectedYear == 2027 ? 2026 : 2027,
            PublicAddress,
            None
        );

        Assert.Equal([expectedYear], years.Value.Years);
        Assert.Equal("UTC", year.Value.TimeZone);
        Assert.Equal(start, Assert.Single(year.Value.Legs).StartedAt);
        Assert.Equal(ErrorKind.NotFound, other.Error!.Kind);
        Assert.DoesNotContain(
            boatZone,
            JsonSerializer.Serialize(year.Value)
                + JsonSerializer.Serialize(years.Value),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task APublicAnswerNeverNeedsAValidBoatZone()
    {
        await SeedPublicAsync();
        TimelapseApi api = Over(
            SegmentsOver(_segments, _gpsFixes),
            PublicApi(_public),
            new LogbookOptions { BoatTimeZone = "Nowhere/Land" }
        );

        Assert.Equal(
            [2027, 2026],
            (
                await api.GetYearsAsync(
                    NashaPrincipal.Anonymous,
                    PublicAddress,
                    None
                )
            )
                .Value
                .Years
        );
    }

    [Fact]
    public async Task TheRulesOffFlagComesFromThePublicSourceOnly()
    {
        await SeedPublicAsync(rulesOff: true);
        await SeedCrewAsync();

        Assert.True(
            (
                await Api.GetYearAsync(
                    NashaPrincipal.Anonymous,
                    2026,
                    PublicAddress,
                    None
                )
            )
                .Value
                .PrivacyRulesOff
        );
        Assert.False(
            (
                await Api.GetYearAsync(
                    LogbookApiFixture.Crew,
                    2030,
                    PublicAddress,
                    None
                )
            )
                .Value
                .PrivacyRulesOff
        );
    }

    [Fact]
    public async Task NoPassagesAtAllIsAnEmptyYearListForEveryone()
    {
        Assert.Empty(
            (
                await Api.GetYearsAsync(
                    NashaPrincipal.Anonymous,
                    PublicAddress,
                    None
                )
            )
                .Value
                .Years
        );
        Assert.Empty(
            (
                await Api.GetYearsAsync(
                    LogbookApiFixture.Crew,
                    PublicAddress,
                    None
                )
            )
                .Value
                .Years
        );
    }

    [Fact]
    public async Task AnonymousCallersShareThePublicRateLimitAndCrewIsNotCounted()
    {
        await SeedCrewAsync();
        await SeedPublicAsync();
        Result<TimelapseYearsResponse> last = null!;

        for (
            int callIdx = 0;
            callIdx <= PublicPassagesApi.RateLimitPerMinute;
            callIdx++
        )
        {
            last = await Api.GetYearsAsync(
                NashaPrincipal.Anonymous,
                PublicAddress,
                None
            );
        }

        // The public passages answer is cached for 60 seconds per instance, but
        // the limiter counts every call first.
        Assert.Equal(ErrorKind.RateLimited, last.Error!.Kind);
        Assert.True(
            (
                await Api.GetYearsAsync(
                    LogbookApiFixture.Crew,
                    PublicAddress,
                    None
                )
            ).IsSuccess
        );
    }

    [Fact]
    public void TheApiHoldsNoStoreItselfAndReachesThePublicPassagesOnlyThroughTheOneSeam()
    {
        Type[] parameters =
        [
            .. typeof(TimelapseApi)
                .GetConstructors()
                .Single()
                .GetParameters()
                .Select(parameter => parameter.ParameterType),
        ];

        Assert.DoesNotContain(parameters, type =>
            type.IsAssignableTo(typeof(IGpsFixStore))
            || type.IsAssignableTo(typeof(ISegmentStore))
            || type.IsAssignableTo(typeof(IPublicPassageSource))
        );
        Assert.Contains(typeof(ITimelapsePublicLegs), parameters);
        Assert.DoesNotContain(typeof(PublicPassagesApi), parameters);
    }

    [Fact]
    public async Task AnAnonymousCallerIsServedFromWhateverTheSeamReturns()
    {
        TimelapseApi api = new(
            SegmentsOver(new ThrowingSegmentStore(), new ThrowingGpsFixStore()),
            new FixedLegs(),
            new TestOptionsMonitor<LogbookOptions>(new LogbookOptions()),
            new RoleGuard(),
            new FixedTimeProvider(_now)
        );

        TimelapseYearResponse year = (
            await api.GetYearAsync(
                NashaPrincipal.Anonymous,
                2026,
                PublicAddress,
                None
            )
        ).Value;

        Assert.Equal("seam-leg", Assert.Single(year.Legs).Id);
    }

    private sealed class FixedLegs : ITimelapsePublicLegs
    {
        public Task<Result<TimelapsePublicLegs>> GetAsync(
            string? callerAddress,
            CancellationToken cancellationToken
        )
        {
            DateTimeOffset start = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
            return Task.FromResult(
                Result.Success(
                    new TimelapsePublicLegs(
                        [
                            new TimelapseLegLine(
                                "seam-leg",
                                start,
                                start.AddHours(1),
                                5,
                                [
                                    [10.0, 20.0],
                                    [10.1, 20.1],
                                ],
                                [start, start.AddHours(1)]
                            ),
                        ],
                        false
                    )
                )
            );
        }
    }

    // Both hosts
    // -----------------------------------------------------------------------------------------------------------

    private static DefaultHttpContext ContextAs(LogbookCaller caller)
    {
        DefaultHttpContext context = new();
        NashaPrincipal principal = LogbookApiFixture.As(caller);
        if (principal.User is { } user)
        {
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(
                    SignInProviders.Entra,
                    user.Value,
                    user.Value,
                    principal.Roles
                );
        }

        return context;
    }

    private static PrincipalReader Reader() =>
        new(
            Microsoft.Extensions.Options.Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            )
        );

    [Fact]
    public void TheFunctionsTriggersAreAnonymousOnTheRoutesAndTakeTheYearFromTheRoute()
    {
        MethodInfo years = typeof(GetTimelapseYears).GetMethod(
            nameof(GetTimelapseYears.Run)
        )!;
        MethodInfo year = typeof(GetTimelapseYear).GetMethod(
            nameof(GetTimelapseYear.Run)
        )!;

        HttpTriggerAttribute yearsTrigger = years
            .GetParameters()
            .Select(parameter =>
                parameter.GetCustomAttribute<HttpTriggerAttribute>()
            )
            .OfType<HttpTriggerAttribute>()
            .Single();
        HttpTriggerAttribute yearTrigger = year.GetParameters()
            .Select(parameter =>
                parameter.GetCustomAttribute<HttpTriggerAttribute>()
            )
            .OfType<HttpTriggerAttribute>()
            .Single();

        Assert.Equal(TimelapseRoutes.Years, yearsTrigger.Route);
        Assert.Equal(TimelapseRoutes.Year, yearTrigger.Route);
        Assert.Equal(AuthorizationLevel.Anonymous, yearsTrigger.AuthLevel);
        Assert.Equal(AuthorizationLevel.Anonymous, yearTrigger.AuthLevel);
        Assert.Equal(["get"], yearTrigger.Methods!);
        Assert.Contains(year.GetParameters(), parameter =>
            parameter.Name == "year" && parameter.ParameterType == typeof(int)
        );
        Assert.Equal(
            nameof(GetTimelapseYear),
            year.GetCustomAttribute<FunctionAttribute>()!.Name
        );
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous, TimelapseApi.PublicSource, 2026)]
    [InlineData(LogbookCaller.Guest, TimelapseApi.PublicSource, 2026)]
    [InlineData(LogbookCaller.Crew, TimelapseApi.CrewSource, 2030)]
    [InlineData(LogbookCaller.Owner, TimelapseApi.CrewSource, 2030)]
    public async Task TheFunctionsTriggerPicksTheSourceFromThePrincipalAndNeverCaches(
        LogbookCaller caller,
        string source,
        int year
    )
    {
        await SeedCrewAsync();
        await SeedPublicAsync();
        DefaultHttpContext context = ContextAs(caller);

        IActionResult result = await new GetTimelapseYear(Reader(), Api).Run(
            context.Request,
            year,
            None
        );

        Assert.Equal(
            source,
            Assert
                .IsType<TimelapseYearResponse>(
                    Assert.IsType<OkObjectResult>(result).Value
                )
                .Source
        );
        Assert.Equal(
            PerUserResponse.CacheControl,
            context.Response.Headers.CacheControl.ToString()
        );
    }

    [Fact]
    public async Task TheFunctionsTriggerAnswersAnUnknownYearWith404AndTheYearListWith200()
    {
        await SeedPublicAsync();
        DefaultHttpContext missing = ContextAs(LogbookCaller.Anonymous);
        DefaultHttpContext listed = ContextAs(LogbookCaller.Anonymous);

        IActionResult notFound = await new GetTimelapseYear(Reader(), Api).Run(
            missing.Request,
            2025,
            None
        );
        IActionResult ok = await new GetTimelapseYears(Reader(), Api).Run(
            listed.Request,
            None
        );

        Assert.Equal(
            404,
            Assert
                .IsAssignableFrom<IStatusCodeActionResult>(notFound)
                .StatusCode
        );
        Assert.Equal(
            [2027, 2026],
            Assert
                .IsType<TimelapseYearsResponse>(
                    Assert.IsType<OkObjectResult>(ok).Value
                )
                .Years
        );
        Assert.Equal(
            PerUserResponse.CacheControl,
            missing.Response.Headers.CacheControl.ToString()
        );
    }

    [Fact]
    public async Task TheFunctionsTriggerForAnAnonymousCallerNeverReadsTheSegments()
    {
        await SeedPublicAsync();
        TimelapseApi api = Over(
            SegmentsOver(new ThrowingSegmentStore(), new ThrowingGpsFixStore()),
            PublicApi(_public)
        );
        DefaultHttpContext context = ContextAs(LogbookCaller.Anonymous);

        IActionResult result = await new GetTimelapseYear(Reader(), api).Run(
            context.Request,
            2026,
            None
        );

        Assert.Equal(
            TimelapseApi.PublicSource,
            Assert
                .IsType<TimelapseYearResponse>(
                    Assert.IsType<OkObjectResult>(result).Value
                )
                .Source
        );
    }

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

    [Theory]
    [InlineData(null, "/api/timelapse/years", HttpStatusCode.OK)]
    [InlineData("crew", "/api/timelapse/years", HttpStatusCode.OK)]
    [InlineData("public", "/api/timelapse/years", HttpStatusCode.OK)]
    [InlineData(null, "/api/timelapse/years/2026", HttpStatusCode.NotFound)]
    [InlineData("crew", "/api/timelapse/years/2026", HttpStatusCode.NotFound)]
    [InlineData(null, "/api/timelapse/years/abc", HttpStatusCode.NotFound)]
    public async Task NashaWebRoutesBothCallsForEveryoneAndNeverCachesThem(
        string? devUser,
        string route,
        HttpStatusCode expected
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };
        if (devUser is not null)
        {
            client.DefaultRequestHeaders.Add(
                "Cookie",
                $"nasha_dev_user={devUser}"
            );
        }

        using HttpResponseMessage response = await client.GetAsync(route);

        Assert.Equal(expected, response.StatusCode);
        Assert.DoesNotContain(
            "public",
            response.Headers.CacheControl?.ToString() ?? string.Empty,
            StringComparison.Ordinal
        );
        if (expected == HttpStatusCode.OK)
        {
            Assert.Empty(
                (
                    await response.Content.ReadFromJsonAsync<TimelapseYearsResponse>(
                        new JsonSerializerOptions(JsonSerializerDefaults.Web)
                    )
                )!.Years
            );
        }
    }
}
