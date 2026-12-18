/*
 * Module Name
 *
 *      TestAlarmMachineFacts.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 10
 *
 * Abstract
 *
 *      The test alarm state machine: everyone at once, each with their own
 *      receipt; a missed acknowledgement, a duplicate or late event, a clock
 *      that goes back, a value exactly on the threshold, Pushover down, nobody
 *      to ring, a dead key.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;
using NashaLib.Notify;
using Xunit;

namespace NashaLib.Tests;

public sealed class TestAlarmMachineFacts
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

    private static readonly TimeSpan _expire = TimeSpan.FromMinutes(10);

    private static TestAlarmStep Begin(params string[] ids)
    {
        Result<TestAlarmStep> started = TestAlarmMachine.Start(
            "t1",
            [.. ids.Select(id => new AlarmPerson(id, id.ToUpperInvariant()))],
            _t0,
            _expire
        );
        Assert.True(started.IsSuccess, started.Error?.Message);
        return started.Value;
    }

    private static TestAlarmState Apply(
        TestAlarmState state,
        AlarmEvent alarmEvent,
        int seconds
    ) =>
        TestAlarmMachine
            .Apply(state, alarmEvent, _t0.AddSeconds(seconds))
            .State;

    private static AlarmPerson Person(TestAlarmState state, string id) =>
        state.People.Single(person => person.PersonId == id);

    [Fact]
    public void TheTestGoesToEveryoneAtOnceAndNobodyIsAcknowledgedYet()
    {
        TestAlarmStep step = Begin("a", "b", "c");

        Assert.Equal(
            ["a", "b", "c"],
            step.Actions.OfType<SendAction>().Select(action => action.PersonId)
        );
        Assert.All(step.State.People, person =>
            Assert.Equal(AlarmPersonState.Pending, person.State)
        );
        Assert.Equal(TestAlarmOutcome.Running, step.State.Outcome);
        Assert.Equal(_t0 + _expire, step.State.ExpiresAt);
    }

    [Fact]
    public void AnEmptyListIsALoudFailureAndNeverAllAcknowledged()
    {
        Result<TestAlarmStep> started = TestAlarmMachine.Start(
            "t1",
            [],
            _t0,
            _expire
        );

        Assert.True(started.IsFailure);
        Assert.Equal(ErrorKind.Validation, started.Error.Kind);
    }

    [Fact]
    public void ADuplicatePersonOrANoTimeToWaitIsRefused()
    {
        Assert.True(
            TestAlarmMachine
                .Start(
                    "t1",
                    [new AlarmPerson("a", "A"), new AlarmPerson("a", "A")],
                    _t0,
                    _expire
                )
                .IsFailure
        );
        Assert.True(
            TestAlarmMachine
                .Start("t1", [new AlarmPerson("a", "A")], _t0, TimeSpan.Zero)
                .IsFailure
        );
    }

    [Fact]
    public void EveryoneAcknowledgingEndsTheTestAsAllAcknowledgedAndNothingIsCancelled()
    {
        TestAlarmState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), 1);
        state = Apply(state, new AlarmSent("b", "rb"), 2);
        state = Apply(
            state,
            new AlarmPolled("a", true, _t0.AddSeconds(8), false),
            10
        );
        Assert.Equal(TestAlarmOutcome.Running, state.Outcome);

        TestAlarmStep last = TestAlarmMachine.Apply(
            state,
            new AlarmPolled("b", true, _t0.AddSeconds(12), false),
            _t0.AddSeconds(15)
        );

        Assert.Equal(TestAlarmOutcome.AllAcknowledged, last.State.Outcome);
        Assert.Empty(last.Actions);
        Assert.Equal(_t0.AddSeconds(15), last.State.FinishedAt);
    }

    [Fact]
    public void AMissedAcknowledgementEndsAsSomeAcknowledgedAndTheOutstandingReceiptIsCancelled()
    {
        TestAlarmState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), 1);
        state = Apply(state, new AlarmSent("b", "rb"), 2);
        state = Apply(
            state,
            new AlarmPolled("a", true, _t0.AddSeconds(8), false),
            10
        );

        TestAlarmStep ended = TestAlarmMachine.Apply(
            state,
            new AlarmTimeout(),
            _t0 + _expire
        );

        Assert.Equal(TestAlarmOutcome.SomeAcknowledged, ended.State.Outcome);
        Assert.Equal(AlarmPersonState.Expired, Person(ended.State, "b").State);
        Assert.Equal(
            AlarmPersonState.Acknowledged,
            Person(ended.State, "a").State
        );
        CancelReceiptAction cancel = Assert.Single(
            ended.Actions.OfType<CancelReceiptAction>()
        );
        Assert.Equal(("b", "rb"), (cancel.PersonId, cancel.Receipt));
    }

    [Fact]
    public void NobodyAcknowledgingEndsAsNoneAcknowledgedAndEveryReceiptIsCancelled()
    {
        TestAlarmState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), 1);
        state = Apply(state, new AlarmSent("b", "rb"), 2);

        TestAlarmStep ended = TestAlarmMachine.Apply(
            state,
            new AlarmTimeout(),
            _t0 + _expire
        );

        Assert.Equal(TestAlarmOutcome.NoneAcknowledged, ended.State.Outcome);
        Assert.Equal(2, ended.Actions.OfType<CancelReceiptAction>().Count());
    }

    [Fact]
    public void PushoverBeingDownForEveryoneIsDeliveryFailedNotNoneAcknowledged()
    {
        TestAlarmState state = Begin("a", "b").State;
        state = Apply(
            state,
            new AlarmSendFailed("a", "Pushover is not working (HTTP 503)."),
            1
        );
        TestAlarmStep last = TestAlarmMachine.Apply(
            state,
            new AlarmSendFailed("b", "Pushover is not working (HTTP 503)."),
            _t0.AddSeconds(2)
        );

        Assert.Equal(TestAlarmOutcome.DeliveryFailed, last.State.Outcome);
        Assert.All(last.State.People, person =>
            Assert.Equal(AlarmPersonState.Failed, person.State)
        );
        Assert.Contains(
            "503",
            Person(last.State, "a").Failure,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void OneFailedSendAndOneAcknowledgementIsSomeAcknowledgedNotDeliveryFailed()
    {
        TestAlarmState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSendFailed("a", "no"), 1);
        state = Apply(state, new AlarmSent("b", "rb"), 2);

        TestAlarmStep last = TestAlarmMachine.Apply(
            state,
            new AlarmPolled("b", true, null, false),
            _t0.AddSeconds(9)
        );

        Assert.Equal(TestAlarmOutcome.SomeAcknowledged, last.State.Outcome);
    }

    [Fact]
    public void ADeadKeyFailsThatPersonAndIsFlaggedWhileTheOthersGoOn()
    {
        TestAlarmState state = Begin("a", "b").State;
        state = Apply(
            state,
            new AlarmSendFailed(
                "a",
                "Pushover says the user key is invalid",
                KeyInvalid: true
            ),
            1
        );
        state = Apply(state, new AlarmSent("b", "rb"), 2);

        Assert.True(Person(state, "a").KeyInvalid);
        Assert.Equal(AlarmPersonState.Failed, Person(state, "a").State);
        Assert.Equal(AlarmPersonState.Sent, Person(state, "b").State);
        Assert.Equal(TestAlarmOutcome.Running, state.Outcome);
    }

    [Fact]
    public void ATimeoutOneSecondBeforeTheExpiryIsIgnoredAndOneExactlyOnItEndsTheTest()
    {
        TestAlarmState state = Begin("a").State;
        state = Apply(state, new AlarmSent("a", "ra"), 1);

        TestAlarmStep early = TestAlarmMachine.Apply(
            state,
            new AlarmTimeout(),
            _t0 + _expire - TimeSpan.FromSeconds(1)
        );
        TestAlarmStep onIt = TestAlarmMachine.Apply(
            early.State,
            new AlarmTimeout(),
            _t0 + _expire
        );

        Assert.Equal(TestAlarmOutcome.Running, early.State.Outcome);
        Assert.Empty(early.Actions);
        Assert.Equal(TestAlarmOutcome.NoneAcknowledged, onIt.State.Outcome);
    }

    [Fact]
    public void ATimeoutWhileASendIsStillInFlightFailsThatPersonAndALateSendIsCancelled()
    {
        TestAlarmState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), 1);
        TestAlarmStep ended = TestAlarmMachine.Apply(
            state,
            new AlarmTimeout(),
            _t0 + _expire
        );

        Assert.Equal(AlarmPersonState.Failed, Person(ended.State, "b").State);

        TestAlarmStep late = TestAlarmMachine.Apply(
            ended.State,
            new AlarmSent("b", "rb"),
            _t0 + _expire + TimeSpan.FromSeconds(3)
        );

        Assert.Equal(ended.State.Outcome, late.State.Outcome);
        Assert.Equal(AlarmPersonState.Failed, Person(late.State, "b").State);
        Assert.Equal(
            "rb",
            Assert.Single(late.Actions.OfType<CancelReceiptAction>()).Receipt
        );
    }

    [Fact]
    public void ADuplicateSentKeepsTheFirstReceiptAndCancelsADifferentOne()
    {
        TestAlarmState state = Begin("a").State;
        state = Apply(state, new AlarmSent("a", "ra"), 1);

        TestAlarmStep same = TestAlarmMachine.Apply(
            state,
            new AlarmSent("a", "ra"),
            _t0.AddSeconds(2)
        );
        TestAlarmStep other = TestAlarmMachine.Apply(
            same.State,
            new AlarmSent("a", "rx"),
            _t0.AddSeconds(3)
        );

        Assert.Empty(same.Actions);
        Assert.Equal("ra", Person(other.State, "a").Receipt);
        Assert.Equal(
            "rx",
            Assert.Single(other.Actions.OfType<CancelReceiptAction>()).Receipt
        );
    }

    [Fact]
    public void ASentForSomeoneNotInTheTestIsCancelled()
    {
        TestAlarmState state = Begin("a").State;

        TestAlarmStep stray = TestAlarmMachine.Apply(
            state,
            new AlarmSent("zzz", "rz"),
            _t0.AddSeconds(1)
        );

        Assert.Equal(
            "rz",
            Assert.Single(stray.Actions.OfType<CancelReceiptAction>()).Receipt
        );
        Assert.Equal(AlarmPersonState.Pending, Person(stray.State, "a").State);
    }

    [Fact]
    public void AnEmergencyAnswerWithNoReceiptIsAFailedDeliveryNotASilentSend()
    {
        TestAlarmState state = Begin("a").State;

        TestAlarmStep step = TestAlarmMachine.Apply(
            state,
            new AlarmSent("a", null),
            _t0.AddSeconds(1)
        );

        Assert.Equal(AlarmPersonState.Failed, Person(step.State, "a").State);
        Assert.Equal(TestAlarmOutcome.DeliveryFailed, step.State.Outcome);
    }

    [Fact]
    public void ALateOrDuplicatePollNeverUndoesAnAcknowledgementOrChangesAFinishedTest()
    {
        TestAlarmState state = Begin("a").State;
        state = Apply(state, new AlarmSent("a", "ra"), 1);
        state = Apply(
            state,
            new AlarmPolled("a", true, _t0.AddSeconds(5), false),
            6
        );

        TestAlarmStep again = TestAlarmMachine.Apply(
            state,
            new AlarmPolled("a", false, null, true),
            _t0.AddSeconds(20)
        );
        TestAlarmStep timeout = TestAlarmMachine.Apply(
            again.State,
            new AlarmTimeout(),
            _t0 + _expire
        );

        Assert.Equal(
            AlarmPersonState.Acknowledged,
            Person(again.State, "a").State
        );
        Assert.Equal(TestAlarmOutcome.AllAcknowledged, timeout.State.Outcome);
        Assert.Empty(timeout.Actions);
    }

    [Fact]
    public void PushoverSayingTheReceiptExpiredEndsThatPersonWithoutWaitingForOurClock()
    {
        TestAlarmState state = Begin("a").State;
        state = Apply(state, new AlarmSent("a", "ra"), 1);

        TestAlarmStep step = TestAlarmMachine.Apply(
            state,
            new AlarmPolled("a", false, null, true),
            _t0.AddSeconds(30)
        );

        Assert.Equal(AlarmPersonState.Expired, Person(step.State, "a").State);
        Assert.Equal(TestAlarmOutcome.NoneAcknowledged, step.State.Outcome);
    }

    [Fact]
    public void AnAcknowledgementTimeFromPushoverIsKeptInsideTheTest()
    {
        TestAlarmState state = Begin("a").State;
        state = Apply(state, new AlarmSent("a", "ra"), 10);

        TestAlarmStep before = TestAlarmMachine.Apply(
            state,
            new AlarmPolled("a", true, _t0.AddHours(-5), false),
            _t0.AddSeconds(20)
        );

        Assert.Equal(
            _t0.AddSeconds(10),
            Person(before.State, "a").AcknowledgedAt
        );
    }

    [Fact]
    public void AClockJumpBackNeverMovesTimeBackwardsAndNeverReopensATest()
    {
        TestAlarmState state = Begin("a").State;
        state = Apply(state, new AlarmSent("a", "ra"), 100);

        TestAlarmStep back = TestAlarmMachine.Apply(
            state,
            new AlarmPolled("a", false, null, false),
            _t0.AddSeconds(-3600)
        );

        Assert.Equal(_t0.AddSeconds(100), back.State.LastEventAt);
        // A timeout during the jump is ignored (before the expiry by the
        // machine's own time); Pushover's own flag still ends it.
        TestAlarmStep timeout = TestAlarmMachine.Apply(
            back.State,
            new AlarmTimeout(),
            _t0.AddSeconds(-3600)
        );
        Assert.Equal(TestAlarmOutcome.Running, timeout.State.Outcome);
        TestAlarmStep expired = TestAlarmMachine.Apply(
            timeout.State,
            new AlarmPolled("a", false, null, true),
            _t0.AddSeconds(-3600)
        );
        Assert.Equal(TestAlarmOutcome.NoneAcknowledged, expired.State.Outcome);
    }

    [Fact]
    public void PollsAreDueAtMostEveryFiveSecondsAndALastPollInTheFutureCountsAsDue()
    {
        TestAlarmState state = Begin("a").State;
        state = Apply(state, new AlarmSent("a", "ra"), 1);
        state = Apply(state, new AlarmPolled("a", false, null, false), 10);

        Assert.Empty(
            TestAlarmMachine.PollsDue(
                state,
                _t0.AddSeconds(10).AddMilliseconds(4999)
            )
        );
        Assert.Single(TestAlarmMachine.PollsDue(state, _t0.AddSeconds(15)));
        // The clock went back: due, so polling cannot stall behind a LastPollAt
        // that is ahead of now.
        Assert.Single(
            TestAlarmMachine.PollsDue(
                state with
                {
                    LastPollAt = _t0.AddHours(2),
                },
                _t0.AddSeconds(20)
            )
        );
    }

    [Fact]
    public void NothingIsPolledForAPendingPersonOrAFinishedTest()
    {
        TestAlarmState state = Begin("a").State;
        Assert.Empty(TestAlarmMachine.PollsDue(state, _t0.AddSeconds(30)));

        state = Apply(state, new AlarmSent("a", "ra"), 1);
        state = TestAlarmMachine
            .Apply(state, new AlarmTimeout(), _t0 + _expire)
            .State;
        Assert.Empty(TestAlarmMachine.PollsDue(state, _t0 + _expire));
    }

    [Fact]
    public void CancellingStopsTheTestFailsThePendingAndCancelsTheSentReceipts()
    {
        TestAlarmState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), 1);

        TestAlarmStep cancelled = TestAlarmMachine.Apply(
            state,
            new AlarmCancel(),
            _t0.AddSeconds(5)
        );

        Assert.True(cancelled.State.Cancelled);
        Assert.True(cancelled.State.IsFinished);
        Assert.Equal(
            AlarmPersonState.Failed,
            Person(cancelled.State, "b").State
        );
        Assert.Equal(
            "ra",
            Assert
                .Single(cancelled.Actions.OfType<CancelReceiptAction>())
                .Receipt
        );
        Assert.Empty(
            TestAlarmMachine
                .Apply(cancelled.State, new AlarmCancel(), _t0.AddSeconds(6))
                .Actions
        );
    }

    [Fact]
    public void ACancelRetryIsPlannedUntilTheReceiptsOwnExpiryAndGivenUpExactlyOnIt()
    {
        TestAlarmState sent = Apply(
            Begin("a", "b").State,
            new AlarmSent("a", "ra"),
            30
        );
        DateTimeOffset receiptEnds = _t0.AddSeconds(30) + _expire;

        CancelRetryPlan before = TestAlarmMachine.RetryCancels(
            sent,
            ["a"],
            receiptEnds - TimeSpan.FromSeconds(1)
        );
        CancelRetryPlan onTheDot = TestAlarmMachine.RetryCancels(
            sent,
            ["a"],
            receiptEnds
        );

        Assert.Equal("ra", Assert.Single(before.Retry).Receipt);
        Assert.Empty(before.GivenUp);
        Assert.Empty(onTheDot.Retry);
        Assert.Equal(["a"], onTheDot.GivenUp);
    }

    [Fact]
    public void ACancelRetryForSomeoneWithNoReceiptOrNotInTheRunIsGivenUpNotLooped()
    {
        TestAlarmState state = Begin("a").State;

        CancelRetryPlan plan = TestAlarmMachine.RetryCancels(
            state,
            ["a", "ghost", "a"],
            _t0.AddSeconds(5)
        );

        Assert.Empty(plan.Retry);
        Assert.Equal(["a", "ghost"], plan.GivenUp);
    }

    [Fact]
    public void ACancelRetryNeverGoesBackInTimeWhenTheClockJumpsBack()
    {
        TestAlarmState sent = Apply(
            Begin("a").State,
            new AlarmSent("a", "ra"),
            30
        );
        TestAlarmState late = Apply(sent, new AlarmTimeout(), 3600);

        CancelRetryPlan plan = TestAlarmMachine.RetryCancels(late, ["a"], _t0);

        Assert.Equal(["a"], plan.GivenUp);
    }
}
