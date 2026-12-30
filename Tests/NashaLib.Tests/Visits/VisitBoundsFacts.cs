/*
 * Module Name
 *
 *      VisitBoundsFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *      docs/architecture/common/visit-telemetry.md section 7
 *
 * Abstract
 *
 *      The permanent visit totals stay bounded: only known pages keep their
 *      own row, the rest is "(other)", and the row cap folds the tail.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NashaLib.Common;
using NashaLib.Common.Visits;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public class VisitBoundsFacts
{
    private static readonly DateTimeOffset _day1 = new(
        2026,
        12,
        15,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static VisitTotals AddOne(
        VisitTotals totals,
        int dayOffset,
        IEnumerable<VisitTotalRow> rows
    ) => VisitRollupRule.Add(totals, _day1.AddDays(dayOffset), rows)!;

    private static long Visits(VisitTotals totals) =>
        totals.Rows.Sum(row => row.Visits);

    private static long Ms(VisitTotals totals) =>
        totals.Rows.Sum(row => row.TotalMs);

    [Theory]
    [InlineData("/")]
    [InlineData("/our-story/")]
    [InlineData("/journal/post/")]
    [InlineData("/logbook/inventory/")]
    [InlineData("/logbook/project/")]
    [InlineData("/admin/")]
    public void AKnownPageKeepsItsOwnPath(string page)
    {
        Assert.Equal(page, VisitPaths.Classify(page));
    }

    [Fact]
    public void AKnownPageWithNoEndSlashGetsOne()
    {
        Assert.Equal("/privacy/", VisitPaths.Classify("/privacy"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/Our-Story/")]
    [InlineData("/our-story/?x=1")]
    [InlineData("/our-story/#top")]
    [InlineData("/our-story/../admin/x")]
    [InlineData("/./our-story/")]
    [InlineData("/journal%2Fpost/")]
    [InlineData("/journal/some-slug/")]
    [InlineData("/logbook/12345/")]
    [InlineData("/café/")]
    [InlineData("/\u0000/")]
    [InlineData("//")]
    [InlineData("/404.html")]
    public void AnythingElseIsOther(string? path)
    {
        Assert.Equal(VisitPaths.Other, VisitPaths.Classify(path));
    }

    [Fact]
    public void AVeryLongPathIsOtherAndDoesNotThrow()
    {
        Assert.Equal(
            VisitPaths.Other,
            VisitPaths.Classify("/" + new string('x', 100_000))
        );
    }

    [Fact]
    public void EveryListedPageIsCanonical()
    {
        foreach (string page in VisitPaths.Pages)
        {
            Assert.StartsWith("/", page);
            Assert.EndsWith("/", page);
            Assert.Equal(page, VisitPaths.Classify(page));
        }

        Assert.Equal(
            VisitPaths.Pages.Count,
            VisitPaths.Pages.Distinct(StringComparer.Ordinal).Count()
        );
    }

    [Fact]
    public void UnknownPathsFoldIntoOneRowPerPlaceAndKeepTheSums()
    {
        VisitTotal([
            new("US", "FL", "/", 2, 100),
            new("US", "FL", "/random-1/", 3, 30),
            new("US", "FL", "/random-2/", 4, 40),
            new("US", "WA", "/random-3/", 1, 5),
        ]);
    }

    private static void VisitTotal(VisitTotalRow[] rows)
    {
        VisitTotals totals = AddOne(VisitTotals.Empty, 0, rows);

        Assert.Equal(rows.Sum(row => row.Visits), Visits(totals));
        Assert.Equal(rows.Sum(row => row.TotalMs), Ms(totals));
        Assert.Equal(3, totals.Rows.Count);
        Assert.Equal(
            7,
            totals
                .Rows.Single(row =>
                    row is { Region: "FL", Path: VisitPaths.Other }
                )
                .Visits
        );
        Assert.Equal(
            2,
            totals.Rows.Single(row => row is { Region: "FL", Path: "/" }).Visits
        );
    }

    [Fact]
    public void RowsAlreadyStoredWithAJunkPathAreFoldedOnTheNextRollup()
    {
        VisitTotals stored = new(
            _day1,
            [
                new("US", "FL", "/junk-1/", 1, 1),
                new("US", "FL", "/junk-2/", 2, 2),
            ]
        );

        VisitTotals next = AddOne(stored, 1, [new("US", "FL", "/", 1, 1)]);

        Assert.Equal(2, next.Rows.Count);
        Assert.Equal(
            3,
            next.Rows.Single(row => row.Path == VisitPaths.Other).Visits
        );
    }

    [Fact]
    public void AFloodFromOneAddressStaysInsideTheAllowList()
    {
        List<VisitTotalRow> flood = [];
        for (int pathIdx = 0; pathIdx < 20_000; pathIdx++)
        {
            flood.Add(new("US", "FL", $"/{Guid.NewGuid():N}/", 1, 10));
        }

        VisitTotals totals = AddOne(VisitTotals.Empty, 0, flood);

        Assert.Single(totals.Rows);
        Assert.Equal(20_000, Visits(totals));
        Assert.Equal(200_000, Ms(totals));
    }

    [Fact]
    public void AFloodFromManyPlacesEndsWithinTheCapAndKeepsTheSums()
    {
        List<VisitTotalRow> flood = [];
        for (
            int placeIdx = 0;
            placeIdx < 3 * VisitRollupRule.MaxRows;
            placeIdx++
        )
        {
            flood.Add(
                new($"C{placeIdx}", $"R{placeIdx}", $"/junk-{placeIdx}/", 1, 7)
            );
            flood.Add(new($"C{placeIdx}", $"R{placeIdx}", "/our-story/", 1, 7));
        }

        VisitTotals totals = AddOne(VisitTotals.Empty, 0, flood);

        Assert.Equal(VisitRollupRule.MaxRows, totals.Rows.Count);
        Assert.Equal(flood.Sum(row => row.Visits), Visits(totals));
        Assert.Equal(flood.Sum(row => row.TotalMs), Ms(totals));
        Assert.All(totals.Rows, row =>
            Assert.Contains(row.Path, VisitPaths.Pages.Append(VisitPaths.Other))
        );
        Assert.Contains(totals.Rows, row =>
            row is { Country: null, Region: null, Path: VisitPaths.Other }
        );
    }

    [Fact]
    public void TheRecordStaysUnderHalfOfTheItemLimitAtTheCapWithLongPlaces()
    {
        string longPlace = new('x', 500);
        List<VisitTotalRow> flood = [];
        for (int rowIdx = 0; rowIdx < 2 * VisitRollupRule.MaxRows; rowIdx++)
        {
            string suffix = rowIdx.ToString("D5");
            flood.Add(
                new(
                    longPlace + suffix,
                    longPlace + suffix,
                    "/where-we-are/",
                    999_999_999_999_999,
                    999_999_999_999_999
                )
            );
        }

        VisitTotals totals = AddOne(VisitTotals.Empty, 0, flood);

        int bytes = JsonSerializer
            .SerializeToUtf8Bytes(totals, StorageJson.Options)
            .Length;
        Assert.True(totals.Rows.Count <= VisitRollupRule.MaxRows);
        Assert.True(
            bytes < 1_150_000,
            $"{bytes} bytes for {totals.Rows.Count} rows"
        );
    }

    [Fact]
    public void ExactlyAtTheCapNothingFoldsAndOneOverFoldsTheLowestRow()
    {
        VisitTotalRow[] atCap =
        [
            .. Enumerable
                .Range(0, VisitRollupRule.MaxRows)
                .Select(idx => new VisitTotalRow(
                    "US",
                    $"R{idx:D5}",
                    "/",
                    1000 - (idx % 500),
                    1
                )),
        ];
        VisitTotals full = AddOne(VisitTotals.Empty, 0, atCap);
        Assert.Equal(VisitRollupRule.MaxRows, full.Rows.Count);
        Assert.DoesNotContain(full.Rows, row => row.Path == VisitPaths.Other);

        VisitTotals over = AddOne(full, 1, [new("US", "ZZZ", "/", 1, 1)]);

        Assert.Equal(VisitRollupRule.MaxRows, over.Rows.Count);
        Assert.Equal(Visits(full) + 1, Visits(over));
        VisitTotalRow other = over.Rows.Single(row =>
            row.Path == VisitPaths.Other
        );
        Assert.Null(other.Country);
        Assert.True(other.Visits >= 2);
    }

    [Fact]
    public void TiesAreBrokenByNameSoTheFoldIsRepeatable()
    {
        VisitTotalRow[] rows =
        [
            .. Enumerable
                .Range(0, VisitRollupRule.MaxRows + 5)
                .Select(idx => new VisitTotalRow(
                    "US",
                    $"R{idx:D5}",
                    "/",
                    1,
                    1
                )),
        ];

        VisitTotals first = AddOne(VisitTotals.Empty, 0, rows);
        VisitTotals second = AddOne(VisitTotals.Empty, 0, rows.Reverse());

        Assert.Equal(first.Rows, second.Rows);
        Assert.Equal(
            6,
            first.Rows.Single(row => row.Path == VisitPaths.Other).Visits
        );
        Assert.Contains(first.Rows, row => row.Region == "R00000");
    }

    [Fact]
    public void TheOtherRowSurvivesWhenItIsTheLowestCount()
    {
        VisitTotals stored = new(
            _day1,
            [
                new(null, null, VisitPaths.Other, 1, 1),
                .. Enumerable
                    .Range(0, VisitRollupRule.MaxRows)
                    .Select(idx => new VisitTotalRow(
                        "US",
                        $"R{idx:D5}",
                        "/",
                        50,
                        1
                    )),
            ]
        );

        VisitTotals next = AddOne(stored, 1, [new("US", "NEW", "/", 50, 1)]);

        Assert.Equal(VisitRollupRule.MaxRows, next.Rows.Count);
        Assert.Contains(next.Rows, row =>
            row is { Country: null, Path: VisitPaths.Other }
        );
        Assert.Equal(Visits(stored) + 50, Visits(next));
    }

    [Fact]
    public void AnOverlongPlaceNameIsCut()
    {
        VisitTotals totals = AddOne(
            VisitTotals.Empty,
            0,
            [new(new string('c', 300), new string('r', 300), "/", 1, 1)]
        );

        Assert.Equal(
            VisitRollupRule.MaxPlaceLength,
            totals.Rows.Single().Country!.Length
        );
        Assert.Equal(
            VisitRollupRule.MaxPlaceLength,
            totals.Rows.Single().Region!.Length
        );
    }

    [Fact]
    public void RunningTheSameDayTwiceChangesNothing()
    {
        VisitTotalRow[] rows = [new("US", "FL", "/junk/", 3, 9)];
        VisitTotals once = AddOne(VisitTotals.Empty, 0, rows);

        Assert.Null(VisitRollupRule.Add(once, _day1, rows));
    }
}
