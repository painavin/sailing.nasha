/*
 * Module Name
 *
 *      SpareRulesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 2
 *      docs/architecture/inventory/inventory.md section 9
 *      docs/architecture/inventory/inventory.md section 11
 *
 * Abstract
 *
 *      The inventory rules at their edges: low stock, recently used, a change
 *      to the count, the kept history and the limits.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;
using NashaLib.Inventory;
using Xunit;
using F = NashaLib.Tests.InventoryFixture;

namespace NashaLib.Tests;

public class SpareRulesFacts
{
    [Theory]
    [InlineData(1, 2, true)]
    [InlineData(2, 2, false)]
    [InlineData(0, 0, false)]
    [InlineData(0, 1, true)]
    public void LowStockIsBelowTheMinimumNeverAtIt(
        int onHand,
        int minimum,
        bool low
    ) =>
        Assert.Equal(
            low,
            SpareRules.IsLow(F.Seed(onHand: onHand, minimum: minimum))
        );

    [Fact]
    public void AFlaggedSpareIsToBuyWithoutBeingLow()
    {
        Spare spare = F.Seed(onHand: 5, minimum: 2) with { ToBuy = true };

        Assert.False(SpareRules.IsLow(spare));
        Assert.True(SpareRules.IsToBuy(spare));
    }

    [Theory]
    [InlineData(29, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public void RecentlyUsedIsThirtyDays(int daysAgo, bool recent) =>
        Assert.Equal(
            recent,
            SpareRules.IsRecentlyUsed(
                F.Seed() with
                {
                    LastUsedAt = F.Now.AddDays(-daysAgo),
                },
                F.Now
            )
        );

    [Fact]
    public void ASpareNeverUsedIsNotRecentlyUsed() =>
        Assert.False(SpareRules.IsRecentlyUsed(F.Seed(), F.Now));

    [Fact]
    public void AChangeBelowZeroIsRefusedOnDelta()
    {
        Result<Spare> result = SpareRules.ApplyUse(
            F.Seed(onHand: 1),
            -2,
            null,
            "navin",
            F.Now
        );

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Validation, result.Error.Kind);
        Assert.Equal("Only 1 on hand.", result.Error.FieldErrors!["delta"][0]);
    }

    [Fact]
    public void TakingExactlyWhatIsLeftIsAllowed()
    {
        Result<Spare> result = SpareRules.ApplyUse(
            F.Seed(onHand: 2),
            -2,
            null,
            "navin",
            F.Now
        );

        Assert.Equal(0, result.Value.OnHand);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100001)]
    [InlineData(-100001)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void ADeltaOutOfRangeIsRefused(int delta) =>
        Assert.True(
            SpareRules.ApplyUse(F.Seed(), delta, null, "navin", F.Now).IsFailure
        );

    [Fact]
    public void AnEmptyUseIsRefused() =>
        Assert.True(
            SpareRules.ApplyUse(F.Seed(), null, null, "navin", F.Now).IsFailure
        );

    [Fact]
    public void TakingOneSetsLastUsedAndRecordsTheChange()
    {
        Spare next = SpareRules
            .ApplyUse(F.Seed(onHand: 3), -1, null, "navin", F.Now)
            .Value;

        Assert.Equal(2, next.OnHand);
        Assert.Equal(F.Now, next.LastUsedAt);
        Assert.Equal(
            new SpareChange(F.Now, "navin", -1),
            next.Changes.Single()
        );
    }

    [Fact]
    public void BoughtAddsAndClearsTheFlagWithoutSettingLastUsed()
    {
        Spare flagged = F.Seed(onHand: 0) with { ToBuy = true };

        Spare next = SpareRules
            .ApplyUse(flagged, 4, false, "navin", F.Now)
            .Value;

        Assert.Equal(4, next.OnHand);
        Assert.False(next.ToBuy);
        Assert.Null(next.LastUsedAt);
    }

    [Fact]
    public void AFlagOnlyUseLeavesTheCountAndHistoryAlone()
    {
        Spare next = SpareRules
            .ApplyUse(F.Seed(onHand: 3), null, true, "navin", F.Now)
            .Value;

        Assert.True(next.ToBuy);
        Assert.Equal(3, next.OnHand);
        Assert.Empty(next.Changes);
    }

    [Fact]
    public void TheHistoryKeepsTheTenNewestFirst()
    {
        Spare spare = F.Seed(onHand: 50);
        for (int changeIdx = 1; changeIdx <= 12; changeIdx++)
        {
            spare = SpareRules
                .ApplyUse(
                    spare,
                    changeIdx,
                    null,
                    "navin",
                    F.Now.AddMinutes(changeIdx)
                )
                .Value;
        }

        Assert.Equal(SpareLimits.MaxChanges, spare.Changes.Count);
        Assert.Equal(12, spare.Changes[0].Delta);
        Assert.Equal(3, spare.Changes[^1].Delta);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void TheNameLimitIsOneHundred(int length, bool valid) =>
        Assert.Equal(
            valid,
            SpareRules
                .Validate(F.Seed(name: new string('a', length)), ["Engines"])
                .IsSuccess
        );

    [Fact]
    public void AnUnknownCategoryIsRefusedOnCategory()
    {
        Result result = SpareRules.Validate(F.Seed(), ["Rigging"]);

        Assert.True(result.Error!.FieldErrors!.ContainsKey("category"));
    }

    [Fact]
    public void AMinimumAboveTheLimitIsRefusedOnMinimum()
    {
        Result result = SpareRules.Validate(
            F.Seed(minimum: SpareLimits.MaxQuantity + 1),
            ["Engines"]
        );

        Assert.True(result.Error!.FieldErrors!.ContainsKey("minimum"));
    }

    [Fact]
    public void CountsIgnoreTheSearchAndTheViewButItemsDoNot()
    {
        List<Spare> spares =
        [
            F.Seed("a", "Impeller", onHand: 1, minimum: 2),
            F.Seed("b", "Fuel filter", onHand: 5, minimum: 2),
        ];

        SparePage page = SpareRules.Page(
            spares,
            SpareView.LowStock,
            "FUEL",
            F.Now
        );

        Assert.Equal(2, page.All);
        Assert.Equal(1, page.LowStock);
        Assert.Empty(page.Items);
        Assert.Equal(["Impeller"], page.ToBuyPanel.Select(spare => spare.Name));
        Assert.Equal(["Port engine bay"], page.Locations);
    }

    [Fact]
    public void TheToBuyPanelHoldsAtMostFifty()
    {
        List<Spare> spares =
        [
            .. Enumerable
                .Range(0, 60)
                .Select(idx => F.Seed($"s{idx:D2}", $"Part {idx:D2}", 0, 1)),
        ];

        SparePage page = SpareRules.Page(spares, SpareView.All, null, F.Now);

        Assert.Equal(60, page.ToBuy);
        Assert.Equal(SpareLimits.ToBuyPanel, page.ToBuyPanel.Count);
    }
}
