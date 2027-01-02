/*
 * Module Name
 *
 *      EquipmentFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 2
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      The Equipment kind: the Tool rules, the kind filter, the price and
 *      Money visibility of equipmentSpent.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Inventory;
using Xunit;
using F = NashaLib.Tests.InventoryFixture;

namespace NashaLib.Tests;

public class EquipmentFacts
{
    private const string Vessel = "nasha";

    private static readonly IReadOnlyList<string> _categories = ["Engines"];

    private static Spare Equipment(
        string id = "e-vhf",
        string name = "Handheld VHF",
        decimal? paid = 150m
    ) =>
        F.Seed(id, name, onHand: 1, minimum: 0) with
        {
            Kind = SpareKind.Equipment,
            Paid = paid,
            PurchasedAt = F.Now.AddDays(-9),
        };

    private static Spare Tool(string id = "t-saw") =>
        F.Seed(id, "Saw", onHand: 1, minimum: 0) with
        {
            Kind = SpareKind.Tool,
            Paid = 40m,
        };

    [Fact]
    public void EquipmentIsNeverLowRecentlyUsedOrToBuyUnlessFlagged()
    {
        Spare item = Equipment() with { OnHand = 0, Minimum = 5 };

        Assert.False(SpareRules.IsLow(item));
        Assert.False(
            SpareRules.IsRecentlyUsed(item with { LastUsedAt = F.Now }, F.Now)
        );
        Assert.False(SpareRules.IsToBuy(item));
        Assert.True(SpareRules.IsToBuy(item with { ToBuy = true }));
    }

    [Fact]
    public void EquipmentWithAMinimumOrCriticalIsRefusedOnThatField()
    {
        Result minimum = SpareRules.Validate(
            Equipment() with
            {
                Minimum = 1,
            },
            _categories
        );
        Result critical = SpareRules.Validate(
            Equipment() with
            {
                Critical = true,
            },
            _categories
        );

        Assert.Equal(
            "Equipment has no minimum: use 0.",
            minimum.Error!.FieldErrors!["minimum"].Single()
        );
        Assert.True(critical.Error!.FieldErrors!.ContainsKey("critical"));
    }

    [Fact]
    public void EquipmentMayHaveAPriceAndASpareIsRefusedWithBothKindsNamed()
    {
        Assert.True(SpareRules.Validate(Equipment(), _categories).IsSuccess);

        Result result = SpareRules.Validate(
            F.Seed() with
            {
                Paid = 5m,
                PurchasedAt = F.Now,
            },
            _categories
        );

        Assert.Equal(
            "Only a tool or equipment has a price.",
            result.Error!.FieldErrors!["paid"].Single()
        );
        Assert.True(result.Error.FieldErrors.ContainsKey("purchasedAt"));
    }

    [Fact]
    public void TheKindFilterNarrowsToEquipmentAndCountsIt()
    {
        List<Spare> all =
        [
            F.Seed("s-1", "Impeller", onHand: 0, minimum: 2),
            Tool(),
            Equipment("e-1") with
            {
                ToBuy = true,
            },
            Equipment("e-2"),
        ];

        SparePage page = SpareRules.Page(
            all,
            new SpareFilter(SpareView.All, null)
            {
                Kind = SpareKindFilter.Equipment,
            },
            F.Now
        );

        Assert.Equal(2, page.All);
        Assert.Equal(0, page.LowStock);
        Assert.Equal(1, page.ToBuy);
        Assert.Equal(["e-1", "e-2"], page.Items.Select(item => item.Id));
    }

    [Fact]
    public void EquipmentSpentSumsOnlyEquipmentOrIsNullWithNone()
    {
        Assert.Null(SpareRules.EquipmentSpent([F.Seed(), Tool()]));
        Assert.Null(SpareRules.EquipmentSpent([Equipment(paid: null)]));
        Assert.Equal(
            200.5m,
            SpareRules.EquipmentSpent([
                Equipment("e-1", paid: 150m),
                Equipment("e-2", paid: 50.5m),
                Tool(),
            ])
        );
        Assert.Equal(40m, SpareRules.ToolsSpent([Equipment(), Tool()]));
    }

    [Theory]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Lookout, false)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task PriceAndEquipmentSpentAreForMoneyReadersOnly(
        LogbookCaller caller,
        bool seesMoney
    )
    {
        InventoryFixture fixture = new();
        await fixture.Store.CreateAsync(Equipment(), CancellationToken.None);

        Result<InventoryResponse> result = await fixture.Api.ListAsync(
            LogbookApiFixture.As(caller),
            Vessel,
            null,
            null,
            "Equipment",
            default
        );

        SpareResponse item = result.Value.Items.Single();
        Assert.Equal(SpareKind.Equipment, item.Kind);
        Assert.Equal(seesMoney ? 150m : null, item.Paid);
        Assert.Equal(seesMoney ? 150m : null, result.Value.EquipmentSpent);
        Assert.Null(result.Value.ToolsSpent);
    }

    [Fact]
    public async Task CreatingEquipmentStoresItWithItsPrice()
    {
        InventoryFixture fixture = new();

        Result<SpareResponse> result = await fixture.Api.CreateAsync(
            LogbookApiFixture.Editor,
            Vessel,
            new CreateSpareRequest("Binoculars", "Engines", 1, 0)
            {
                Kind = SpareKind.Equipment,
                Paid = 90m,
            },
            default
        );

        Assert.Equal(SpareKind.Equipment, result.Value.Kind);
        Assert.Equal(90m, result.Value.Paid);
        Assert.Contains("kind", fixture.Audit.Entries.Single().ChangedFields);
    }

    [Fact]
    public async Task EquipmentCreatedWithAMinimumIsRefusedNotChanged()
    {
        InventoryFixture fixture = new();

        Result<SpareResponse> result = await fixture.Api.CreateAsync(
            LogbookApiFixture.Editor,
            Vessel,
            new CreateSpareRequest("Binoculars", "Engines", 1, 2)
            {
                Kind = SpareKind.Equipment,
            },
            default
        );

        Assert.True(result.Error!.FieldErrors!.ContainsKey("minimum"));
        Assert.Equal(1, fixture.Store.Count);
    }
}
