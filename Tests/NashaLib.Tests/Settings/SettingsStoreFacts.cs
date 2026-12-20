/*
 * Module Name
 *
 *      SettingsStoreFacts.cs
 *
 * Abstract
 *
 *      Tests: settings store.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Facts about the settings stores: both keep one document per area with the
// logbook container's system properties, run the mutation again on a racing
// write, and write nothing when the mutation refuses.
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class SettingsStoreFacts
{
    public static IEnumerable<object[]> Stores() =>
        [
            [new Func<ISettingsStore>(() => new InMemorySettingsStore())],
            [
                new Func<ISettingsStore>(() =>
                    new CosmosSettingsStore(new FakeLogbookDocuments())
                ),
            ],
        ];

    private static Result Put(JsonObject body, int value)
    {
        body["values"] = new JsonObject { ["k"] = value };
        return Result.Success();
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task ADocumentThatDoesNotExistReadsAsNullAndAWriteCreatesIt(
        Func<ISettingsStore> make
    )
    {
        ISettingsStore store = make();
        Assert.Null(
            (
                await store.ReadAsync(
                    Vessels.Nasha,
                    "settings:public",
                    CancellationToken.None
                )
            ).Value
        );

        Assert.True(
            (
                await store.UpdateAsync(
                    Vessels.Nasha,
                    "settings:public",
                    body => Put(body, 1),
                    CancellationToken.None
                )
            ).IsSuccess
        );

        JsonObject read = (
            await store.ReadAsync(
                Vessels.Nasha,
                "settings:public",
                CancellationToken.None
            )
        ).Value!;
        Assert.Equal(1, read["values"]!["k"]!.GetValue<int>());
        Assert.False(read.ContainsKey("id"));
        Assert.False(read.ContainsKey("vesselId"));
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task AMutationThatRefusesWritesNothingAndComesBackUnchanged(
        Func<ISettingsStore> make
    )
    {
        ISettingsStore store = make();
        await store.UpdateAsync(
            Vessels.Nasha,
            "settings:public",
            body => Put(body, 1),
            CancellationToken.None
        );

        Result refused = await store.UpdateAsync(
            Vessels.Nasha,
            "settings:public",
            body =>
            {
                Put(body, 2);
                return Error.Conflict("no");
            },
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Conflict, refused.Error!.Kind);
        Assert.Equal(
            1,
            (
                await store.ReadAsync(
                    Vessels.Nasha,
                    "settings:public",
                    CancellationToken.None
                )
            ).Value!["values"]!["k"]!.GetValue<int>()
        );
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task AnUnknownVesselIsNotFound(Func<ISettingsStore> make)
    {
        ISettingsStore store = make();
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await store.ReadAsync(
                    "nope",
                    "settings:public",
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await store.UpdateAsync(
                    "nope",
                    "settings:public",
                    body => Put(body, 1),
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
    }

    [Fact]
    public async Task TheCosmosStoreWritesTheDocumentShapeTheContainerNeeds()
    {
        FakeLogbookDocuments documents = new();
        CosmosSettingsStore store = new(documents);

        await store.UpdateAsync(
            Vessels.Nasha,
            "settings:public",
            body => Put(body, 1),
            CancellationToken.None
        );

        JsonObject raw = documents.Raw(Vessels.Nasha, "settings:public")!;
        Assert.Equal("setting", raw["type"]!.GetValue<string>());
        Assert.Equal("settings:public", raw["id"]!.GetValue<string>());
        Assert.Equal(Vessels.Nasha, raw["vesselId"]!.GetValue<string>());
    }

    [Fact]
    public async Task ARacingWriteMakesTheCosmosStoreReadAgainAndRunTheMutationOnWhatIsThereNow()
    {
        FakeLogbookDocuments documents = new();
        CosmosSettingsStore store = new(documents);
        await store.UpdateAsync(
            Vessels.Nasha,
            "settings:public",
            body => Put(body, 1),
            CancellationToken.None
        );
        bool raced = false;
        documents.AfterReplace = () => Task.CompletedTask;

        int runs = 0;
        Result result = await store.UpdateAsync(
            Vessels.Nasha,
            "settings:public",
            body =>
            {
                runs++;
                if (!raced)
                {
                    raced = true;

                    // Another writer gets in between our read and our write.
                    StoredDocument other = documents
                        .ReadAsync(
                            Vessels.Nasha,
                            "settings:public",
                            CancellationToken.None
                        )
                        .GetAwaiter()
                        .GetResult()!;
                    JsonObject changed = (JsonObject)other.Body.DeepClone();
                    changed["values"] = new JsonObject { ["k"] = 5 };
                    documents
                        .ReplaceAsync(
                            Vessels.Nasha,
                            changed,
                            other.ETag,
                            CancellationToken.None
                        )
                        .GetAwaiter()
                        .GetResult();
                }

                return Put(body, (body["values"]!["k"]!.GetValue<int>()) + 1);
            },
            CancellationToken.None
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(2, runs);
        Assert.Equal(
            6,
            (
                await store.ReadAsync(
                    Vessels.Nasha,
                    "settings:public",
                    CancellationToken.None
                )
            ).Value!["values"]!["k"]!.GetValue<int>()
        );
    }
}
