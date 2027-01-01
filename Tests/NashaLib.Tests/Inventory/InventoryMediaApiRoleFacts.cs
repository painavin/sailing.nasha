/*
 * Module Name
 *
 *      InventoryMediaApiRoleFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 4
 *
 * Abstract
 *
 *      Who may use each of an item's five file routes: a refusal is always a
 *      404, for a caller below Crew, signed out, and for a Crew or Lookout on
 *      a write.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaLib.Common;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;
using M = NashaLib.Tests.InventoryMediaFixture;

namespace NashaLib.Tests;

public class InventoryMediaApiRoleFacts
{
    // Route, caller, whether it is allowed.
    public static TheoryData<string, LogbookCaller, bool> Matrix() =>
        new()
        {
            { "request", LogbookCaller.Anonymous, false },
            { "request", LogbookCaller.Guest, false },
            { "request", LogbookCaller.Lookout, false },
            { "request", LogbookCaller.Crew, false },
            { "request", LogbookCaller.Editor, true },
            { "request", LogbookCaller.Owner, true },
            { "renew", LogbookCaller.Anonymous, false },
            { "renew", LogbookCaller.Guest, false },
            { "renew", LogbookCaller.Lookout, false },
            { "renew", LogbookCaller.Crew, false },
            { "renew", LogbookCaller.Editor, true },
            { "renew", LogbookCaller.Owner, true },
            { "complete", LogbookCaller.Anonymous, false },
            { "complete", LogbookCaller.Guest, false },
            { "complete", LogbookCaller.Lookout, false },
            { "complete", LogbookCaller.Crew, false },
            { "complete", LogbookCaller.Editor, true },
            { "complete", LogbookCaller.Owner, true },
            { "read", LogbookCaller.Anonymous, false },
            { "read", LogbookCaller.Guest, false },
            { "read", LogbookCaller.Lookout, true },
            { "read", LogbookCaller.Crew, true },
            { "read", LogbookCaller.Editor, true },
            { "read", LogbookCaller.Owner, true },
            { "delete", LogbookCaller.Anonymous, false },
            { "delete", LogbookCaller.Guest, false },
            { "delete", LogbookCaller.Lookout, false },
            { "delete", LogbookCaller.Crew, false },
            { "delete", LogbookCaller.Editor, true },
            { "delete", LogbookCaller.Owner, true },
        };

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task EachRouteAnswersTheRoleMatrixAnd404ForARefusal(
        string route,
        LogbookCaller caller,
        bool allowed
    )
    {
        M fixture = new();
        await fixture.SeedAsync();

        ErrorKind? kind = await RunAsync(fixture, route, F.As(caller));

        if (allowed)
        {
            Assert.Null(kind);
        }
        else
        {
            Assert.Equal(ErrorKind.NotFound, kind);
            Assert.Empty(fixture.Audit.Entries);
            Assert.Equal(3, (await fixture.StoredAsync()).Attachments.Count);
        }
    }

    [Theory]
    [InlineData("request")]
    [InlineData("renew")]
    [InlineData("complete")]
    [InlineData("read")]
    [InlineData("delete")]
    public async Task AnUnknownVesselSpareOrAttachmentIsA404(string route)
    {
        M fixture = new();
        await fixture.SeedAsync();
        string missing = "eeeeeeee000040008000000000000001";

        ErrorKind? vessel = await RunAsync(
            fixture,
            route,
            F.Editor,
            vesselId: F.UnknownVessel
        );
        ErrorKind? spare = await RunAsync(
            fixture,
            route,
            F.Editor,
            spareId: missing
        );
        ErrorKind? malformed = await RunAsync(
            fixture,
            route,
            F.Editor,
            spareId: "not-an-id"
        );
        ErrorKind? attachment =
            route == "request"
                ? ErrorKind.NotFound
                : await RunAsync(
                    fixture,
                    route,
                    F.Editor,
                    attachmentId: missing
                );

        Assert.Equal(ErrorKind.NotFound, vessel);
        Assert.Equal(ErrorKind.NotFound, spare);
        Assert.Equal(ErrorKind.NotFound, malformed);
        Assert.Equal(ErrorKind.NotFound, attachment);
    }

    // The error kind, or null on success.
    private static async Task<ErrorKind?> RunAsync(
        M fixture,
        string route,
        NashaApi.Helpers.NashaPrincipal caller,
        string vesselId = Vessels.Nasha,
        string spareId = M.SpareId,
        string? attachmentId = null
    )
    {
        // Renew needs a Pending file, the others a Ready one.
        SpareAttachmentRef target = new(
            vesselId,
            spareId,
            attachmentId ?? (route == "renew" ? M.PendingId : M.ReadyId)
        );
        Error? error = route switch
        {
            "request" => (
                await fixture.Api.RequestUploadAsync(
                    caller,
                    new UploadSpareAttachmentCommand(
                        vesselId,
                        spareId,
                        M.PhotoRequest()
                    ),
                    M.None
                )
            ).Error,
            "renew" => (
                await fixture.Api.RenewUploadAsync(caller, target, M.None)
            ).Error,
            "complete" => (
                await fixture.Api.CompleteUploadAsync(caller, target, M.None)
            ).Error,
            "read" => (
                await fixture.Api.GetAttachmentReadAsync(caller, target, M.None)
            ).Error,
            _ => (
                await fixture.Api.DeleteAttachmentAsync(caller, target, M.None)
            ).Error,
        };
        return error?.Kind;
    }
}
