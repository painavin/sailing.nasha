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

    // Rows in the permanent record. A row is at most about 260 bytes, so
    // this stays near half of Cosmos's 2 MB item limit (a test measures it).
    public const int MaxRows = 4000;

    // A place name is cut here, so no row can grow past the budget.
    public const int MaxPlaceLength = 64;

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

        Dictionary<(string?, string?, string), VisitTotalRow> merged = [];
        foreach (VisitTotalRow row in Folded(totals.Rows.Concat(rows)))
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
            .. CapRows(merged.Values)
                .OrderBy(row => row.Country, StringComparer.Ordinal)
                .ThenBy(row => row.Region, StringComparer.Ordinal)
                .ThenBy(row => row.Path, StringComparer.Ordinal),
        ];
        return new VisitTotals(start, ordered);
    }

    // Any path outside the allow-list becomes "(other)", the stored rows
    // too; the place is cut.
    private static IEnumerable<VisitTotalRow> Folded(
        IEnumerable<VisitTotalRow> rows
    ) =>
        rows.Select(row =>
            row with
            {
                Country = Cut(row.Country),
                Region = Cut(row.Region),
                Path = VisitPaths.Classify(row.Path),
            }
        );

    private static string? Cut(string? place) =>
        place is { Length: > MaxPlaceLength } ? place[..MaxPlaceLength] : place;

    // Past MaxRows the lowest-count rows are added to one row with no place
    // and the path "(other)", which is never dropped. Sums stay exact.
    private static IEnumerable<VisitTotalRow> CapRows(
        IEnumerable<VisitTotalRow> rows
    )
    {
        VisitTotalRow[] all = [.. rows];
        if (all.Length <= MaxRows)
        {
            return all;
        }

        (string?, string?, string) overflowKey = (null, null, VisitPaths.Other);
        VisitTotalRow[] ranked =
        [
            .. all.Where(row => KeyOf(row) != overflowKey)
                .OrderByDescending(row => row.Visits)
                .ThenByDescending(row => row.TotalMs)
                .ThenBy(row => row.Country, StringComparer.Ordinal)
                .ThenBy(row => row.Region, StringComparer.Ordinal)
                .ThenBy(row => row.Path, StringComparer.Ordinal),
        ];
        VisitTotalRow overflow = all.FirstOrDefault(row =>
            KeyOf(row) == overflowKey
        ) ?? new VisitTotalRow(null, null, VisitPaths.Other, 0, 0);
        VisitTotalRow[] kept = ranked[..(MaxRows - 1)];
        foreach (VisitTotalRow tail in ranked[(MaxRows - 1)..])
        {
            overflow = overflow with
            {
                Visits = overflow.Visits + tail.Visits,
                TotalMs = overflow.TotalMs + tail.TotalMs,
            };
        }

        return [.. kept, overflow];
    }

    private static (string?, string?, string) KeyOf(VisitTotalRow row) =>
        (row.Country, row.Region, row.Path);
}
