/*
 * Module Name
 *
 *      InventoryApiRoleFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 4
 *      docs/architecture/inventory/inventory.md section 6
 *      docs/architecture/inventory/inventory.md section 8
 *
 * Abstract
 *
 *      Who may call each of the five inventory operations, with literal
 *      expectations, and what each write leaves in the audit log.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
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

public class InventoryApiRoleFacts
{
    private const string Vessel = "nasha";

    // Operation, caller, whether it is allowed. Refusals are always 404.
    public static TheoryData<string, LogbookCaller, bool> Matrix() =>
        new()
        {
            { "list", LogbookCaller.Anonymous, false },
            { "list", LogbookCaller.Guest, false },
            { "list", LogbookCaller.Lookout, true },
            { "list", LogbookCaller.Crew, true },
            { "list", LogbookCaller.Editor, true },
            { "list", LogbookCaller.Owner, true },
            { "use", LogbookCaller.Anonymous, false },
            { "use", LogbookCaller.Guest, false },
            { "use", LogbookCaller.Lookout, false },
            { "use", LogbookCaller.Crew, false },
            { "use", LogbookCaller.Editor, true },
            { "use", LogbookCaller.Owner, true },
            { "create", LogbookCaller.Anonymous, false },
            { "create", LogbookCaller.Guest, false },
            { "create", LogbookCaller.Lookout, false },
            { "create", LogbookCaller.Crew, false },
            { "create", LogbookCaller.Editor, true },
            { "create", LogbookCaller.Owner, true },
            { "update", LogbookCaller.Anonymous, false },
            { "update", LogbookCaller.Guest, false },
            { "update", LogbookCaller.Lookout, false },
            { "update", LogbookCaller.Crew, false },
            { "update", LogbookCaller.Editor, true },
            { "update", LogbookCaller.Owner, true },
            { "delete", LogbookCaller.Anonymous, false },
            { "delete", LogbookCaller.Guest, false },
            { "delete", LogbookCaller.Lookout, false },
            { "delete", LogbookCaller.Crew, false },
            { "delete", LogbookCaller.Editor, true },
            { "delete", LogbookCaller.Owner, true },
        };

    private static Task<Result> CallAsync(
        InventoryFixture fixture,
        string operation,
        NashaPrincipal principal,
        string vessel = Vessel
    ) =>
        operation switch
        {
            "list" => Wrap(
                fixture.Api.ListAsync(principal, vessel, null, null, default)
            ),
            "use" => Wrap(
                fixture.Api.UseAsync(
                    principal,
                    vessel,
                    F.SpareId,
                    new UseSpareRequest { Delta = -1 },
                    default
                )
            ),
            "create" => Wrap(
                fixture.Api.CreateAsync(
                    principal,
                    vessel,
                    F.CreateRequest(),
                    default
                )
            ),
            "update" => Wrap(
                fixture.Api.UpdateAsync(
                    principal,
                    vessel,
                    F.SpareId,
                    F.UpdateRequest(),
                    default
                )
            ),
            "delete" => fixture.Api.DeleteAsync(
                principal,
                vessel,
                F.SpareId,
                default
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

    private static async Task<Result> Wrap<T>(Task<Result<T>> call) =>
        await call;

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task EachRoleSeesTheLiteralOutcome(
        string operation,
        LogbookCaller caller,
        bool allowed
    )
    {
        InventoryFixture fixture = new();

        Result result = await CallAsync(
            fixture,
            operation,
            InventoryCaller(caller)
        );

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
            Assert.Empty(fixture.Audit.Entries);
            Assert.Equal(1, fixture.Store.Count);
            Assert.Equal(1, fixture.Store.Get(F.SpareId).OnHand);
        }
    }

    [Theory]
    [InlineData("list")]
    [InlineData("use")]
    public async Task AnUnknownVesselIsNotFound(string operation)
    {
        Result result = await CallAsync(
            new InventoryFixture(),
            operation,
            LogbookApiFixture.Owner,
            "atlantis"
        );

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }

    [Fact]
    public async Task TheSimulatedVesselNeedsAnEditorEvenToRead()
    {
        InventoryFixture fixture = new();

        Result crew = await CallAsync(
            fixture,
            "list",
            LogbookApiFixture.Crew,
            Vessels.Sim
        );
        Result editor = await CallAsync(
            fixture,
            "list",
            LogbookApiFixture.Editor,
            Vessels.Sim
        );

        Assert.Equal(ErrorKind.NotFound, crew.Error!.Kind);
        Assert.True(editor.IsSuccess);
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public async Task AnExtremeDeltaIsA400OnDeltaNotAnError(int delta)
    {
        InventoryFixture fixture = new();

        Result<SpareResponse> result = await fixture.Api.UseAsync(
            LogbookApiFixture.Editor,
            Vessel,
            F.SpareId,
            new UseSpareRequest { Delta = delta },
            default
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.True(result.Error.FieldErrors!.ContainsKey("delta"));
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AUseWritesOneAuditEntryNamingTheFieldNotTheValue()
    {
        InventoryFixture fixture = new();

        await CallAsync(fixture, "use", LogbookApiFixture.Editor);

        AuditEntry entry = Assert.Single(fixture.Audit.Entries);
        Assert.Equal("inventory.use", entry.Action);
        Assert.Equal("spare", entry.TargetType);
        Assert.Equal(F.SpareId, entry.TargetId);
        Assert.Equal(["onHand"], entry.ChangedFields);
    }

    [Fact]
    public async Task ARefusedUseWritesNoAuditEntryAndKeepsTheCount()
    {
        InventoryFixture fixture = new();

        Result<SpareResponse> result = await fixture.Api.UseAsync(
            LogbookApiFixture.Editor,
            Vessel,
            F.SpareId,
            new UseSpareRequest { Delta = -2 },
            default
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Empty(fixture.Audit.Entries);
        Assert.Equal(1, fixture.Store.Get(F.SpareId).OnHand);
    }

    [Fact]
    public async Task ABusyStoreIsAConflictAndNothingIsAudited()
    {
        InventoryFixture fixture = new();
        fixture.Store.Busy = true;

        Result result = await CallAsync(
            fixture,
            "use",
            LogbookApiFixture.Editor
        );

        Assert.Equal(ErrorKind.Busy, result.Error!.Kind);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AnAuditThatFailsFailsTheRequestLoudly()
    {
        InventoryFixture fixture = new(new ThrowingAuditLog());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CallAsync(fixture, "use", LogbookApiFixture.Editor)
        );
    }

    [Fact]
    public async Task EditNeverChangesTheCountOrTheHistory()
    {
        InventoryFixture fixture = new();
        await CallAsync(fixture, "use", LogbookApiFixture.Editor);

        await CallAsync(fixture, "update", LogbookApiFixture.Editor);

        Spare spare = fixture.Store.Get(F.SpareId);
        Assert.Equal("Impeller kit", spare.Name);
        Assert.Equal(0, spare.OnHand);
        Assert.Single(spare.Changes);
    }

    [Fact]
    public async Task TheListAnswersWithPersonNamesAndTheFourCounts()
    {
        InventoryFixture fixture = new();
        await CallAsync(fixture, "use", LogbookApiFixture.Editor);
        await fixture.Store.UpdateAsync(
            Vessel,
            F.SpareId,
            spare =>
                SpareRules.ApplyUse(
                    spare,
                    1,
                    null,
                    "bbbbbbbb-0000-4000-8000-000000000099",
                    F.Now
                ),
            CancellationToken.None
        );

        Result<InventoryResponse> result = await fixture.Api.ListAsync(
            LogbookApiFixture.Crew,
            Vessel,
            "LowStock",
            null,
            default
        );

        Assert.Equal(new InventoryCounts(1, 1, 1, 1), result.Value.Counts);
        Assert.Null(result.Value.Items.Single().Changes[0].By);
        Assert.Equal("Alex Editor", result.Value.Items.Single().Changes[1].By);
    }

    [Fact]
    public async Task AnUnknownViewIsRefusedOnView()
    {
        Result<InventoryResponse> result =
            await new InventoryFixture().Api.ListAsync(
                LogbookApiFixture.Crew,
                Vessel,
                "Nope",
                null,
                default
            );

        Assert.True(result.Error!.FieldErrors!.ContainsKey("view"));
    }

    private static NashaPrincipal InventoryCaller(LogbookCaller caller) =>
        LogbookApiFixture.As(caller);
}
