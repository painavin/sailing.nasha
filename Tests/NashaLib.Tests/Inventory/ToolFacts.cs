/*
 * Module Name
 *
 *      ToolFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 2
 *      docs/architecture/inventory/inventory.md section 4
 *      docs/architecture/inventory/inventory.md section 5
 *      docs/architecture/inventory/inventory.md section 9
 *
 * Abstract
 *
 *      The Tool rules, the kind filter, the price and Money visibility, the
 *      links and the audit names of an item.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.InventoryFixture;

namespace NashaLib.Tests;

public class ToolFacts
{
    private const string Vessel = "nasha";

    private static readonly IReadOnlyList<string> _categories = ["Engines"];

    private static Spare Tool(
        string id = "t-saw",
        string name = "Saw",
        decimal? paid = 40m
    ) =>
        F.Seed(id, name, onHand: 1, minimum: 0) with
        {
            Kind = SpareKind.Tool,
            Paid = paid,
            PurchasedAt = F.Now.AddDays(-9),
        };

    private static NoteAttachment Receipt() =>
        new(
            "a-receipt",
            NoteAttachmentKind.Document,
            "receipt.pdf",
            "application/pdf",
            10,
            true,
            NoteAttachmentStatus.Ready
        )
        {
            Caption = "Paid",
        };

    private static NoteAttachment Photo() =>
        new(
            "a-photo",
            NoteAttachmentKind.Photo,
            "saw.jpg",
            "image/jpeg",
            10,
            false,
            NoteAttachmentStatus.Ready
        )
        {
            Capture = new AttachmentCapture(F.Now, 26.1, -80.1),
        };

    private static async Task<InventoryFixture> WithToolAsync(
        Spare? tool = null
    )
    {
        InventoryFixture fixture = new();
        await fixture.Store.CreateAsync(tool ?? Tool(), CancellationToken.None);
        return fixture;
    }

    [Fact]
    public void AToolIsNeverLowEvenBelowAnyMinimum() =>
        Assert.False(SpareRules.IsLow(Tool() with { OnHand = 0, Minimum = 5 }));

    [Fact]
    public void AToolIsNeverRecentlyUsed() =>
        Assert.False(
            SpareRules.IsRecentlyUsed(Tool() with { LastUsedAt = F.Now }, F.Now)
        );

    [Fact]
    public void AToolIsToBuyOnlyWhenFlagged()
    {
        Assert.False(SpareRules.IsToBuy(Tool() with { OnHand = 0 }));
        Assert.True(SpareRules.IsToBuy(Tool() with { ToBuy = true }));
    }

    [Fact]
    public void ASpareStaysLowBelowItsMinimumAndNotAtIt()
    {
        Assert.True(SpareRules.IsLow(F.Seed(onHand: 1, minimum: 2)));
        Assert.False(SpareRules.IsLow(F.Seed(onHand: 2, minimum: 2)));
    }

    [Fact]
    public void AToolWithAMinimumOrCriticalIsRefusedOnThatField()
    {
        Result minimum = SpareRules.Validate(
            Tool() with
            {
                Minimum = 1,
            },
            _categories
        );
        Result critical = SpareRules.Validate(
            Tool() with
            {
                Critical = true,
            },
            _categories
        );

        Assert.Equal(
            "A tool has no minimum: use 0.",
            minimum.Error!.FieldErrors!["minimum"].Single()
        );
        Assert.True(critical.Error!.FieldErrors!.ContainsKey("critical"));
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("1000000", true)]
    [InlineData("19.99", true)]
    [InlineData("1000000.01", false)]
    [InlineData("-0.01", false)]
    [InlineData("1.005", false)]
    public void APriceIsZeroToTheLimitWithTwoDecimals(string text, bool valid)
    {
        Result result = SpareRules.Validate(
            Tool(paid: decimal.Parse(text)),
            _categories
        );

        Assert.Equal(valid, result.IsSuccess);
        if (!valid)
        {
            Assert.True(result.Error!.FieldErrors!.ContainsKey("paid"));
        }
    }

    [Fact]
    public void ASpareWithAPriceOrADateIsRefusedOnThoseFields()
    {
        Result result = SpareRules.Validate(
            F.Seed() with
            {
                Paid = 5m,
                PurchasedAt = F.Now,
            },
            _categories
        );

        Assert.True(result.Error!.FieldErrors!.ContainsKey("paid"));
        Assert.True(result.Error.FieldErrors.ContainsKey("purchasedAt"));
    }

    [Fact]
    public void TheKindFilterNarrowsTheListTheCountsAndThePanel()
    {
        List<Spare> all =
        [
            F.Seed("s-1", "Impeller", onHand: 0, minimum: 2),
            Tool("t-1", "Saw") with
            {
                ToBuy = true,
            },
            Tool("t-2", "Drill"),
        ];

        SparePage tools = SpareRules.Page(
            all,
            new SpareFilter(SpareView.All, null)
            {
                Kind = SpareKindFilter.Tool,
            },
            F.Now
        );
        SparePage spares = SpareRules.Page(
            all,
            new SpareFilter(SpareView.ToBuy, null)
            {
                Kind = SpareKindFilter.Spare,
            },
            F.Now
        );

        Assert.Equal(2, tools.All);
        Assert.Equal(0, tools.LowStock);
        Assert.Equal(1, tools.ToBuy);
        Assert.Equal(["t-1"], tools.ToBuyPanel.Select(item => item.Id));
        Assert.Equal(1, spares.All);
        Assert.Equal(["s-1"], spares.Items.Select(item => item.Id));
        Assert.Equal(["s-1"], spares.ToBuyPanel.Select(item => item.Id));
    }

    [Fact]
    public void ToolsSpentIsTheSumOfToolPricesOrNullWithNone()
    {
        Assert.Null(SpareRules.ToolsSpent([F.Seed()]));
        Assert.Null(SpareRules.ToolsSpent([Tool(paid: null)]));
        Assert.Equal(
            70.5m,
            SpareRules.ToolsSpent([
                Tool("t-1", paid: 40m),
                Tool("t-2", paid: 30.5m),
                F.Seed(),
            ])
        );
    }

    [Theory]
    [InlineData("All", 2)]
    [InlineData("Tool", 1)]
    [InlineData("spare", 1)]
    [InlineData(null, 2)]
    public async Task TheListHonoursTheKindParameter(string? kind, int count)
    {
        InventoryFixture fixture = await WithToolAsync();

        Result<InventoryResponse> result = await fixture.Api.ListAsync(
            LogbookApiFixture.Crew,
            Vessel,
            null,
            null,
            kind,
            default
        );

        Assert.Equal(count, result.Value.Items.Count);
        Assert.Equal(count, result.Value.Counts.All);
    }

    [Fact]
    public async Task AnUnknownKindIsRefusedOnKind()
    {
        Result<InventoryResponse> result =
            await new InventoryFixture().Api.ListAsync(
                LogbookApiFixture.Crew,
                Vessel,
                null,
                null,
                "Gadget",
                default
            );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.True(result.Error.FieldErrors!.ContainsKey("kind"));
    }

    [Theory]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Lookout, false)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task PriceDateReceiptAndToolsSpentAreForMoneyReadersOnly(
        LogbookCaller caller,
        bool seesMoney
    )
    {
        InventoryFixture fixture = await WithToolAsync(
            Tool() with
            {
                Attachments = [Receipt(), Photo()],
            }
        );

        Result<InventoryResponse> result = await fixture.Api.ListAsync(
            LogbookApiFixture.As(caller),
            Vessel,
            null,
            null,
            "Tool",
            default
        );

        SpareResponse tool = result.Value.Items.Single();
        Assert.Equal(seesMoney ? 40m : null, tool.Paid);
        Assert.Equal(seesMoney, tool.PurchasedAt is not null);
        Assert.Equal(seesMoney ? 40m : null, result.Value.ToolsSpent);
        Assert.Equal(
            seesMoney ? ["a-receipt", "a-photo"] : ["a-photo"],
            tool.Attachments.Select(attachment => attachment.Id)
        );
        Assert.Equal(
            seesMoney,
            tool.Attachments.Single(a => a.Id == "a-photo").Capture is not null
        );
    }

    [Fact]
    public async Task ToolsSpentIsNotNarrowedByTheKindFilter()
    {
        InventoryFixture fixture = await WithToolAsync();

        Result<InventoryResponse> result = await fixture.Api.ListAsync(
            LogbookApiFixture.Editor,
            Vessel,
            null,
            null,
            "Spare",
            default
        );

        Assert.Equal(40m, result.Value.ToolsSpent);
    }

    [Fact]
    public async Task ToolsSpentIsNullWhenNoToolHasAPrice()
    {
        InventoryFixture fixture = await WithToolAsync(Tool(paid: null));

        Result<InventoryResponse> result = await fixture.Api.ListAsync(
            LogbookApiFixture.Owner,
            Vessel,
            null,
            null,
            null,
            default
        );

        Assert.Null(result.Value.ToolsSpent);
    }

    [Fact]
    public async Task CreatingAToolStoresItAndAuditsFieldNamesOnly()
    {
        InventoryFixture fixture = new();

        Result<SpareResponse> result = await fixture.Api.CreateAsync(
            LogbookApiFixture.Editor,
            Vessel,
            new CreateSpareRequest("Saw", "Engines", 1, 0)
            {
                Kind = SpareKind.Tool,
                Paid = 40m,
                PurchasedAt = F.Now,
                Links =
                [
                    new NoteLinkRequest("https://example.com/m", "Manual"),
                ],
            },
            default
        );

        Assert.Equal(SpareKind.Tool, result.Value.Kind);
        Assert.Equal(40m, result.Value.Paid);
        Assert.Single(result.Value.Attachments);
        AuditEntry entry = Assert.Single(fixture.Audit.Entries);
        Assert.Equal(
            [
                "name",
                "category",
                "onHand",
                "minimum",
                "kind",
                "paid",
                "purchasedAt",
                "links",
            ],
            entry.ChangedFields
        );
    }

    [Fact]
    public async Task ASpareCreatedWithAPriceIsRefusedAndNothingIsStored()
    {
        InventoryFixture fixture = new();

        Result<SpareResponse> result = await fixture.Api.CreateAsync(
            LogbookApiFixture.Editor,
            Vessel,
            F.CreateRequest() with
            {
                Paid = 5m,
            },
            default
        );

        Assert.True(result.Error!.FieldErrors!.ContainsKey("paid"));
        Assert.Equal(1, fixture.Store.Count);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AToolCreatedWithAMinimumIsRefusedNotChanged()
    {
        InventoryFixture fixture = new();

        Result<SpareResponse> result = await fixture.Api.CreateAsync(
            LogbookApiFixture.Editor,
            Vessel,
            new CreateSpareRequest("Saw", "Engines", 1, 2)
            {
                Kind = SpareKind.Tool,
            },
            default
        );

        Assert.True(result.Error!.FieldErrors!.ContainsKey("minimum"));
        Assert.Equal(1, fixture.Store.Count);
    }

    [Fact]
    public async Task AnUpdateReplacesLinksKeepsFilesAndLeavesThemWhenNull()
    {
        NoteAttachment oldLink = new(
            "a-link",
            NoteAttachmentKind.Link,
            "",
            "",
            0,
            false,
            NoteAttachmentStatus.Ready
        )
        {
            Url = "https://example.com/old",
            Title = "Old",
        };
        InventoryFixture fixture = await WithToolAsync(
            Tool() with
            {
                Attachments = [Photo(), oldLink],
            }
        );
        UpdateSpareRequest keep = new("Saw", "Engines", 0)
        {
            Paid = 40m,
            PurchasedAt = F.Now,
        };

        await fixture.Api.UpdateAsync(
            LogbookApiFixture.Editor,
            Vessel,
            "t-saw",
            keep,
            default
        );
        Assert.Equal(2, fixture.Store.Get("t-saw").Attachments.Count);

        Result<SpareResponse> replaced = await fixture.Api.UpdateAsync(
            LogbookApiFixture.Editor,
            Vessel,
            "t-saw",
            keep with
            {
                Links = [new NoteLinkRequest("https://example.com/new", null)],
            },
            default
        );

        Assert.True(replaced.IsSuccess);
        IReadOnlyList<NoteAttachment> stored = fixture
            .Store.Get("t-saw")
            .Attachments;
        Assert.Equal(["a-photo"], stored.Take(1).Select(a => a.Id));
        Assert.Equal("https://example.com/new", stored.Last().Url);
        Assert.Equal(2, stored.Count);
        Assert.Contains("links", fixture.Audit.Entries.Last().ChangedFields);
    }

    [Fact]
    public async Task AToolUpdatedWithAMinimumIsRefusedAndKeepsItsRecord()
    {
        InventoryFixture fixture = await WithToolAsync();

        Result<SpareResponse> result = await fixture.Api.UpdateAsync(
            LogbookApiFixture.Editor,
            Vessel,
            "t-saw",
            new UpdateSpareRequest("Saw", "Engines", 3),
            default
        );

        Assert.True(result.Error!.FieldErrors!.ContainsKey("minimum"));
        Assert.Equal(0, fixture.Store.Get("t-saw").Minimum);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task TheMapperHidesMoneyFromARoleThatCannotReadIt()
    {
        InventoryFixture fixture = new();
        Spare tool = Tool() with { Attachments = [Receipt(), Photo()] };

        SpareResponse crew = await fixture.Api.ToResponseAsync(
            tool,
            LogbookApiFixture.Crew.Roles,
            default
        );
        SpareResponse owner = await fixture.Api.ToResponseAsync(
            tool,
            LogbookApiFixture.Owner.Roles,
            default
        );

        Assert.Null(crew.Paid);
        Assert.Null(crew.PurchasedAt);
        Assert.Single(crew.Attachments);
        Assert.Null(crew.Attachments[0].Capture);
        Assert.Equal(40m, owner.Paid);
        Assert.Equal(2, owner.Attachments.Count);
        Assert.NotNull(owner.Attachments[1].Capture);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    public async Task ASignedOutOrPublicCallerGetsA404ForTheKindFilter(
        LogbookCaller caller
    )
    {
        Result<InventoryResponse> result =
            await new InventoryFixture().Api.ListAsync(
                LogbookApiFixture.As(caller),
                Vessel,
                null,
                null,
                "Tool",
                default
            );

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }
}
