/*
 * Module Name
 *
 *      MoneyRules.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 2
 *      docs/architecture/logbook/money-card.md section 3
 *      docs/architecture/logbook/money-card.md section 7
 *
 * Abstract
 *
 *      The Money card's rule, with no I/O: read the area, period and group
 *      from the query string, cut the counted items to the period (calendar
 *      years and months in the boat's time zone) and add them up per group.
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
using NashaLib.Common;

namespace NashaLib.Logbook;

public static class MoneyRules
{
    public const string Last12MonthsText = "last-12-months";

    public const string ThisYearText = "this-year";

    public const string AllText = "all";

    public const string YearPrefix = "year:";

    public const string NoDateKey = "none";

    public const string OtherKey = "other";

    private const int FirstYear = 1900;

    private const int LastYear = 2200;

    private const int MonthsInPeriod = 12;

    public static Result<MoneyArea> ParseArea(string? text) =>
        Enum.TryParse(text, ignoreCase: true, out MoneyArea area)
        && Enum.IsDefined(area)
        && !int.TryParse(text, out _)
            ? area
            : Error.Validation(
                "area",
                "The area must be Projects, Maintenance or Inventory."
            );

    public static Result<MoneyGroup> ParseGroup(string? text) =>
        string.IsNullOrWhiteSpace(text) ? MoneyGroup.Total
        : Enum.TryParse(text, ignoreCase: true, out MoneyGroup group)
        && Enum.IsDefined(group)
        && !int.TryParse(text, out _)
            ? group
        : Error.Validation(
            "group",
            "The group must be total, year, month, category, series or kind."
        );

    // Absent means the default, Last 12 months.
    public static Result<MoneyPeriod> ParsePeriod(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text == Last12MonthsText)
        {
            return new MoneyPeriod(MoneyPeriodKind.Last12Months);
        }

        if (text == ThisYearText)
        {
            return new MoneyPeriod(MoneyPeriodKind.ThisYear);
        }

        if (text == AllText)
        {
            return new MoneyPeriod(MoneyPeriodKind.All);
        }

        if (
            text.StartsWith(YearPrefix, StringComparison.Ordinal)
            && text.Length == YearPrefix.Length + 4
            && int.TryParse(
                text.AsSpan(YearPrefix.Length),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int year
            )
            && year is >= FirstYear and <= LastYear
        )
        {
            return new MoneyPeriod(MoneyPeriodKind.Year, year);
        }

        return Error.Validation(
            "period",
            "The period must be last-12-months, this-year, year:2026 or all."
        );
    }

    public static string PeriodText(MoneyPeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);

        return period.Kind switch
        {
            MoneyPeriodKind.Last12Months => Last12MonthsText,
            MoneyPeriodKind.ThisYear => ThisYearText,
            MoneyPeriodKind.All => AllText,
            _ => $"{YearPrefix}{period.Year}",
        };
    }

    // Series fits Maintenance only and Kind Inventory only.
    public static Result FitsArea(MoneyArea area, MoneyGroup group) =>
        group == MoneyGroup.Series && area != MoneyArea.Maintenance
            ? Error.Validation(
                "group",
                "The series group is for the Maintenance area only."
            )
        : group == MoneyGroup.Kind && area != MoneyArea.Inventory
            ? Error.Validation(
                "group",
                "The kind group is for the Inventory area only."
            )
        : Result.Success();

    // The items are the counted ones (a Cancelled project or job is never in
    // them). An item with no date is in All time only.
    public static Result<MoneyAnswer> Answer(
        IReadOnlyList<MoneyItem> items,
        MoneyArea area,
        MoneyPeriod period,
        MoneyGroup group,
        DateTimeOffset now,
        TimeZoneInfo zone
    )
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(period);
        ArgumentNullException.ThrowIfNull(zone);

        Result fits = FitsArea(area, group);
        if (fits.IsFailure)
        {
            return fits.Error;
        }

        int nowMonth = MonthIndex(TimeZoneInfo.ConvertTime(now, zone));
        List<Dated> dated =
        [
            .. items.Select(item => new Dated(
                item,
                item.At is { } at ? TimeZoneInfo.ConvertTime(at, zone) : null
            )),
        ];
        IReadOnlyList<int> years =
        [
            .. dated
                .Where(entry => entry.Local is not null)
                .Select(entry => entry.Local!.Value.Year)
                .Distinct()
                .Order(),
        ];
        List<Dated> inPeriod =
        [
            .. dated.Where(entry =>
                InPeriod(entry.Local, period, nowMonth, now, zone)
            ),
        ];
        List<MoneyRow> rows = Trim(Rows(inPeriod, group), group);
        return new MoneyAnswer(
            area,
            PeriodText(period),
            group,
            years,
            rows.Sum(row => row.Spent),
            rows
        );
    }

    private sealed record Dated(MoneyItem Item, DateTimeOffset? Local);

    private static int MonthIndex(DateTimeOffset local) =>
        (local.Year * MonthsInPeriod) + local.Month - 1;

    private static bool InPeriod(
        DateTimeOffset? local,
        MoneyPeriod period,
        int nowMonth,
        DateTimeOffset now,
        TimeZoneInfo zone
    )
    {
        if (period.Kind == MoneyPeriodKind.All)
        {
            return true;
        }

        if (local is not { } at)
        {
            return false;
        }

        return period.Kind switch
        {
            // The current month and the eleven before it.
            MoneyPeriodKind.Last12Months => MonthIndex(at) is var month
                && month <= nowMonth
                && month > nowMonth - MonthsInPeriod,
            MoneyPeriodKind.ThisYear => at.Year
                == TimeZoneInfo.ConvertTime(now, zone).Year,
            _ => at.Year == period.Year,
        };
    }

    private static List<MoneyRow> Rows(List<Dated> entries, MoneyGroup group)
    {
        List<MoneyRow> undated =
        [
            .. Summed(entries.Where(e => e.Local is null), _ =>
                (NoDateKey, "No date")
            ),
        ];
        List<Dated> dated =
        [
            .. entries.Where(entry => entry.Local is not null),
        ];
        List<MoneyRow> rows = group switch
        {
            MoneyGroup.Total =>
            [
                .. Summed(entries, _ => ("total", "Total")).Take(1),
            ],
            MoneyGroup.Year => [.. Chronological(dated, YearOf)],
            MoneyGroup.Month => [.. Chronological(dated, MonthOf)],
            MoneyGroup.Category => [.. BySpent(dated, CategoryOf)],
            MoneyGroup.Series => [.. BySpent(dated, SeriesOf)],
            _ => [.. Kinds(dated)],
        };
        return group == MoneyGroup.Total ? rows : [.. rows, .. undated];
    }

    private static (string, string) YearOf(Dated entry) =>
        (
            $"year:{entry.Local!.Value.Year}",
            entry.Local.Value.Year.ToString(CultureInfo.InvariantCulture)
        );

    private static (string, string) MonthOf(Dated entry) =>
        (
            "month:"
                + entry.Local!.Value.ToString(
                    "yyyy-MM",
                    CultureInfo.InvariantCulture
                ),
            entry.Local.Value.ToString(
                "MMMM yyyy",
                CultureInfo.InvariantCulture
            )
        );

    private static (string, string) CategoryOf(Dated entry) =>
        string.IsNullOrWhiteSpace(entry.Item.Category)
            ? ("category:", "Uncategorized")
            : ($"category:{entry.Item.Category}", entry.Item.Category);

    private static (string, string) SeriesOf(Dated entry) =>
        entry.Item.SeriesId is { } id
            ? ($"series:{id}", entry.Item.SeriesLabel ?? id)
            : ("series:none", "Not in a series");

    // Tools first, then Equipment.
    private static IEnumerable<MoneyRow> Kinds(List<Dated> entries) =>
        Summed(entries, entry =>
                ($"kind:{entry.Item.Kind}", KindLabel(entry.Item.Kind))
            )
            .OrderBy(row => row.Key == "kind:Tool" ? 0 : 1)
            .ThenBy(row => row.Key, StringComparer.Ordinal);

    private static string KindLabel(string? kind) =>
        kind == "Tool" ? "Tools"
        : kind == "Equipment" ? "Equipment"
        : kind ?? "Other";

    // Oldest first; a key sorts as its date does.
    private static IEnumerable<MoneyRow> Chronological(
        List<Dated> entries,
        Func<Dated, (string Key, string Label)> keyOf
    ) => Summed(entries, keyOf).OrderBy(row => row.Key, StringComparer.Ordinal);

    // Largest first, then by name so the order never wobbles.
    private static IEnumerable<MoneyRow> BySpent(
        List<Dated> entries,
        Func<Dated, (string Key, string Label)> keyOf
    ) =>
        Summed(entries, keyOf)
            .OrderByDescending(row => row.Spent)
            .ThenBy(row => row.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Key, StringComparer.Ordinal);

    private static IEnumerable<MoneyRow> Summed(
        IEnumerable<Dated> entries,
        Func<Dated, (string Key, string Label)> keyOf
    ) =>
        entries
            .GroupBy(entry => keyOf(entry).Key, StringComparer.Ordinal)
            .Select(group => new MoneyRow(
                group.Key,
                keyOf(group.First()).Label,
                group.Sum(entry => entry.Item.Amount),
                group.Count()
            ));

    // At most MoneyLimits.MaxRows: the "No date" row is kept, and the rest of
    // the rows past the limit are one `other` row (the oldest for a year or
    // month, the smallest for the others).
    private static List<MoneyRow> Trim(List<MoneyRow> rows, MoneyGroup group)
    {
        if (rows.Count <= MoneyLimits.MaxRows)
        {
            return rows;
        }

        MoneyRow? undated = rows.FirstOrDefault(row => row.Key == NoDateKey);
        List<MoneyRow> rest = [.. rows.Where(row => row.Key != NoDateKey)];
        int keep = MoneyLimits.MaxRows - 1 - (undated is null ? 0 : 1);
        bool oldestFirst = group is MoneyGroup.Year or MoneyGroup.Month;
        List<MoneyRow> kept = oldestFirst
            ? [.. rest.Skip(rest.Count - keep)]
            : [.. rest.Take(keep)];
        List<MoneyRow> folded = oldestFirst
            ? [.. rest.Take(rest.Count - keep)]
            : [.. rest.Skip(keep)];
        MoneyRow other = new(
            OtherKey,
            "Other",
            folded.Sum(row => row.Spent),
            folded.Sum(row => row.Count)
        );
        List<MoneyRow> result = oldestFirst
            ? [other, .. kept]
            : [.. kept, other];
        if (undated is not null)
        {
            result.Add(undated);
        }

        return result;
    }
}
