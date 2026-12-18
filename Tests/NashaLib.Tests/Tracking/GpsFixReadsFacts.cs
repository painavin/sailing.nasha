/*
 * Module Name
 *
 *      GpsFixReadsFacts.cs
 *
 * Abstract
 *
 *      The newest-GPS-fix read the hold-back relies on: the lower bound is
 *      honoured, and the real newest GPS fix is always in the answer even when
 *      a GPS fix dated ahead of the clock is the newest day in the store.
 *      Positions are made up.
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
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class GpsFixReadsFacts
{
    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        10,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryGpsFixStore _gpsFixes = new();

    private static GpsFix MakeGpsFix(
        string id,
        DateTimeOffset time,
        double lat
    ) =>
        new(
            Vessels.Nasha,
            "test",
            GpsFixSourceKind.Import,
            id,
            time,
            lat,
            20,
            true
        );

    [Fact]
    public async Task EveryGpsFixFromTheLowerBoundIsReadAndOlderOnesAreNot()
    {
        await _gpsFixes.WriteAsync(
            [
                MakeGpsFix("old", _now.AddDays(-5), 10),
                MakeGpsFix("recent", _now.AddDays(-3).AddHours(-8), 10.1),
                MakeGpsFix("newest", _now.AddDays(-1), 10.2),
            ],
            None
        );

        Result<List<GpsFix>> read = await GpsFixReads.ReadNewestAsync(
            _gpsFixes,
            Vessels.Nasha,
            _now.AddDays(-4),
            _now,
            None
        );

        Assert.Equal(
            ["recent", "newest"],
            read.Value.Select(gpsFix => gpsFix.SourceGpsFixId)
        );
    }

    [Fact]
    public async Task WithALowerBoundNewerThanEverythingTheNewestDayIsStillRead()
    {
        await _gpsFixes.WriteAsync(
            [
                MakeGpsFix("old", _now.AddDays(-5), 10),
                MakeGpsFix("newest", _now.AddDays(-2), 10.2),
            ],
            None
        );

        Result<List<GpsFix>> read = await GpsFixReads.ReadNewestAsync(
            _gpsFixes,
            Vessels.Nasha,
            _now,
            _now,
            None
        );

        Assert.Equal(
            ["newest"],
            read.Value.Select(gpsFix => gpsFix.SourceGpsFixId)
        );
    }

    [Fact]
    public async Task AGpsFixDatedAheadIsReadAndSoIsTheRealNewestGpsFixOfAStaleFeed()
    {
        await _gpsFixes.WriteAsync(
            [
                MakeGpsFix("real", _now.AddDays(-60), 10),
                MakeGpsFix("glitch", _now.AddHours(20), 30),
            ],
            None
        );

        Result<List<GpsFix>> read = await GpsFixReads.ReadNewestAsync(
            _gpsFixes,
            Vessels.Nasha,
            _now.AddDays(-1),
            _now,
            None
        );

        Assert.Equal(
            ["real", "glitch"],
            read.Value.Select(gpsFix => gpsFix.SourceGpsFixId)
        );
    }

    [Fact]
    public async Task AGpsFixDatedLaterTheSameDayDoesNotHideTheRealNewestGpsFixOfAStaleFeed()
    {
        DateTimeOffset earlyToday = new(2026, 12, 10, 1, 0, 0, TimeSpan.Zero);
        await _gpsFixes.WriteAsync(
            [
                MakeGpsFix("real", earlyToday.AddDays(-60), 10.01),
                MakeGpsFix("glitch", earlyToday.AddHours(10), 30),
            ],
            None
        );

        Result<List<GpsFix>> read = await GpsFixReads.ReadNewestAsync(
            _gpsFixes,
            Vessels.Nasha,
            earlyToday.AddDays(-1),
            earlyToday,
            None
        );

        Assert.Equal(
            ["real", "glitch"],
            read.Value.Select(gpsFix => gpsFix.SourceGpsFixId)
        );
    }

    [Fact]
    public async Task AnEmptyStoreReadsNothing()
    {
        Result<List<GpsFix>> read = await GpsFixReads.ReadNewestAsync(
            _gpsFixes,
            Vessels.Nasha,
            _now,
            _now,
            None
        );

        Assert.Empty(read.Value);
    }
}
