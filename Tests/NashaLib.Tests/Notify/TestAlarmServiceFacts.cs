/*
 * Module Name
 *
 *      TestAlarmServiceFacts.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 10
 *
 * Abstract
 *
 *      The test alarm service with fakes: every key checked before anything is
 *      sent, a dead key cleared and reported, everyone rung at once at
 *      emergency priority, the email as information only, receipts read no
 *      faster than every 5 seconds, the rest cancelled at the end, one test at
 *      a time with a cool-down, and no key, email or acknowledged_by in the
 *      record, the audit or the answer.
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
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Notify;
using Xunit;

namespace NashaLib.Tests;

public sealed class TestAlarmServiceFacts
{
    private const string Owner = "owner-object-id";

    private readonly FixedTimeProvider _time = new(
        new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero)
    );

    private readonly FakeAlertRecipients _recipients =
        FakeAlertRecipients.Two();

    private readonly FakePushover _pushover = new();

    private readonly InMemoryAlertMailer _mailer = new();

    private readonly FakeSettingsReader _settings = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly InMemoryTestAlarmStore _store = new();

    private readonly FakeLogger<TestAlarmService> _log = new();

    public TestAlarmServiceFacts()
    {
        _pushover.Clock = _time;
    }

    private TestAlarmService Service() =>
        new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            _store,
            _audit,
            _time,
            _log
        );

    private async Task<TestAlarmRun> StartedAsync(
        TestAlarmService? service = null
    )
    {
        Result<TestAlarmRecord> started = await (
            service ?? Service()
        ).StartAsync(Owner, CancellationToken.None);
        Assert.True(started.IsSuccess, started.Error?.Message);
        return started.Value.Current!;
    }

    [Fact]
    public async Task EveryKeyIsCheckedBeforeAnythingIsSentAndEveryoneWithAKeyIsRungAtEmergencyPriority()
    {
        TestAlarmRun run = await StartedAsync();

        Assert.Equal(
            [
                "validate:" + FakeKeys.Navin,
                "validate:" + FakeKeys.Shannon,
                "send:" + FakeKeys.Navin,
                "send:" + FakeKeys.Shannon,
            ],
            _pushover.Calls
        );
        Assert.All(_pushover.Sent, message =>
        {
            Assert.Equal(PushoverPriority.Emergency, message.Priority);
            Assert.Equal(TimeSpan.FromSeconds(60), message.Retry);
            Assert.Equal(TimeSpan.FromMinutes(10), message.Expire);
            Assert.True(message.Body.Length <= PushoverLimits.MaxBodyLength);
        });
        Assert.Equal(
            2,
            run.State.People.Count(person =>
                person.State == AlarmPersonState.Sent
            )
        );
        Assert.Equal(TestAlarmOutcome.Running, run.State.Outcome);
    }

    [Fact]
    public async Task TheEscalationTimeSettingSetsTheExpiryAndIsNeverAboveThreeHours()
    {
        _settings.EscalateMinutes = 60;

        await StartedAsync();

        Assert.All(_pushover.Sent, message =>
        {
            Assert.Equal(TimeSpan.FromHours(1), message.Expire);
            Assert.True(
                message.Expire!.Value.TotalSeconds
                    / message.Retry!.Value.TotalSeconds
                    <= PushoverLimits.MaxRepeats
            );
        });
    }

    [Fact]
    public async Task ADeadKeyIsClearedReportedAndNotRungWhileTheOthersAre()
    {
        _pushover.DeadKeys.Add(FakeKeys.Shannon);

        TestAlarmRun run = await StartedAsync();

        Assert.Equal(["shannon"], _recipients.Cleared);
        Assert.Equal(["Shannon"], run.ClearedNames);
        Assert.Equal(
            ["Navin", "Shannon"],
            run.State.People.Select(person => person.Label)
        );
        AlarmPerson shannon = run.State.People.Single(person =>
            person.Label == "Shannon"
        );
        Assert.Equal(AlarmPersonState.Failed, shannon.State);
        Assert.Contains("removed", shannon.Failure, StringComparison.Ordinal);
        Assert.DoesNotContain(_pushover.Calls, call =>
            call == "send:" + FakeKeys.Shannon
        );
    }

    [Fact]
    public async Task AListedPersonWhoWasNotRungIsNamedAndTheOutcomeCanNeverBeAllAcknowledged()
    {
        _recipients.Skipped.Add(
            new SkippedRecipient(
                "lars",
                "Lars",
                AlertRecipients.NoLongerOnTheTeam
            )
        );
        _recipients.Skipped.Add(
            new SkippedRecipient("ola", "Ola", AlertRecipients.NoChannel)
        );
        TestAlarmService service = Service();

        TestAlarmRun run = await StartedAsync(service);
        _pushover.Acknowledged[_pushover.ReceiptOf(FakeKeys.Navin)] =
            _time.GetUtcNow();
        _pushover.Acknowledged[_pushover.ReceiptOf(FakeKeys.Shannon)] =
            _time.GetUtcNow();
        _time.Advance(TimeSpan.FromSeconds(6));
        TestAlarmRecord after = (
            await service.GetAsync(CancellationToken.None)
        ).Value;

        Assert.Equal(
            ["Navin", "Shannon", "Lars", "Ola"],
            run.State.People.Select(person => person.Label)
        );
        Assert.Equal(
            TestAlarmOutcome.SomeAcknowledged,
            after.Current!.State.Outcome
        );
        Assert.Equal(
            [AlertRecipients.NoLongerOnTheTeam, AlertRecipients.NoChannel],
            after.Current.State.People.Skip(2).Select(person => person.Failure)
        );
        Assert.All(after.Current.State.People.Skip(2), person =>
            Assert.Equal(AlarmPersonState.Failed, person.State)
        );
        Assert.Contains(
            "Not rung: Lars, Ola.",
            TestAlarmApi.Words(after.Current.State),
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(_pushover.Calls, call =>
            call.Contains("lars", StringComparison.Ordinal)
        );
    }

    private (TestAlarmService Service, FlakyTestAlarmStore Flaky) FlakyService()
    {
        FlakyTestAlarmStore flaky = new(_store);
        return (
            new TestAlarmService(
                _recipients,
                _pushover,
                _mailer,
                _settings,
                flaky,
                _audit,
                _time,
                _log
            ),
            flaky
        );
    }

    [Fact]
    public async Task ASaveThatFailsOnceAfterASendIsRetriedAndTheRunGoesOn()
    {
        (TestAlarmService service, FlakyTestAlarmStore flaky) = FlakyService();
        flaky.FailWrites.Add(2);

        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        Assert.True(started.IsSuccess, started.Error?.Message);
        Assert.Equal(
            [AlarmPersonState.Sent, AlarmPersonState.Sent],
            started.Value.Current!.State.People.Select(person => person.State)
        );
        Assert.Empty(_pushover.Cancelled);
    }

    [Fact]
    public async Task ASaveThatFailsTwiceCancelsEveryReceiptStopsTheRunAuditsItAndSaysSoLoudly()
    {
        (TestAlarmService service, FlakyTestAlarmStore flaky) = FlakyService();
        flaky.FailWrites.Add(2);
        flaky.FailWrites.Add(3);

        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        Assert.True(started.IsFailure);
        Assert.Contains(
            "stopped because its record could not be saved",
            started.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            [_pushover.ReceiptOf(FakeKeys.Navin)],
            _pushover.Cancelled
        );
        Assert.Single(_pushover.Sent);
        AuditEntry aborted = Assert.Single(_audit.Entries, entry =>
            entry.Action == TestAlarmAudit.Result
        );
        Assert.Contains(aborted.ChangedFields, field =>
            field.StartsWith("outcome: Aborted", StringComparison.Ordinal)
        );
        TestAlarmRecord stored = (
            await _store.GetAsync(Vessels.Nasha, CancellationToken.None)
        )
            .Value!
            .Record;
        Assert.True(stored.Current!.State.IsFinished);
        Assert.True(stored.Current.ResultAudited);
        Assert.DoesNotContain(
            FakeKeys.Navin,
            JsonSerializer.Serialize(_audit.Entries),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ABusyWriteBecauseTheTimerWroteInBetweenIsMergedNeverOverwritten()
    {
        (TestAlarmService service, FlakyTestAlarmStore flaky) = FlakyService();
        // Before the save that records Shannon's send, the timer stores Navin's
        // acknowledgement.
        flaky.Before[3] = async () =>
        {
            StoredTestAlarm stored = (
                await _store.GetAsync(Vessels.Nasha, CancellationToken.None)
            ).Value!;
            TestAlarmRun live = stored.Record.Current!;
            TestAlarmState polled = TestAlarmMachine
                .Apply(
                    live.State,
                    new AlarmPolled("navin", true, _time.GetUtcNow(), false),
                    _time.GetUtcNow()
                )
                .State;
            await _store.TryWriteAsync(
                Vessels.Nasha,
                stored.Record with
                {
                    Current = live with { State = polled },
                },
                stored.ETag,
                CancellationToken.None
            );
        };

        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        Assert.True(started.IsSuccess, started.Error?.Message);
        Assert.Equal(
            [AlarmPersonState.Acknowledged, AlarmPersonState.Sent],
            (
                await _store.GetAsync(Vessels.Nasha, CancellationToken.None)
            ).Value!.Record.Current!.State.People.Select(person => person.State)
        );
        Assert.Empty(_pushover.Cancelled);
    }

    [Fact]
    public async Task ACredentialFailureThatThrowsOnTheSecondPersonCancelsTheFirstAndFailsLoudly()
    {
        _pushover.SendThrowsFor.Add(FakeKeys.Shannon);
        (TestAlarmService service, _) = FlakyService();

        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        Assert.True(started.IsFailure);
        Assert.Contains(
            "failed unexpectedly (CredentialUnavailableException)",
            started.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            [_pushover.ReceiptOf(FakeKeys.Navin)],
            _pushover.Cancelled
        );
        Assert.Contains(_audit.Entries, entry =>
            entry.Action == TestAlarmAudit.Result
            && entry.ChangedFields.Any(field =>
                field.StartsWith("outcome: Aborted", StringComparison.Ordinal)
            )
        );
        Assert.True(
            (await _store.GetAsync(Vessels.Nasha, CancellationToken.None))
                .Value!
                .Record
                .Current!
                .State
                .IsFinished
        );
    }

    [Fact]
    public async Task AnUnusableTokenOnTheSecondPersonIsTheSameLoudStopAndCancel()
    {
        _pushover.SendFailsFor[FakeKeys.Shannon] = PushoverErrors.Create(
            PushoverFailureKind.TokenMissing,
            "The Pushover application token could not be read from the secret store: Key Vault is down."
        );
        (TestAlarmService service, _) = FlakyService();

        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        Assert.True(started.IsFailure);
        Assert.Contains(
            "the Pushover token could not be used",
            started.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            [_pushover.ReceiptOf(FakeKeys.Navin)],
            _pushover.Cancelled
        );
    }

    [Fact]
    public async Task OnlyEmailOnlyPeopleListedRingsNobodySendsNothingAndRefusesLoudly()
    {
        _recipients.People.Clear();
        _recipients.People.Add(
            new AlertRecipient("lars", "Lars", null, "lars@example.invalid")
        );

        Result<TestAlarmRecord> started = await Service()
            .StartAsync(Owner, CancellationToken.None);

        Assert.Equal(ErrorKind.Validation, started.Error!.Kind);
        Assert.Empty(_pushover.Sent);
        Assert.Empty(_mailer.Sent);
        Assert.Null(
            (await _store.GetAsync(Vessels.Nasha, CancellationToken.None)).Value
        );
    }

    [Fact]
    public async Task APersonWithNeitherKeyNorEmailIsStillFailedNotEmailOnly()
    {
        _recipients.Skipped.Add(
            new SkippedRecipient("ola", "Ola", AlertRecipients.NoChannel)
        );

        TestAlarmRun run = await StartedAsync();

        Assert.Empty(run.EmailOnlyNames);
        Assert.Equal(
            AlarmPersonState.Failed,
            run.State.People.Single(person => person.Label == "Ola").State
        );
    }

    [Fact]
    public async Task EveryoneListedAndRungStillGivesAllAcknowledged()
    {
        TestAlarmService service = Service();
        await StartedAsync(service);
        _pushover.Acknowledged[_pushover.ReceiptOf(FakeKeys.Navin)] =
            _time.GetUtcNow();
        _pushover.Acknowledged[_pushover.ReceiptOf(FakeKeys.Shannon)] =
            _time.GetUtcNow();
        _time.Advance(TimeSpan.FromSeconds(6));

        TestAlarmRecord after = (
            await service.GetAsync(CancellationToken.None)
        ).Value;

        Assert.Equal(
            TestAlarmOutcome.AllAcknowledged,
            after.Current!.State.Outcome
        );
    }

    [Fact]
    public async Task IfNobodyHasAWorkingSubscriptionNothingIsSentAndTheAnswerSaysWhoLostTheirs()
    {
        _pushover.DeadKeys.Add(FakeKeys.Navin);
        _pushover.DeadKeys.Add(FakeKeys.Shannon);

        Result<TestAlarmRecord> started = await Service()
            .StartAsync(Owner, CancellationToken.None);

        Assert.Equal(ErrorKind.Validation, started.Error!.Kind);
        Assert.Contains(
            "Navin, Shannon",
            started.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(_pushover.Sent);
        Assert.Empty(_audit.Entries);
        Assert.Null(
            (await _store.GetAsync(Vessels.Nasha, CancellationToken.None)).Value
        );
    }

    [Fact]
    public async Task AnEmptyRecipientListIsALoudFailureNotAnAllAcknowledged()
    {
        _recipients.People.Clear();

        Result<TestAlarmRecord> started = await Service()
            .StartAsync(Owner, CancellationToken.None);

        Assert.True(started.IsFailure);
        Assert.Empty(_pushover.Sent);
    }

    [Fact]
    public async Task AnOutageOrABadTokenWhileCheckingKeysStopsTheTestBeforeAnythingIsSent()
    {
        _pushover.ValidateFails = PushoverErrors.Create(
            PushoverFailureKind.Unavailable,
            "Pushover is not working (HTTP 503)."
        );

        Result<TestAlarmRecord> started = await Service()
            .StartAsync(Owner, CancellationToken.None);

        Assert.True(started.IsFailure);
        Assert.Contains("503", started.Error.Message, StringComparison.Ordinal);
        Assert.Empty(_pushover.Sent);
        Assert.Empty(_recipients.Cleared);
    }

    [Fact]
    public async Task APushoverOutageAtSendTimeIsShownPerPersonAndTheTestIsDeliveryFailed()
    {
        _pushover.SendFails = PushoverErrors.Create(
            PushoverFailureKind.Unavailable,
            "Pushover is not working (HTTP 503)."
        );

        TestAlarmRun run = await StartedAsync();

        Assert.Equal(TestAlarmOutcome.DeliveryFailed, run.State.Outcome);
        Assert.All(run.State.People, person =>
            Assert.Contains("503", person.Failure, StringComparison.Ordinal)
        );
        Assert.Contains(_audit.Entries, entry =>
            entry.Action == TestAlarmAudit.Result
            && entry.ChangedFields.Contains("outcome: DeliveryFailed")
        );
    }

    [Fact]
    public async Task UnsetRecipientsFailLoudlyWithTheSettingsOwnException()
    {
        _settings.RecipientsUnset = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Service().StartAsync(Owner, CancellationToken.None)
        );
        Assert.Empty(_pushover.Calls);
    }

    [Fact]
    public async Task AnEmailOnlyPersonGetsTheInformationalEmailCanNeverAcknowledgeAndNeverDecidesTheResult()
    {
        _recipients.People.Add(
            new AlertRecipient("lars", "Lars", null, "lars@example.invalid")
        );
        TestAlarmService service = Service();

        TestAlarmRun run = await StartedAsync(service);
        _pushover.Acknowledged[_pushover.ReceiptOf(FakeKeys.Navin)] =
            _time.GetUtcNow();
        _pushover.Acknowledged[_pushover.ReceiptOf(FakeKeys.Shannon)] =
            _time.GetUtcNow();
        _time.Advance(TimeSpan.FromSeconds(6));
        TestAlarmRecord after = (
            await service.GetAsync(CancellationToken.None)
        ).Value;

        Assert.DoesNotContain(run.State.People, person =>
            person.PersonId == "lars"
        );
        Assert.Equal(["Lars"], run.EmailOnlyNames);
        Assert.Contains(
            "Email only, not rung: Lars.",
            TestAlarmApi.ToView(after.Current!).Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "@",
            TestAlarmApi.ToView(after.Current!).Message,
            StringComparison.Ordinal
        );
        Assert.Contains(_mailer.Sent, email =>
            email.To == "lars@example.invalid"
        );
        Assert.Contains(_mailer.Sent, email => email.To == FakeKeys.NavinEmail);
        Assert.Equal(
            TestAlarmOutcome.AllAcknowledged,
            after.Current!.State.Outcome
        );
    }

    [Fact]
    public async Task AFailedEmailIsShownButNeverChangesTheOutcome()
    {
        _mailer.FailWith = "The alarm email is not set up.";

        TestAlarmRun run = await StartedAsync();

        Assert.Contains(run.Emails, email =>
            !email.Sent
            && email.Label == "Navin"
            && email.Failure!.Contains("not set up", StringComparison.Ordinal)
        );
        Assert.Equal(TestAlarmOutcome.Running, run.State.Outcome);
    }

    [Fact]
    public async Task ReceiptsAreReadNoFasterThanEveryFiveSecondsAndAcknowledgementsEndTheTest()
    {
        TestAlarmService service = Service();
        await StartedAsync(service);

        await service.GetAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(4));
        await service.GetAsync(CancellationToken.None);
        int readsInsideFive = _pushover.ReceiptReads.Count;
        _time.Advance(TimeSpan.FromSeconds(1));
        await service.GetAsync(CancellationToken.None);

        Assert.Equal(2, readsInsideFive);
        Assert.Equal(4, _pushover.ReceiptReads.Count);
        Assert.All(
            _pushover.ReceiptReads.Zip(_pushover.ReceiptReads.Skip(2)),
            pair =>
                Assert.True(
                    pair.Second - pair.First
                        >= TimeSpan.FromSeconds(PushoverLimits.MinPollSeconds)
                )
        );
    }

    [Fact]
    public async Task OneAcknowledgementAndOneMissedIsSomeAcknowledgedAndTheMissedReceiptIsCancelledAtTheEnd()
    {
        TestAlarmService service = Service();
        await StartedAsync(service);
        string navin = _pushover.ReceiptOf(FakeKeys.Navin);
        string shannon = _pushover.ReceiptOf(FakeKeys.Shannon);
        _pushover.Acknowledged[navin] = _time.GetUtcNow().AddSeconds(3);
        _time.Advance(TimeSpan.FromSeconds(6));
        await service.GetAsync(CancellationToken.None);

        _time.Advance(TimeSpan.FromMinutes(10));
        TestAlarmRecord ended = (
            await service.GetAsync(CancellationToken.None)
        ).Value;

        TestAlarmState state = ended.Current!.State;
        Assert.Equal(TestAlarmOutcome.SomeAcknowledged, state.Outcome);
        Assert.Equal([shannon], _pushover.Cancelled);
        Assert.Contains(_audit.Entries, entry =>
            entry.Action == TestAlarmAudit.Result
            && entry.ChangedFields.Contains("acknowledged: Navin")
            && entry.ChangedFields.Contains("not acknowledged: Shannon")
        );
    }

    [Fact]
    public async Task NobodyAcknowledgingEndsAtTheExpiryExactlyAndTheResultIsAuditedOnceNoMatterHowOftenItIsRead()
    {
        TestAlarmService service = Service();
        await StartedAsync(service);

        _time.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        TestAlarmRecord before = (
            await service.GetAsync(CancellationToken.None)
        ).Value;
        _time.Advance(TimeSpan.FromSeconds(1));
        TestAlarmRecord onTheDot = (
            await service.GetAsync(CancellationToken.None)
        ).Value;
        await service.GetAsync(CancellationToken.None);
        await service.AdvanceAsync(CancellationToken.None);

        Assert.Equal(TestAlarmOutcome.Running, before.Current!.State.Outcome);
        Assert.Equal(
            TestAlarmOutcome.NoneAcknowledged,
            onTheDot.Current!.State.Outcome
        );
        Assert.Single(_audit.Entries, entry =>
            entry.Action == TestAlarmAudit.Result
        );
        Assert.Equal(2, _pushover.Cancelled.Count);
    }

    [Fact]
    public async Task APushoverReceiptThatCannotBeReadIsShownAsAProblemNotHiddenAndTheTestStillEnds()
    {
        TestAlarmService service = Service();
        await StartedAsync(service);
        _pushover.ReceiptFails = PushoverErrors.Create(
            PushoverFailureKind.Unavailable,
            "Pushover is not working (HTTP 502)."
        );
        _time.Advance(TimeSpan.FromSeconds(6));

        TestAlarmRecord during = (
            await service.GetAsync(CancellationToken.None)
        ).Value;
        _time.Advance(TimeSpan.FromMinutes(11));
        TestAlarmRecord after = (
            await service.GetAsync(CancellationToken.None)
        ).Value;

        Assert.Contains(during.Current!.Problems, problem =>
            problem.Contains("502", StringComparison.Ordinal)
        );
        Assert.True(after.Current!.State.IsFinished);
    }

    [Fact]
    public async Task ASecondRequestWhileOneRunsIsRefusedBusyAndOneDuringTheCooldownIsRateLimitedThenAllowed()
    {
        TestAlarmService service = Service();
        await StartedAsync(service);

        Result<TestAlarmRecord> second = await service.StartAsync(
            Owner,
            CancellationToken.None
        );
        _pushover.Acknowledged[_pushover.ReceiptOf(FakeKeys.Navin)] =
            _time.GetUtcNow();
        _pushover.Acknowledged[_pushover.ReceiptOf(FakeKeys.Shannon)] =
            _time.GetUtcNow();
        _time.Advance(TimeSpan.FromSeconds(6));
        await service.GetAsync(CancellationToken.None);
        Result<TestAlarmRecord> cooling = await service.StartAsync(
            Owner,
            CancellationToken.None
        );
        _time.Advance(TimeSpan.FromSeconds(TestAlarmLimits.CooldownSeconds));
        Result<TestAlarmRecord> allowed = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Busy, second.Error!.Kind);
        Assert.Contains(
            "already running",
            second.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(ErrorKind.RateLimited, cooling.Error!.Kind);
        Assert.True(allowed.IsSuccess, allowed.Error?.Message);
        Assert.Single(allowed.Value.History);
    }

    [Fact]
    public async Task AFinishTimeInTheFutureBecauseTheClockWentBackDoesNotBlockTheNextTest()
    {
        TestAlarmService service = Service();
        await StartedAsync(service);
        _time.Advance(TimeSpan.FromMinutes(10));
        await service.GetAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromHours(-2));

        Result<TestAlarmRecord> again = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        Assert.True(again.IsSuccess, again.Error?.Message);
    }

    [Fact]
    public async Task OnlyTheLastFiveFinishedTestsAreKept()
    {
        TestAlarmService service = Service();
        for (
            int testIdx = 0;
            testIdx < TestAlarmLimits.HistoryKept + 2;
            testIdx++
        )
        {
            await StartedAsync(service);
            _time.Advance(TimeSpan.FromMinutes(11));
            await service.GetAsync(CancellationToken.None);
            _time.Advance(
                TimeSpan.FromSeconds(TestAlarmLimits.CooldownSeconds)
            );
        }

        await StartedAsync(service);
        TestAlarmRecord record = (
            await service.GetAsync(CancellationToken.None)
        ).Value;

        Assert.Equal(TestAlarmLimits.HistoryKept, record.History.Count);
    }

    [Fact]
    public async Task TheAuditNamesPeopleOnlyAndNeverAKeyAnEmailAReceiptOrAcknowledgedBy()
    {
        TestAlarmService service = Service();
        await StartedAsync(service);
        _pushover.Acknowledged[_pushover.ReceiptOf(FakeKeys.Navin)] =
            _time.GetUtcNow();
        _time.Advance(TimeSpan.FromMinutes(11));
        await service.GetAsync(CancellationToken.None);

        AuditEntry sent = Assert.Single(_audit.Entries, entry =>
            entry.Action == TestAlarmAudit.Sent
        );
        Assert.Equal(Owner, sent.Actor);
        Assert.Contains("rang: Navin", sent.ChangedFields);
        Assert.Contains("emailed: Navin", sent.ChangedFields);
        string everything =
            JsonSerializer.Serialize(_audit.Entries)
            + JsonSerializer.Serialize(
                await _store.GetAsync(Vessels.Nasha, CancellationToken.None)
            )
            + JsonSerializer.Serialize(
                TestAlarmApi.ToResponse(
                    (await service.GetAsync(CancellationToken.None)).Value
                )
            )
            + string.Join(
                '\n',
                _log.Collector.GetSnapshot().Select(record => record.Message)
            );
        foreach (
            string secret in new[]
            {
                FakeKeys.Navin,
                FakeKeys.Shannon,
                FakeKeys.NavinEmail,
                "acknowledged_by",
                "acknowledgedBy",
                "rAAAA" + "1",
            }
        )
        {
            if (secret == "rAAAA1")
            {
                // Receipts are stored (only the application token can use them)
                // but are never in an answer.
                Assert.DoesNotContain(
                    secret,
                    JsonSerializer.Serialize(
                        TestAlarmApi.ToResponse(
                            (
                                await service.GetAsync(CancellationToken.None)
                            ).Value
                        )
                    ),
                    StringComparison.Ordinal
                );
                continue;
            }

            Assert.DoesNotContain(secret, everything, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AnAuditFailureAtTheStartStopsTheTestBeforeAnythingIsSentAndTheRecordIsClosed()
    {
        TestAlarmService service = new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            _store,
            new ThrowingAudit(),
            _time,
            _log
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.StartAsync(Owner, CancellationToken.None)
        );

        Assert.Empty(_pushover.Sent);
        TestAlarmRecord stored = (
            await _store.GetAsync(Vessels.Nasha, CancellationToken.None)
        )
            .Value!
            .Record;
        Assert.True(stored.Current!.State.IsFinished);
    }

    private static Error Unknown() =>
        PushoverErrors.Create(
            PushoverFailureKind.Unavailable,
            "Pushover could not be reached (TimeoutRejectedException)."
        );

    [Fact]
    public async Task ASendThatTimedOutIsCancelledByTheTagItSentAndIsWordedMayHaveRungNotNotRung()
    {
        _pushover.SendFailsFor[FakeKeys.Shannon] = Unknown();

        TestAlarmRun run = await StartedAsync();

        Assert.Equal(
            [TestAlarmService.TagOf(run.State.Id, "shannon")],
            _pushover.TagsCancelled
        );
        Assert.Equal(
            TestAlarmService.TagOf(run.State.Id, "navin"),
            Assert.Single(_pushover.Sent).Tag
        );
        AlarmPerson shannon = run.State.People.Single(person =>
            person.Label == "Shannon"
        );
        Assert.Equal(AlarmSendDoubt.MayHaveRung, shannon.Doubt);
        Assert.Contains(
            "TimeoutRejectedException",
            shannon.Failure,
            StringComparison.Ordinal
        );
        string words = TestAlarmApi.Words(run.State);
        Assert.Contains(
            "May have rung: Shannon.",
            words,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("Not rung", words, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryAttemptTimingOutReadsMayHaveRungInTheResultAndTheAudit()
    {
        _pushover.SendFails = Unknown();

        TestAlarmRun run = await StartedAsync();

        Assert.Equal(TestAlarmOutcome.DeliveryFailed, run.State.Outcome);
        Assert.Equal(2, _pushover.TagsCancelled.Count);
        Assert.Equal(
            "The test alarm could not be delivered to anyone. May have rung: Navin, Shannon.",
            TestAlarmApi.Words(run.State)
        );
        AuditEntry result = Assert.Single(_audit.Entries, entry =>
            entry.Action == TestAlarmAudit.Result
        );
        Assert.Contains("may have rung: Navin", result.ChangedFields);
        Assert.DoesNotContain(result.ChangedFields, field =>
            field.StartsWith("failed:", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task AFailedCancelByTagIsReportedAsMayBeRingingAndDoesNotHideTheOriginalFailure()
    {
        _pushover.SendFailsFor[FakeKeys.Shannon] = Unknown();
        _pushover.CancelByTagFails = true;

        TestAlarmRun run = await StartedAsync();

        AlarmPerson shannon = run.State.People.Single(person =>
            person.Label == "Shannon"
        );
        Assert.Equal(AlarmSendDoubt.MayBeRinging, shannon.Doubt);
        Assert.Contains(
            "TimeoutRejectedException",
            shannon.Failure,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "may be ringing; cancel failed",
            shannon.Failure,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Contains(run.Problems, problem =>
            problem.Contains("cancel by tag failed", StringComparison.Ordinal)
        );
        Assert.Contains(
            "May be ringing; cancel failed: Shannon.",
            TestAlarmApi.Words(run.State),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AKnownRefusalDoesNotCancelByTagAndKeepsItsNotRungWording()
    {
        _pushover.SendFailsFor[FakeKeys.Shannon] = PushoverErrors.Create(
            PushoverFailureKind.Rejected,
            "Pushover refused the call (HTTP 400): message cannot be blank"
        );

        TestAlarmRun run = await StartedAsync();

        Assert.Empty(_pushover.TagsCancelled);
        AlarmPerson shannon = run.State.People.Single(person =>
            person.Label == "Shannon"
        );
        Assert.Equal(AlarmSendDoubt.None, shannon.Doubt);
        Assert.Contains(
            "Not rung: Shannon.",
            TestAlarmApi.Words(run.State),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AClientCancelledMidSendCancelsByTagAndTheReceiptsAndAuditsIt()
    {
        _pushover.SendCancelledFor.Add(FakeKeys.Shannon);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Service().StartAsync(Owner, CancellationToken.None)
        );

        TestAlarmRun stored = await StoredRunAsync();
        Assert.Equal(
            [TestAlarmService.TagOf(stored.State.Id, "shannon")],
            _pushover.TagsCancelled
        );
        Assert.Equal(
            [_pushover.ReceiptOf(FakeKeys.Navin)],
            _pushover.Cancelled
        );
        Assert.Contains(
            "a send was in flight: cancelled by tag",
            AbortAudit().ChangedFields
        );
    }

    [Fact]
    public async Task AClientCancelledMidSendWhoseTagCancelFailsIsAuditedAndNamedLoudly()
    {
        _pushover.SendCancelledFor.Add(FakeKeys.Shannon);
        _pushover.CancelByTagFails = true;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Service().StartAsync(Owner, CancellationToken.None)
        );

        Assert.Contains(
            "a send was in flight: cancel by tag failed",
            AbortAudit().ChangedFields
        );
        Assert.Contains((await StoredRunAsync()).Problems, problem =>
            problem.Contains("cancel by tag failed", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task ACancelByTagThatThrowsInTheAbortIsStillAuditedNotSwallowed()
    {
        _pushover.SendThrowsFor.Add(FakeKeys.Shannon);
        _pushover.CancelByTagThrows = true;

        Result<TestAlarmRecord> started = await Service()
            .StartAsync(Owner, CancellationToken.None);

        Assert.True(started.IsFailure);
        Assert.Contains(
            "may be ringing with no receipt",
            started.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "a send was in flight: cancel by tag failed",
            AbortAudit().ChangedFields
        );
    }

    [Fact]
    public async Task AnUnusableTokenNeverReachedPushoverSoNothingIsCancelledByTag()
    {
        _pushover.SendFailsFor[FakeKeys.Shannon] = PushoverErrors.Create(
            PushoverFailureKind.TokenMissing,
            "The Pushover application token is not set."
        );

        Result<TestAlarmRecord> started = await Service()
            .StartAsync(Owner, CancellationToken.None);

        Assert.True(started.IsFailure);
        Assert.Empty(_pushover.TagsCancelled);
    }

    private void AddThird() =>
        _recipients.People.Add(
            new AlertRecipient("lars", "Lars", FakeKeys.Third, null)
        );

    private static string KeyOf(string person) =>
        person switch
        {
            "navin" => FakeKeys.Navin,
            "shannon" => FakeKeys.Shannon,
            _ => FakeKeys.Third,
        };

    [Theory]
    [InlineData("navin")]
    [InlineData("shannon")]
    [InlineData("lars")]
    public async Task AnUnknownSendCancelsOnlyThatPersonsTagWhoeverIsFirstMiddleOrLast(
        string unknown
    )
    {
        AddThird();
        _pushover.SendLostFor.Add(KeyOf(unknown));

        TestAlarmRun run = await StartedAsync();

        Assert.Equal(
            [TestAlarmService.TagOf(run.State.Id, unknown)],
            _pushover.TagsCancelled
        );
        foreach (string other in new[] { "navin", "shannon", "lars" })
        {
            string receipt = _pushover
                .ReceiptOwners.First(pair => pair.Value == KeyOf(other))
                .Key;
            Assert.Equal(
                other == unknown,
                _pushover.CancelledReceipts.Contains(receipt)
            );
        }

        AlarmPerson doubted = run.State.People.Single(person =>
            person.PersonId == unknown
        );
        Assert.Equal(AlarmSendDoubt.MayHaveRung, doubted.Doubt);
        Assert.Contains(
            "May have rung: " + doubted.Label + ".",
            TestAlarmApi.Words(run.State),
            StringComparison.Ordinal
        );
        Assert.All(
            run.State.People.Where(person => person.PersonId != unknown),
            person => Assert.Null(person.Failure)
        );
    }

    [Fact]
    public async Task ALaterUnknownSendLeavesTheEarlierReceiptsOpenAndStillPolled()
    {
        AddThird();
        _pushover.SendLostFor.Add(FakeKeys.Third);
        TestAlarmService service = Service();
        await StartedAsync(service);
        string navin = _pushover.ReceiptOf(FakeKeys.Navin);
        string shannon = _pushover.ReceiptOf(FakeKeys.Shannon);
        _pushover.Acknowledged[navin] = _time.GetUtcNow().AddSeconds(3);

        _time.Advance(TimeSpan.FromSeconds(6));
        TestAlarmRecord polled = (
            await service.GetAsync(CancellationToken.None)
        ).Value;

        Assert.DoesNotContain(navin, _pushover.CancelledReceipts);
        Assert.DoesNotContain(shannon, _pushover.CancelledReceipts);
        Assert.Contains("receipt:" + navin, _pushover.Calls);
        Assert.Contains("receipt:" + shannon, _pushover.Calls);
        Assert.Equal(TestAlarmOutcome.Running, polled.Current!.State.Outcome);

        // A missed acknowledgement still ends the run and cancels the rest.
        _time.Advance(TimeSpan.FromMinutes(10));
        TestAlarmRecord ended = (
            await service.GetAsync(CancellationToken.None)
        ).Value;
        Assert.Equal(
            TestAlarmOutcome.SomeAcknowledged,
            ended.Current!.State.Outcome
        );
        Assert.Contains(shannon, _pushover.Cancelled);
    }

    [Fact]
    public async Task APolledReceiptCancelledByItsTagReadsAsExpiredAndRepeatedPollsAreHarmless()
    {
        AddThird();
        _pushover.SendLostFor.Add(FakeKeys.Third);
        TestAlarmService service = Service();
        await StartedAsync(service);
        string lost = _pushover
            .ReceiptOwners.First(pair => pair.Value == FakeKeys.Third)
            .Key;

        Result<PushoverReceipt> read = await _pushover.GetReceiptAsync(
            lost,
            CancellationToken.None
        );
        _time.Advance(TimeSpan.FromSeconds(6));
        await service.GetAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(6));
        await service.GetAsync(CancellationToken.None);

        Assert.True(read.Value.Expired);
        Assert.Single(_pushover.TagsCancelled);
    }

    [Fact]
    public async Task AnAbortStillCancelsEveryonesReceiptsAndTheInFlightPersonsTag()
    {
        AddThird();
        _pushover.SendCancelledFor.Add(FakeKeys.Third);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Service().StartAsync(Owner, CancellationToken.None)
        );

        TestAlarmRun stored = await StoredRunAsync();
        Assert.Equal(
            [TestAlarmService.TagOf(stored.State.Id, "lars")],
            _pushover.TagsCancelled
        );
        Assert.Equal(
            [
                _pushover.ReceiptOf(FakeKeys.Navin),
                _pushover.ReceiptOf(FakeKeys.Shannon),
            ],
            _pushover.Cancelled
        );
    }

    [Fact]
    public async Task AFailedCancelByTagLeavesTheEarlierPeoplesReceiptsOpen()
    {
        AddThird();
        _pushover.SendLostFor.Add(FakeKeys.Third);
        _pushover.CancelByTagFails = true;

        TestAlarmRun run = await StartedAsync();

        Assert.Empty(_pushover.CancelledReceipts);
        AlarmPerson lars = run.State.People.Single(person =>
            person.PersonId == "lars"
        );
        Assert.Equal(AlarmSendDoubt.MayBeRinging, lars.Doubt);
    }

    [Theory]
    [InlineData("navin")]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("a_b-1")]
    public void ATagIsPerPersonPerRunAndMadeOfSafeCharactersAndShort(
        string person
    )
    {
        string runId = Guid.NewGuid().ToString("N");

        string tag = TestAlarmService.TagOf(runId, person);

        Assert.Equal($"test-{runId}-{person}", tag);
        Assert.True(tag.Length <= TestAlarmService.MaxTagLength);
        Assert.All(tag, letter =>
            Assert.True(
                char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_'
            )
        );
        Assert.NotEqual(tag, TestAlarmService.TagOf(runId, person + "x"));
        Assert.NotEqual(
            tag,
            TestAlarmService.TagOf(Guid.NewGuid().ToString("N"), person)
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("Navin Pai")]
    [InlineData("navin@example.invalid")]
    [InlineData("a,b")]
    [InlineData("naïve")]
    public void ATagRefusesAnIdWithUnsafeCharacters(string person)
    {
        Assert.Throws<ArgumentException>(() =>
            TestAlarmService.TagOf("run1", person)
        );
    }

    [Fact]
    public void ATagRefusesAnIdThatMakesItTooLong()
    {
        Assert.Throws<ArgumentException>(() =>
            TestAlarmService.TagOf("run1", new string('a', 100))
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AnUnsafePersonIdAnywhereInTheListRingsNobodyAndNamesThePerson(
        int badIdx
    )
    {
        AddThird();
        string badName = _recipients.People[badIdx].DisplayName;
        _recipients.People[badIdx] = _recipients.People[badIdx] with
        {
            PersonId = "Unsafe Id",
        };

        Result<TestAlarmRecord> started = await Service()
            .StartAsync(Owner, CancellationToken.None);

        Assert.True(started.IsFailure);
        Assert.Contains(
            $"the id of {badName} cannot be used as a tag",
            started.Error.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "Unsafe Id",
            started.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(_pushover.Sent);
        Assert.Empty(_pushover.Cancelled);
        Assert.Empty(_pushover.TagsCancelled);
        Assert.DoesNotContain(_pushover.Calls, call =>
            call.StartsWith("send:", StringComparison.Ordinal)
        );
        AbortAudit();
        Assert.True((await StoredRunAsync()).State.IsFinished);
    }

    private async Task<TestAlarmRun> StoredRunAsync() =>
        (await _store.GetAsync(Vessels.Nasha, CancellationToken.None))
            .Value!
            .Record
            .Current!;

    private AuditEntry AbortAudit() =>
        Assert.Single(_audit.Entries, entry =>
            entry.Action == TestAlarmAudit.Result
            && entry.ChangedFields.Any(field =>
                field.StartsWith("outcome: Aborted", StringComparison.Ordinal)
            )
        );

    private async Task AssertAbortedAsync(
        Result<TestAlarmRecord> started,
        string text
    )
    {
        Assert.True(started.IsFailure);
        Assert.Equal(ErrorKind.Conflict, started.Error.Kind);
        Assert.Contains(text, started.Error.Message, StringComparison.Ordinal);
        Assert.Equal(
            [_pushover.ReceiptOf(FakeKeys.Navin)],
            _pushover.Cancelled
        );
        Assert.Single(_pushover.Sent);
        AbortAudit();
        Assert.True((await StoredRunAsync()).State.IsFinished);
    }

    [Fact]
    public async Task AProgressSaveThatThrowsAfterAPhoneRangCancelsItClosesTheRunAuditsAndFailsLoudly()
    {
        ThrowingTestAlarmStore throwing = new(_store);
        throwing.ThrowWrites.Add(2);
        TestAlarmService service = new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            throwing,
            _audit,
            _time,
            _log
        );

        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        await AssertAbortedAsync(
            started,
            "a step failed unexpectedly (InvalidOperationException)"
        );
    }

    [Fact]
    public async Task ARereadThatThrowsAfterTheProgressSaveIsTheSameLoudStop()
    {
        ThrowingTestAlarmStore throwing = new(_store);
        throwing.ThrowGets.Add(3);
        TestAlarmService service = new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            throwing,
            _audit,
            _time,
            _log
        );

        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        await AssertAbortedAsync(
            started,
            "a step failed unexpectedly (InvalidOperationException)"
        );
    }

    [Fact]
    public async Task AReadThatThrowsOnTheRetryAfterAFailedSaveIsTheSameLoudStop()
    {
        FlakyTestAlarmStore flaky = new(_store);
        flaky.FailWrites.Add(2);
        ThrowingTestAlarmStore throwing = new(flaky);
        throwing.ThrowGets.Add(3);
        TestAlarmService service = new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            throwing,
            _audit,
            _time,
            _log
        );

        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        await AssertAbortedAsync(
            started,
            "a step failed unexpectedly (InvalidOperationException)"
        );
    }

    [Fact]
    public async Task AKeyClearThatThrowsAfterAPhoneRangCancelsItAndFailsLoudly()
    {
        _pushover.SendFailsFor[FakeKeys.Shannon] = PushoverErrors.Create(
            PushoverFailureKind.InvalidUserKey,
            "Pushover says the user key is invalid: user key is invalid"
        );
        _recipients.ClearThrows = true;
        TestAlarmService service = new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            _store,
            _audit,
            _time,
            _log
        );

        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        await AssertAbortedAsync(
            started,
            "a step failed unexpectedly (InvalidOperationException)"
        );
    }

    [Fact]
    public async Task ACancellationMidLoopCancelsWhatHasRungClosesTheRunAuditsAndStillCancels()
    {
        FlakyTestAlarmStore flaky = new(_store);
        using CancellationTokenSource client = new();
        flaky.Before[2] = () =>
        {
            client.Cancel();
            return Task.CompletedTask;
        };
        TestAlarmService service = new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            flaky,
            _audit,
            _time,
            _log
        );

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.StartAsync(Owner, client.Token)
        );

        Assert.Equal(
            [_pushover.ReceiptOf(FakeKeys.Navin)],
            _pushover.Cancelled
        );
        Assert.Single(_pushover.Sent);
        AbortAudit();
        Assert.True((await StoredRunAsync()).State.IsFinished);
    }

    [Fact]
    public async Task AnAbortWhoseRecordReadThrowsStillAuditsCancelsAndReturnsTheConflictNotARawException()
    {
        FlakyTestAlarmStore flaky = new(_store);
        flaky.FailWrites.Add(2);
        flaky.FailWrites.Add(3);
        ThrowingTestAlarmStore throwing = new(flaky);
        throwing.ThrowGetsFrom = 4;
        TestAlarmService service = new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            throwing,
            _audit,
            _time,
            _log
        );

        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        Assert.True(started.IsFailure);
        Assert.Contains(
            "stopped because its record could not be saved",
            started.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "The record itself could not be updated",
            started.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            [_pushover.ReceiptOf(FakeKeys.Navin)],
            _pushover.Cancelled
        );
        Assert.Contains(
            "receipts not cancelled: 0",
            AbortAudit().ChangedFields
        );
    }

    [Fact]
    public async Task AnAbortWhoseRecordWriteThrowsStillAuditsCancelsAndReturnsTheConflict()
    {
        ThrowingTestAlarmStore throwing = new(_store);
        throwing.ThrowWritesFrom = 2;
        TestAlarmService service = new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            throwing,
            _audit,
            _time,
            _log
        );

        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        Assert.True(started.IsFailure);
        Assert.Equal(ErrorKind.Conflict, started.Error.Kind);
        Assert.Contains(
            "The record itself could not be updated",
            started.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            [_pushover.ReceiptOf(FakeKeys.Navin)],
            _pushover.Cancelled
        );
        AbortAudit();
    }

    [Fact]
    public async Task AnAbortWhoseAuditFailsStillCancelsEveryPhoneAndThePlainFailureGoesToTheCaller()
    {
        FlakyTestAlarmStore flaky = new(_store);
        flaky.FailWrites.Add(2);
        flaky.FailWrites.Add(3);
        TestAlarmService service = new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            flaky,
            new ThrowingAudit(okCalls: 1),
            _time,
            _log
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.StartAsync(Owner, CancellationToken.None)
        );

        Assert.Equal(
            [_pushover.ReceiptOf(FakeKeys.Navin)],
            _pushover.Cancelled
        );
    }

    [Fact]
    public async Task AnAbortThatCannotCancelOneOfTwoReceiptsSaysSoInTheAuditAndNamesWhoWasNeverRung()
    {
        _pushover.CancelFailsFor.Add("rAAAA1");
        _recipients.Skipped.Add(
            new SkippedRecipient("lars", "Lars", AlertRecipients.NoChannel)
        );
        FlakyTestAlarmStore flaky = new(_store);
        flaky.FailWrites.Add(3);
        flaky.FailWrites.Add(4);
        TestAlarmService service = new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            flaky,
            _audit,
            _time,
            _log
        );

        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        Assert.True(started.IsFailure);
        Assert.Contains(
            "1 receipt(s) could not be cancelled",
            started.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            [_pushover.ReceiptOf(FakeKeys.Shannon)],
            _pushover.Cancelled
        );
        IReadOnlyList<string> fields = AbortAudit().ChangedFields;
        Assert.Contains("receipts not cancelled: 1", fields);
        Assert.Contains("stopped: Navin", fields);
        Assert.Contains("never rung: Lars", fields);
        Assert.DoesNotContain(
            _audit.Entries.SelectMany(entry => entry.ChangedFields),
            field => field.Contains("rAAAA", StringComparison.Ordinal)
        );
        TestAlarmRun stored = await StoredRunAsync();
        Assert.True(stored.State.IsFinished);
        Assert.Equal(["navin"], stored.CancelPendingPersonIds);
    }

    private async Task<TestAlarmService> AbortedWithOneCancelFailedAsync()
    {
        _pushover.CancelFailsFor.Add("rAAAA1");
        FlakyTestAlarmStore flaky = new(_store);
        flaky.FailWrites.Add(3);
        flaky.FailWrites.Add(4);
        TestAlarmService service = new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            flaky,
            _audit,
            _time,
            _log
        );
        Result<TestAlarmRecord> started = await service.StartAsync(
            Owner,
            CancellationToken.None
        );
        Assert.True(started.IsFailure);
        return service;
    }

    [Fact]
    public async Task TheTimerRetriesAFailedCancelNoFasterThanTheLimitAndStopsCleanlyOnceItWorks()
    {
        TestAlarmService service = await AbortedWithOneCancelFailedAsync();
        int cancelCalls() =>
            _pushover.Calls.Count(call => call == "cancel:rAAAA1");

        await service.AdvanceAsync(CancellationToken.None);
        Assert.Equal(1, cancelCalls());
        _time.Advance(TimeSpan.FromSeconds(6));
        await service.AdvanceAsync(CancellationToken.None);
        Assert.Equal(2, cancelCalls());
        Assert.Equal(
            ["navin"],
            (await StoredRunAsync()).CancelPendingPersonIds
        );

        _pushover.CancelFailsFor.Clear();
        _time.Advance(TimeSpan.FromSeconds(6));
        await service.AdvanceAsync(CancellationToken.None);

        Assert.Contains("rAAAA1", _pushover.Cancelled);
        Assert.Empty((await StoredRunAsync()).CancelPendingPersonIds);
        AuditEntry final = Assert.Single(_audit.Entries, entry =>
            entry.ChangedFields.Contains("outcome: Cancel retry finished")
        );
        Assert.Contains("receipts cancelled on retry: 1", final.ChangedFields);
        Assert.Contains(
            "receipts not cancelled before they expired: 0",
            final.ChangedFields
        );
        int calls = _pushover.Calls.Count;
        _time.Advance(TimeSpan.FromMinutes(1));
        await service.AdvanceAsync(CancellationToken.None);
        Assert.Equal(calls, _pushover.Calls.Count);
        Assert.Single(_audit.Entries, entry =>
            entry.ChangedFields.Contains("outcome: Cancel retry finished")
        );
    }

    [Fact]
    public async Task AFailedCancelIsNeverRetriedPastTheReceiptsOwnExpiryAndTheEndIsAuditedOnce()
    {
        TestAlarmService service = await AbortedWithOneCancelFailedAsync();
        int cancelCalls() =>
            _pushover.Calls.Count(call => call == "cancel:rAAAA1");

        _time.Advance(TimeSpan.FromSeconds(6));
        await service.AdvanceAsync(CancellationToken.None);
        Assert.Equal(2, cancelCalls());
        _time.Advance(TimeSpan.FromMinutes(11));
        await service.AdvanceAsync(CancellationToken.None);
        await service.AdvanceAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(1));
        await service.AdvanceAsync(CancellationToken.None);

        Assert.Equal(2, cancelCalls());
        Assert.Empty((await StoredRunAsync()).CancelPendingPersonIds);
        AuditEntry final = Assert.Single(_audit.Entries, entry =>
            entry.ChangedFields.Contains("outcome: Cancel retry finished")
        );
        Assert.Contains(
            "receipts not cancelled before they expired: 1",
            final.ChangedFields
        );
    }

    [Fact]
    public async Task ANewTestWaitsWhileAPhoneMayStillBeRingingFromAnAbortedOne()
    {
        TestAlarmService service = await AbortedWithOneCancelFailedAsync();
        _time.Advance(
            TimeSpan.FromSeconds(TestAlarmLimits.CooldownSeconds + 10)
        );

        Result<TestAlarmRecord> again = await service.StartAsync(
            Owner,
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Busy, again.Error?.Kind);
        Assert.Contains(
            "still be ringing",
            again.Error!.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ALateSendWhoseRetryFoundTheRunFinishedByTheTimerIsCancelled()
    {
        FlakyTestAlarmStore flaky = new(_store);
        flaky.FailWrites.Add(2);
        flaky.Before[2] = async () =>
        {
            StoredTestAlarm stored = (
                await _store.GetAsync(Vessels.Nasha, CancellationToken.None)
            ).Value!;
            TestAlarmState ended = TestAlarmMachine
                .Apply(
                    stored.Record.Current!.State,
                    new AlarmCancel(),
                    _time.GetUtcNow()
                )
                .State;
            await _store.TryWriteAsync(
                Vessels.Nasha,
                stored.Record with
                {
                    Current = stored.Record.Current with { State = ended },
                },
                stored.ETag,
                CancellationToken.None
            );
        };
        TestAlarmService service = new(
            _recipients,
            _pushover,
            _mailer,
            _settings,
            flaky,
            _audit,
            _time,
            _log
        );

        await service.StartAsync(Owner, CancellationToken.None);

        Assert.Contains(
            _pushover.ReceiptOf(FakeKeys.Navin),
            _pushover.Cancelled
        );
    }

    // Throws on every call after the first okCalls.
    private sealed class ThrowingAudit(int okCalls = 0) : IAuditLog
    {
        private int _calls;

        public Task AppendAsync(
            AuditEntry entry,
            CancellationToken cancellationToken
        ) =>
            ++_calls > okCalls
                ? throw new InvalidOperationException("audit store down")
                : Task.CompletedTask;
    }
}
