/*
 * Module Name
 *
 *      AlertsIntegrationFacts.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *      docs/architecture/notify/alarm-delivery.md section 10
 *
 * Abstract
 *
 *      The two halves of the alarm channels together: the real recipients list, in
 *      the order of the setting, feeds the test alarm service, and a key
 *      Pushover refuses is cleared from the real people store. Fake keys only;
 *      nothing leaves the process.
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
using Microsoft.Extensions.Logging.Testing;
using NashaLib.Common;
using NashaLib.Notify;
using Xunit;

namespace NashaLib.Tests;

public sealed class AlertsIntegrationFacts
{
    private const string Starter = "owner-object-id";

    private static async Task<(
        AlertFixture Fixture,
        FakePushover Pushover,
        TestAlarmService Service
    )> RigAsync()
    {
        AlertFixture fixture = new();
        await fixture.SeedAsync();
        FakePushover pushover = new() { Clock = fixture.Time };
        TestAlarmService service = new(
            fixture.Recipients,
            pushover,
            new InMemoryAlertMailer(),
            fixture.Reader,
            new InMemoryTestAlarmStore(),
            fixture.Audit,
            fixture.Time,
            new FakeLogger<TestAlarmService>()
        );
        return (fixture, pushover, service);
    }

    [Fact]
    public async Task ThePeopleAreRungInTheOrderOfTheSettingWhateverOrderTheyJoined()
    {
        (
            AlertFixture fixture,
            FakePushover pushover,
            TestAlarmService service
        ) = await RigAsync();
        await fixture.SubscribeAsync(
            LogbookApiFixture.OwnerId,
            AlertFixture.FakeKey
        );
        await fixture.SubscribeAsync(
            LogbookApiFixture.CrewId,
            AlertFixture.OtherKey
        );
        await fixture.SetRecipientsAsync(
            LogbookApiFixture.CrewId,
            LogbookApiFixture.OwnerId
        );

        Result<TestAlarmRecord> started = await service.StartAsync(
            Starter,
            CancellationToken.None
        );

        Assert.True(started.IsSuccess, started.Error?.Message);
        Assert.Equal(
            [
                "validate:" + AlertFixture.OtherKey,
                "validate:" + AlertFixture.FakeKey,
                "send:" + AlertFixture.OtherKey,
                "send:" + AlertFixture.FakeKey,
            ],
            pushover.Calls
        );
    }

    [Fact]
    public async Task AKeyPushoverRefusesIsClearedFromThePeopleStoreAndTheOthersAreStillRung()
    {
        (
            AlertFixture fixture,
            FakePushover pushover,
            TestAlarmService service
        ) = await RigAsync();
        await fixture.SubscribeAsync(
            LogbookApiFixture.OwnerId,
            AlertFixture.FakeKey
        );
        await fixture.SubscribeAsync(
            LogbookApiFixture.CrewId,
            AlertFixture.OtherKey
        );
        await fixture.SetRecipientsAsync(
            LogbookApiFixture.OwnerId,
            LogbookApiFixture.CrewId
        );
        pushover.DeadKeys.Add(AlertFixture.OtherKey);

        Result<TestAlarmRecord> started = await service.StartAsync(
            Starter,
            CancellationToken.None
        );

        Assert.True(started.IsSuccess, started.Error?.Message);
        Assert.Null(
            (await fixture.RecordOfAsync(LogbookApiFixture.CrewId)).PushoverKey
        );
        Assert.Equal(
            AlertFixture.FakeKey,
            (await fixture.RecordOfAsync(LogbookApiFixture.OwnerId)).PushoverKey
        );
        Assert.Equal(
            ["send:" + AlertFixture.FakeKey],
            pushover.Calls.Where(call =>
                call.StartsWith("send:", StringComparison.Ordinal)
            )
        );
    }

    [Fact]
    public async Task APersonWhoLeftOrHasNoChannelIsNamedNotRungAndTheTestIsNeverAllAcknowledged()
    {
        (
            AlertFixture fixture,
            FakePushover pushover,
            TestAlarmService service
        ) = await RigAsync();
        await fixture.SubscribeAsync(
            LogbookApiFixture.OwnerId,
            AlertFixture.FakeKey
        );
        await fixture.SubscribeAsync(
            AlertFixture.LeftId,
            AlertFixture.OtherKey
        );
        await fixture.SetRecipientsAsync(
            LogbookApiFixture.OwnerId,
            AlertFixture.LeftId,
            LogbookApiFixture.EditorId
        );

        Result<TestAlarmRecord> started = await service.StartAsync(
            Starter,
            CancellationToken.None
        );
        pushover.Acknowledged[pushover.ReceiptOf(AlertFixture.FakeKey)] =
            fixture.Time.GetUtcNow();
        fixture.Time.Advance(TimeSpan.FromSeconds(6));
        TestAlarmRecord after = (
            await service.GetAsync(CancellationToken.None)
        ).Value;

        Assert.True(started.IsSuccess, started.Error?.Message);
        Assert.NotEqual(
            TestAlarmOutcome.AllAcknowledged,
            after.Current!.State.Outcome
        );
        Assert.Equal(
            [
                ("Navin Owner", AlarmPersonState.Acknowledged),
                ("Disabled Crew", AlarmPersonState.Failed),
                ("Shannon Editor", AlarmPersonState.Failed),
            ],
            after.Current.State.People.Select(person =>
                (person.Label, person.State)
            )
        );
        Assert.Equal(
            ["send:" + AlertFixture.FakeKey],
            pushover.Calls.Where(call =>
                call.StartsWith("send:", StringComparison.Ordinal)
            )
        );
    }

    [Fact]
    public async Task AListWithNobodyWhoCanBeRungRingsNothingAndSaysSo()
    {
        (
            AlertFixture fixture,
            FakePushover pushover,
            TestAlarmService service
        ) = await RigAsync();
        await fixture.SetRecipientsAsync(LogbookApiFixture.OwnerId);

        Result<TestAlarmRecord> started = await service.StartAsync(
            Starter,
            CancellationToken.None
        );

        Assert.True(started.IsFailure);
        Assert.Empty(pushover.Calls);
    }
}
