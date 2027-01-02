/*
 * Module Name
 *
 *      MoneyRulesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 10
 *
 * Abstract
 *
 *      The Money card's rule: what is read from the query string, and the
 *      period edges in the boat's time zone, the groups, the undated row and
 *      the row limit.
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
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public sealed class MoneyRulesFacts
{
    private static readonly TimeZoneInfo _newYork =
        TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    private static readonly DateTimeOffset _now = Utc(2026, 6, 15, 12);

    private static DateTimeOffset Utc(
        int year,
        int month,
        int day,
        int hour = 0,
        int minute = 0
    ) => new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    private static MoneyItem Item(
        DateTimeOffset? at,
        decimal amount,
        string category = "Engines"
    ) => new(at, amount, category);

    private static MoneyAnswer Answer(
        IReadOnlyList<MoneyItem> items,
        string? period = null,
        MoneyGroup group = MoneyGroup.Total,
        MoneyArea area = MoneyArea.Projects,
        DateTimeOffset? now = null
    ) =>
        MoneyRules
            .Answer(
                items,
                area,
                MoneyRules.ParsePeriod(period).Value,
                group,
                now ?? _now,
                _newYork
            )
            .Value;

    [Theory]
    [InlineData(null, MoneyPeriodKind.Last12Months, null)]
    [InlineData("", MoneyPeriodKind.Last12Months, null)]
    [InlineData("last-12-months", MoneyPeriodKind.Last12Months, null)]
    [InlineData("this-year", MoneyPeriodKind.ThisYear, null)]
    [InlineData("all", MoneyPeriodKind.All, null)]
    [InlineData("year:2026", MoneyPeriodKind.Year, 2026)]
    public void APeriodIsReadFromItsWireForm(
        string? text,
        MoneyPeriodKind kind,
        int? year
    )
    {
        MoneyPeriod period = MoneyRules.ParsePeriod(text).Value;

        Assert.Equal(new MoneyPeriod(kind, year), period);
    }

    [Theory]
    [InlineData("year:26")]
    [InlineData("year:20266")]
    [InlineData("year:-026")]
    [InlineData("year:1800")]
    [InlineData("yesterday")]
    [InlineData("ALL")]
    public void ABadPeriodIsAValidationErrorNamingThePeriod(string text)
    {
        Result<MoneyPeriod> result = MoneyRules.ParsePeriod(text);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("period", result.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public void AGroupAndAnAreaAreReadAndABadOneNamesItsParameter()
    {
        Assert.Equal(MoneyGroup.Total, MoneyRules.ParseGroup(null).Value);
        Assert.Equal(MoneyGroup.Series, MoneyRules.ParseGroup("series").Value);
        Assert.Equal(MoneyGroup.Kind, MoneyRules.ParseGroup("Kind").Value);
        Assert.Equal(
            MoneyArea.Inventory,
            MoneyRules.ParseArea("inventory").Value
        );
        Assert.Contains(
            "group",
            MoneyRules.ParseGroup("5").Error!.FieldErrors!.Keys
        );
        Assert.Contains(
            "group",
            MoneyRules.ParseGroup("weekly").Error!.FieldErrors!.Keys
        );
        Assert.Contains(
            "area",
            MoneyRules.ParseArea(null).Error!.FieldErrors!.Keys
        );
        Assert.Contains(
            "area",
            MoneyRules.ParseArea("1").Error!.FieldErrors!.Keys
        );
        Assert.Contains(
            "area",
            MoneyRules.ParseArea("Spares").Error!.FieldErrors!.Keys
        );
    }

    [Theory]
    [InlineData(MoneyArea.Projects, MoneyGroup.Series)]
    [InlineData(MoneyArea.Inventory, MoneyGroup.Series)]
    [InlineData(MoneyArea.Projects, MoneyGroup.Kind)]
    [InlineData(MoneyArea.Maintenance, MoneyGroup.Kind)]
    public void AGroupThatDoesNotFitTheAreaIsAValidationError(
        MoneyArea area,
        MoneyGroup group
    )
    {
        Result<MoneyAnswer> result = MoneyRules.Answer(
            [],
            area,
            new MoneyPeriod(MoneyPeriodKind.All),
            group,
            _now,
            _newYork
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("group", result.Error!.FieldErrors!.Keys);
    }

    [Fact]
    public void AYearRunsFromMidnightToMidnightInTheBoatsZone()
    {
        // New York is UTC-5 in winter: 2026 starts at 05:00 UTC.
        MoneyItem lastOf2025 = Item(Utc(2026, 1, 1, 4, 59), 1);
        MoneyItem firstOf2026 = Item(Utc(2026, 1, 1, 5, 0), 10);
        MoneyItem lastOf2026 = Item(Utc(2027, 1, 1, 4, 59), 100);
        MoneyItem firstOf2027 = Item(Utc(2027, 1, 1, 5, 0), 1000);

        MoneyAnswer answer = Answer(
            [lastOf2025, firstOf2026, lastOf2026, firstOf2027],
            "year:2026"
        );

        Assert.Equal(110m, answer.Spent);
        Assert.Equal("year:2026", answer.Period);
        Assert.Equal([2025, 2026, 2027], answer.Years);
    }

    [Fact]
    public void ANoteOnNewYearsDayBelongsToThatYearInTheBoatsZone()
    {
        // 03:00 UTC on 1 January is still 31 December in New York.
        MoneyItem eve = Item(Utc(2026, 1, 1, 3, 0), 5);
        MoneyItem day = Item(Utc(2026, 1, 1, 17, 0), 7);

        MoneyAnswer answer = Answer(
            [eve, day],
            group: MoneyGroup.Year,
            period: "all"
        );

        Assert.Equal(
            [("year:2025", 5m), ("year:2026", 7m)],
            answer.Rows.Select(row => (row.Key, row.Spent))
        );
    }

    // The API hands the rules SpentOn ?? RecordedAt as the item's date, so a
    // note entered in June and spent last March is an item dated last March.
    [Fact]
    public void ACostSpentLastMarchCountsInLastMarchsYearAndMonth()
    {
        MoneyItem late = Item(Utc(2025, 3, 10, 16, 0), 40);
        MoneyItem recent = Item(Utc(2026, 6, 1, 16, 0), 5);

        MoneyAnswer years = Answer(
            [late, recent],
            group: MoneyGroup.Year,
            period: "all"
        );
        MoneyAnswer thisYear = Answer([late, recent], period: "this-year");

        Assert.Equal(
            [("year:2025", 40m), ("year:2026", 5m)],
            years.Rows.Select(row => (row.Key, row.Spent))
        );
        Assert.Equal(5m, thisYear.Spent);
    }

    [Fact]
    public void ASpentOnJustAfterMidnightUtcOnNewYearIsStillLastYearAboard()
    {
        // 04:59 UTC on 1 January is 23:59 on 31 December in New York.
        MoneyItem lastInstant = Item(Utc(2026, 1, 1, 4, 59), 3);
        MoneyItem firstInstant = Item(Utc(2026, 1, 1, 5, 0), 4);

        MoneyAnswer answer = Answer(
            [lastInstant, firstInstant],
            group: MoneyGroup.Year,
            period: "all"
        );

        Assert.Equal(
            [("year:2025", 3m), ("year:2026", 4m)],
            answer.Rows.Select(row => (row.Key, row.Spent))
        );
    }

    [Fact]
    public void ThisYearIsTheBoatsCalendarYearOfNow()
    {
        // 03:00 UTC on 1 January 2027 is still 2026 aboard.
        DateTimeOffset now = Utc(2027, 1, 1, 3, 0);
        MoneyItem old = Item(Utc(2025, 12, 31, 12), 1);
        MoneyItem current = Item(Utc(2026, 3, 1, 12), 2);

        MoneyAnswer answer = Answer([old, current], "this-year", now: now);

        Assert.Equal(2m, answer.Spent);
    }

    [Fact]
    public void LastTwelveMonthsIsTheDefaultAndIsTheCurrentMonthAndTheElevenBefore()
    {
        // June 2026: July 2025 through June 2026.
        MoneyItem june2025 = Item(Utc(2025, 6, 30, 12), 1);
        MoneyItem july2025 = Item(Utc(2025, 7, 1, 12), 10);
        MoneyItem june2026 = Item(Utc(2026, 6, 30, 12), 100);
        MoneyItem july2026 = Item(Utc(2026, 7, 1, 12), 1000);

        MoneyAnswer answer = Answer([june2025, july2025, june2026, july2026]);

        Assert.Equal("last-12-months", answer.Period);
        Assert.Equal(110m, answer.Spent);
    }

    [Fact]
    public void LastTwelveMonthsOnALeapDayStartsOnTheFirstOfMarchTheYearBefore()
    {
        DateTimeOffset leapDay = Utc(2028, 2, 29, 17);
        MoneyItem before = Item(Utc(2027, 3, 1, 4, 59), 1);
        MoneyItem first = Item(Utc(2027, 3, 1, 5, 0), 10);
        MoneyItem today = Item(leapDay, 100);

        MoneyAnswer answer = Answer([before, first, today], now: leapDay);

        Assert.Equal(110m, answer.Spent);
    }

    [Fact]
    public void AnUndatedItemIsInAllTimeOnlyInItsOwnRow()
    {
        MoneyItem undated = Item(null, 40);
        MoneyItem dated = Item(Utc(2026, 5, 1, 12), 2);

        MoneyAnswer last = Answer([undated, dated]);
        MoneyAnswer year = Answer([undated, dated], "year:2026");
        MoneyAnswer all = Answer([undated, dated], "all");
        MoneyAnswer allByYear = Answer(
            [undated, dated],
            "all",
            MoneyGroup.Year
        );

        Assert.Equal(2m, last.Spent);
        Assert.Equal(2m, year.Spent);
        Assert.Equal(42m, all.Spent);
        Assert.Equal(
            [("year:2026", 2m), ("none", 40m)],
            allByYear.Rows.Select(row => (row.Key, row.Spent))
        );
        Assert.Equal("No date", allByYear.Rows[^1].Label);
        Assert.Equal([2026], allByYear.Years);
    }

    [Fact]
    public void YearsDoNotDependOnThePeriodAndAreOldestFirst()
    {
        MoneyAnswer answer = Answer(
            [
                Item(Utc(2027, 1, 20, 12), 1),
                Item(Utc(2024, 1, 20, 12), 1),
                Item(Utc(2026, 1, 20, 12), 1),
            ],
            "year:2026"
        );

        Assert.Equal([2024, 2026, 2027], answer.Years);
    }

    [Fact]
    public void TotalIsOneRowAndNothingInThePeriodIsNoRow()
    {
        MoneyAnswer one = Answer([
            Item(Utc(2026, 5, 1, 12), 2),
            Item(Utc(2026, 5, 2, 12), 3),
        ]);
        MoneyAnswer none = Answer([Item(Utc(2020, 5, 1, 12), 2)]);

        Assert.Equal(new MoneyRow("total", "Total", 5m, 2), one.Rows.Single());
        Assert.Empty(none.Rows);
        Assert.Equal(0m, none.Spent);
    }

    [Fact]
    public void MonthsAreOldestFirstAndNamed()
    {
        MoneyAnswer answer = Answer(
            [
                Item(Utc(2026, 5, 20, 12), 3),
                Item(Utc(2026, 3, 5, 12), 1),
                Item(Utc(2026, 3, 9, 12), 1),
            ],
            group: MoneyGroup.Month
        );

        Assert.Equal(
            [
                new MoneyRow("month:2026-03", "March 2026", 2m, 2),
                new MoneyRow("month:2026-05", "May 2026", 3m, 1),
            ],
            answer.Rows
        );
    }

    [Fact]
    public void TheMonthKeyIgnoresTheCurrentCulture()
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("th-TH");

            MoneyAnswer answer = Answer(
                [Item(Utc(2026, 3, 5, 12), 1)],
                group: MoneyGroup.Month
            );

            Assert.Equal("month:2026-03", answer.Rows.Single().Key);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void CategoriesAreLargestFirstThenByName()
    {
        DateTimeOffset at = Utc(2026, 5, 1, 12);

        MoneyAnswer answer = Answer(
            [
                Item(at, 5, "Rigging"),
                Item(at, 9, "Engines"),
                Item(at, 5, "Electrical"),
            ],
            group: MoneyGroup.Category
        );

        Assert.Equal(
            ["Engines", "Electrical", "Rigging"],
            answer.Rows.Select(row => row.Label)
        );
        Assert.Equal("category:Engines", answer.Rows[0].Key);
    }

    [Fact]
    public void SeriesNameTheNewestJobAndAJobInNoSeriesHasItsOwnRow()
    {
        DateTimeOffset at = Utc(2026, 5, 1, 12);
        MoneyItem oil = Item(at, 20) with
        {
            SeriesId = "s-oil",
            SeriesLabel = "Port engine oil",
        };
        MoneyItem oilAgain = oil with { Amount = 30 };
        MoneyItem loose = Item(at, 100);

        MoneyAnswer answer = Answer(
            [oil, oilAgain, loose],
            group: MoneyGroup.Series,
            area: MoneyArea.Maintenance
        );

        Assert.Equal(
            [
                new MoneyRow("series:none", "Not in a series", 100m, 1),
                new MoneyRow("series:s-oil", "Port engine oil", 50m, 2),
            ],
            answer.Rows
        );
    }

    [Fact]
    public void KindsAreToolsThenEquipment()
    {
        DateTimeOffset at = Utc(2026, 5, 1, 12);

        MoneyAnswer answer = Answer(
            [
                Item(at, 900) with
                {
                    Kind = "Equipment",
                },
                Item(at, 10) with
                {
                    Kind = "Tool",
                },
            ],
            group: MoneyGroup.Kind,
            area: MoneyArea.Inventory
        );

        Assert.Equal(
            [("kind:Tool", "Tools"), ("kind:Equipment", "Equipment")],
            answer.Rows.Select(row => (row.Key, row.Label))
        );
    }

    [Fact]
    public void MoreThanFiftyCategoriesKeepTheLargestAndFoldTheRestIntoOther()
    {
        DateTimeOffset at = Utc(2026, 5, 1, 12);
        List<MoneyItem> items =
        [
            .. Enumerable
                .Range(1, 60)
                .Select(number => Item(at, number, $"Category {number:00}")),
        ];

        MoneyAnswer answer = Answer(items, group: MoneyGroup.Category);

        Assert.Equal(MoneyLimits.MaxRows, answer.Rows.Count);
        MoneyRow other = answer.Rows[^1];
        Assert.Equal("other", other.Key);
        // 1..11 are folded: the 49 largest are kept.
        Assert.Equal(66m, other.Spent);
        Assert.Equal(11, other.Count);
        Assert.Equal(items.Sum(item => item.Amount), answer.Spent);
    }

    [Fact]
    public void MoreThanFiftyMonthsFoldTheOldestAndKeepTheNoDateRow()
    {
        List<MoneyItem> items =
        [
            .. Enumerable
                .Range(0, 60)
                .Select(month =>
                    Item(Utc(2021, 1, 15, 12).AddMonths(month), 1)
                ),
            Item(null, 1),
        ];

        MoneyAnswer answer = Answer(items, "all", MoneyGroup.Month);

        Assert.Equal(MoneyLimits.MaxRows, answer.Rows.Count);
        Assert.Equal("other", answer.Rows[0].Key);
        Assert.Equal("none", answer.Rows[^1].Key);
        Assert.Equal(61m, answer.Spent);
    }

    [Fact]
    public void ExactlyFiftyRowsAreNotFolded()
    {
        DateTimeOffset at = Utc(2026, 5, 1, 12);

        MoneyAnswer answer = Answer(
            [
                .. Enumerable
                    .Range(1, 50)
                    .Select(number => Item(at, number, $"C{number:00}")),
            ],
            group: MoneyGroup.Category
        );

        Assert.Equal(50, answer.Rows.Count);
        Assert.DoesNotContain(answer.Rows, row => row.Key == "other");
    }
}
