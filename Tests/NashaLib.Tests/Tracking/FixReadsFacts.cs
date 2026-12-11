/*
 * Module Name
 *
 *      FixReadsFacts.cs
 *
 * Abstract
 *
 *      The newest-fix read the hold-back relies on: the lower bound is honoured, and the real newest fix is always in the answer
 *      even when a fix dated ahead of the clock is the newest day in the store. Positions are made up.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class FixReadsFacts
{
    private static readonly DateTimeOffset _now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken None => CancellationToken.None;

    private readonly InMemoryFixStore _fixes = new();

    private static PositionFix Fix(string id, DateTimeOffset time, double lat) =>
        new(Vessels.Nasha, "test", FixSourceKind.Import, id, time, lat, 20, true);

    [Fact]
    public async Task EveryFixFromTheLowerBoundIsReadAndOlderOnesAreNot()
    {
        await _fixes.WriteAsync([Fix("old", _now.AddDays(-5), 10), Fix("recent", _now.AddDays(-3).AddHours(-8), 10.1), Fix("newest", _now.AddDays(-1), 10.2)], None);

        var read = await FixReads.ReadNewestAsync(_fixes, Vessels.Nasha, _now.AddDays(-4), _now, None);

        Assert.Equal(["recent", "newest"], read.Value.Select(fix => fix.SourceFixId));
    }

    [Fact]
    public async Task WithALowerBoundNewerThanEverythingTheNewestDayIsStillRead()
    {
        await _fixes.WriteAsync([Fix("old", _now.AddDays(-5), 10), Fix("newest", _now.AddDays(-2), 10.2)], None);

        var read = await FixReads.ReadNewestAsync(_fixes, Vessels.Nasha, _now, _now, None);

        Assert.Equal(["newest"], read.Value.Select(fix => fix.SourceFixId));
    }

    [Fact]
    public async Task AFixDatedAheadIsReadAndSoIsTheRealNewestFixOfAStaleFeed()
    {
        await _fixes.WriteAsync([Fix("real", _now.AddDays(-60), 10), Fix("glitch", _now.AddHours(20), 30)], None);

        var read = await FixReads.ReadNewestAsync(_fixes, Vessels.Nasha, _now.AddDays(-1), _now, None);

        Assert.Equal(["real", "glitch"], read.Value.Select(fix => fix.SourceFixId));
    }

    [Fact]
    public async Task AnEmptyStoreReadsNothing()
    {
        var read = await FixReads.ReadNewestAsync(_fixes, Vessels.Nasha, _now, _now, None);

        Assert.Empty(read.Value);
    }
}
