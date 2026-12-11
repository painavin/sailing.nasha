/*
 * Module Name
 *
 *      FixReads.cs
 *
 * Abstract
 *
 *      Windowed reads of the fix store for the public passages and the stats: a long range in 31 day windows, and the newest
 *      day of fixes with a lower bound, found from the day counts so no start date has to be guessed.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;


namespace NashaLib.Tracking;

internal static class FixReads
{
    // One query never has to hold years of fixes.
    public static readonly TimeSpan Window = TimeSpan.FromDays(31);

    public static async Task<Result<List<PositionFix>>> ReadRangeAsync(
        IFixStore store, string vesselId, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var all = new List<PositionFix>();
        for (var windowStart = from; windowStart < until; windowStart += Window)
        {
            var windowEnd = windowStart + Window < until ? windowStart + Window : until;
            var read = await store.ReadAsync(new FixRangeQuery(vesselId, windowStart, windowEnd), cancellationToken);
            if (read.IsFailure)
            {
                return read.Error;
            }

            all.AddRange(read.Value);
        }

        return all;
    }

    // The fixes from the newest UTC day at or before now up to the newest day the store holds, and everything from notBefore if
    // that is earlier: the real newest fix is always among them, even when a glitch dated ahead is the newest day.
    public static async Task<Result<List<PositionFix>>> ReadNewestAsync(
        IFixStore store, string vesselId, DateTimeOffset notBefore, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var counts = await store.CountAsync(vesselId, null, cancellationToken);
        if (counts.IsFailure)
        {
            return counts.Error;
        }

        if (counts.Value.Count == 0)
        {
            return new List<PositionFix>();
        }

        var days = counts.Value.Select(count => ParseDay(count.Day)).ToList();
        var newestDay = days.Max();
        var today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var realDay = days.Where(day => day <= today).DefaultIfEmpty(newestDay).Max();
        var from = new[] { notBefore, realDay }.Min();
        return await ReadRangeAsync(store, vesselId, from, newestDay.AddDays(1), cancellationToken);
    }

    private static DateTimeOffset ParseDay(string day) =>
        DateTimeOffset.Parse(day, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
