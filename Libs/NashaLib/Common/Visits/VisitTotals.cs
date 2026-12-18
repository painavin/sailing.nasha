/*
 * Module Name
 *
 *      VisitTotals.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *
 * Abstract
 *
 *      The lifetime visit totals: one row per country, region and path with
 *      the number of visits and the visible time, and the last day added.
 *      The roll-up rule is pure: a day already added is skipped, a missed
 *      day is caught up in order, and rows add exactly (there is no unique
 *      count to merge). No city, address, id or browser string is a field.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

namespace NashaLib.Common.Visits;

public sealed record VisitTotalRow(
    string? Country,
    string? Region,
    string Path,
    long Visits,
    long TotalMs
);

// LastRolledDate is the UTC midnight that starts the last day added; null
// before the first roll-up.
public sealed record VisitTotals(
    DateTimeOffset? LastRolledDate,
    IReadOnlyList<VisitTotalRow> Rows
)
{
    public static VisitTotals Empty { get; } = new(null, []);
}

public static class VisitRollupRule
{
    // Visit detail is kept 90 days, so an older missed day can no longer be
    // read and is not tried.
    public const int MaxCatchUpDays = 90;

    public static DateTimeOffset DayStart(DateTimeOffset instant)
    {
        DateTimeOffset utc = instant.ToUniversalTime();
        return new DateTimeOffset(
            utc.Year,
            utc.Month,
            utc.Day,
            0,
            0,
            0,
            TimeSpan.Zero
        );
    }

    // Complete days after the last one added, oldest first, up to and
    // including yesterday. The first ever run adds yesterday only. A last
    // day in the future (the clock went back) gives none.
    public static IReadOnlyList<DateTimeOffset> DaysToRoll(
        VisitTotals totals,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(totals);

        DateTimeOffset yesterday = DayStart(now).AddDays(-1);
        DateTimeOffset first = totals.LastRolledDate is { } last
            ? DayStart(last).AddDays(1)
            : yesterday;
        DateTimeOffset oldest = yesterday.AddDays(-(MaxCatchUpDays - 1));
        if (first < oldest)
        {
            first = oldest;
        }

        List<DateTimeOffset> days = [];
        for (DateTimeOffset day = first; day <= yesterday; day = day.AddDays(1))
        {
            days.Add(day);
        }

        return days;
    }

    // Null when the day was already added (a re-run or a late run changes
    // nothing). Otherwise the totals with the rows added.
    public static VisitTotals? Add(
        VisitTotals totals,
        DateTimeOffset day,
        IEnumerable<VisitTotalRow> rows
    )
    {
        ArgumentNullException.ThrowIfNull(totals);
        ArgumentNullException.ThrowIfNull(rows);

        DateTimeOffset start = DayStart(day);
        if (totals.LastRolledDate is { } last && start <= last)
        {
            return null;
        }

        Dictionary<(string?, string?, string), VisitTotalRow> merged =
            totals.Rows.ToDictionary(KeyOf);
        foreach (VisitTotalRow row in rows)
        {
            if (row.Visits <= 0 && row.TotalMs <= 0)
            {
                continue;
            }

            (string?, string?, string) key = KeyOf(row);
            merged[key] = merged.TryGetValue(key, out VisitTotalRow? known)
                ? known with
                {
                    Visits = known.Visits + row.Visits,
                    TotalMs = known.TotalMs + row.TotalMs,
                }
                : row;
        }

        VisitTotalRow[] ordered =
        [
            .. merged
                .Values.OrderBy(row => row.Country, StringComparer.Ordinal)
                .ThenBy(row => row.Region, StringComparer.Ordinal)
                .ThenBy(row => row.Path, StringComparer.Ordinal),
        ];
        return new VisitTotals(start, ordered);
    }

    private static (string?, string?, string) KeyOf(VisitTotalRow row) =>
        (row.Country, row.Region, row.Path);
}
