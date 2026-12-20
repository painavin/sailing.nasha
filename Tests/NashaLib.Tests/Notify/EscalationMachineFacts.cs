/*
 * Module Name
 *
 *      EscalationMachineFacts.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarms.md sections 3 and 7
 *      docs/architecture/notify/alarm-delivery.md section 11
 *
 * Abstract
 *
 *      The escalation for a real alarm: next person on no acknowledgement with
 *      the previous receipt cancelled, an acknowledgement from anyone on the
 *      list stops it (a late one after DeliveryFailed is only recorded), the
 *      deadline runs from the send's start when 'sent' is lost, an unknown
 *      send outcome rings the next person and retries once (attempt 2), every
 *      send in flight is cancelled by tag when the run ends, and DeliveryFailed
 *      emits its action once. The machine is not wired to any alarm source
 *      yet; these facts are its only driver.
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

public sealed class EscalationMachineFacts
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

    private static readonly TimeSpan _escalate = TimeSpan.FromMinutes(10);

    private static readonly EscalationOptions _options = new()
    {
        VesselId = "nasha",
    };

    private static EscalationStep Begin(params string[] ids)
    {
        Result<EscalationStep> started = EscalationMachine.Start(
            ids,
            _escalate,
            _t0,
            _options
        );
        Assert.True(started.IsSuccess, started.Error?.Message);
        return started.Value;
    }

    private static EscalationState Apply(
        EscalationState state,
        AlarmEvent alarmEvent,
        TimeSpan after
    ) => EscalationMachine.Apply(state, alarmEvent, _t0 + after).State;

    [Theory]
    [InlineData(1, 60, 60)]
    [InlineData(10, 60, 600)]
    [InlineData(30, 60, 1800)]
    [InlineData(60, 72, 3600)]
    [InlineData(240, 216, 10_800)]
    public void EmergencyTimingIsRetry60SecondsExpireTheEscalationTimeNeverAboveThreeHoursAndUnderFiftyRepeats(
        int minutes,
        int retrySeconds,
        int expireSeconds
    )
    {
        EmergencyTiming timing = EmergencyTiming.For(
            TimeSpan.FromMinutes(minutes)
        );

        Assert.Equal(TimeSpan.FromSeconds(retrySeconds), timing.Retry);
        Assert.Equal(TimeSpan.FromSeconds(expireSeconds), timing.Expire);
        Assert.True(
            timing.Expire.TotalSeconds / timing.Retry.TotalSeconds
                <= PushoverLimits.MaxRepeats
        );
        Assert.True(
            timing.Expire
                <= TimeSpan.FromSeconds(PushoverLimits.MaxExpireSeconds)
        );
        Assert.True(
            timing.Retry >= TimeSpan.FromSeconds(PushoverLimits.MinRetrySeconds)
        );
    }

    [Fact]
    public void ANoTimeToWaitIsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            EmergencyTiming.For(TimeSpan.Zero)
        );

    [Fact]
    public void StartSendsToTheFirstPersonOnlyAndNobodyOrNoTimeIsRefused()
    {
        EscalationStep step = Begin("a", "b");

        Assert.Equal(
            "a",
            Assert.Single(step.Actions.OfType<SendAction>()).PersonId
        );
        Assert.True(
            EscalationMachine.Start([], _escalate, _t0, _options).IsFailure
        );
        Assert.True(
            EscalationMachine
                .Start(["a"], TimeSpan.Zero, _t0, _options)
                .IsFailure
        );
    }

    [Fact]
    public void NoAcknowledgementGoesToTheNextPersonAndCancelsThePreviousReceipt()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.FromSeconds(1));

        EscalationStep step = EscalationMachine.Apply(
            state,
            new AlarmTimeout(),
            _t0 + TimeSpan.FromSeconds(1) + _escalate
        );

        Assert.Equal(1, step.State.Current);
        Assert.Equal(
            "ra",
            Assert.Single(step.Actions.OfType<CancelReceiptAction>()).Receipt
        );
        Assert.Equal(
            "b",
            Assert.Single(step.Actions.OfType<SendAction>()).PersonId
        );
        Assert.Null(step.State.Receipt);
    }

    [Fact]
    public void ATimeoutOneSecondBeforeTheEscalationTimeDoesNothingAndOneExactlyOnItEscalates()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.Zero);

        EscalationStep early = EscalationMachine.Apply(
            state,
            new AlarmTimeout(),
            _t0 + _escalate - TimeSpan.FromSeconds(1)
        );
        EscalationStep onIt = EscalationMachine.Apply(
            early.State,
            new AlarmTimeout(),
            _t0 + _escalate
        );

        Assert.Empty(early.Actions);
        Assert.Equal(0, early.State.Current);
        Assert.Equal(1, onIt.State.Current);
    }

    [Fact]
    public void AnAcknowledgementStopsTheEscalationAndALateTimeoutDoesNothing()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.Zero);
        state = Apply(
            state,
            new AlarmPolled("a", true, _t0, false),
            TimeSpan.FromSeconds(30)
        );

        EscalationStep late = EscalationMachine.Apply(
            state,
            new AlarmTimeout(),
            _t0 + _escalate + TimeSpan.FromMinutes(5)
        );

        Assert.Equal(EscalationOutcome.Acknowledged, late.State.Outcome);
        Assert.Equal("a", late.State.AcknowledgedPersonId);
        Assert.Empty(late.Actions);
    }

    [Fact]
    public void WhenTheListIsExhaustedTheResultIsDeliveryFailedAndTheLastReceiptIsCancelled()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.Zero);
        state = EscalationMachine
            .Apply(state, new AlarmTimeout(), _t0 + _escalate)
            .State;
        state = Apply(
            state,
            new AlarmSent("b", "rb"),
            _escalate + TimeSpan.FromSeconds(1)
        );

        EscalationStep step = EscalationMachine.Apply(
            state,
            new AlarmTimeout(),
            _t0 + _escalate + _escalate + TimeSpan.FromSeconds(1)
        );

        Assert.Equal(EscalationOutcome.DeliveryFailed, step.State.Outcome);
        Assert.Equal(
            "rb",
            Assert.Single(step.Actions.OfType<CancelReceiptAction>()).Receipt
        );
        Assert.Empty(step.Actions.OfType<SendAction>());
    }

    [Fact]
    public void AFailedSendEscalatesAtOnceAndAFailedLastSendIsDeliveryFailed()
    {
        EscalationState state = Begin("a", "b").State;

        EscalationStep first = EscalationMachine.Apply(
            state,
            new AlarmSendFailed("a", "down"),
            _t0.AddSeconds(1)
        );
        EscalationStep second = EscalationMachine.Apply(
            first.State,
            new AlarmSendFailed("b", "down"),
            _t0.AddSeconds(2)
        );

        Assert.Equal(
            "b",
            Assert.Single(first.Actions.OfType<SendAction>()).PersonId
        );
        Assert.Equal(EscalationOutcome.DeliveryFailed, second.State.Outcome);
    }

    [Fact]
    public void PushoverSayingTheReceiptExpiredEscalatesWithoutWaitingForOurClock()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.Zero);

        EscalationStep step = EscalationMachine.Apply(
            state,
            new AlarmPolled("a", false, null, true),
            _t0.AddSeconds(30)
        );

        Assert.Equal(1, step.State.Current);
    }

    [Fact]
    public void ALateOrDuplicateSendIsCancelledAndChangesNothing()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.Zero);

        EscalationStep duplicate = EscalationMachine.Apply(
            state,
            new AlarmSent("a", "ra"),
            _t0.AddSeconds(2)
        );
        EscalationStep other = EscalationMachine.Apply(
            state,
            new AlarmSent("a", "rx"),
            _t0.AddSeconds(2)
        );
        EscalationStep wrongPerson = EscalationMachine.Apply(
            state,
            new AlarmSent("b", "rb"),
            _t0.AddSeconds(2)
        );

        Assert.Empty(duplicate.Actions);
        Assert.Equal(
            "rx",
            Assert.Single(other.Actions.OfType<CancelReceiptAction>()).Receipt
        );
        Assert.Equal(
            "rb",
            Assert
                .Single(wrongPerson.Actions.OfType<CancelReceiptAction>())
                .Receipt
        );
        Assert.Equal("ra", wrongPerson.State.Receipt);
    }

    [Fact]
    public void AReceiptlessSendCountsAsAFailedDeliveryAndGoesOn()
    {
        EscalationState state = Begin("a", "b").State;

        EscalationStep step = EscalationMachine.Apply(
            state,
            new AlarmSent("a", null),
            _t0.AddSeconds(1)
        );

        Assert.Equal(
            "b",
            Assert.Single(step.Actions.OfType<SendAction>()).PersonId
        );
    }

    [Fact]
    public void AClockJumpBackNeverMakesATimeoutEarlyOrMovesTimeBackwards()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.FromMinutes(5));

        EscalationStep back = EscalationMachine.Apply(
            state,
            new AlarmTimeout(),
            _t0.AddHours(-2)
        );

        Assert.Empty(back.Actions);
        Assert.Equal(_t0.AddMinutes(5), back.State.LastEventAt);
    }

    [Fact]
    public void CancellingStopsItAndCancelsTheOutstandingReceipt()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.Zero);

        EscalationStep step = EscalationMachine.Apply(
            state,
            new AlarmCancel(),
            _t0.AddSeconds(5)
        );

        Assert.Equal(EscalationOutcome.Cancelled, step.State.Outcome);
        Assert.Equal(
            "ra",
            Assert.Single(step.Actions.OfType<CancelReceiptAction>()).Receipt
        );
    }

    private static AlarmPolled Ack(string personId) =>
        new(personId, true, _t0, false);

    private static EscalationStep Step(
        EscalationState state,
        AlarmEvent alarmEvent,
        TimeSpan after
    ) => EscalationMachine.Apply(state, alarmEvent, _t0 + after);

    // a, b, c with a sent (ra) and escalated to b, b sent (rb).
    private static EscalationState ThirdRingingSecond()
    {
        EscalationState state = Begin("a", "b", "c").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.Zero);
        state = Apply(state, new AlarmTimeout(), _escalate);
        return Apply(
            state,
            new AlarmSent("b", "rb"),
            _escalate + TimeSpan.FromSeconds(1)
        );
    }

    [Fact]
    public void AnAcknowledgementFromAnEarlierPersonAfterEscalatingPastThemStopsTheAlarm()
    {
        EscalationState state = ThirdRingingSecond();

        EscalationStep step = Step(
            state,
            Ack("a"),
            _escalate + TimeSpan.FromSeconds(5)
        );

        Assert.Equal(EscalationOutcome.Acknowledged, step.State.Outcome);
        Assert.Equal("a", step.State.AcknowledgedPersonId);
        Assert.Equal(
            "rb",
            Assert.Single(step.Actions.OfType<CancelReceiptAction>()).Receipt
        );
        Assert.Empty(step.Actions.OfType<SendAction>());
    }

    [Fact]
    public void AnAcknowledgementFromTheCurrentPersonCancelsNothingOfTheirOwn()
    {
        EscalationState state = ThirdRingingSecond();

        EscalationStep step = Step(
            state,
            Ack("b"),
            _escalate + TimeSpan.FromSeconds(5)
        );

        Assert.Equal("b", step.State.AcknowledgedPersonId);
        Assert.Empty(step.Actions);
    }

    [Fact]
    public void ADuplicateAcknowledgementChangesNothingAndANonAcknowledgedPollOfAnEarlierPersonIsIgnored()
    {
        EscalationState state = ThirdRingingSecond();
        EscalationStep ignored = Step(
            state,
            new AlarmPolled("a", false, null, true),
            _escalate + TimeSpan.FromSeconds(2)
        );
        EscalationStep first = Step(
            ignored.State,
            Ack("b"),
            _escalate + TimeSpan.FromSeconds(5)
        );

        EscalationStep again = Step(
            first.State,
            Ack("a"),
            _escalate + TimeSpan.FromSeconds(6)
        );

        Assert.Empty(ignored.Actions);
        Assert.Equal(1, ignored.State.Current);
        Assert.Empty(again.Actions);
        Assert.Equal("b", again.State.AcknowledgedPersonId);
    }

    [Fact]
    public void AnAcknowledgementFromAnUnknownIdOrAPersonNotYetRungNeverStopsTheAlarm()
    {
        EscalationState state = ThirdRingingSecond();

        EscalationStep stranger = Step(
            state,
            Ack("zz"),
            _escalate + TimeSpan.FromSeconds(5)
        );
        EscalationStep notYet = Step(
            state,
            Ack("c"),
            _escalate + TimeSpan.FromSeconds(5)
        );

        Assert.Equal(EscalationOutcome.InProgress, stranger.State.Outcome);
        Assert.Equal(EscalationOutcome.InProgress, notYet.State.Outcome);
        Assert.Empty(stranger.Actions);
        Assert.Empty(notYet.Actions);
    }

    [Fact]
    public void AnAcknowledgementAfterDeliveryFailedIsRecordedOnceAndNeverReopensTheRun()
    {
        EscalationState state = Begin("a").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.Zero);
        EscalationStep failed = Step(state, new AlarmTimeout(), _escalate);

        EscalationStep late = Step(
            failed.State,
            Ack("a"),
            _escalate + TimeSpan.FromMinutes(1)
        );
        EscalationStep again = Step(
            late.State,
            Ack("a"),
            _escalate + TimeSpan.FromMinutes(2)
        );
        EscalationStep stranger = Step(
            failed.State,
            Ack("zz"),
            _escalate + TimeSpan.FromMinutes(1)
        );

        Assert.Equal(EscalationOutcome.DeliveryFailed, late.State.Outcome);
        Assert.Equal("a", late.State.LateAcknowledgedPersonId);
        Assert.Null(late.State.AcknowledgedPersonId);
        Assert.Equal(
            "a",
            Assert
                .Single(late.Actions.OfType<RecordLateAcknowledgementAction>())
                .PersonId
        );
        Assert.Empty(late.Actions.OfType<SendAction>());
        Assert.Empty(again.Actions);
        Assert.Empty(stranger.Actions);
    }

    [Fact]
    public void AcknowledgingWhileAnInDoubtPersonIsRungAgainCancelsEveryOpenReceipt()
    {
        EscalationState state = Begin("a", "b", "c").State;
        state = Apply(
            state,
            new AlarmSendUnknown("a"),
            TimeSpan.FromSeconds(1)
        );
        state = Apply(state, new AlarmSent("b", "rb"), TimeSpan.FromSeconds(2));
        state = Apply(
            state,
            new AlarmSent("a", "ra2", 2),
            TimeSpan.FromSeconds(3)
        );

        EscalationStep step = Step(state, Ack("c"), TimeSpan.FromSeconds(4));
        EscalationStep byRetry = Step(state, Ack("a"), TimeSpan.FromSeconds(4));

        // c was never rung, so nobody can answer for c.
        Assert.Equal(EscalationOutcome.InProgress, step.State.Outcome);
        Assert.Equal(EscalationOutcome.Acknowledged, byRetry.State.Outcome);
        Assert.Equal(
            ["rb"],
            byRetry.Actions.OfType<CancelReceiptAction>().Select(c => c.Receipt)
        );

        EscalationStep byCurrent = Step(
            state,
            Ack("b"),
            TimeSpan.FromSeconds(4)
        );
        Assert.Equal(
            ["ra2"],
            byCurrent
                .Actions.OfType<CancelReceiptAction>()
                .Select(c => c.Receipt)
        );
    }

    [Fact]
    public void ALostSentEventStillEscalatesAtTheDeadlineFromTheSendStart()
    {
        EscalationState state = Begin("a", "b").State;

        EscalationStep early = Step(
            state,
            new AlarmTimeout(),
            _escalate - TimeSpan.FromMilliseconds(1)
        );
        EscalationStep onIt = Step(early.State, new AlarmTimeout(), _escalate);

        Assert.Null(state.SentAt);
        Assert.Empty(early.Actions);
        Assert.Equal(0, early.State.Current);
        Assert.Equal(1, onIt.State.Current);
        Assert.Equal(
            "a",
            Assert.Single(onIt.Actions.OfType<CancelByTagAction>()).PersonId
        );
        Assert.Equal(
            "b",
            Assert.Single(onIt.Actions.OfType<SendAction>()).PersonId
        );
    }

    [Fact]
    public void ALostSentEventForTheLastPersonEndsAsDeliveryFailedWithItsAction()
    {
        EscalationState state = Begin("a").State;

        EscalationStep step = Step(state, new AlarmTimeout(), _escalate);

        Assert.Equal(EscalationOutcome.DeliveryFailed, step.State.Outcome);
        Assert.Single(step.Actions.OfType<RaiseDeliveryFailureAction>());
    }

    [Fact]
    public void ALateSentAfterTheLostSentTimeoutIsCancelledAndADuplicateSentChangesNothing()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmTimeout(), _escalate);

        EscalationStep late = Step(
            state,
            new AlarmSent("a", "ra"),
            _escalate + TimeSpan.FromSeconds(1)
        );
        EscalationStep sent = Step(
            late.State,
            new AlarmSent("b", "rb"),
            _escalate + TimeSpan.FromSeconds(2)
        );
        EscalationStep duplicate = Step(
            sent.State,
            new AlarmSent("b", "rb"),
            _escalate + TimeSpan.FromSeconds(3)
        );

        Assert.Equal(
            "ra",
            Assert.Single(late.Actions.OfType<CancelReceiptAction>()).Receipt
        );
        Assert.Equal(1, late.State.Current);
        Assert.Equal("rb", sent.State.Receipt);
        Assert.Empty(duplicate.Actions);
    }

    [Fact]
    public void TheDeadlineAfterAReceiptRunsFromTheReceiptNotTheSendStart()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.FromMinutes(4));

        EscalationStep early = Step(state, new AlarmTimeout(), _escalate);
        EscalationStep onIt = Step(
            early.State,
            new AlarmTimeout(),
            TimeSpan.FromMinutes(4) + _escalate
        );

        Assert.Equal(0, early.State.Current);
        Assert.Equal(1, onIt.State.Current);
    }

    [Fact]
    public void AClockJumpForwardEscalatesOnceAndAJumpBackAfterwardsDoesNotUndoIt()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.Zero);

        EscalationStep forward = Step(
            state,
            new AlarmTimeout(),
            TimeSpan.FromDays(3)
        );
        EscalationStep back = Step(
            forward.State,
            new AlarmTimeout(),
            TimeSpan.FromDays(-3)
        );

        Assert.Equal(1, forward.State.Current);
        Assert.Equal(1, back.State.Current);
        Assert.Empty(back.Actions);
        Assert.Equal(_t0.AddDays(3), back.State.LastEventAt);
    }

    [Fact]
    public void ASendFailedTwiceForTheSamePersonEscalatesOnlyOnce()
    {
        EscalationState state = Begin("a", "b", "c").State;

        EscalationStep first = Step(
            state,
            new AlarmSendFailed("a", "down"),
            TimeSpan.FromSeconds(1)
        );
        EscalationStep second = Step(
            first.State,
            new AlarmSendFailed("a", "down"),
            TimeSpan.FromSeconds(2)
        );

        Assert.Equal(1, first.State.Current);
        Assert.Equal(1, second.State.Current);
        Assert.Empty(second.Actions);
    }

    [Fact]
    public void AnUnknownOutcomeForTheFirstPersonRingsTheNextAtOnceAndRetriesTheFirstOnce()
    {
        EscalationState state = Begin("a", "b", "c").State;

        EscalationStep step = Step(
            state,
            new AlarmSendUnknown("a"),
            TimeSpan.FromSeconds(1)
        );

        Assert.Equal(
            "a",
            Assert.Single(step.Actions.OfType<CancelByTagAction>()).PersonId
        );
        Assert.Equal(
            ["b", "a"],
            step.Actions.OfType<SendAction>().Select(s => s.PersonId)
        );
        Assert.IsType<CancelByTagAction>(step.Actions[0]);
        Assert.Equal(1, step.State.Current);
        Assert.Equal(["a"], step.State.RetriedPersonIds);
    }

    [Fact]
    public void TheRetryFailingAgainRingsNobodyElseAndDoesNotLoop()
    {
        EscalationState state = Begin("a", "b", "c").State;
        state = Apply(
            state,
            new AlarmSendUnknown("a"),
            TimeSpan.FromSeconds(1)
        );
        state = Apply(state, new AlarmSent("b", "rb"), TimeSpan.FromSeconds(2));

        EscalationStep again = Step(
            state,
            new AlarmSendUnknown("a", 2),
            TimeSpan.FromSeconds(3)
        );
        EscalationStep repeat = Step(
            again.State,
            new AlarmSendUnknown("a"),
            TimeSpan.FromSeconds(4)
        );

        Assert.Empty(again.Actions.OfType<SendAction>());
        Assert.Equal(1, again.State.Current);
        Assert.Empty(again.State.Retries);
        Assert.Equal("rb", again.State.Receipt);
        Assert.Equal(
            "a",
            Assert.Single(repeat.Actions.OfType<CancelByTagAction>()).PersonId
        );
        Assert.Empty(repeat.Actions.OfType<SendAction>());
    }

    [Fact]
    public void AnUnknownOutcomeForAMiddlePersonRingsTheNextAndRetriesTheMiddleOnce()
    {
        EscalationState state = Begin("a", "b", "c").State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.Zero);
        state = Apply(state, new AlarmTimeout(), _escalate);

        EscalationStep step = Step(
            state,
            new AlarmSendUnknown("b"),
            _escalate + TimeSpan.FromSeconds(1)
        );

        Assert.Equal(2, step.State.Current);
        Assert.Equal(
            ["c", "b"],
            step.Actions.OfType<SendAction>().Select(s => s.PersonId)
        );
        Assert.Equal(
            "b",
            Assert.Single(step.Actions.OfType<CancelByTagAction>()).PersonId
        );
    }

    [Fact]
    public void AnUnknownOutcomeForTheLastPersonRetriesThemOnceThenFailsDelivery()
    {
        EscalationState state = Begin("a").State;

        EscalationStep retry = Step(
            state,
            new AlarmSendUnknown("a"),
            TimeSpan.FromSeconds(1)
        );
        EscalationStep failed = Step(
            retry.State,
            new AlarmSendUnknown("a", 2),
            TimeSpan.FromSeconds(2)
        );

        Assert.Equal(
            "a",
            Assert.Single(retry.Actions.OfType<SendAction>()).PersonId
        );
        Assert.Equal(EscalationOutcome.InProgress, retry.State.Outcome);
        Assert.Equal(EscalationOutcome.DeliveryFailed, failed.State.Outcome);
        Assert.Empty(failed.Actions.OfType<SendAction>());
        Assert.Single(failed.Actions.OfType<RaiseDeliveryFailureAction>());
    }

    [Fact]
    public void ARetryThatRingsButIsNeverAnsweredIsCancelledAtItsOwnDeadlineWithoutEscalatingFurther()
    {
        EscalationState state = Begin("a", "b", "c").State;
        state = Apply(
            state,
            new AlarmSendUnknown("a"),
            TimeSpan.FromSeconds(1)
        );
        state = Apply(
            state,
            new AlarmSent("a", "ra2", 2),
            TimeSpan.FromSeconds(2)
        );
        state = Apply(state, new AlarmSent("b", "rb"), TimeSpan.FromSeconds(3));

        EscalationStep step = Step(
            state,
            new AlarmTimeout(),
            TimeSpan.FromSeconds(2) + _escalate
        );

        Assert.Equal(
            "ra2",
            step.Actions.OfType<CancelReceiptAction>().First().Receipt
        );
        Assert.Empty(step.State.Retries);
    }

    [Fact]
    public void DeliveryFailedEmitsItsActionOnceWithTheVesselAndEveryoneTried()
    {
        Result<EscalationStep> started = EscalationMachine.Start(
            ["a", "b"],
            _escalate,
            _t0,
            new EscalationOptions { VesselId = "nasha" }
        );
        EscalationState state = started.Value.State;
        state = Apply(state, new AlarmSent("a", "ra"), TimeSpan.Zero);
        state = Apply(state, new AlarmTimeout(), _escalate);
        state = Apply(
            state,
            new AlarmSent("b", "rb"),
            _escalate + TimeSpan.FromSeconds(1)
        );

        EscalationStep failed = Step(
            state,
            new AlarmTimeout(),
            _escalate + _escalate + TimeSpan.FromSeconds(1)
        );
        EscalationStep repeat = Step(
            failed.State,
            new AlarmTimeout(),
            _escalate + _escalate + TimeSpan.FromSeconds(9)
        );

        RaiseDeliveryFailureAction raise = Assert.Single(
            failed.Actions.OfType<RaiseDeliveryFailureAction>()
        );
        Assert.Equal("nasha", raise.VesselId);
        Assert.Equal(["a", "b"], raise.PeopleTried);
        Assert.Empty(repeat.Actions);
    }

    private static TimeSpan Sec(int seconds) => TimeSpan.FromSeconds(seconds);

    private static TimeSpan Min(int minutes) => TimeSpan.FromMinutes(minutes);

    [Fact]
    public void AnAcknowledgementWhileASendIsInFlightCancelsItByTag()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSent("a", "ra"), Sec(1));
        state = Apply(state, new AlarmTimeout(), _escalate + Sec(1));

        EscalationStep step = Step(state, Ack("a"), _escalate + Sec(5));

        Assert.Equal(
            ["b"],
            step.Actions.OfType<CancelByTagAction>().Select(c => c.PersonId)
        );
        Assert.Empty(step.Actions.OfType<SendAction>());
    }

    [Fact]
    public void ACancelOrDeliveryFailedWhileSendsAreInFlightCancelsEachByTag()
    {
        EscalationState state = Begin("a", "b", "c").State;
        state = Apply(state, new AlarmSendUnknown("a"), Sec(1));

        EscalationStep cancelled = Step(state, new AlarmCancel(), Sec(2));

        // c is not rung yet; b and the retry of a are in flight.
        Assert.Equal(
            ["b", "a"],
            cancelled
                .Actions.OfType<CancelByTagAction>()
                .Select(c => c.PersonId)
        );
        EscalationState last = Begin("a").State;
        EscalationStep failed = Step(last, new AlarmTimeout(), _escalate);
        Assert.Equal(
            "a",
            Assert.Single(failed.Actions.OfType<CancelByTagAction>()).PersonId
        );
        Assert.Single(failed.Actions.OfType<RaiseDeliveryFailureAction>());
    }

    [Fact]
    public void ALateUnknownOutcomeAfterTheRunEndedOrForAPersonPastIsCancelledByTag()
    {
        EscalationState state = ThirdRingingSecond();
        EscalationStep past = Step(
            state,
            new AlarmSendUnknown("a"),
            _escalate + Sec(5)
        );
        EscalationStep live = Step(
            state,
            new AlarmSendUnknown("b"),
            _escalate + Sec(5)
        );
        EscalationStep stranger = Step(
            state,
            new AlarmSendUnknown("zz"),
            _escalate + Sec(5)
        );
        EscalationState done = Step(state, Ack("b"), _escalate + Sec(6)).State;
        EscalationStep afterEnd = Step(
            done,
            new AlarmSendUnknown("c"),
            _escalate + Sec(7)
        );

        Assert.Equal(
            "a",
            Assert.Single(past.Actions.OfType<CancelByTagAction>()).PersonId
        );
        Assert.Equal(1, past.State.Current);
        // b holds a live receipt: a cancel by tag would silence it.
        Assert.Empty(live.Actions);
        Assert.Empty(stranger.Actions);
        Assert.Equal(
            "c",
            Assert.Single(afterEnd.Actions.OfType<CancelByTagAction>()).PersonId
        );
    }

    [Fact]
    public void ALateSentAfterTheRunEndedStillCancelsItsReceipt()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmCancel(), Sec(1));

        EscalationStep step = Step(state, new AlarmSent("a", "late"), Sec(2));

        Assert.Equal(
            "late",
            Assert.Single(step.Actions.OfType<CancelReceiptAction>()).Receipt
        );
    }

    [Fact]
    public void AListWithAPersonTwiceIsRefused()
    {
        Result<EscalationStep> twice = EscalationMachine.Start(
            ["a", "b", "a"],
            _escalate,
            _t0,
            _options
        );

        Assert.True(twice.IsFailure);
        Assert.True(
            EscalationMachine.Start([], _escalate, _t0, _options).IsFailure
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public void AnAlarmWithoutAVesselIdIsRefused(string? vesselId)
    {
        Result<EscalationStep> started = EscalationMachine.Start(
            ["a"],
            _escalate,
            _t0,
            new EscalationOptions { VesselId = vesselId! }
        );

        Assert.True(started.IsFailure);
        Assert.True(
            EscalationMachine.Start(["a"], _escalate, _t0, null!).IsFailure
        );
    }

    [Fact]
    public void AForwardClockJumpThenACorrectionBackDelaysTheNextEscalationUntilRealTimeCatchesUp()
    {
        // Deliberate: time never runs backwards inside a run, so a bad forward
        // jump escalates early and the next person's deadline is measured from
        // it. The driver must feed a trusted, monotonic clock (alarms.md).
        EscalationState state = Begin("a", "b", "c").State;
        state = Apply(state, new AlarmSent("a", "ra"), Sec(1));
        EscalationStep jumped = Step(
            state,
            new AlarmTimeout(),
            TimeSpan.FromDays(3)
        );
        EscalationState moved = Apply(
            jumped.State,
            new AlarmSent("b", "rb"),
            TimeSpan.FromDays(3) + Sec(1)
        );

        EscalationStep realTime = Step(moved, new AlarmTimeout(), Min(30));

        Assert.Equal(1, jumped.State.Current);
        Assert.Equal(1, realTime.State.Current);
        Assert.Empty(realTime.Actions);
    }

    [Fact]
    public void TheLastPersonsInPlaceRetryCancelsByTagBeforeItSends()
    {
        EscalationStep step = Step(
            Begin("a").State,
            new AlarmSendUnknown("a"),
            Sec(1)
        );

        Assert.IsType<CancelByTagAction>(step.Actions[0]);
        Assert.Equal(new SendAction("a", 2), step.Actions[1]);
        Assert.Equal(2, step.Actions.Count);
    }

    [Fact]
    public void AttemptNumbersTellTheFirstSendFromTheRetryAndALateFirstSentIsNotTheRetrysReceipt()
    {
        EscalationState state = Begin("a", "b", "c").State;
        EscalationStep unknown = Step(state, new AlarmSendUnknown("a"), Sec(1));

        EscalationStep late = Step(
            unknown.State,
            new AlarmSent("a", "first", 1),
            Sec(2)
        );
        EscalationStep retry = Step(
            late.State,
            new AlarmSent("a", "second", 2),
            Sec(3)
        );

        Assert.Equal(
            [new SendAction("b", 1), new SendAction("a", 2)],
            unknown.Actions.OfType<SendAction>()
        );
        Assert.Equal(
            "first",
            Assert.Single(late.Actions.OfType<CancelReceiptAction>()).Receipt
        );
        Assert.Null(Assert.Single(late.State.Retries).Receipt);
        Assert.Equal("second", Assert.Single(retry.State.Retries).Receipt);
    }

    [Fact]
    public void ALateFirstAttemptSentForTheLastPersonDuringTheirRetryIsCancelled()
    {
        EscalationState state = Begin("a").State;
        state = Apply(state, new AlarmSendUnknown("a"), Sec(1));

        EscalationStep late = Step(
            state,
            new AlarmSent("a", "first", 1),
            Sec(2)
        );
        EscalationStep retry = Step(
            late.State,
            new AlarmSent("a", "second", 2),
            Sec(3)
        );

        Assert.Equal(
            "first",
            Assert.Single(late.Actions.OfType<CancelReceiptAction>()).Receipt
        );
        Assert.Null(late.State.Receipt);
        Assert.Equal("second", retry.State.Receipt);
        Assert.Equal(2, retry.State.CurrentAttempt);
    }

    [Fact]
    public void AStaleFirstAttemptFailureOrUnknownDoesNotTouchTheRetryInFlight()
    {
        EscalationState state = Begin("a").State;
        state = Apply(state, new AlarmSendUnknown("a"), Sec(1));

        EscalationStep failed = Step(
            state,
            new AlarmSendFailed("a", "x", Attempt: 1),
            Sec(2)
        );
        EscalationStep unknown = Step(
            failed.State,
            new AlarmSendUnknown("a", 1),
            Sec(3)
        );

        Assert.Empty(failed.Actions);
        Assert.Empty(unknown.Actions);
        Assert.Equal(EscalationOutcome.InProgress, unknown.State.Outcome);
    }

    [Fact]
    public void TheDriverGetsItsNextDeadlineFromTheState()
    {
        EscalationState state = Begin("a", "b", "c").State;
        Assert.Equal(_t0 + _escalate, state.NextDeadline);

        state = Apply(state, new AlarmSendUnknown("a"), Min(1));
        state = Apply(state, new AlarmSent("b", "rb"), Min(5));
        Assert.Equal(_t0 + Min(11), state.NextDeadline);

        state = Apply(state, new AlarmSent("a", "ra2", 2), Min(6));
        Assert.Equal(_t0 + Min(15), state.NextDeadline);

        state = Apply(state, new AlarmCancel(), Min(7));
        Assert.Null(state.NextDeadline);
    }

    [Fact]
    public void EveryReceiptIsKeptForPollingEvenAfterThePersonIsEscalatedPast()
    {
        EscalationState state = ThirdRingingSecond();

        Assert.Equal(
            ["ra", "rb"],
            state.Receipts.Select(receipt => receipt.Receipt)
        );
        Assert.Equal("a", state.Receipts[0].PersonId);
        Assert.Equal(1, state.Receipts[0].Attempt);
    }

    [Fact]
    public void ASendFailedAfterDeliveryFailedRaisesNothingAndNeverARepeatedAction()
    {
        EscalationState state = Begin("a").State;
        EscalationStep failed = Step(state, new AlarmTimeout(), _escalate);

        EscalationStep again = Step(
            failed.State,
            new AlarmSendFailed("a", "x"),
            _escalate + Sec(1)
        );
        EscalationStep timeout = Step(
            again.State,
            new AlarmTimeout(),
            _escalate + Min(30)
        );

        Assert.Empty(again.Actions);
        Assert.Empty(timeout.Actions);
        Assert.Equal(EscalationOutcome.DeliveryFailed, timeout.State.Outcome);
    }

    [Fact]
    public void DeliveryFailedWithARetryReceiptStillOpenCancelsIt()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSendUnknown("a"), Sec(1));
        state = Apply(state, new AlarmSent("b", "rb"), Sec(2));
        state = Apply(state, new AlarmSent("a", "ra2", 2), Min(8));

        EscalationStep step = Step(
            state,
            new AlarmTimeout(),
            Sec(2) + _escalate
        );

        Assert.Equal(EscalationOutcome.DeliveryFailed, step.State.Outcome);
        Assert.Equal(
            ["rb", "ra2"],
            step.Actions.OfType<CancelReceiptAction>().Select(c => c.Receipt)
        );
        Assert.Single(step.Actions.OfType<RaiseDeliveryFailureAction>());
    }

    [Fact]
    public void ASecondPersonWhoseSentIsAlsoLostHasTheirDeadlineFromTheirOwnSendStart()
    {
        EscalationState state = Begin("a", "b", "c").State;
        state = Apply(state, new AlarmTimeout(), _escalate);

        EscalationStep early = Step(
            state,
            new AlarmTimeout(),
            _escalate + _escalate - TimeSpan.FromMilliseconds(1)
        );
        EscalationStep onIt = Step(
            early.State,
            new AlarmTimeout(),
            _escalate + _escalate
        );

        Assert.Equal(_t0 + _escalate, state.SendStartedAt);
        Assert.Equal(1, early.State.Current);
        Assert.Equal(2, onIt.State.Current);
    }

    [Fact]
    public void ARetrysDeadlineRunsFromItsStartWithoutAReceiptAndItIsCancelledByTag()
    {
        EscalationState state = Begin("a", "b", "c").State;
        state = Apply(state, new AlarmSendUnknown("a"), Min(1));
        state = Apply(state, new AlarmSent("b", "rb"), Min(5));

        EscalationStep early = Step(
            state,
            new AlarmTimeout(),
            Min(11) - TimeSpan.FromMilliseconds(1)
        );
        EscalationStep onIt = Step(early.State, new AlarmTimeout(), Min(11));

        Assert.Equal(_t0 + Min(1), state.Retries[0].StartedAt);
        Assert.Equal(_t0 + Min(1), state.SendStartedAt);
        Assert.Empty(early.Actions);
        Assert.Equal(
            "a",
            Assert.Single(onIt.Actions.OfType<CancelByTagAction>()).PersonId
        );
        Assert.Empty(onIt.State.Retries);
        Assert.Equal(1, onIt.State.Current);
    }

    [Fact]
    public void ARetrysDeadlineRunsFromItsReceiptWhenItHasOne()
    {
        EscalationState state = Begin("a", "b", "c").State;
        state = Apply(state, new AlarmSendUnknown("a"), Min(1));
        state = Apply(state, new AlarmSent("b", "rb"), Min(5));
        state = Apply(state, new AlarmSent("a", "ra2", 2), Min(6));

        EscalationStep at11 = Step(state, new AlarmTimeout(), Min(11));
        EscalationStep at16 = Step(
            Step(at11.State, new AlarmTimeout(), Min(15)).State,
            new AlarmTimeout(),
            Min(16)
        );

        Assert.Single(at11.State.Retries);
        Assert.Empty(at11.Actions);
        Assert.Equal(
            "ra2",
            Assert.Single(at16.Actions.OfType<CancelReceiptAction>()).Receipt
        );
        Assert.Empty(at16.State.Retries);
    }

    [Fact]
    public void ADuplicateSentForARetrysLiveReceiptIsNotCancelled()
    {
        EscalationState state = Begin("a", "b").State;
        state = Apply(state, new AlarmSendUnknown("a"), Sec(1));
        state = Apply(state, new AlarmSent("a", "ra2", 2), Sec(2));

        EscalationStep duplicate = Step(
            state,
            new AlarmSent("a", "ra2", 2),
            Sec(3)
        );

        Assert.Empty(duplicate.Actions);
        Assert.Equal("ra2", Assert.Single(duplicate.State.Retries).Receipt);
    }

    [Fact]
    public void ARetryThatFailsExpiresOrIsSentWithoutAReceiptIsDroppedWithoutEscalating()
    {
        EscalationState start = Apply(
            Begin("a", "b", "c").State,
            new AlarmSendUnknown("a"),
            Sec(1)
        );

        EscalationStep failed = Step(
            start,
            new AlarmSendFailed("a", "x", Attempt: 2),
            Sec(2)
        );
        EscalationStep noReceipt = Step(
            start,
            new AlarmSent("a", null, 2),
            Sec(2)
        );
        EscalationState rung = Apply(
            start,
            new AlarmSent("a", "ra2", 2),
            Sec(2)
        );
        EscalationStep expired = Step(
            rung,
            new AlarmPolled("a", false, null, true),
            Sec(3)
        );

        foreach (EscalationStep step in new[] { failed, noReceipt, expired })
        {
            Assert.Empty(step.State.Retries);
            Assert.Equal(1, step.State.Current);
        }

        Assert.Empty(failed.Actions);
        Assert.Empty(expired.Actions);
        Assert.Equal([new CancelByTagAction("a")], noReceipt.Actions);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TheRunStaysReproducibleAndKeepsItsInvariantsForRandomEvents(
        int seedBlock
    )
    {
        // Seeds 1..100 per block; the failing seed is in the message.
        for (int seedIdx = 0; seedIdx < 100; seedIdx++)
        {
            RunRandomAlarm((seedBlock * 1000) + seedIdx);
        }
    }

    private static AlarmEvent RandomEvent(
        Random random,
        string[] people,
        ref int receiptNo
    )
    {
        string person =
            random.Next(8) == 0 ? "zz" : people[random.Next(people.Length)];
        int attempt = random.Next(1, 3);
        return random.Next(10) switch
        {
            0 or 1 => new AlarmSent(person, $"r{receiptNo++}", attempt),
            2 => new AlarmSent(person, null, attempt),
            3 => new AlarmSendFailed(person, "x", Attempt: attempt),
            4 => new AlarmSendUnknown(person, attempt),
            5 => random.Next(5) == 0
                ? new AlarmPolled(person, true, _t0, false)
                : new AlarmPolled(person, false, null, false),
            6 => new AlarmPolled(person, false, null, true),
            7 => random.Next(10) == 0 ? new AlarmCancel() : new AlarmTimeout(),
            _ => new AlarmTimeout(),
        };
    }

    private static void RunRandomAlarm(int seed)
    {
        string[] people = ["a", "b", "c"];
        Random random = new(seed);
        EscalationState state = Begin(people).State;
        int receiptNo = 0;
        TimeSpan clock = TimeSpan.Zero;
        Dictionary<string, string> receiptOwner = [];
        HashSet<string> exempt = [];
        HashSet<string> cancelled = [];
        Dictionary<string, int> sends = [];
        int raised = 0;
        EscalationOutcome? ended = null;
        string why = $"seed {seed}";
        sends["a"] = 1;

        for (int eventIdx = 0; eventIdx < 80; eventIdx++)
        {
            clock += TimeSpan.FromMinutes(random.Next(-20, 40));
            AlarmEvent next = RandomEvent(random, people, ref receiptNo);
            if (next is AlarmSent { Receipt: { } fed } feed)
            {
                receiptOwner[fed] = feed.PersonId;
            }

            if (next is AlarmPolled { Expired: true } expiredPoll)
            {
                foreach (KeyValuePair<string, string> pair in receiptOwner)
                {
                    if (pair.Value == expiredPoll.PersonId)
                    {
                        exempt.Add(pair.Key);
                    }
                }
            }

            bool wasFinished = state.IsFinished;
            EscalationStep step = EscalationMachine.Apply(
                state,
                next,
                _t0 + clock
            );
            foreach (AlarmAction action in step.Actions)
            {
                switch (action)
                {
                    case SendAction send:
                        Assert.False(wasFinished, $"{why}: send after end");
                        sends[send.PersonId] =
                            sends.GetValueOrDefault(send.PersonId) + 1;
                        Assert.True(
                            sends[send.PersonId] <= 2,
                            $"{why}: {send.PersonId} sent three times"
                        );
                        break;
                    case CancelReceiptAction cancel:
                        Assert.True(
                            cancelled.Add(cancel.Receipt),
                            $"{why}: {cancel.Receipt} cancelled twice"
                        );
                        break;
                    case RaiseDeliveryFailureAction:
                        raised++;
                        Assert.True(raised <= 1, $"{why}: failure twice");
                        break;
                }
            }

            if (wasFinished)
            {
                Assert.Equal(state.Outcome, step.State.Outcome);
            }

            ended ??= step.State.IsFinished ? step.State.Outcome : null;
            if (ended is { } outcome)
            {
                Assert.Equal(outcome, step.State.Outcome);
            }

            state = step.State;
        }

        // Time alone ends a run that is still going.
        for (int drainIdx = 0; drainIdx < 20 && !state.IsFinished; drainIdx++)
        {
            clock += TimeSpan.FromDays(1);
            EscalationStep step = EscalationMachine.Apply(
                state,
                new AlarmTimeout(),
                _t0 + clock
            );
            foreach (
                CancelReceiptAction cancel in step.Actions.OfType<CancelReceiptAction>()
            )
            {
                Assert.True(cancelled.Add(cancel.Receipt), $"{why}: twice");
            }

            raised += step.Actions.OfType<RaiseDeliveryFailureAction>().Count();
            state = step.State;
        }

        Assert.True(state.IsFinished, $"{why}: never ended");
        Assert.True(raised <= 1, $"{why}: failure raised {raised} times");
        if (state.AcknowledgedPersonId is { } acker)
        {
            foreach (KeyValuePair<string, string> pair in receiptOwner)
            {
                if (pair.Value == acker)
                {
                    exempt.Add(pair.Key);
                }
            }
        }

        foreach (string receipt in receiptOwner.Keys)
        {
            Assert.True(
                cancelled.Contains(receipt) || exempt.Contains(receipt),
                $"{why}: {receipt} left open"
            );
        }
    }

    // a unknown (b rung, a retried) and the retry's receipt in hand.
    private static EscalationState RetryInFlightForFirst()
    {
        EscalationState state = Begin("a", "b", "c").State;
        state = Apply(state, new AlarmSendUnknown("a"), Sec(1));
        return Apply(state, new AlarmSent("b", "rb"), Sec(2));
    }

    [Fact]
    public void TheRetrysOwnReceiptIsKeptForPolling()
    {
        EscalationState state = Apply(
            RetryInFlightForFirst(),
            new AlarmSent("a", "ra2", 2),
            Sec(3)
        );

        Assert.Contains(new IssuedReceipt("a", "ra2", 2), state.Receipts);
        Assert.Contains(new IssuedReceipt("b", "rb", 1), state.Receipts);
        Assert.Equal(
            EscalationOutcome.Acknowledged,
            Step(state, Ack("a"), Sec(4)).State.Outcome
        );
    }

    [Fact]
    public void ARetryThatIsItselfUnknownIsCancelledByTagForANonLastAndTheLastPerson()
    {
        EscalationStep nonLast = Step(
            RetryInFlightForFirst(),
            new AlarmSendUnknown("a", 2),
            Sec(3)
        );
        EscalationState last = Apply(
            Begin("a").State,
            new AlarmSendUnknown("a"),
            Sec(1)
        );
        EscalationStep lastStep = Step(
            last,
            new AlarmSendUnknown("a", 2),
            Sec(2)
        );

        Assert.Equal([new CancelByTagAction("a")], nonLast.Actions);
        Assert.Empty(nonLast.State.Retries);
        Assert.Equal(
            [new CancelByTagAction("a")],
            lastStep.Actions.OfType<CancelByTagAction>()
        );
        Assert.Equal(EscalationOutcome.DeliveryFailed, lastStep.State.Outcome);
    }

    [Fact]
    public void APollBothAcknowledgedAndExpiredStillCountsAsAnAcknowledgement()
    {
        EscalationState state = Apply(
            Begin("a", "b").State,
            new AlarmSent("a", "ra"),
            Sec(1)
        );

        EscalationStep step = Step(
            state,
            new AlarmPolled("a", true, _t0, true),
            Sec(2)
        );

        Assert.Equal(EscalationOutcome.Acknowledged, step.State.Outcome);
        Assert.Empty(step.Actions.OfType<SendAction>());
    }

    [Fact]
    public void StaleFirstAttemptFailedAndUnknownDoNotDropARetryForANonLastPerson()
    {
        EscalationState state = RetryInFlightForFirst();

        EscalationStep failed = Step(
            state,
            new AlarmSendFailed("a", "x", Attempt: 1),
            Sec(3)
        );
        EscalationStep unknown = Step(
            failed.State,
            new AlarmSendUnknown("a", 1),
            Sec(4)
        );

        Assert.Single(unknown.State.Retries);
        Assert.Empty(failed.Actions);
        Assert.Empty(unknown.Actions);
    }

    [Fact]
    public void AnUnknownForAPersonNotYetRungChangesNothingAndRingsNobody()
    {
        // a's send is still in flight (no receipt), so a wrong reading would
        // treat b as the current person.
        EscalationState state = Begin("a", "b").State;

        EscalationStep step = Step(state, new AlarmSendUnknown("b"), Sec(2));

        Assert.Empty(step.Actions);
        Assert.Equal(0, step.State.Current);
        Assert.Empty(step.State.Retries);
        Assert.Empty(step.State.RetriedPersonIds);
    }

    [Fact]
    public void ASendFailedAfterTheSentForTheSameAttemptDoesNotEscalate()
    {
        EscalationState state = Apply(
            RetryInFlightForFirst(),
            new AlarmSent("a", "ra2", 2),
            Sec(3)
        );

        EscalationStep current = Step(
            state,
            new AlarmSendFailed("b", "x"),
            Sec(4)
        );
        EscalationStep retry = Step(
            current.State,
            new AlarmSendFailed("a", "x", Attempt: 2),
            Sec(5)
        );

        Assert.Empty(retry.Actions);
        Assert.Equal(1, retry.State.Current);
        Assert.Equal("rb", retry.State.Receipt);
        Assert.Equal("ra2", Assert.Single(retry.State.Retries).Receipt);
    }

    [Fact]
    public void ASecondDifferentReceiptForAnAnsweredSendIsCancelledAndTheFirstKeptTracked()
    {
        EscalationState state = Apply(
            RetryInFlightForFirst(),
            new AlarmSent("a", "ra2", 2),
            Sec(3)
        );

        EscalationStep retry = Step(
            state,
            new AlarmSent("a", "other", 2),
            Sec(4)
        );
        EscalationStep current = Step(
            retry.State,
            new AlarmSent("b", "other-b"),
            Sec(5)
        );

        Assert.Equal(
            "other",
            Assert.Single(retry.Actions.OfType<CancelReceiptAction>()).Receipt
        );
        Assert.Equal("ra2", Assert.Single(retry.State.Retries).Receipt);
        Assert.Equal(
            "other-b",
            Assert.Single(current.Actions.OfType<CancelReceiptAction>()).Receipt
        );
        Assert.Equal("rb", current.State.Receipt);
    }

    [Fact]
    public void AfterTheLastPersonsInPlaceRetryTheDeadlineRunsFromTheRetrysStart()
    {
        EscalationStep retry = Step(
            Begin("a").State,
            new AlarmSendUnknown("a"),
            Min(3)
        );

        Assert.Equal(_t0 + Min(3) + _escalate, retry.State.NextDeadline);
        Assert.Equal(_t0 + Min(3), retry.State.SendStartedAt);
    }

    [Fact]
    public void ASentWithoutAReceiptIsCancelledByTagBeforeEscalatingAndForARetryToo()
    {
        EscalationStep current = Step(
            Begin("a", "b").State,
            new AlarmSent("a", null),
            Sec(1)
        );
        EscalationStep retry = Step(
            RetryInFlightForFirst(),
            new AlarmSent("a", null, 2),
            Sec(3)
        );

        Assert.IsType<CancelByTagAction>(current.Actions[0]);
        Assert.Equal(
            "a",
            Assert.Single(current.Actions.OfType<CancelByTagAction>()).PersonId
        );
        Assert.Equal(1, current.State.Current);
        Assert.Equal([new CancelByTagAction("a")], retry.Actions);
        Assert.Empty(retry.State.Retries);
    }

    [Fact]
    public void ABlankOrNullPersonIdIsRefused()
    {
        foreach (string?[] ids in new string?[][] { ["a", " "], ["a", null] })
        {
            Result<EscalationStep> started = EscalationMachine.Start(
                ids!,
                _escalate,
                _t0,
                _options
            );

            Assert.True(started.IsFailure);
        }
    }

    [Fact]
    public void AStateNotMadeByStartMustNameItsVessel()
    {
        Assert.True(
            Attribute.IsDefined(
                typeof(EscalationState),
                typeof(System.Runtime.CompilerServices.RequiredMemberAttribute)
            )
        );
        Assert.Equal("nasha", Begin("a").State.VesselId);
    }
}
