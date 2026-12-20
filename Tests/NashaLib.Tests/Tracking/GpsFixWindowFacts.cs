/*
 * Module Name
 *
 *      GpsFixWindowFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.2
 *      docs/architecture/tracking/gps-fix-processing.md section 5.4
 *
 * Abstract
 *
 *      GPS fixes are read in windows of GpsFixReads.Window (3 days) so no
 *      query runs long between two lease renewals. A passage longer than a
 *      window is still made whole: a GPS fix on a window boundary is read
 *      once and in order, a 10 day Leg gives the same segments as one read of
 *      the whole range, a Process and a Reprocess agree whatever the chunk
 *      span, and each window query renews the lease. Positions are
 *      synthetic.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class GpsFixWindowFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly DateTimeOffset _origin = SyntheticTrack.Origin;

    private static GpsFix FixAt(DateTimeOffset time, int number) =>
        new(
            Vessels.Nasha,
            "sample",
            GpsFixSourceKind.Import,
            "g" + number,
            time,
            1 + number * 0.00001,
            -30,
            true
        );

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(8)]
    public async Task AGpsFixOnAWindowBoundaryIsReadOnceAndInTimeOrder(
        int rangeDays
    )
    {
        InMemoryGpsFixStore store = new();
        TimeSpan window = GpsFixReads.Window;
        DateTimeOffset until = _origin.AddDays(rangeDays);
        List<DateTimeOffset> times =
        [
            _origin,
            _origin.AddMilliseconds(1),
            .. Enumerable
                .Range(1, 3)
                .SelectMany(window_ =>
                    new[]
                    {
                        _origin
                            + window * window_
                            - TimeSpan.FromMilliseconds(1),
                        _origin + window * window_,
                        _origin
                            + window * window_
                            + TimeSpan.FromMilliseconds(1),
                    }
                ),
            until - TimeSpan.FromMilliseconds(1),
        ];
        List<DateTimeOffset> expected =
        [
            .. times.Where(time => time < until).Distinct().Order(),
        ];
        await store.WriteAsync(
            [.. expected.Select((time, idx) => FixAt(time, idx))],
            None
        );

        Result<List<GpsFix>> read = await GpsFixReads.ReadRangeAsync(
            store,
            Vessels.Nasha,
            _origin,
            until,
            None
        );

        Assert.Equal(expected, read.Value.Select(gpsFix => gpsFix.Time));
        Assert.Equal(
            read.Value.Count,
            read.Value.Select(gpsFix => gpsFix.SourceGpsFixId)
                .Distinct()
                .Count()
        );
    }

    [Fact]
    public async Task AGpsFixAtTheEndOfTheRangeIsLeftToTheNextRead()
    {
        InMemoryGpsFixStore store = new();
        DateTimeOffset until = _origin.AddDays(7);
        await store.WriteAsync(
            [FixAt(until - TimeSpan.FromMilliseconds(1), 1), FixAt(until, 2)],
            None
        );

        Result<List<GpsFix>> read = await GpsFixReads.ReadRangeAsync(
            store,
            Vessels.Nasha,
            _origin,
            until,
            None
        );

        Assert.Single(read.Value);
    }

    // A made-up Leg of 10 days with a GPS fix every 10 minutes.
    private static List<GpsFix> TenDayLeg() =>
        new SyntheticTrack().Start().Sail(10 * 24 * 60, 5, 10).GpsFixes;

    private static List<Segment> Wanted(IReadOnlyList<GpsFix> gpsFixes) =>
        [
            .. new LegStaySplitter(FakeZones.Always("UTC"))
                .Split(
                    new SplitRequest(
                        Vessels.Nasha,
                        gpsFixes,
                        TestRules.Source(null, "UTC").Current
                    )
                )
                .Segments,
        ];

    private static IEnumerable<object[]> Shape(IEnumerable<Segment> segments) =>
        segments.Select(segment =>
            new object[]
            {
                segment.Id,
                segment.Start,
                segment.End,
                segment.GpsFixes,
                Math.Round(segment.DistanceM, 3),
            }
        );

    private static async Task<List<Segment>> OneReadAsync(
        PassageLogRig rig,
        List<GpsFix> all
    )
    {
        Result<GpsFixTimeBounds?> bounds = await rig.GpsFixes.TimeBoundsAsync(
            Vessels.Nasha,
            None
        );
        Result<IReadOnlyList<GpsFix>> whole = await rig.GpsFixes.ReadAsync(
            new GpsFixRangeQuery(
                Vessels.Nasha,
                bounds.Value!.Oldest,
                bounds.Value.Newest.AddMilliseconds(1)
            ),
            None
        );
        Assert.Equal(all.Count, whole.Value.Count);
        return Wanted(whole.Value);
    }

    [Fact]
    public async Task ATenDayLegThroughThreeDayWindowsGivesWhatOneReadOfTheWholeRangeGives()
    {
        List<GpsFix> all = TenDayLeg();
        PassageLogRig rig = new();
        await rig.WriteAsync(all);
        List<Segment> wanted = await OneReadAsync(rig, all);
        Assert.Single(wanted, segment => segment.Kind == SegmentKind.Leg);
        Assert.True(wanted[0].End - wanted[0].Start > GpsFixReads.Window * 3);

        await rig.ProcessAsync();
        List<Segment> processed = await rig.StoredAsync();
        await rig.ReprocessAsync();
        List<Segment> reprocessed = await rig.StoredAsync();

        Assert.Equal(Shape(wanted), Shape(processed));
        Assert.Equal(Shape(wanted), Shape(reprocessed));
    }

    // A Leg of 6 days, a Stay that begins on a window boundary (6 days is two
    // windows), then a Leg of 4 days.
    private static List<GpsFix> LegStayLeg() =>
        new SyntheticTrack()
            .Start()
            .Sail(6 * 24 * 60 - 10, 5, 10)
            .Stay(1500, 10)
            .Sail(4 * 24 * 60, 5, 10)
            .GpsFixes;

    [Theory]
    [InlineData(31)]
    [InlineData(1)]
    public async Task AProcessAndAReprocessAgreeOverTheTenDayPassageWithAStayOnAWindowBoundary(
        int chunkDays
    )
    {
        List<GpsFix> all = LegStayLeg();
        TimeSpan chunk = TimeSpan.FromDays(chunkDays);
        PassageLogRig reference = new();
        await reference.WriteAsync(all);
        List<Segment> wanted = await OneReadAsync(reference, all);
        Segment stay = Assert.Single(wanted, segment =>
            segment.Kind == SegmentKind.Stay
        );
        Assert.Equal(
            0,
            (stay.Start - _origin).Ticks % GpsFixReads.Window.Ticks
        );

        PassageLogRig process = new();
        await process.WriteAsync(all);
        await process.ProcessAsync(chunk);
        PassageLogRig reprocess = new();
        await reprocess.WriteAsync(all);
        await reprocess.ProcessAsync(chunk);
        await reprocess.ReprocessAsync(chunk);

        List<Segment> processed = await process.StoredAsync();
        List<Segment> reprocessed = await reprocess.StoredAsync();
        Assert.Equal(Shape(wanted), Shape(processed));
        Assert.Equal(processed, reprocessed);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(10)]
    [InlineData(11)]
    public async Task EveryWindowQueryOfARunRenewsTheLease(int rangeDays)
    {
        InMemoryProcessRunStore runs = new();
        FakeTimeProvider time = new(_origin);
        await runs.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Running)
            {
                StartedAt = time.GetUtcNow(),
                LeaseUntil = time.GetUtcNow() + ProcessOptions.Lease,
                HolderId = "holder-1",
            },
            null,
            None
        );
        LockLease lease = new(
            runs,
            time,
            Vessels.Nasha,
            "holder-1",
            time.GetUtcNow()
        );
        LeasedGpsFixStore store = new(new InMemoryGpsFixStore(), lease);
        DateTimeOffset until = _origin.AddDays(rangeDays);
        int windows = (int)
            Math.Ceiling(
                (until - _origin).TotalMilliseconds
                    / GpsFixReads.Window.TotalMilliseconds
            );

        Result<List<GpsFix>> read = await GpsFixReads.ReadRangeAsync(
            store,
            Vessels.Nasha,
            _origin,
            until,
            None
        );

        Assert.True(read.IsSuccess);
        Assert.True(
            lease.Renewals >= windows,
            $"{lease.Renewals} renewals for {windows} windows"
        );
    }
}
