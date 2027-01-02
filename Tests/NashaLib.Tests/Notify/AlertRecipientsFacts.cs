/*
 * Module Name
 *
 *      AlertRecipientsFacts.cs
 *
 *      Who an alarm can reach: the alert list in its order, who is eligible and
 *      has a channel, clearing a dead key, and who may be added to the list.
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *      docs/architecture/notify/alarms.md section 3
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
using NashaLib.People;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class AlertRecipientsFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static async Task<AlertFixture> SeededAsync()
    {
        AlertFixture fixture = new();
        await fixture.SeedAsync();
        return fixture;
    }

    [Fact]
    public async Task TheListComesBackInTheOrderOfTheSettingNotTheOrderOfTheStore()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(
            LogbookApiFixture.OwnerId,
            AlertFixture.FakeKey
        );
        await fixture.SubscribeAsync(
            LogbookApiFixture.CrewId,
            AlertFixture.OtherKey
        );
        await fixture.SubscribeAsync(
            LogbookApiFixture.ShoreId,
            "uCCCCCCCCCCCCCCCCCCCCCCCCCCCCC"
        );
        await fixture.SetRecipientsAsync(
            LogbookApiFixture.ShoreId,
            LogbookApiFixture.OwnerId,
            LogbookApiFixture.CrewId
        );

        Result<IReadOnlyList<AlertRecipient>> listed =
            await fixture.Recipients.ListAsync(None);

        Assert.Equal(
            ["Sam Lookout", "Navin Owner", "Alex Crew"],
            listed.Value.Select(recipient => recipient.DisplayName)
        );
        Assert.Equal(AlertFixture.OtherKey, listed.Value[2].PushoverKey);
    }

    [Fact]
    public async Task OnlyPeopleWithAWorkingRoleWhoHaveNotLeftAndHaveAChannelAreListed()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(LogbookApiFixture.OwnerId);
        await fixture.SubscribeAsync(LogbookApiFixture.NoRoleId);
        await fixture.SubscribeAsync(AlertFixture.LeftId);
        // Editor has nothing at all; Crew has only an email.
        await fixture.People.UpdateAsync(
            AlertFixture.Id(LogbookApiFixture.CrewId),
            person => person with { AlertEmail = "crew.alerts@example.com" },
            None
        );
        await fixture.SetRecipientsAsync(
            LogbookApiFixture.OwnerId,
            LogbookApiFixture.NoRoleId,
            AlertFixture.LeftId,
            LogbookApiFixture.EditorId,
            LogbookApiFixture.CrewId
        );

        Result<IReadOnlyList<AlertRecipient>> listed =
            await fixture.Recipients.ListAsync(None);

        Assert.Equal(
            ["Navin Owner", "Alex Crew"],
            listed.Value.Select(recipient => recipient.DisplayName)
        );
        Assert.Null(listed.Value[1].PushoverKey);
        Assert.Equal("crew.alerts@example.com", listed.Value[1].AlertEmail);
        Assert.Null(listed.Value[0].AlertEmail);
    }

    [Fact]
    public async Task EveryoneLeftOutIsReturnedByNameWithAPlainReasonAndNeverAnIdOrAnEmail()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(LogbookApiFixture.OwnerId);
        await fixture.SubscribeAsync(AlertFixture.LeftId);
        await fixture.SubscribeAsync(LogbookApiFixture.NoRoleId);
        Guid stranger = Guid.NewGuid();
        await fixture.SetRecipientsAsync(
            LogbookApiFixture.OwnerId,
            AlertFixture.LeftId,
            LogbookApiFixture.NoRoleId,
            LogbookApiFixture.EditorId,
            stranger
        );

        Result<AlertRecipientList> listed =
            await fixture.Recipients.ListWithSkippedAsync(None);

        Assert.Equal(
            ["Navin Owner"],
            listed.Value.Recipients.Select(recipient => recipient.DisplayName)
        );
        Assert.Equal(
            [
                ("Disabled Crew", AlertRecipients.NoLongerOnTheTeam),
                ("Guest Visitor", AlertRecipients.NoLongerAlertable),
                ("Shannon Editor", AlertRecipients.NoChannel),
                (
                    AlertRecipients.UnknownName,
                    AlertRecipients.NoLongerOnTheTeam
                ),
            ],
            listed.Value.Skipped.Select(skip => (skip.DisplayName, skip.Reason))
        );
        Assert.DoesNotContain(
            "@",
            string.Join(
                ' ',
                listed.Value.Skipped.Select(skip =>
                    skip.DisplayName + skip.Reason
                )
            ),
            StringComparison.Ordinal
        );
        Assert.Single((await fixture.Recipients.ListAsync(None)).Value);
    }

    [Fact]
    public async Task AnIdWithNoPersonBehindItIsSkippedAndTheOthersStayInOrder()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(LogbookApiFixture.OwnerId);
        await fixture.SubscribeAsync(LogbookApiFixture.CrewId);
        await fixture.SetRecipientsAsync(
            LogbookApiFixture.CrewId,
            Guid.NewGuid(),
            LogbookApiFixture.OwnerId
        );

        Result<IReadOnlyList<AlertRecipient>> listed =
            await fixture.Recipients.ListAsync(None);

        Assert.Equal(
            ["Alex Crew", "Navin Owner"],
            listed.Value.Select(recipient => recipient.DisplayName)
        );
    }

    [Fact]
    public async Task APersonNotOnTheListIsNotAnAlarmRecipientHoweverSubscribed()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(LogbookApiFixture.OwnerId);
        await fixture.SubscribeAsync(LogbookApiFixture.CrewId);
        await fixture.SetRecipientsAsync(LogbookApiFixture.OwnerId);

        Result<IReadOnlyList<AlertRecipient>> listed =
            await fixture.Recipients.ListAsync(None);

        Assert.Equal(
            ["Navin Owner"],
            listed.Value.Select(recipient => recipient.DisplayName)
        );
    }

    [Fact]
    public async Task AnUnsetListIsNobody()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(LogbookApiFixture.OwnerId);

        Assert.Empty((await fixture.Recipients.ListAsync(None)).Value);
    }

    [Fact]
    public async Task ClearingAKeyRemovesTheKeyAndTheDateAuditsTheNameAndLeavesTheEmailAlone()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(LogbookApiFixture.CrewId);
        await fixture.People.UpdateAsync(
            AlertFixture.Id(LogbookApiFixture.CrewId),
            person => person with { AlertEmail = "crew.alerts@example.com" },
            None
        );

        Result cleared = await fixture.Recipients.ClearPushoverKeyAsync(
            AlertFixture.Id(LogbookApiFixture.CrewId),
            "Pushover says the key no longer works",
            None
        );

        Assert.True(cleared.IsSuccess);
        PersonRecord stored = await fixture.RecordOfAsync(
            LogbookApiFixture.CrewId
        );
        Assert.Null(stored.PushoverKey);
        Assert.Null(stored.PushoverSubscribedAt);
        Assert.Equal("crew.alerts@example.com", stored.AlertEmail);
        AuditEntry entry = Assert.Single(fixture.Audit.Entries);
        Assert.Equal(AuditActions.AlertPushoverKeyCleared, entry.Action);
        Assert.Equal(["name: Alex Crew"], entry.ChangedFields);
        string written = JsonSerializer.Serialize(entry);
        Assert.DoesNotContain(
            AlertFixture.FakeKey,
            written,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "Pushover says",
            written,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "crew.alerts@example.com",
            written,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ClearingTheKeyOfSomeoneUnknownIsNotFoundAndWritesNothing()
    {
        AlertFixture fixture = await SeededAsync();

        Result cleared = await fixture.Recipients.ClearPushoverKeyAsync(
            AlertFixture.Id(Guid.NewGuid()),
            "gone",
            None
        );

        Assert.Equal(ErrorKind.NotFound, cleared.Error!.Kind);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AReasonIsRequired()
    {
        AlertFixture fixture = await SeededAsync();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            fixture.Recipients.ClearPushoverKeyAsync(
                AlertFixture.Id(LogbookApiFixture.CrewId),
                " ",
                None
            )
        );
    }

    // ---- who may be added to the list

    [Fact]
    public async Task OnlySomeoneWhoHasSubscribedAndMayBeAlertedCanBeAdded()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(LogbookApiFixture.OwnerId);
        await fixture.SubscribeAsync(LogbookApiFixture.NoRoleId);
        await fixture.SubscribeAsync(AlertFixture.LeftId);

        Error? good = await fixture.Check.CheckAsync(
            [AlertFixture.Id(LogbookApiFixture.OwnerId)],
            None
        );
        Error? notSubscribed = await fixture.Check.CheckAsync(
            [AlertFixture.Id(LogbookApiFixture.CrewId)],
            None
        );
        Error? guest = await fixture.Check.CheckAsync(
            [AlertFixture.Id(LogbookApiFixture.NoRoleId)],
            None
        );
        Error? left = await fixture.Check.CheckAsync(
            [AlertFixture.Id(AlertFixture.LeftId)],
            None
        );
        Error? unknown = await fixture.Check.CheckAsync(
            [AlertFixture.Id(Guid.NewGuid())],
            None
        );

        Assert.Null(good);
        foreach (
            Error? refused in new[] { notSubscribed, guest, left, unknown }
        )
        {
            Assert.Equal(ErrorKind.Validation, refused!.Kind);
            Assert.Equal(
                AlertRecipientsCheck.NotSubscribedMessage,
                refused.Message
            );
        }
    }

    [Fact]
    public async Task SomeoneAlreadyOnTheListStaysSavableEvenIfTheirKeyIsGone()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SetRecipientsAsync(
            LogbookApiFixture.CrewId,
            LogbookApiFixture.OwnerId
        );

        Error? keepBoth = await fixture.Check.CheckAsync(
            [
                AlertFixture.Id(LogbookApiFixture.CrewId),
                AlertFixture.Id(LogbookApiFixture.OwnerId),
            ],
            None
        );
        Error? removeOne = await fixture.Check.CheckAsync(
            [AlertFixture.Id(LogbookApiFixture.OwnerId)],
            None
        );

        Assert.Null(keepBoth);
        Assert.Null(removeOne);
    }

    [Fact]
    public async Task RemovingFromTheListDoesNotTouchTheirSubscription()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(LogbookApiFixture.CrewId);
        await fixture.SetRecipientsAsync(
            LogbookApiFixture.CrewId,
            LogbookApiFixture.OwnerId
        );

        await fixture.SetRecipientsAsync(LogbookApiFixture.OwnerId);

        Assert.Equal(
            AlertFixture.FakeKey,
            (await fixture.RecordOfAsync(LogbookApiFixture.CrewId)).PushoverKey
        );
    }
}
