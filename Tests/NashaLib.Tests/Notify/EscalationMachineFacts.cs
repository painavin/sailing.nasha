/*
 * Module Name
 *
 *      EscalationMachineFacts.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarms.md section 3
 *
 * Abstract
 *
 *      The escalation for a real alarm: next person on no acknowledgement with
 *      the previous receipt cancelled, DeliveryFailed when the list is
 *      exhausted, the emergency timing. The machine is not wired to any alarm
 *      source yet; these facts are its only driver.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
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

    private static EscalationStep Begin(params string[] ids)
    {
        Result<EscalationStep> started = EscalationMachine.Start(
            ids,
            _escalate,
            _t0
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
        Assert.True(EscalationMachine.Start([], _escalate, _t0).IsFailure);
        Assert.True(
            EscalationMachine.Start(["a"], TimeSpan.Zero, _t0).IsFailure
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
}
