/*
 * Module Name
 *
 *      SegmentPagingFacts.cs
 *
 * Abstract
 *
 *      Tests: segment paging.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The whole-log segments answer is newest first, SegmentsApi.PageSize at a
// time, by a cursor (open item #124).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class SegmentPagingFacts
{
    private static readonly DateTimeOffset _now = SyntheticTrack.Origin.AddDays(
        60
    );

    private readonly InMemorySegmentStore _segments = new();

    private SegmentsApi ApiWith(SegmentOptions? settings = null) =>
        new(
            _segments,
            new InMemoryGpsFixStore(),
            new TestOptionsMonitor<SegmentOptions>(
                settings ?? new SegmentOptions()
            ),
            new RoleGuard(),
            new FixedTimeProvider(_now),
            new FakeLogger<SegmentsApi>()
        );

    // Stay, Leg, Stay, Leg ... one every two hours, oldest first, so even
    // indexes are Stays.
    private async Task SeedAsync(int count)
    {
        List<Segment> segments =
        [
            .. Enumerable
                .Range(0, count)
                .Select(index =>
                    SegmentStoreContract.Make(
                        index * 2,
                        index % 2 == 0 ? SegmentKind.Stay : SegmentKind.Leg,
                        hours: 1
                    )
                ),
        ];
        await _segments.UpsertAsync(
            Vessels.Nasha,
            segments,
            CancellationToken.None
        );
    }

    private static Task<Result<SegmentListResponse>> AskAsync(
        SegmentsApi api,
        string? cursor = null
    ) =>
        api.GetSegmentsAsync(
            LogbookApiFixture.Crew,
            new SegmentsQuery { Cursor = cursor },
            CancellationToken.None
        );

    [Fact]
    public async Task TheFirstPageIsTheNewestPageSizeSegmentsNewestFirst()
    {
        await SeedAsync(100);

        SegmentListResponse page = (await AskAsync(ApiWith())).Value;

        Assert.Equal(SegmentsApi.PageSize, page.Segments.Count);
        Assert.Equal(
            page.Segments.OrderByDescending(segment => segment.Start),
            page.Segments
        );
        Assert.Equal(
            SyntheticTrack.Origin.AddHours(99 * 2),
            page.Segments[0].Start
        );
        Assert.NotNull(page.NextCursor);
        Assert.False(page.Capped);
    }

    [Fact]
    public async Task TheCursorWalksTheWholeLogOnceAndEndsWithNoCursor()
    {
        await SeedAsync(100);
        SegmentsApi api = ApiWith(
            new SegmentOptions { ApiMaxSegments = 1_000 }
        );
        List<string> ids = [];
        List<int> sizes = [];
        string? cursor = null;
        do
        {
            SegmentListResponse page = (await AskAsync(api, cursor)).Value;
            ids.AddRange(page.Segments.Select(segment => segment.Id));
            sizes.Add(page.Segments.Count);
            cursor = page.NextCursor;
        } while (cursor is not null);

        Assert.Equal([40, 40, 20], sizes);
        Assert.Equal(100, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task ANewStayOrAReprocessMidSessionNeitherShiftsNorRepeatsARow()
    {
        await SeedAsync(100);
        SegmentsApi api = ApiWith(
            new SegmentOptions { ApiMaxSegments = 1_000 }
        );
        SegmentListResponse first = (await AskAsync(api)).Value;

        // A newer Stay arrives and an already-served Leg is rewritten (a
        // Reprocess upserts by id).
        await _segments.UpsertAsync(
            Vessels.Nasha,
            [
                SegmentStoreContract.Make(500, SegmentKind.Stay),
                SegmentStoreContract.Make((99 * 2), SegmentKind.Leg, hours: 1),
            ],
            CancellationToken.None
        );
        SegmentListResponse second = (
            await AskAsync(api, first.NextCursor)
        ).Value;

        Assert.Empty(
            first
                .Segments.Select(segment => segment.Id)
                .Intersect(second.Segments.Select(segment => segment.Id))
        );
        Assert.Equal(
            SyntheticTrack.Origin.AddHours(59 * 2),
            second.Segments[0].Start
        );
    }

    [Fact]
    public async Task TheStayJustOlderThanThePageComesAsTheOlderStayAndLegsOlderCountsTheRest()
    {
        await SeedAsync(100);

        SegmentListResponse first = (await AskAsync(ApiWith())).Value;

        // The newest 40 are indexes 60..99; index 59 is a Leg (odd), so there
        // is no neighbour Stay; 30 Legs lie older (odd 1..59).
        Assert.Null(first.OlderStay);
        Assert.Equal(30, first.LegsOlder);

        await SeedAsync(101);
        SegmentListResponse again = (await AskAsync(ApiWith())).Value;

        // Now the newest 40 are indexes 61..100 and index 60 is a Stay.
        Assert.Equal(SegmentKind.Stay.ToString(), again.OlderStay!.Kind);
        Assert.Equal(
            SyntheticTrack.Origin.AddHours(60 * 2),
            again.OlderStay.Start
        );
        Assert.DoesNotContain(again.Segments, segment =>
            segment.Id == again.OlderStay.Id
        );
    }

    [Fact]
    public async Task TheTotalLoadedStopsAtApiMaxSegmentsAndSaysSo()
    {
        await SeedAsync(100);
        SegmentsApi api = ApiWith(new SegmentOptions { ApiMaxSegments = 50 });

        SegmentListResponse first = (await AskAsync(api)).Value;
        SegmentListResponse second = (
            await AskAsync(api, first.NextCursor)
        ).Value;

        Assert.Equal(40, first.Segments.Count);
        Assert.False(first.Capped);
        Assert.Equal(10, second.Segments.Count);
        Assert.True(second.Capped);
        Assert.Null(second.NextCursor);
    }

    [Fact]
    public async Task ALogExactlyAtTheCapIsNotCapped()
    {
        await SeedAsync(50);
        SegmentsApi api = ApiWith(new SegmentOptions { ApiMaxSegments = 50 });

        SegmentListResponse first = (await AskAsync(api)).Value;
        SegmentListResponse second = (
            await AskAsync(api, first.NextCursor)
        ).Value;

        Assert.False(second.Capped);
        Assert.Null(second.NextCursor);
    }

    [Fact]
    public async Task ACursorAlreadyPastALoweredCapGivesAnEmptyCappedPage()
    {
        await SeedAsync(100);
        string cursor = SegmentCursor.Encode(
            Vessels.Nasha,
            new SegmentPosition(
                SyntheticTrack.Origin.AddHours(100),
                "segment:nasha:leg:1",
                80
            )
        );

        SegmentListResponse page = (
            await AskAsync(
                ApiWith(new SegmentOptions { ApiMaxSegments = 50 }),
                cursor
            )
        ).Value;

        Assert.Empty(page.Segments);
        Assert.True(page.Capped);
    }

    [Theory]
    [InlineData("not a cursor!")]
    [InlineData("e30")]
    [InlineData("bm90LWpzb24")]
    public async Task AnInvalidCursorIsA400NeverAnException(string cursor)
    {
        await SeedAsync(10);

        Result<SegmentListResponse> result = await AskAsync(ApiWith(), cursor);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }

    [Fact]
    public async Task ACursorForAnotherVesselOrOverlongOrNegativeIsRefused()
    {
        await SeedAsync(10);
        string other = SegmentCursor.Encode(
            Vessels.Sim,
            new SegmentPosition(_now, "segment:sim:leg:1", 0)
        );
        string negative = SegmentCursor.Encode(
            Vessels.Nasha,
            new SegmentPosition(_now, "segment:nasha:leg:1", -1)
        );

        Assert.Equal(
            ErrorKind.Validation,
            (await AskAsync(ApiWith(), other)).Error!.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (await AskAsync(ApiWith(), negative)).Error!.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await AskAsync(
                    ApiWith(),
                    new string('a', SegmentCursor.MaxLength + 1)
                )
            )
                .Error!
                .Kind
        );
    }

    [Fact]
    public async Task ACursorWithARangeIsRefusedAndARangeStillAnswersWhole()
    {
        await SeedAsync(100);
        SegmentsApi api = ApiWith(
            new SegmentOptions { ApiMaxSegments = 1_000 }
        );
        string cursor = SegmentCursor.Encode(
            Vessels.Nasha,
            new SegmentPosition(_now, "segment:nasha:leg:1", 0)
        );

        Result<SegmentListResponse> both = await api.GetSegmentsAsync(
            LogbookApiFixture.Crew,
            new SegmentsQuery
            {
                From = "2020-01-01T00:00:00Z",
                Cursor = cursor,
            },
            CancellationToken.None
        );
        Result<SegmentListResponse> range = await api.GetSegmentsAsync(
            LogbookApiFixture.Crew,
            new SegmentsQuery
            {
                From = SyntheticTrack.Origin.ToString("o"),
                Until = SyntheticTrack.Origin.AddDays(30).ToString("o"),
            },
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Validation, both.Error!.Kind);
        Assert.Equal(100, range.Value.Segments.Count);
        Assert.Null(range.Value.NextCursor);
    }

    [Fact]
    public async Task ASegmentAtTheSameStartAsTheCursorIsOrderedByIdSoNothingIsLost()
    {
        List<Segment> same =
        [
            SegmentStoreContract.Make(0, SegmentKind.Stay),
            SegmentStoreContract.Make(0, SegmentKind.Leg),
        ];
        await _segments.UpsertAsync(
            Vessels.Nasha,
            same,
            CancellationToken.None
        );
        string cursor = SegmentCursor.Encode(
            Vessels.Nasha,
            new SegmentPosition(
                same[0].Start,
                same.Max(segment => segment.Id)!,
                1
            )
        );

        SegmentListResponse page = (await AskAsync(ApiWith(), cursor)).Value;

        Assert.Single(page.Segments);
        Assert.Equal(same.Min(segment => segment.Id), page.Segments[0].Id);
    }
}
