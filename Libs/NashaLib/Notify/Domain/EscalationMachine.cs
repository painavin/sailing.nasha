/*
 * Module Name
 *
 *      EscalationMachine.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarms.md section 3
 *
 * Abstract
 *
 *      The escalation for a real alarm as a plain state machine: send to the
 *      first person, and if they do not acknowledge within
 *      Nasha:Alerts:EscalateMinutes cancel that receipt and go to the next;
 *      when the list is exhausted the alarm is DeliveryFailed. NOT WIRED to any
 *      alarm source yet (the alarm sources do not exist); only its tests drive
 *      it.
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

namespace NashaLib.Notify;

public enum EscalationOutcome
{
    InProgress,
    Acknowledged,

    // Everyone on the list was tried and nobody acknowledged: that is itself an
    // alarm.
    DeliveryFailed,
    Cancelled,
}

public sealed record EscalationState(
    IReadOnlyList<string> PersonIds,
    TimeSpan EscalateAfter
)
{
    // The person being alerted now, as a position in PersonIds.
    public int Current { get; init; }

    public EscalationOutcome Outcome { get; init; } =
        EscalationOutcome.InProgress;

    // Null while the send to Current is still in flight.
    public string? Receipt { get; init; }

    public DateTimeOffset? SentAt { get; init; }

    public string? AcknowledgedPersonId { get; init; }

    public DateTimeOffset LastEventAt { get; init; }

    public bool IsFinished => Outcome != EscalationOutcome.InProgress;
}

public sealed record EscalationStep(
    EscalationState State,
    IReadOnlyList<AlarmAction> Actions
);

// What Pushover is told for an emergency message, from the escalation time.
public sealed record EmergencyTiming(TimeSpan Retry, TimeSpan Expire)
{
    // Retry 60 s; expire = the escalation time, never above Pushover's 3 hours.
    // Pushover repeats at most 50 times, so a longer expire raises the retry
    // just enough to stay under that (60 minutes gives 72 s) rather than being
    // cut short unseen.
    public static EmergencyTiming For(TimeSpan escalateAfter)
    {
        if (escalateAfter <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(escalateAfter),
                escalateAfter,
                "The escalation time must be above zero."
            );
        }

        TimeSpan expire = TimeSpan.FromSeconds(
            Math.Min(
                Math.Ceiling(escalateAfter.TotalSeconds),
                PushoverLimits.MaxExpireSeconds
            )
        );
        double retrySeconds = Math.Max(
            60,
            Math.Ceiling(expire.TotalSeconds / PushoverLimits.MaxRepeats)
        );
        return new EmergencyTiming(TimeSpan.FromSeconds(retrySeconds), expire);
    }
}

public static class EscalationMachine
{
    public static Result<EscalationStep> Start(
        IReadOnlyList<string> personIds,
        TimeSpan escalateAfter,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(personIds);

        if (personIds.Count == 0)
        {
            return Error.Validation("There is nobody to alert.");
        }

        if (escalateAfter <= TimeSpan.Zero)
        {
            return Error.Validation("The escalation time must be above zero.");
        }

        EscalationState state = new(personIds, escalateAfter)
        {
            LastEventAt = now.ToUniversalTime(),
        };
        return new EscalationStep(state, [new SendAction(personIds[0])]);
    }

    public static EscalationStep Apply(
        EscalationState state,
        AlarmEvent alarmEvent,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(alarmEvent);

        DateTimeOffset at =
            now.ToUniversalTime() > state.LastEventAt
                ? now.ToUniversalTime()
                : state.LastEventAt;
        EscalationStep step = alarmEvent switch
        {
            AlarmSent sent => OnSent(state, sent, at),
            AlarmPolled polled => OnPolled(state, polled),
            AlarmSendFailed failed => OnSendFailed(state, failed),
            AlarmTimeout => OnTimeout(state, at),
            AlarmCancel => OnCancel(state),
            _ => throw new ArgumentOutOfRangeException(
                nameof(alarmEvent),
                alarmEvent,
                "Unknown escalation event."
            ),
        };
        return step with { State = step.State with { LastEventAt = at } };
    }

    private static EscalationStep OnSent(
        EscalationState state,
        AlarmSent sent,
        DateTimeOffset at
    )
    {
        // A receipt that is not the one being waited on (a late send, a repeat,
        // the wrong person) is cancelled so it stops ringing.
        bool expected =
            !state.IsFinished
            && state.Receipt is null
            && sent.PersonId == state.PersonIds[state.Current];
        if (!expected)
        {
            return new EscalationStep(
                state,
                string.IsNullOrWhiteSpace(sent.Receipt)
                || sent.Receipt == state.Receipt
                    ? []
                    : [new CancelReceiptAction(sent.PersonId, sent.Receipt)]
            );
        }

        // No receipt means no way to see an acknowledgement: treat it as a
        // failed delivery and go on.
        return string.IsNullOrWhiteSpace(sent.Receipt)
            ? Escalate(state)
            : new EscalationStep(
                state with
                {
                    Receipt = sent.Receipt,
                    SentAt = at,
                },
                []
            );
    }

    private static EscalationStep OnPolled(
        EscalationState state,
        AlarmPolled polled
    )
    {
        if (
            state.IsFinished
            || state.Receipt is null
            || polled.PersonId != state.PersonIds[state.Current]
        )
        {
            return new EscalationStep(state, []);
        }

        if (polled.Acknowledged)
        {
            return new EscalationStep(
                state with
                {
                    Outcome = EscalationOutcome.Acknowledged,
                    AcknowledgedPersonId = polled.PersonId,
                },
                []
            );
        }

        // Pushover itself says the receipt ran out: no reason to wait for our
        // own clock.
        return polled.Expired ? Escalate(state) : new EscalationStep(state, []);
    }

    private static EscalationStep OnSendFailed(
        EscalationState state,
        AlarmSendFailed failed
    ) =>
        state.IsFinished
        || state.Receipt is not null
        || failed.PersonId != state.PersonIds[state.Current]
            ? new EscalationStep(state, [])
            : Escalate(state);

    // A timeout before SentAt + EscalateAfter is ignored; exactly on it counts.
    private static EscalationStep OnTimeout(
        EscalationState state,
        DateTimeOffset at
    ) =>
        state.IsFinished
        || state.SentAt is not { } sentAt
        || at < sentAt + state.EscalateAfter
            ? new EscalationStep(state, [])
            : Escalate(state);

    private static EscalationStep OnCancel(EscalationState state) =>
        state.IsFinished
            ? new EscalationStep(state, [])
            : new EscalationStep(
                state with
                {
                    Outcome = EscalationOutcome.Cancelled,
                },
                CancelCurrent(state)
            );

    private static EscalationStep Escalate(EscalationState state)
    {
        IReadOnlyList<AlarmAction> cancel = CancelCurrent(state);
        int next = state.Current + 1;
        if (next >= state.PersonIds.Count)
        {
            return new EscalationStep(
                state with
                {
                    Outcome = EscalationOutcome.DeliveryFailed,
                    Receipt = null,
                },
                cancel
            );
        }

        EscalationState moved = state with
        {
            Current = next,
            Receipt = null,
            SentAt = null,
        };
        return new EscalationStep(
            moved,
            [.. cancel, new SendAction(state.PersonIds[next])]
        );
    }

    private static IReadOnlyList<AlarmAction> CancelCurrent(
        EscalationState state
    ) =>
        state.Receipt is { } receipt
            ? [new CancelReceiptAction(state.PersonIds[state.Current], receipt)]
            : [];
}
