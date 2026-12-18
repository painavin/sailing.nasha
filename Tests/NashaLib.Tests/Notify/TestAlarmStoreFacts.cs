/*
 * Module Name
 *
 *      TestAlarmStoreFacts.cs
 *
 * Abstract
 *
 *      The stored test alarm record over memory and over the document seam
 *      (Cosmos and local SQLite share it): create, replace with an ETag, a
 *      stale write refused, a round trip that keeps everything the page needs,
 *      and nothing personal in the stored document.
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
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Notify;
using Xunit;

namespace NashaLib.Tests;

public sealed class TestAlarmStoreFacts
{
    private static readonly DateTimeOffset _t0 = new(
        2026,
        12,
        11,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    public static TheoryData<Func<ITestAlarmStore>> Stores() =>
        new()
        {
            { () => new InMemoryTestAlarmStore() },
            { () => new CosmosTestAlarmStore(new FakeLogbookDocuments()) },
        };

    private static TestAlarmRecord Record()
    {
        TestAlarmStep step = TestAlarmMachine
            .Start(
                "t1",
                [
                    new AlarmPerson("navin", "Navin"),
                    new AlarmPerson("shannon", "Shannon"),
                ],
                _t0,
                TimeSpan.FromMinutes(10)
            )
            .Value;
        TestAlarmState state = TestAlarmMachine
            .Apply(
                step.State,
                new AlarmSent("navin", "rAAAA1"),
                _t0.AddSeconds(1)
            )
            .State;
        TestAlarmRun run = new(state, "owner-object-id")
        {
            ClearedNames = ["Lars"],
            Emails = [new TestAlarmEmailResult("navin", "Navin", true, null)],
            Problems = ["a problem"],
        };
        return new TestAlarmRecord(Vessels.Nasha) { Current = run };
    }

    [Fact]
    public void ARecordStoredBeforeTheEmailOnlyListExistedReadsAsNoneAndOneWithItReadsBack()
    {
        TestAlarmState state = new(
            "t1",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch.AddMinutes(10),
            [new AlarmPerson("a", "Ada")]
        );
        TestAlarmRecord record = new(Vessels.Nasha)
        {
            Current = new TestAlarmRun(state, "owner")
            {
                EmailOnlyNames = ["Lars"],
            },
        };

        System.Text.Json.Nodes.JsonObject stored = JsonSerializer
            .SerializeToNode(record, StorageJson.Options)!
            .AsObject();
        TestAlarmRecord withField = stored.Deserialize<TestAlarmRecord>(
            StorageJson.Options
        )!;
        stored["current"]!.AsObject().Remove("emailOnlyNames");
        TestAlarmRecord old = stored.Deserialize<TestAlarmRecord>(
            StorageJson.Options
        )!;

        Assert.Equal(["Lars"], withField.Current!.EmailOnlyNames);
        Assert.Empty(old.Current!.EmailOnlyNames);
        Assert.Equal("Ada", old.Current.State.People.Single().Label);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task ARecordIsCreatedOnceReadBackWholeAndReplacedOnlyWithItsETag(
        Func<ITestAlarmStore> make
    )
    {
        ITestAlarmStore store = make();
        Assert.Null(
            (await store.GetAsync(Vessels.Nasha, CancellationToken.None)).Value
        );

        Assert.True(
            (
                await store.TryWriteAsync(
                    Vessels.Nasha,
                    Record(),
                    null,
                    CancellationToken.None
                )
            ).Value
        );
        Assert.False(
            (
                await store.TryWriteAsync(
                    Vessels.Nasha,
                    Record(),
                    null,
                    CancellationToken.None
                )
            ).Value
        );
        StoredTestAlarm read = (
            await store.GetAsync(Vessels.Nasha, CancellationToken.None)
        ).Value!;

        TestAlarmRun run = read.Record.Current!;
        Assert.Equal("t1", run.State.Id);
        Assert.Equal(
            ["Navin", "Shannon"],
            run.State.People.Select(person => person.Label)
        );
        Assert.Equal(AlarmPersonState.Sent, run.State.People[0].State);
        Assert.Equal("rAAAA1", run.State.People[0].Receipt);
        Assert.Equal(_t0.AddMinutes(10), run.State.ExpiresAt);
        Assert.Equal(["Lars"], run.ClearedNames);
        Assert.Equal(["a problem"], run.Problems);
        Assert.True(run.Emails.Single().Sent);

        Assert.False(
            (
                await store.TryWriteAsync(
                    Vessels.Nasha,
                    Record(),
                    "stale",
                    CancellationToken.None
                )
            ).Value
        );
        Assert.True(
            (
                await store.TryWriteAsync(
                    Vessels.Nasha,
                    Record(),
                    read.ETag,
                    CancellationToken.None
                )
            ).Value
        );
        Assert.False(
            (
                await store.TryWriteAsync(
                    Vessels.Nasha,
                    Record(),
                    read.ETag,
                    CancellationToken.None
                )
            ).Value
        );
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task AnUnknownVesselIsNotFound(Func<ITestAlarmStore> make)
    {
        ITestAlarmStore store = make();

        Assert.Equal(
            ErrorKind.NotFound,
            (await store.GetAsync("no-such-boat", CancellationToken.None))
                .Error!
                .Kind
        );
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await store.TryWriteAsync(
                    "no-such-boat",
                    Record(),
                    null,
                    CancellationToken.None
                )
            )
                .Error!
                .Kind
        );
    }

    [Fact]
    public void TheStoredShapeHasNoMemberThatCouldHoldAKeyAnEmailOrAcknowledgedBy()
    {
        string json = JsonSerializer.Serialize(Record());

        foreach (
            string forbidden in new[]
            {
                "pushoverKey",
                "alertEmail",
                "acknowledgedBy",
                "acknowledged_by",
                "email\"",
                "userKey",
            }
        )
        {
            Assert.DoesNotContain(
                forbidden,
                json,
                StringComparison.OrdinalIgnoreCase
            );
        }
    }
}
