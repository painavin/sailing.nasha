/*
 * Module Name
 *
 *      EscalationMachine.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarms.md sections 3, 5 and 7
 *      docs/architecture/notify/alarm-delivery.md section 11
 *
 * Abstract
 *
 *      The escalation for a real alarm as a plain state machine: send to the
 *      first person, and if they do not acknowledge within
 *      Nasha:Alerts:EscalateMinutes cancel that receipt and go to the next.
 *      An acknowledgement from anyone on the list ends the run. A send of
 *      unknown outcome goes on to the next person at once and is retried once.
 *      When the list is exhausted the alarm is DeliveryFailed and the machine
 *      says so with RaiseDeliveryFailureAction. The driver must feed a trusted,
 *      monotonic clock (never a wall-clock reading that can jump) and run each
 *      step's actions in order, never in parallel. NOT WIRED to any alarm
 *      source yet (the alarm sources do not exist); only its tests drive it.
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

// A send ended with no answer (a timeout, a 5xx): it may have rung.
public sealed record AlarmSendUnknown(string PersonId, int Attempt = 1)
    : AlarmEvent;

// Cancel whatever was sent to this person by their own tag, receipt unknown.
// Safe to repeat: the tag is per person per run.
public sealed record CancelByTagAction(string PersonId) : AlarmAction;

// Nobody on the list took the alarm: the driver must raise an alarm for it.
public sealed record RaiseDeliveryFailureAction(
    string VesselId,
    IReadOnlyList<string> PeopleTried
) : AlarmAction;

// Someone answered after DeliveryFailed: for the audit only.
public sealed record RecordLateAcknowledgementAction(string PersonId)
    : AlarmAction;

// A person rung a second time (attempt 2) after a send of unknown outcome,
// while the escalation has gone on to the next person.
public sealed record InDoubtRetry(string PersonId, DateTimeOffset StartedAt)
{
    public const int Attempt = 2;

    public string? Receipt { get; init; }

    public DateTimeOffset? SentAt { get; init; }
}

// A receipt the machine accepted. The driver polls every one of these until
// the run is finished, including those of people already escalated past.
public sealed record IssuedReceipt(
    string PersonId,
    string Receipt,
    int Attempt
);

public sealed record EscalationOptions
{
    public required string VesselId { get; init; }
}

public sealed record EscalationState(
    IReadOnlyList<string> PersonIds,
    TimeSpan EscalateAfter
)
{
    // The person being alerted now, as a position in PersonIds.
    public int Current { get; init; }

    // 1 for the first send to Current; 2 for the in-place retry of the last
    // person.
    public int CurrentAttempt { get; init; } = 1;

    public EscalationOutcome Outcome { get; init; } =
        EscalationOutcome.InProgress;

    // Null while the send to Current is still in flight.
    public string? Receipt { get; init; }

    public DateTimeOffset? SentAt { get; init; }

    // Without a receipt the deadline runs from here, so a lost 'sent' event
    // cannot stall the escalation.
    public DateTimeOffset? SendStartedAt { get; init; }

    public required string VesselId { get; init; }

    // In-doubt people rung again while the escalation has moved on.
    public IReadOnlyList<InDoubtRetry> Retries { get; init; } = [];

    // Each person is retried after an unknown outcome at most once.
    public IReadOnlyList<string> RetriedPersonIds { get; init; } = [];

    public IReadOnlyList<IssuedReceipt> Receipts { get; init; } = [];

    public string? AcknowledgedPersonId { get; init; }

    // Someone answered after DeliveryFailed: recorded, the run stays failed.
    public string? LateAcknowledgedPersonId { get; init; }

    public DateTimeOffset LastEventAt { get; init; }

    public bool IsFinished => Outcome != EscalationOutcome.InProgress;

    // When the driver's timer must fire next (send an AlarmTimeout then);
    // null once the run is finished.
    public DateTimeOffset? NextDeadline
    {
        get
        {
            if (IsFinished)
            {
                return null;
            }

            DateTimeOffset? soonest = (SentAt ?? SendStartedAt) is { } since
                ? since + EscalateAfter
                : null;
            foreach (InDoubtRetry retry in Retries)
            {
                DateTimeOffset due =
                    (retry.SentAt ?? retry.StartedAt) + EscalateAfter;
                soonest = soonest is { } now && now < due ? now : due;
            }

            return soonest;
        }
    }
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
        DateTimeOffset now,
        EscalationOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(personIds);

        if (personIds.Count == 0)
        {
            return Error.Validation("There is nobody to alert.");
        }

        if (personIds.Any(string.IsNullOrWhiteSpace))
        {
            return Error.Validation("A person id on the list is blank.");
        }

        if (personIds.Distinct().Count() != personIds.Count)
        {
            return Error.Validation("A person is on the alert list twice.");
        }

        if (escalateAfter <= TimeSpan.Zero)
        {
            return Error.Validation("The escalation time must be above zero.");
        }

        if (string.IsNullOrWhiteSpace(options?.VesselId))
        {
            return Error.Validation("The alarm needs a vessel id.");
        }

        EscalationState state = new(personIds, escalateAfter)
        {
            VesselId = options.VesselId,
            LastEventAt = now.ToUniversalTime(),
            SendStartedAt = now.ToUniversalTime(),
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
            AlarmPolled polled => OnPolled(state, polled, at),
            AlarmSendFailed failed => OnSendFailed(state, failed, at),
            AlarmSendUnknown unknown => OnSendUnknown(state, unknown, at),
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

    private static EscalationStep Unchanged(EscalationState state) =>
        new(state, []);

    private static string CurrentPerson(EscalationState state) =>
        state.PersonIds[state.Current];

    private static int PositionOf(EscalationState state, string personId)
    {
        for (int personIdx = 0; personIdx < state.PersonIds.Count; personIdx++)
        {
            if (state.PersonIds[personIdx] == personId)
            {
                return personIdx;
            }
        }

        return -1;
    }

    private static InDoubtRetry? RetryOf(
        EscalationState state,
        string personId
    ) => state.Retries.FirstOrDefault(retry => retry.PersonId == personId);

    private static EscalationState Without(
        EscalationState state,
        InDoubtRetry retry
    ) => state with { Retries = [.. state.Retries.Where(r => r != retry)] };

    private static EscalationState WithReceipt(
        EscalationState state,
        string personId,
        string receipt,
        int attempt
    ) =>
        state with
        {
            Receipts = [.. state.Receipts, new(personId, receipt, attempt)],
        };

    private static EscalationStep OnSent(
        EscalationState state,
        AlarmSent sent,
        DateTimeOffset at
    )
    {
        bool hasReceipt = !string.IsNullOrWhiteSpace(sent.Receipt);
        InDoubtRetry? retry = RetryOf(state, sent.PersonId);
        bool expectedCurrent =
            !state.IsFinished
            && state.Receipt is null
            && sent.PersonId == CurrentPerson(state)
            && sent.Attempt == state.CurrentAttempt;

        // No receipt means no way to see an acknowledgement: a failed
        // delivery, and the run goes on.
        if (expectedCurrent)
        {
            return hasReceipt
                ? new EscalationStep(
                    WithReceipt(
                        state,
                        sent.PersonId,
                        sent.Receipt!,
                        sent.Attempt
                    ) with
                    {
                        Receipt = sent.Receipt,
                        SentAt = at,
                    },
                    []
                )
                : Escalate(state, at, [new CancelByTagAction(sent.PersonId)]);
        }

        if (
            !state.IsFinished
            && retry is { Receipt: null }
            && sent.Attempt == InDoubtRetry.Attempt
        )
        {
            return hasReceipt
                ? new EscalationStep(
                    WithReceipt(
                        state,
                        sent.PersonId,
                        sent.Receipt!,
                        sent.Attempt
                    ) with
                    {
                        Retries =
                        [
                            .. state.Retries.Select(r =>
                                r == retry
                                    ? r with
                                    {
                                        Receipt = sent.Receipt,
                                        SentAt = at,
                                    }
                                    : r
                            ),
                        ],
                    },
                    []
                )
                : new EscalationStep(
                    Without(state, retry),
                    [new CancelByTagAction(sent.PersonId)]
                );
        }

        // A receipt that is not one being waited on (a late send, a repeat,
        // the wrong person or attempt) is cancelled so it stops ringing.
        bool known =
            !hasReceipt
            || (!state.IsFinished && sent.Receipt == state.Receipt)
            || state.Retries.Any(r => r.Receipt == sent.Receipt);
        return new EscalationStep(
            state,
            known ? [] : [new CancelReceiptAction(sent.PersonId, sent.Receipt!)]
        );
    }

    private static EscalationStep OnPolled(
        EscalationState state,
        AlarmPolled polled,
        DateTimeOffset at
    )
    {
        int position = PositionOf(state, polled.PersonId);

        // After DeliveryFailed an answer is only recorded; it never reopens
        // the run.
        if (state.IsFinished)
        {
            bool late =
                state.Outcome == EscalationOutcome.DeliveryFailed
                && polled.Acknowledged
                && position >= 0
                && state.LateAcknowledgedPersonId is null;
            return late
                ? new EscalationStep(
                    state with
                    {
                        LateAcknowledgedPersonId = polled.PersonId,
                    },
                    [new RecordLateAcknowledgementAction(polled.PersonId)]
                )
                : Unchanged(state);
        }

        // Not on the list, or not rung yet: it cannot be an answer to us.
        if (position < 0 || position > state.Current)
        {
            return Unchanged(state);
        }

        if (polled.Acknowledged)
        {
            return EndRun(
                state with
                {
                    Outcome = EscalationOutcome.Acknowledged,
                    AcknowledgedPersonId = polled.PersonId,
                },
                [],
                polled.PersonId,
                null
            );
        }

        if (!polled.Expired)
        {
            return Unchanged(state);
        }

        // Pushover itself says the receipt ran out: no reason to wait for our
        // own clock.
        InDoubtRetry? retry = RetryOf(state, polled.PersonId);
        if (retry is { Receipt: not null })
        {
            return new EscalationStep(Without(state, retry), []);
        }

        return
            state.Receipt is not null && polled.PersonId == CurrentPerson(state)
            ? Escalate(state, at, [])
            : Unchanged(state);
    }

    private static EscalationStep OnSendFailed(
        EscalationState state,
        AlarmSendFailed failed,
        DateTimeOffset at
    )
    {
        if (state.IsFinished)
        {
            return Unchanged(state);
        }

        if (
            RetryOf(state, failed.PersonId) is { Receipt: null } retry
            && failed.Attempt == InDoubtRetry.Attempt
        )
        {
            return new EscalationStep(Without(state, retry), []);
        }

        return
            state.Receipt is not null
            || failed.PersonId != CurrentPerson(state)
            || failed.Attempt != state.CurrentAttempt
            ? Unchanged(state)
            : Escalate(state, at, []);
    }

    private static EscalationStep OnSendUnknown(
        EscalationState state,
        AlarmSendUnknown unknown,
        DateTimeOffset at
    )
    {
        int position = PositionOf(state, unknown.PersonId);
        CancelByTagAction byTag = new(unknown.PersonId);

        // A late report for a finished run, or for a person already escalated
        // past: the send may have rung, and the tag is safe to repeat.
        if (state.IsFinished)
        {
            return position >= 0
                ? new EscalationStep(state, [byTag])
                : Unchanged(state);
        }

        if (RetryOf(state, unknown.PersonId) is { } inDoubt)
        {
            return
                inDoubt.Receipt is null
                && unknown.Attempt == InDoubtRetry.Attempt
                ? new EscalationStep(Without(state, inDoubt), [byTag])
                : Unchanged(state);
        }

        if (position < 0 || position > state.Current)
        {
            return Unchanged(state);
        }

        if (position < state.Current)
        {
            return new EscalationStep(state, [byTag]);
        }

        if (
            state.Receipt is not null
            || unknown.Attempt != state.CurrentAttempt
        )
        {
            return Unchanged(state);
        }

        // Retried once already: no loop, go on to the next person or fail.
        if (state.RetriedPersonIds.Contains(unknown.PersonId))
        {
            return Escalate(state, at, [byTag]);
        }

        EscalationState retried = state with
        {
            RetriedPersonIds = [.. state.RetriedPersonIds, unknown.PersonId],
        };
        int next = state.Current + 1;
        if (next >= state.PersonIds.Count)
        {
            // The cancel by tag runs first, so it cannot silence the retry.
            return new EscalationStep(
                retried with
                {
                    CurrentAttempt = InDoubtRetry.Attempt,
                    SendStartedAt = at,
                },
                [byTag, new SendAction(unknown.PersonId, InDoubtRetry.Attempt)]
            );
        }

        // The next person is rung at once, and the in-doubt one rung again.
        return new EscalationStep(
            retried with
            {
                Current = next,
                CurrentAttempt = 1,
                Receipt = null,
                SentAt = null,
                SendStartedAt = at,
                Retries =
                [
                    .. state.Retries,
                    new InDoubtRetry(unknown.PersonId, at),
                ],
            },
            [
                byTag,
                new SendAction(state.PersonIds[next]),
                new SendAction(unknown.PersonId, InDoubtRetry.Attempt),
            ]
        );
    }

    // A timeout before the deadline is ignored; exactly on it counts. The
    // deadline runs from the receipt, or from the send's start without one.
    private static EscalationStep OnTimeout(
        EscalationState state,
        DateTimeOffset at
    )
    {
        if (state.IsFinished)
        {
            return Unchanged(state);
        }

        List<AlarmAction> actions = [];
        EscalationState current = state;
        foreach (InDoubtRetry retry in state.Retries)
        {
            if (at < (retry.SentAt ?? retry.StartedAt) + state.EscalateAfter)
            {
                continue;
            }

            current = Without(current, retry);
            actions.Add(
                retry.Receipt is { } receipt
                    ? new CancelReceiptAction(retry.PersonId, receipt)
                    : new CancelByTagAction(retry.PersonId)
            );
        }

        if (
            (state.SentAt ?? state.SendStartedAt) is not { } since
            || at < since + state.EscalateAfter
        )
        {
            return new EscalationStep(current, actions);
        }

        // No receipt after the whole time: the send may still be out there.
        if (state.Receipt is null)
        {
            actions.Add(new CancelByTagAction(CurrentPerson(state)));
        }

        return Escalate(current, at, actions);
    }

    private static EscalationStep OnCancel(EscalationState state) =>
        state.IsFinished
            ? Unchanged(state)
            : EndRun(
                state with
                {
                    Outcome = EscalationOutcome.Cancelled,
                },
                [],
                null,
                null
            );

    private static EscalationStep Escalate(
        EscalationState state,
        DateTimeOffset at,
        IReadOnlyList<AlarmAction> before
    )
    {
        int next = state.Current + 1;
        if (next >= state.PersonIds.Count)
        {
            return EndRun(
                state with
                {
                    Outcome = EscalationOutcome.DeliveryFailed,
                },
                before,
                null,
                new RaiseDeliveryFailureAction(
                    state.VesselId,
                    [.. state.PersonIds]
                )
            );
        }

        EscalationState moved = state with
        {
            Current = next,
            CurrentAttempt = 1,
            Receipt = null,
            SentAt = null,
            SendStartedAt = at,
        };
        return new EscalationStep(
            moved,
            Distinct([
                .. before,
                .. CancelCurrent(state),
                new SendAction(state.PersonIds[next]),
            ])
        );
    }

    // Ends the run. Every receipt still open is cancelled (except the one just
    // answered), and every send still in flight with no receipt is cancelled
    // by tag, so nothing is left ringing that nothing tracks.
    private static EscalationStep EndRun(
        EscalationState ended,
        IReadOnlyList<AlarmAction> before,
        string? answeredPersonId,
        AlarmAction? last
    )
    {
        List<AlarmAction> actions = [.. before];
        foreach (AlarmAction cancel in CancelCurrent(ended))
        {
            if (
                cancel is not CancelReceiptAction { PersonId: { } owner }
                || owner != answeredPersonId
            )
            {
                actions.Add(cancel);
            }
        }

        actions.AddRange(
            CancelRetries(ended)
                .OfType<CancelReceiptAction>()
                .Where(c => c.PersonId != answeredPersonId)
        );
        if (ended.Receipt is null)
        {
            actions.Add(new CancelByTagAction(CurrentPerson(ended)));
        }

        actions.AddRange(
            ended
                .Retries.Where(r => r.Receipt is null)
                .Select(r => new CancelByTagAction(r.PersonId))
        );
        if (last is not null)
        {
            actions.Add(last);
        }

        return new EscalationStep(
            ended with
            {
                Receipt = null,
                Retries = [],
            },
            Distinct(actions)
        );
    }

    private static IReadOnlyList<AlarmAction> Distinct(
        IEnumerable<AlarmAction> actions
    ) => [.. actions.Distinct()];

    private static IReadOnlyList<AlarmAction> CancelCurrent(
        EscalationState state
    ) =>
        state.Receipt is { } receipt
            ? [new CancelReceiptAction(CurrentPerson(state), receipt)]
            : [];

    private static IReadOnlyList<AlarmAction> CancelRetries(
        EscalationState state
    ) =>
        [
            .. state
                .Retries.Where(r => r.Receipt is not null)
                .Select(r => new CancelReceiptAction(r.PersonId, r.Receipt!)),
        ];
}
