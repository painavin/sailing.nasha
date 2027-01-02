/*
 * Module Name
 *
 *      InventoryPagingFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      The inventory list's pages: the name order, a cursor that survives
 *      changes between pages, a cursor bound to its list, whole counts, the
 *      limit's bounds and refusals before the cursor is read.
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
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Inventory;
using Xunit;
using F = NashaLib.Tests.InventoryFixture;

namespace NashaLib.Tests;

public class InventoryPagingFacts
{
    private const string Vessel = "nasha";

    private static async Task<InventoryFixture> SeededAsync(int count)
    {
        InventoryFixture fixture = new();
        await fixture.Store.DeleteAsync(Vessel, F.SpareId, default);
        for (int itemIdx = 0; itemIdx < count; itemIdx++)
        {
            await fixture.Store.CreateAsync(
                F.Seed($"s-{itemIdx:D3}", $"Item {itemIdx:D3}", 5, 2),
                CancellationToken.None
            );
        }

        return fixture;
    }

    private static Task<Result<InventoryResponse>> ListAsync(
        InventoryFixture fixture,
        InventoryListQuery query,
        NashaPrincipal? principal = null
    ) =>
        fixture.Api.ListAsync(
            principal ?? LogbookApiFixture.Crew,
            Vessel,
            query,
            default
        );

    [Fact]
    public async Task PagesFollowTheNameOrderAndEndWithNoCursor()
    {
        InventoryFixture fixture = await SeededAsync(5);
        List<string> seen = [];
        string? cursor = null;
        do
        {
            InventoryResponse page = (
                await ListAsync(
                    fixture,
                    new InventoryListQuery { Limit = "2", Cursor = cursor }
                )
            ).Value;
            Assert.Equal(5, page.Total);
            seen.AddRange(page.Items.Select(item => item.Id));
            cursor = page.NextCursor;
        } while (cursor is not null);

        Assert.Equal(["s-000", "s-001", "s-002", "s-003", "s-004"], seen);
    }

    [Fact]
    public async Task ACursorSurvivesAChangeBetweenPages()
    {
        InventoryFixture fixture = await SeededAsync(5);
        InventoryResponse first = (
            await ListAsync(fixture, new InventoryListQuery { Limit = "2" })
        ).Value;
        await fixture.Store.DeleteAsync(Vessel, "s-001", default);
        await fixture.Store.CreateAsync(
            F.Seed("s-new", "Item 001a", 5, 2),
            CancellationToken.None
        );

        InventoryResponse next = (
            await ListAsync(
                fixture,
                new InventoryListQuery
                {
                    Limit = "2",
                    Cursor = first.NextCursor,
                }
            )
        ).Value;

        Assert.Equal(["s-new", "s-002"], next.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task ACursorFromAnotherViewSearchOrKindIsRefused()
    {
        InventoryFixture fixture = await SeededAsync(5);
        string cursor = (
            await ListAsync(
                fixture,
                new InventoryListQuery { Limit = "2", Query = "item" }
            )
        )
            .Value
            .NextCursor!;

        foreach (
            InventoryListQuery other in new[]
            {
                new InventoryListQuery { Query = "item", View = "ToBuy" },
                new InventoryListQuery { Query = "other" },
                new InventoryListQuery { Query = "item", Kind = "Tool" },
            }
        )
        {
            Result<InventoryResponse> result = await ListAsync(
                fixture,
                other with
                {
                    Cursor = cursor,
                }
            );
            Assert.True(result.Error!.FieldErrors!.ContainsKey("cursor"));
        }

        // The same search in other letters and spaces is the same list.
        Assert.True(
            (
                await ListAsync(
                    fixture,
                    new InventoryListQuery { Query = " ITEM ", Cursor = cursor }
                )
            ).IsSuccess
        );
    }

    [Theory]
    [InlineData("not a cursor")]
    [InlineData("e30")]
    public async Task AGarbledCursorIsRefusedOnCursor(string cursor)
    {
        Result<InventoryResponse> result = await ListAsync(
            await SeededAsync(1),
            new InventoryListQuery { Cursor = cursor }
        );

        Assert.True(result.Error!.FieldErrors!.ContainsKey("cursor"));
    }

    [Fact]
    public async Task ACursorFromAnotherVesselIsRefused()
    {
        InventoryFixture fixture = await SeededAsync(3);
        string cursor = InventoryCursor.Encode(
            "other",
            InventoryScope.Of(SpareView.All, SpareKindFilter.All, null),
            new SparePosition("Item 000", "s-000")
        );

        Result<InventoryResponse> result = await ListAsync(
            fixture,
            new InventoryListQuery { Cursor = cursor }
        );

        Assert.True(result.Error!.FieldErrors!.ContainsKey("cursor"));
    }

    [Fact]
    public async Task CountsToBuyAndLocationsAreWholeOnEveryPage()
    {
        InventoryFixture fixture = await SeededAsync(4);
        await fixture.Store.CreateAsync(
            F.Seed("s-low", "Zinc", 0, 3),
            CancellationToken.None
        );
        InventoryResponse whole = (
            await ListAsync(fixture, new InventoryListQuery())
        ).Value;
        string? cursor = null;
        do
        {
            InventoryResponse page = (
                await ListAsync(
                    fixture,
                    new InventoryListQuery
                    {
                        Limit = "2",
                        Cursor = cursor,
                        Query = "i",
                    },
                    LogbookApiFixture.Owner
                )
            ).Value;
            Assert.Equal(whole.Counts, page.Counts);
            Assert.Equal(whole.ToBuy.Count, page.ToBuy.Count);
            Assert.Equal(whole.Locations, page.Locations);
            cursor = page.NextCursor;
        } while (cursor is not null);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    public async Task ABadLimitIsRefusedOnLimit(string limit)
    {
        Result<InventoryResponse> result = await ListAsync(
            await SeededAsync(1),
            new InventoryListQuery { Limit = limit }
        );

        Assert.True(result.Error!.FieldErrors!.ContainsKey("limit"));
    }

    [Fact]
    public async Task TheLimitDefaultsAndIsCutToTheMost()
    {
        InventoryFixture fixture = await SeededAsync(SpareLimits.MaxPage + 10);

        InventoryResponse standard = (
            await ListAsync(fixture, new InventoryListQuery())
        ).Value;
        InventoryResponse huge = (
            await ListAsync(
                fixture,
                new InventoryListQuery { Limit = "100000" }
            )
        ).Value;

        Assert.Equal(SpareLimits.DefaultPage, standard.Items.Count);
        Assert.Equal(SpareLimits.MaxPage, huge.Items.Count);
        Assert.Equal(SpareLimits.MaxPage + 10, huge.Total);
        Assert.NotNull(huge.NextCursor);
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    public async Task ARefusedCallerGetsNotFoundWhateverTheCursorIs(
        LogbookCaller caller
    )
    {
        InventoryFixture fixture = await SeededAsync(1);

        foreach (string? cursor in new[] { null, "garbage", "e30" })
        {
            Result<InventoryResponse> result = await ListAsync(
                fixture,
                new InventoryListQuery { Cursor = cursor, Limit = "0" },
                LogbookApiFixture.As(caller)
            );
            Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
        }
    }
}
