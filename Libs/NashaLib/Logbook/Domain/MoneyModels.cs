/*
 * Module Name
 *
 *      MoneyModels.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 2
 *      docs/architecture/logbook/money-card.md section 3
 *
 * Abstract
 *
 *      The Money card's words and shapes, shared by Projects, Maintenance and
 *      Inventory: the areas, the periods, the groups, one spent item as the
 *      rules read it, and the answer. Everything is USD.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Logbook;

// The tab the card is on.
public enum MoneyArea
{
    Projects = 0,
    Maintenance = 1,
    Inventory = 2,
}

// What the rows are. Series fits Maintenance only and Kind Inventory only.
public enum MoneyGroup
{
    Total = 0,
    Year = 1,
    Month = 2,
    Category = 3,
    Series = 4,
    Kind = 5,
}

// The wire form of a period is `last-12-months` (the default), `this-year`,
// `year:2026` or `all`; years are calendar years in the boat's time zone.
public enum MoneyPeriodKind
{
    Last12Months = 0,
    ThisYear = 1,
    Year = 2,
    All = 3,
}

public sealed record MoneyPeriod(MoneyPeriodKind Kind, int? Year = null);

// One amount spent, as the rules read it: a note's cost (At is the note's
// SpentOn, else its RecordedAt) or an inventory item's Paid (At is PurchasedAt, null when the
// item has no date: it is in All time only, in the row "No date").
// Category is the project's or item's category; SeriesId and SeriesLabel are
// a job's series (the id and the title of its newest job), null otherwise;
// Kind is `Tool` or `Equipment` for inventory, null otherwise.
public sealed record MoneyItem(
    DateTimeOffset? At,
    decimal Amount,
    string Category
)
{
    public string? SeriesId { get; init; }

    public string? SeriesLabel { get; init; }

    public string? Kind { get; init; }
}

// Key is stable (`year:2026`, `month:2026-03`, `category:Engines`,
// `series:<id>`, `kind:Tool`, `none`, `other`, `total`); Label is what the
// card shows; Count is the number of amounts added up.
public sealed record MoneyRow(
    string Key,
    string Label,
    decimal Spent,
    int Count
);

// Years lists the calendar years with spending in the area, oldest first.
// Spent is the sum of Rows. At most MoneyLimits.MaxRows rows; the rest are
// one row keyed `other`.
public sealed record MoneyAnswer(
    MoneyArea Area,
    string Period,
    MoneyGroup Group,
    IReadOnlyList<int> Years,
    decimal Spent,
    IReadOnlyList<MoneyRow> Rows
);

public static class MoneyLimits
{
    public const int MaxRows = 50;
}

// Every dated note cost of the projects of one kind, for the card; the notes
// of a Cancelled project are left out by the rules, not by the store.
public sealed record NoteCost(
    string ProjectId,
    DateTimeOffset RecordedAt,
    decimal Cost
)
{
    // The day the cost was spent; null means RecordedAt.
    public DateTimeOffset? SpentOn { get; init; }
}
