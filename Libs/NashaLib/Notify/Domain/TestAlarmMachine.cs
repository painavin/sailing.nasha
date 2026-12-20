/*
 * Module Name
 *
 *      TestAlarmMachine.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 10
 *
 * Abstract
 *
 *      The test alarm as a plain state machine: (state, event, time) -> next
 *      state and actions, with no I/O and no clock of its own. The test goes to
 *      every person at once, each with their own send and receipt. A result is
 *      final: a late or duplicate event never changes it (a late send is
 *      cancelled so it does not ring a phone). Time never runs backwards inside
 *      a test. Not wired to any real alarm: the escalation for a real alarm is
 *      EscalationMachine, also unused until the alarm sources exist.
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

public enum AlarmPersonState
{
    Pending,
    Sent,
    Acknowledged,
    Expired,
    Failed,
}

public enum TestAlarmOutcome
{
    // Not an outcome yet: someone is still Pending or Sent and the test has not
    // run out.
    Running,
    AllAcknowledged,
    SomeAcknowledged,
    NoneAcknowledged,
    DeliveryFailed,
}

// What is known of a send that ended without an answer. A failure that
// Pushover answered (a 4xx) is None: it did not ring.
public enum AlarmSendDoubt
{
    None,

    // Outcome unknown; cancelled by tag, so the phone was told to stop.
    MayHaveRung,

    // Outcome unknown and the cancel by tag failed: it may still be ringing.
    MayBeRinging,
}

// Failure and Label are text for the Owner's page: never a key, an email or
// Pushover's acknowledged_by.
public sealed record AlarmPerson(string PersonId, string Label)
{
    public AlarmPersonState State { get; init; } = AlarmPersonState.Pending;

    public string? Receipt { get; init; }

    public DateTimeOffset? SentAt { get; init; }

    public DateTimeOffset? AcknowledgedAt { get; init; }

    public DateTimeOffset? EndedAt { get; init; }

    public string? Failure { get; init; }

    // Pushover said this person's key is dead; the service clears it.
    public bool KeyInvalid { get; init; }

    public AlarmSendDoubt Doubt { get; init; }
}

public sealed record TestAlarmState(
    string Id,
    DateTimeOffset StartedAt,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<AlarmPerson> People
)
{
    public TestAlarmOutcome Outcome { get; init; } = TestAlarmOutcome.Running;

    public DateTimeOffset? FinishedAt { get; init; }

    public bool Cancelled { get; init; }

    // The latest time any event was applied; time never goes below it, so a
    // clock that jumps back cannot reopen or stall a test.
    public DateTimeOffset LastEventAt { get; init; }

    public DateTimeOffset? LastPollAt { get; init; }

    public bool IsFinished => Outcome != TestAlarmOutcome.Running;
}

public abstract record AlarmEvent;

// Attempt: 1 for the first send to a person, 2 for the one retry (escalation
// only; the test alarm never retries).
public sealed record AlarmSent(
    string PersonId,
    string? Receipt,
    int Attempt = 1
) : AlarmEvent;

public sealed record AlarmPolled(
    string PersonId,
    bool Acknowledged,
    DateTimeOffset? AcknowledgedAt,
    bool Expired
) : AlarmEvent;

public sealed record AlarmSendFailed(
    string PersonId,
    string Error,
    bool KeyInvalid = false,
    AlarmSendDoubt Doubt = AlarmSendDoubt.None,
    int Attempt = 1
) : AlarmEvent;

public sealed record AlarmTimeout : AlarmEvent;

public sealed record AlarmCancel : AlarmEvent;

public abstract record AlarmAction;

public sealed record SendAction(string PersonId, int Attempt = 1) : AlarmAction;

public sealed record PollReceiptAction(string PersonId, string Receipt)
    : AlarmAction;

public sealed record CancelReceiptAction(string PersonId, string Receipt)
    : AlarmAction;

public sealed record TestAlarmStep(
    TestAlarmState State,
    IReadOnlyList<AlarmAction> Actions
);

// Receipts to cancel again now, and people whose receipt has run out (or has
// none), so there is nothing left to retry.
public sealed record CancelRetryPlan(
    IReadOnlyList<CancelReceiptAction> Retry,
    IReadOnlyList<string> GivenUp
);

public static class TestAlarmMachine
{
    public static Result<TestAlarmStep> Start(
        string id,
        IReadOnlyList<AlarmPerson> people,
        DateTimeOffset now,
        TimeSpan expire
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(people);

        // Never "all acknowledged" for nobody: a test with no one to ring is a
        // loud failure.
        if (people.Count == 0)
        {
            return Error.Validation(
                "There is nobody to send the test alarm to: no one on the list has a working Pushover subscription."
            );
        }

        if (
            people
                .Select(person => person.PersonId)
                .Distinct(StringComparer.Ordinal)
                .Count() != people.Count
        )
        {
            return Error.Validation(
                "A person is on the test alarm list twice."
            );
        }

        if (expire <= TimeSpan.Zero)
        {
            return Error.Validation("A test alarm needs a time to wait.");
        }

        DateTimeOffset at = now.ToUniversalTime();
        TestAlarmState state = new(
            id,
            at,
            at + expire,
            [
                .. people.Select(person =>
                    person with
                    {
                        State = AlarmPersonState.Pending,
                    }
                ),
            ]
        )
        {
            LastEventAt = at,
        };
        return new TestAlarmStep(
            state,
            [
                .. people.Select(person =>
                    (AlarmAction)new SendAction(person.PersonId)
                ),
            ]
        );
    }

    // Which receipts to read now: none when the test is over, at most one read
    // a person per PushoverLimits.MinPollSeconds.
    public static IReadOnlyList<AlarmAction> PollsDue(
        TestAlarmState state,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.IsFinished)
        {
            return [];
        }

        DateTimeOffset at = Effective(state, now);
        // A last poll in the future (the clock went back) counts as due, so
        // polling never stalls.
        bool due =
            state.LastPollAt is not { } last
            || at < last
            || at - last >= TimeSpan.FromSeconds(PushoverLimits.MinPollSeconds);
        return due
            ?
            [
                .. state
                    .People.Where(person =>
                        person.State == AlarmPersonState.Sent
                        && person.Receipt is not null
                    )
                    .Select(person =>
                        (AlarmAction)
                            new PollReceiptAction(
                                person.PersonId,
                                person.Receipt!
                            )
                    ),
            ]
            : [];
    }

    // A failed cancel is retried until the receipt's own expiry, which Pushover
    // applies anyway; never past it, so there is no endless loop.
    public static CancelRetryPlan RetryCancels(
        TestAlarmState state,
        IReadOnlyList<string> pendingPersonIds,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(pendingPersonIds);

        DateTimeOffset at = Effective(state, now);
        TimeSpan lifetime = state.ExpiresAt - state.StartedAt;
        List<CancelReceiptAction> retry = new();
        List<string> givenUp = new();
        foreach (
            string personId in pendingPersonIds.Distinct(StringComparer.Ordinal)
        )
        {
            AlarmPerson? person = state.People.FirstOrDefault(candidate =>
                candidate.PersonId == personId
            );
            DateTimeOffset receiptEnds =
                (person?.SentAt ?? state.StartedAt) + lifetime;
            if (person?.Receipt is null || at >= receiptEnds)
            {
                givenUp.Add(personId);
            }
            else
            {
                retry.Add(new CancelReceiptAction(personId, person.Receipt));
            }
        }

        return new CancelRetryPlan(retry, givenUp);
    }

    public static TestAlarmStep Apply(
        TestAlarmState state,
        AlarmEvent alarmEvent,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(alarmEvent);

        DateTimeOffset at = Effective(state, now);
        TestAlarmStep step = alarmEvent switch
        {
            AlarmSent sent => OnSent(state, sent, at),
            AlarmPolled polled => OnPolled(state, polled, at),
            AlarmSendFailed failed => OnSendFailed(state, failed, at),
            AlarmTimeout => OnEnd(state, at, cancelled: false),
            AlarmCancel => OnEnd(state, at, cancelled: true),
            _ => throw new ArgumentOutOfRangeException(
                nameof(alarmEvent),
                alarmEvent,
                "Unknown test alarm event."
            ),
        };
        return step with { State = step.State with { LastEventAt = at } };
    }

    private static DateTimeOffset Effective(
        TestAlarmState state,
        DateTimeOffset now
    ) =>
        now.ToUniversalTime() > state.LastEventAt
            ? now.ToUniversalTime()
            : state.LastEventAt;

    private static TestAlarmStep OnSent(
        TestAlarmState state,
        AlarmSent sent,
        DateTimeOffset at
    )
    {
        AlarmPerson? person = state.People.FirstOrDefault(candidate =>
            candidate.PersonId == sent.PersonId
        );

        // An emergency with no receipt cannot be followed, so it is a failed
        // delivery rather than a send nobody can see.
        if (string.IsNullOrWhiteSpace(sent.Receipt))
        {
            return
                person is { State: AlarmPersonState.Pending }
                && !state.IsFinished
                ? Settle(
                    state,
                    sent.PersonId,
                    p =>
                        p with
                        {
                            State = AlarmPersonState.Failed,
                            EndedAt = at,
                            Failure =
                                "Pushover accepted the message but gave no receipt.",
                        },
                    at,
                    []
                )
                : new TestAlarmStep(state, []);
        }

        // A late send (the test is over), a repeat, or one for someone not in
        // the test: the first stands and this receipt is cancelled.
        if (
            state.IsFinished
            || person is not { State: AlarmPersonState.Pending }
        )
        {
            bool sameAsKept = person?.Receipt == sent.Receipt;
            return new TestAlarmStep(
                state,
                sameAsKept
                    ? []
                    : [new CancelReceiptAction(sent.PersonId, sent.Receipt)]
            );
        }

        return Settle(
            state,
            sent.PersonId,
            p =>
                p with
                {
                    State = AlarmPersonState.Sent,
                    Receipt = sent.Receipt,
                    SentAt = at,
                },
            at,
            []
        );
    }

    private static TestAlarmStep OnPolled(
        TestAlarmState state,
        AlarmPolled polled,
        DateTimeOffset at
    )
    {
        AlarmPerson? person = state.People.FirstOrDefault(candidate =>
            candidate.PersonId == polled.PersonId
        );
        if (state.IsFinished || person is not { State: AlarmPersonState.Sent })
        {
            return new TestAlarmStep(state, []);
        }

        TestAlarmState polledState = state with { LastPollAt = at };
        if (polled.Acknowledged)
        {
            // Never a time before the send or after now: a clock-skewed answer
            // cannot put an acknowledgement outside the test.
            DateTimeOffset acknowledgedAt = polled.AcknowledgedAt
                is { } reported
                ? Clamp(
                    reported.ToUniversalTime(),
                    person.SentAt ?? state.StartedAt,
                    at
                )
                : at;
            return Settle(
                polledState,
                polled.PersonId,
                p =>
                    p with
                    {
                        State = AlarmPersonState.Acknowledged,
                        AcknowledgedAt = acknowledgedAt,
                        EndedAt = at,
                    },
                at,
                []
            );
        }

        if (polled.Expired)
        {
            return Settle(
                polledState,
                polled.PersonId,
                p => p with { State = AlarmPersonState.Expired, EndedAt = at },
                at,
                []
            );
        }

        return new TestAlarmStep(polledState, []);
    }

    private static TestAlarmStep OnSendFailed(
        TestAlarmState state,
        AlarmSendFailed failed,
        DateTimeOffset at
    )
    {
        AlarmPerson? person = state.People.FirstOrDefault(candidate =>
            candidate.PersonId == failed.PersonId
        );
        if (
            state.IsFinished
            || person is not { State: AlarmPersonState.Pending }
        )
        {
            return new TestAlarmStep(state, []);
        }

        return Settle(
            state,
            failed.PersonId,
            p =>
                p with
                {
                    State = AlarmPersonState.Failed,
                    EndedAt = at,
                    Failure = failed.Error,
                    KeyInvalid = failed.KeyInvalid,
                    Doubt = failed.Doubt,
                },
            at,
            []
        );
    }

    // The time ran out (Timeout) or the Owner stopped it (Cancel). A timeout
    // before the expiry is ignored, one exactly on it counts.
    private static TestAlarmStep OnEnd(
        TestAlarmState state,
        DateTimeOffset at,
        bool cancelled
    )
    {
        if (state.IsFinished || (!cancelled && at < state.ExpiresAt))
        {
            return new TestAlarmStep(state, []);
        }

        List<AlarmAction> actions = new();
        List<AlarmPerson> people = new();
        foreach (AlarmPerson person in state.People)
        {
            switch (person.State)
            {
                case AlarmPersonState.Sent:
                    actions.Add(
                        new CancelReceiptAction(
                            person.PersonId,
                            person.Receipt!
                        )
                    );
                    people.Add(
                        person with
                        {
                            State = AlarmPersonState.Expired,
                            EndedAt = at,
                        }
                    );
                    break;
                case AlarmPersonState.Pending:
                    people.Add(
                        person with
                        {
                            State = AlarmPersonState.Failed,
                            EndedAt = at,
                            Failure = cancelled
                                ? "Stopped before it was sent."
                                : "Not sent before the test ran out.",
                        }
                    );
                    break;
                default:
                    people.Add(person);
                    break;
            }
        }

        TestAlarmState ended = state with
        {
            People = people,
            Cancelled = cancelled,
        };
        return new TestAlarmStep(Finish(ended, at), actions);
    }

    private static TestAlarmStep Settle(
        TestAlarmState state,
        string personId,
        Func<AlarmPerson, AlarmPerson> change,
        DateTimeOffset at,
        IReadOnlyList<AlarmAction> actions
    )
    {
        List<AlarmPerson> people =
        [
            .. state.People.Select(person =>
                person.PersonId == personId ? change(person) : person
            ),
        ];
        return new TestAlarmStep(
            Finish(state with { People = people }, at),
            actions
        );
    }

    // Sets the outcome once nobody is Pending or Sent; until then the test is
    // still running.
    private static TestAlarmState Finish(
        TestAlarmState state,
        DateTimeOffset at
    )
    {
        if (
            state.People.Any(person =>
                person.State
                    is AlarmPersonState.Pending
                        or AlarmPersonState.Sent
            )
        )
        {
            return state;
        }

        int acknowledged = state.People.Count(person =>
            person.State == AlarmPersonState.Acknowledged
        );
        bool anyDelivered = state.People.Any(person =>
            person.State
                is AlarmPersonState.Acknowledged
                    or AlarmPersonState.Expired
        );
        TestAlarmOutcome outcome =
            !anyDelivered ? TestAlarmOutcome.DeliveryFailed
            : acknowledged == state.People.Count
                ? TestAlarmOutcome.AllAcknowledged
            : acknowledged > 0 ? TestAlarmOutcome.SomeAcknowledged
            : TestAlarmOutcome.NoneAcknowledged;
        return state with { Outcome = outcome, FinishedAt = at };
    }

    private static DateTimeOffset Clamp(
        DateTimeOffset value,
        DateTimeOffset low,
        DateTimeOffset high
    ) =>
        value < low ? low
        : value > high ? high
        : value;
}
