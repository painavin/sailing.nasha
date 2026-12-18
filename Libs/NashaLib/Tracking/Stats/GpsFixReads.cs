/*
 * Module Name
 *
 *      GpsFixReads.cs
 *
 * Abstract
 *
 *      Windowed reads of the GPS fix store for the public passages and the
 *      stats: a long range in 31 day windows, and the newest day of GPS fixes
 *      with a lower bound, found from the day counts so no start date has to be
 *      guessed.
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
using NashaLib.Settings;

namespace NashaLib.Tracking;

internal static class GpsFixReads
{
    // One query never has to hold years of GPS fixes.
    [FixedLimit(
        FixedLimitArea.Processing,
        "The span of GPS fixes read in one store query for the public passages and lifetime stats"
    )]
    public static readonly TimeSpan Window = TimeSpan.FromDays(31);

    public static async Task<Result<List<GpsFix>>> ReadRangeAsync(
        IGpsFixStore store,
        string vesselId,
        DateTimeOffset from,
        DateTimeOffset until,
        CancellationToken cancellationToken
    )
    {
        List<GpsFix> all = new();
        for (
            DateTimeOffset windowStart = from;
            windowStart < until;
            windowStart += Window
        )
        {
            DateTimeOffset windowEnd =
                windowStart + Window < until ? windowStart + Window : until;
            Result<IReadOnlyList<GpsFix>> read = await store.ReadAsync(
                new GpsFixRangeQuery(vesselId, windowStart, windowEnd),
                cancellationToken
            );
            if (read.IsFailure)
            {
                return read.Error;
            }

            all.AddRange(read.Value);
        }

        return all;
    }

    // The GPS fixes from the newest UTC day strictly before today up to the
    // newest day the store holds, and everything from notBefore if that is
    // earlier. A glitch dated ahead on today's own date can't hide the real
    // newest GPS fix; a stale feed's newest is read.
    public static async Task<Result<List<GpsFix>>> ReadNewestAsync(
        IGpsFixStore store,
        string vesselId,
        DateTimeOffset notBefore,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlyList<GpsFixCount>> counts = await store.CountAsync(
            vesselId,
            null,
            cancellationToken
        );
        if (counts.IsFailure)
        {
            return counts.Error;
        }

        if (counts.Value.Count == 0)
        {
            return new List<GpsFix>();
        }

        List<DateTimeOffset> days = counts
            .Value.Select(count => ParseDay(count.Day))
            .ToList();
        DateTimeOffset newestDay = days.Max();
        DateTimeOffset today = new(now.UtcDateTime.Date, TimeSpan.Zero);
        DateTimeOffset earlierDay = days.Where(day => day < today)
            .DefaultIfEmpty(newestDay)
            .Max();
        DateTimeOffset from = new[] { notBefore, earlierDay }.Min();
        return await ReadRangeAsync(
            store,
            vesselId,
            from,
            newestDay.AddDays(1),
            cancellationToken
        );
    }

    private static DateTimeOffset ParseDay(string day) =>
        DateTimeOffset.Parse(
            day,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal
        );
}
