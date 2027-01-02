/*
 * Module Name
 *
 *      AlertPeopleAdminFacts.cs
 *
 *      What the Owner does about who is alerted: the list, the alert email,
 *      removing a subscriber, checking every key and the write-only token. A
 *      key, the token and an unmasked email are in no answer, no audit entry
 *      and no error text.
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Notify;
using NashaLib.People;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class AlertPeopleAdminFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly string _owner = AlertFixture.Id(
        LogbookApiFixture.OwnerId
    );

    private static readonly string _crew = AlertFixture.Id(
        LogbookApiFixture.CrewId
    );

    private static async Task<AlertFixture> SeededAsync()
    {
        AlertFixture fixture = new();
        await fixture.SeedAsync();
        return fixture;
    }

    // ---- the list

    [Theory]
    [InlineData("sam@example.com", "s•••@example.com")]
    [InlineData("a@b.org", "a•••@b.org")]
    [InlineData("first.last+tag@sub.example.co.uk", "f•••@sub.example.co.uk")]
    public void AnEmailIsMaskedToItsFirstLetterAndItsDomain(
        string email,
        string masked
    )
    {
        Assert.Equal(masked, AlertPeopleAdmin.MaskEmail(email));
        Assert.Equal(email[0], masked[0]);
        Assert.DoesNotContain("first.last", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void ATextWithNoLocalPartIsMaskedWhole()
    {
        Assert.Equal("•••", AlertPeopleAdmin.MaskEmail("@example.com"));
        Assert.Equal("•••", AlertPeopleAdmin.MaskEmail("no-at-sign"));
    }

    [Fact]
    public async Task TheListHoldsTheListedPeopleInOrderThenOtherSubscribersByNameAndNobodyElse()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(LogbookApiFixture.OwnerId);
        await fixture.SubscribeAsync(LogbookApiFixture.CrewId);
        await fixture.SubscribeAsync(LogbookApiFixture.ShoreId);
        await fixture.People.UpdateAsync(
            _crew,
            person => person with { AlertEmail = "crew.alerts@example.com" },
            None
        );
        // Editor is on the list with nothing to reach them; the guest and the
        // person who left are subscribed but cannot be alerted.
        await fixture.SubscribeAsync(LogbookApiFixture.NoRoleId);
        await fixture.SubscribeAsync(AlertFixture.LeftId);
        await fixture.SetRecipientsAsync(
            LogbookApiFixture.ShoreId,
            LogbookApiFixture.EditorId,
            LogbookApiFixture.OwnerId
        );

        AlertPeopleResponse answer = (
            await fixture.Admin.ListAsync(None)
        ).Value;

        Assert.Equal(
            ["Sam Lookout", "Shannon Editor", "Navin Owner", "Alex Crew"],
            answer.People.Select(person => person.Name)
        );
        Assert.Equal(
            [1, 2, 3],
            answer.People.Take(3).Select(person => person.Position!.Value)
        );
        Assert.Null(answer.People[3].Position);
        Assert.False(answer.People[3].OnList);
        AlertPersonView crew = answer.People[3];
        Assert.Equal("c•••@example.com", crew.Email);
        Assert.True(crew.Pushover.Subscribed);
        Assert.False(answer.People[1].Pushover.Subscribed);
        Assert.DoesNotContain(answer.People, person =>
            person.Name is "Guest Visitor" or "Disabled Crew"
        );
    }

    [Fact]
    public async Task APersonWhoLeftButIsStillOnTheListIsShownSoTheOwnerCanRemoveThem()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SetRecipientsAsync(
            AlertFixture.LeftId,
            LogbookApiFixture.OwnerId
        );

        AlertPeopleResponse answer = (
            await fixture.Admin.ListAsync(None)
        ).Value;

        AlertPersonView left = Assert.Single(answer.People, person =>
            person.Name == "Disabled Crew"
        );
        Assert.True(left.OnList);
        Assert.False(left.Eligible);
        Assert.Equal(1, left.Position);
    }

    [Fact]
    public async Task NoAnswerHoldsAKeyOrAnUnmaskedEmailEvenAfterEveryOperation()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(LogbookApiFixture.OwnerId);
        await fixture.SubscribeAsync(
            LogbookApiFixture.CrewId,
            AlertFixture.OtherKey
        );
        await fixture.SetRecipientsAsync(
            LogbookApiFixture.OwnerId,
            LogbookApiFixture.CrewId
        );
        List<string> everything = [];

        everything.Add(
            JsonSerializer.Serialize(await fixture.Admin.ListAsync(None))
        );
        everything.Add(
            JsonSerializer.Serialize(
                await fixture.Admin.SetEmailAsync(
                    _owner,
                    _crew,
                    "Crew.Alerts@Example.com",
                    None
                )
            )
        );
        everything.Add(
            JsonSerializer.Serialize(await fixture.Admin.ListAsync(None))
        );
        everything.Add(
            JsonSerializer.Serialize(
                await fixture.Admin.CheckSubscribersAsync(None)
            )
        );
        everything.Add(
            JsonSerializer.Serialize(
                await fixture.Admin.SetTokenAsync(
                    _owner,
                    AlertFixture.FakeToken,
                    None
                )
            )
        );
        everything.Add(
            JsonSerializer.Serialize(await fixture.Admin.GetTokenAsync(None))
        );
        everything.Add(
            JsonSerializer.Serialize(
                await fixture.Admin.RemoveSubscriberAsync(_owner, _crew, None)
            )
        );
        everything.Add(
            JsonSerializer.Serialize(
                (
                    await fixture.Admin.SetTokenAsync(_owner, "bad token", None)
                ).Error
            )
        );
        everything.Add(
            JsonSerializer.Serialize(
                (
                    await fixture.Admin.SetEmailAsync(
                        _owner,
                        _crew,
                        "not an address",
                        None
                    )
                ).Error
            )
        );
        everything.Add(JsonSerializer.Serialize(fixture.Audit.Entries));

        string joined = string.Join('\n', everything);
        foreach (
            string secret in new[]
            {
                AlertFixture.FakeKey,
                AlertFixture.OtherKey,
                AlertFixture.FakeToken,
                "crew.alerts@example.com",
                "Crew.Alerts@Example.com",
                "owner@example.com",
                "crew@example.com",
            }
        )
        {
            Assert.DoesNotContain(
                secret,
                joined,
                StringComparison.OrdinalIgnoreCase
            );
        }
    }

    // ---- the alert email

    [Fact]
    public async Task AnEmailIsStoredInLowerCaseAuditedByNameAndAnswersMaskedOnly()
    {
        AlertFixture fixture = await SeededAsync();

        Result<AlertPersonView> set = await fixture.Admin.SetEmailAsync(
            _owner,
            _crew,
            "  Crew.Alerts@Example.com ",
            None
        );

        Assert.Equal("c•••@example.com", set.Value.Email);
        Assert.Equal(
            "crew.alerts@example.com",
            (await fixture.RecordOfAsync(LogbookApiFixture.CrewId)).AlertEmail
        );
        AuditEntry entry = Assert.Single(fixture.Audit.Entries);
        Assert.Equal(AuditActions.AlertEmailSet, entry.Action);
        Assert.Equal(_owner, entry.Actor);
        Assert.Equal(["name: Alex Crew"], entry.ChangedFields);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("no-at-sign")]
    [InlineData("a@b")]
    [InlineData("a b@example.com")]
    [InlineData("a@example.com\nb@example.com")]
    public async Task ABadEmailIsRefusedAndNothingIsStoredOrAudited(
        string? email
    )
    {
        AlertFixture fixture = await SeededAsync();

        Result<AlertPersonView> set = await fixture.Admin.SetEmailAsync(
            _owner,
            _crew,
            email,
            None
        );

        Assert.Equal(ErrorKind.Validation, set.Error!.Kind);
        Assert.Null(
            (await fixture.RecordOfAsync(LogbookApiFixture.CrewId)).AlertEmail
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AnEmailLongerThanTheLimitIsRefused()
    {
        AlertFixture fixture = await SeededAsync();
        string tooLong =
            new string('a', AlertPeopleAdmin.MaxEmailLength) + "@example.com";

        Result<AlertPersonView> set = await fixture.Admin.SetEmailAsync(
            _owner,
            _crew,
            tooLong,
            None
        );

        Assert.Equal(ErrorKind.Validation, set.Error!.Kind);
    }

    [Fact]
    public async Task AnEmailCannotBeSetForSomeoneWhoCannotBeAlertedOrDoesNotExist()
    {
        AlertFixture fixture = await SeededAsync();

        Result<AlertPersonView> guest = await fixture.Admin.SetEmailAsync(
            _owner,
            AlertFixture.Id(LogbookApiFixture.NoRoleId),
            "guest.alerts@example.com",
            None
        );
        Result<AlertPersonView> left = await fixture.Admin.SetEmailAsync(
            _owner,
            AlertFixture.Id(AlertFixture.LeftId),
            "left.alerts@example.com",
            None
        );
        Result<AlertPersonView> unknown = await fixture.Admin.SetEmailAsync(
            _owner,
            AlertFixture.Id(Guid.NewGuid()),
            "who@example.com",
            None
        );

        Assert.Equal(ErrorKind.Validation, guest.Error!.Kind);
        Assert.Equal(ErrorKind.Validation, left.Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, unknown.Error!.Kind);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AnEmailIsClearedAndAudited()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.Admin.SetEmailAsync(
            _owner,
            _crew,
            "crew.alerts@example.com",
            None
        );

        Result<AlertPersonView> cleared = await fixture.Admin.ClearEmailAsync(
            _owner,
            _crew,
            None
        );

        Assert.Null(cleared.Value.Email);
        Assert.Null(
            (await fixture.RecordOfAsync(LogbookApiFixture.CrewId)).AlertEmail
        );
        Assert.Equal(
            [AuditActions.AlertEmailSet, AuditActions.AlertEmailCleared],
            fixture.Audit.Entries.Select(entry => entry.Action)
        );
    }

    // ---- removing a subscriber

    [Fact]
    public async Task RemovingASubscriberClearsOnlyTheirKeyAndSaysItDoesNotUnsubscribeThemAtPushover()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(LogbookApiFixture.CrewId);
        await fixture.SetRecipientsAsync(
            LogbookApiFixture.CrewId,
            LogbookApiFixture.OwnerId
        );

        Result<AlertPersonView> removed =
            await fixture.Admin.RemoveSubscriberAsync(_owner, _crew, None);

        Assert.False(removed.Value.Pushover.Subscribed);
        PersonRecord stored = await fixture.RecordOfAsync(
            LogbookApiFixture.CrewId
        );
        Assert.Null(stored.PushoverKey);
        Assert.Null(stored.PushoverSubscribedAt);
        Assert.Contains(
            "does not unsubscribe them at Pushover",
            AlertPeopleAdmin.KeyClearedMessage,
            StringComparison.Ordinal
        );
        AuditEntry entry = Assert.Single(fixture.Audit.Entries);
        Assert.Equal(AuditActions.AlertPushoverKeyCleared, entry.Action);
        Assert.Equal(_owner, entry.Actor);
        Assert.Empty(fixture.Pushover.Validated);
    }

    // ---- checking every stored key

    [Fact]
    public async Task CheckSubscribersAsksPushoverForEveryKeyAndClearsOnlyTheDeadOnes()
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
        fixture.Pushover.KeysAreValid = true;

        SubscriberChecksResponse allGood = (
            await fixture.Admin.CheckSubscribersAsync(None)
        ).Value;

        Assert.Equal(
            ["ok", "ok"],
            allGood.People.Select(check => check.Status)
        );
        Assert.Equal(2, fixture.Pushover.Validated.Count);
        Assert.Empty(fixture.Audit.Entries);

        fixture.Pushover.KeysAreValid = false;
        SubscriberChecksResponse allDead = (
            await fixture.Admin.CheckSubscribersAsync(None)
        ).Value;

        Assert.Equal(
            ["cleared", "cleared"],
            allDead.People.Select(check => check.Status)
        );
        Assert.Null(
            (await fixture.RecordOfAsync(LogbookApiFixture.OwnerId)).PushoverKey
        );
        Assert.Null(
            (await fixture.RecordOfAsync(LogbookApiFixture.CrewId)).PushoverKey
        );
        Assert.All(fixture.Audit.Entries, entry =>
            Assert.Equal(AuditActions.AlertPushoverKeyCleared, entry.Action)
        );
        Assert.Equal(2, fixture.Audit.Entries.Count);
    }

    [Fact]
    public async Task APushoverFailureIsReportedAsAnErrorWithItsTextAndTheKeyIsNeitherClearedNorShown()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.SubscribeAsync(LogbookApiFixture.CrewId);
        fixture.Pushover.Failure = Error.BoatOffline(
            $"Pushover said no for {AlertFixture.FakeKey}."
        );

        SubscriberChecksResponse answer = (
            await fixture.Admin.CheckSubscribersAsync(None)
        ).Value;

        SubscriberCheck check = Assert.Single(answer.People);
        Assert.Equal("error", check.Status);
        Assert.StartsWith(
            "Pushover said no for",
            check.Detail,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            AlertFixture.FakeKey,
            check.Detail!,
            StringComparison.Ordinal
        );
        Assert.Equal(
            AlertFixture.FakeKey,
            (await fixture.RecordOfAsync(LogbookApiFixture.CrewId)).PushoverKey
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task CheckSubscribersWithNobodySubscribedAnswersAnEmptyList()
    {
        AlertFixture fixture = await SeededAsync();

        Assert.Empty(
            (await fixture.Admin.CheckSubscribersAsync(None)).Value.People
        );
        Assert.Empty(fixture.Pushover.Validated);
    }

    // ---- the token

    [Fact]
    public async Task TheTokenStatusSaysOnlyWhetherItIsSetAndWhen()
    {
        AlertFixture fixture = await SeededAsync();

        PushoverTokenStatus before = (
            await fixture.Admin.GetTokenAsync(None)
        ).Value;
        fixture.Time.Advance(TimeSpan.FromHours(1));
        Result<PushoverTokenStatus> saved = await fixture.Admin.SetTokenAsync(
            _owner,
            AlertFixture.FakeToken,
            None
        );
        PushoverTokenStatus after = (
            await fixture.Admin.GetTokenAsync(None)
        ).Value;

        Assert.Equal(new PushoverTokenStatus(false, null), before);
        Assert.Equal(
            new PushoverTokenStatus(true, fixture.Time.GetUtcNow()),
            saved.Value
        );
        Assert.Equal(saved.Value, after);
        Assert.DoesNotContain(
            AlertFixture.FakeToken,
            JsonSerializer.Serialize(after),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheTokenGoesToTheSecretStoreUnderItsNameAndNowhereElse()
    {
        AlertFixture fixture = await SeededAsync();

        await fixture.Admin.SetTokenAsync(_owner, AlertFixture.FakeToken, None);

        Assert.Equal(
            AlertFixture.FakeToken,
            fixture.Secrets.Values[SecretNames.PushoverToken]
        );
        Result<JsonObject?> meta = await fixture.SettingsStore.ReadAsync(
            Vessels.Nasha,
            AlertPeopleAdmin.TokenDocumentId,
            None
        );
        Assert.DoesNotContain(
            AlertFixture.FakeToken,
            meta.Value!.ToJsonString(),
            StringComparison.Ordinal
        );
        Assert.Equal("Navin Owner", meta.Value["by"]!.GetValue<string>());
        AuditEntry entry = Assert.Single(fixture.Audit.Entries);
        Assert.Equal(AuditActions.AlertPushoverTokenChanged, entry.Action);
        Assert.Equal(["name: Navin Owner"], entry.ChangedFields);
        Assert.DoesNotContain(
            AlertFixture.FakeToken,
            JsonSerializer.Serialize(entry),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("tooshort")]
    [InlineData("aTTTTTTTTTTTTTTTTTTTTTTTTTTTT")]
    [InlineData("aTTTTTTTTTTTTTTTTTTTTTTTTTTTTTT")]
    [InlineData("aTTTTTTTTTTTTTTTTTTTTTTTTTTTT-")]
    [InlineData("aTTTTTTTTTTTTTTTTTTTTTTTTTTTTT\n")]
    public async Task ATokenOfTheWrongShapeIsRefusedAndTheSecretStoreIsNotTouched(
        string? token
    )
    {
        AlertFixture fixture = await SeededAsync();

        Result<PushoverTokenStatus> saved = await fixture.Admin.SetTokenAsync(
            _owner,
            token,
            None
        );

        Assert.Equal(ErrorKind.Validation, saved.Error!.Kind);
        Assert.Empty(fixture.Secrets.Values);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task WhenTheSecretStoreFailsTheTokenIsNotReportedSavedOrAudited()
    {
        AlertFixture fixture = await SeededAsync();
        fixture.Secrets.SetFailure = Error.BoatOffline(
            "The vault is unavailable."
        );

        Result<PushoverTokenStatus> saved = await fixture.Admin.SetTokenAsync(
            _owner,
            AlertFixture.FakeToken,
            None
        );

        Assert.Equal("The vault is unavailable.", saved.Error!.Message);
        Assert.Equal(
            [
                AuditActions.AlertPushoverTokenChanged,
                AuditActions.AlertPushoverTokenChangeFailed,
            ],
            fixture.Audit.Entries.Select(entry => entry.Action)
        );
        Assert.Contains(
            "did not complete: the secret was not saved",
            fixture.Audit.Entries[1].ChangedFields
        );
        Assert.False((await fixture.Admin.GetTokenAsync(None)).Value.Set);
    }

    private sealed class FailingAudit : IAuditLog
    {
        public Task AppendAsync(
            AuditEntry entry,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The audit log is down.");
    }

    private sealed class FailingTokenMeta(ISettingsStore inner) : ISettingsStore
    {
        public Task<Result<JsonObject?>> ReadAsync(
            string vesselId,
            string documentId,
            CancellationToken cancellationToken
        ) => inner.ReadAsync(vesselId, documentId, cancellationToken);

        public Task<Result> UpdateAsync(
            string vesselId,
            string documentId,
            Func<JsonObject, Result> mutate,
            CancellationToken cancellationToken
        ) =>
            documentId == AlertPeopleAdmin.TokenDocumentId
                ? Task.FromResult<Result>(
                    Error.Conflict("The settings store is down.")
                )
                : inner.UpdateAsync(
                    vesselId,
                    documentId,
                    mutate,
                    cancellationToken
                );
    }

    [Fact]
    public async Task AnInvalidTokenIsRefusedWithAPlainMessageAndNothingIsWrittenOrAudited()
    {
        AlertFixture fixture = await SeededAsync();
        fixture.Pushover.TokenCheckFailure = PushoverErrors.Create(
            PushoverFailureKind.InvalidToken,
            "Pushover says the application token is invalid."
        );

        Result<PushoverTokenStatus> saved = await fixture.Admin.SetTokenAsync(
            _owner,
            AlertFixture.FakeToken,
            None
        );

        Assert.Equal(ErrorKind.Validation, saved.Error!.Kind);
        Assert.Contains(
            "not valid. Nothing was changed.",
            saved.Error.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            AlertFixture.FakeToken,
            saved.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(fixture.Secrets.Values);
        Assert.Empty(fixture.Audit.Entries);
        Assert.False((await fixture.Admin.GetTokenAsync(None)).Value.Set);
    }

    [Theory]
    [InlineData(PushoverFailureKind.Unavailable)]
    [InlineData(PushoverFailureKind.Rejected)]
    [InlineData(PushoverFailureKind.LimitReached)]
    public async Task APushoverThatCannotConfirmTheTokenMeansItIsNotSavedAndNothingChanges(
        PushoverFailureKind kind
    )
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.Admin.SetTokenAsync(_owner, AlertFixture.FakeToken, None);
        int entriesBefore = fixture.Audit.Entries.Count;
        fixture.Pushover.TokenCheckFailure = PushoverErrors.Create(
            kind,
            "Pushover could not be reached."
        );

        Result<PushoverTokenStatus> saved = await fixture.Admin.SetTokenAsync(
            _owner,
            "bTTTTTTTTTTTTTTTTTTTTTTTTTTTTT",
            None
        );

        Assert.Equal(ErrorKind.Conflict, saved.Error!.Kind);
        Assert.Contains(
            "Nothing was changed",
            saved.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            AlertFixture.FakeToken,
            fixture.Secrets.Values[SecretNames.PushoverToken]
        );
        Assert.Equal(entriesBefore, fixture.Audit.Entries.Count);
    }

    [Fact]
    public async Task AnAuditLogThatFailsLeavesTheSecretUntouchedAndTheFailureLoud()
    {
        AlertFixture fixture = await SeededAsync();
        AlertPeopleAdmin admin = new(
            fixture.People,
            fixture.Reader,
            fixture.SettingsStore,
            fixture.Secrets,
            fixture.Pushover,
            fixture.Recipients,
            new FailingAudit(),
            fixture.Time
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            admin.SetTokenAsync(_owner, AlertFixture.FakeToken, None)
        );

        Assert.Empty(fixture.Secrets.Values);
        Assert.False((await fixture.Admin.GetTokenAsync(None)).Value.Set);
    }

    [Fact]
    public async Task AFailureAfterTheSecretWasWrittenIsReportedLoudlyAndAuditedAsNotComplete()
    {
        AlertFixture fixture = await SeededAsync();
        AlertPeopleAdmin admin = new(
            fixture.People,
            fixture.Reader,
            new FailingTokenMeta(fixture.SettingsStore),
            fixture.Secrets,
            fixture.Pushover,
            fixture.Recipients,
            fixture.Audit,
            fixture.Time
        );

        Result<PushoverTokenStatus> saved = await admin.SetTokenAsync(
            _owner,
            AlertFixture.FakeToken,
            None
        );

        Assert.Equal(ErrorKind.Conflict, saved.Error!.Kind);
        Assert.Contains(
            "was saved, but the record",
            saved.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            [
                AuditActions.AlertPushoverTokenChanged,
                AuditActions.AlertPushoverTokenChangeFailed,
            ],
            fixture.Audit.Entries.Select(entry => entry.Action)
        );
        Assert.Contains(
            "did not complete: the secret was saved but its date was not",
            fixture.Audit.Entries[1].ChangedFields
        );
        Assert.DoesNotContain(
            AlertFixture.FakeToken,
            saved.Error.Message
                + JsonSerializer.Serialize(fixture.Audit.Entries),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AGoodTokenIsCheckedWithPushoverSavedAuditedOnceAndNeverShownInAnyText()
    {
        AlertFixture fixture = await SeededAsync();

        Result<PushoverTokenStatus> saved = await fixture.Admin.SetTokenAsync(
            _owner,
            AlertFixture.FakeToken,
            None
        );

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal([AlertFixture.FakeToken], fixture.Pushover.TokensChecked);
        Assert.Equal(
            AlertFixture.FakeToken,
            fixture.Secrets.Values[SecretNames.PushoverToken]
        );
        AuditEntry entry = Assert.Single(fixture.Audit.Entries);
        Assert.DoesNotContain(
            AlertFixture.FakeToken,
            JsonSerializer.Serialize(entry)
                + JsonSerializer.Serialize(saved.Value),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ReplacingTheTokenUpdatesTheDateAndKeepsOneAuditEntryEach()
    {
        AlertFixture fixture = await SeededAsync();
        await fixture.Admin.SetTokenAsync(_owner, AlertFixture.FakeToken, None);
        fixture.Time.Advance(TimeSpan.FromDays(2));

        await fixture.Admin.SetTokenAsync(
            _owner,
            "bTTTTTTTTTTTTTTTTTTTTTTTTTTTTT",
            None
        );

        Assert.Equal(
            fixture.Time.GetUtcNow(),
            (await fixture.Admin.GetTokenAsync(None)).Value.UpdatedAt
        );
        Assert.Equal(2, fixture.Audit.Entries.Count);
    }
}
