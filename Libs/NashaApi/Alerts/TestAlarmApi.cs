/*
 * Module Name
 *
 *      TestAlarmApi.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 10
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Abstract
 *
 *      The test alarm calls: start one, and read the running one and the last
 *      results. Owner only, checked first on every call so a host can run it
 *      before reading a body. Sending needs an explicit confirm because it
 *      rings real phones. Answers carry first names and outcomes only: never a
 *      Pushover key, an email address, a receipt or acknowledged_by.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Notify;
using NashaLib.Settings;

namespace NashaApi.Apis;

public static class TestAlarmRoutes
{
    public const string Test = "alerts/test";

    // One boolean: a request body above this is refused unread.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body the Send test alarm call accepts",
        "bytes"
    )]
    public const int MaxRequestBytes = 256;
}

public sealed record StartTestAlarmRequest(bool Confirm = false);

public sealed record TestAlarmPersonView(
    string Label,
    string State,
    DateTimeOffset? SentAt,
    DateTimeOffset? AcknowledgedAt,
    string? Failure
);

public sealed record TestAlarmEmailView(
    string Label,
    bool Sent,
    string? Failure
);

// Status is "running" or "finished"; Outcome is set once finished. Message says
// it in words, so both hosts and the page agree.
public sealed record TestAlarmView(
    string Id,
    string Status,
    string? Outcome,
    string Message,
    DateTimeOffset StartedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? FinishedAt,
    bool Cancelled,
    IReadOnlyList<TestAlarmPersonView> People,
    IReadOnlyList<TestAlarmEmailView> Emails,
    IReadOnlyList<string> ClearedKeys,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> EmailOnly
);

// Current is the running test, or the one that finished last; Previous are
// older finished ones, newest first.
public sealed record TestAlarmResponse(
    TestAlarmView? Current,
    IReadOnlyList<TestAlarmView> Previous,
    int CooldownSeconds
);

public sealed class TestAlarmApi(TestAlarmService service, RoleGuard roleGuard)
{
    public const string ConfirmMessage =
        "A test alarm rings the phones of everyone on the alert list, so it needs to be confirmed.";

    public Result<IReadOnlySet<Role>> CheckAccess(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return roleGuard.RequireRole(principal, Role.Owner);
    }

    public async Task<Result<TestAlarmResponse>> StartAsync(
        NashaPrincipal principal,
        StartTestAlarmRequest? request,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (request is null)
        {
            return Error.Validation("The request needs a JSON body.");
        }

        if (!request.Confirm)
        {
            return Error.Validation("confirm", ConfirmMessage);
        }

        string actor = principal.User?.Value
            ?? throw new InvalidOperationException(
                "A test alarm reached the service without a signed-in actor."
            );
        Result<TestAlarmRecord> started = await service.StartAsync(
            actor,
            cancellationToken
        );
        return started.IsFailure ? started.Error : ToResponse(started.Value);
    }

    public async Task<Result<TestAlarmResponse>> GetAsync(
        NashaPrincipal principal,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<TestAlarmRecord> read = await service.GetAsync(
            cancellationToken
        );
        return read.IsFailure ? read.Error : ToResponse(read.Value);
    }

    public static TestAlarmResponse ToResponse(TestAlarmRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new TestAlarmResponse(
            record.Current is { } current ? ToView(current) : null,
            [.. record.History.Select(ToView)],
            TestAlarmLimits.CooldownSeconds
        );
    }

    public static TestAlarmView ToView(TestAlarmRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        TestAlarmState state = run.State;
        return new TestAlarmView(
            state.Id,
            state.IsFinished ? "finished" : "running",
            state.IsFinished ? Camel(state.Outcome.ToString()) : null,
            Words(state) + EmailOnlyWords(run.EmailOnlyNames),
            state.StartedAt,
            state.ExpiresAt,
            state.FinishedAt,
            state.Cancelled,
            [
                .. state.People.Select(person => new TestAlarmPersonView(
                    person.Label,
                    Camel(person.State.ToString()),
                    person.SentAt,
                    person.AcknowledgedAt,
                    person.Failure
                )),
            ],
            [
                .. run.Emails.Select(email => new TestAlarmEmailView(
                    email.Label,
                    email.Sent,
                    email.Failure
                )),
            ],
            run.ClearedNames,
            run.Problems,
            run.EmailOnlyNames
        );
    }

    public static TestAlarmView ToView(TestAlarmSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        TestAlarmState asState = new(
            summary.Id,
            summary.StartedAt,
            summary.StartedAt,
            [
                .. summary.People.Select(person => new AlarmPerson(
                    string.Empty,
                    person.Label
                )
                {
                    State = person.State,
                    SentAt = person.SentAt,
                    AcknowledgedAt = person.AcknowledgedAt,
                    Failure = person.Failure,
                }),
            ]
        )
        {
            Outcome = summary.Outcome,
            FinishedAt = summary.FinishedAt,
            Cancelled = summary.Cancelled,
        };
        return ToView(
            new TestAlarmRun(asState, string.Empty)
            {
                EmailOnlyNames = summary.EmailOnlyNames,
            }
        );
    }

    // Said in words, but never part of the outcome.
    private static string EmailOnlyWords(IReadOnlyList<string> names) =>
        names.Count == 0
            ? string.Empty
            : $" Email only, not rung: {string.Join(", ", names)}.";

    private static string[] Labels(
        TestAlarmState state,
        AlarmSendDoubt doubt
    ) =>
        [
            .. state
                .People.Where(person => person.Doubt == doubt)
                .Select(person => person.Label),
        ];

    public static string Words(TestAlarmState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        int total = state.People.Count;
        int acknowledged = state.People.Count(person =>
            person.State == AlarmPersonState.Acknowledged
        );
        string[] silent =
        [
            .. state
                .People.Where(person =>
                    person.State
                        is not (
                            AlarmPersonState.Acknowledged
                            or AlarmPersonState.Failed
                        )
                )
                .Select(person => person.Label),
        ];
        string[] notRung =
        [
            .. state
                .People.Where(person =>
                    person.State == AlarmPersonState.Failed
                    && person.Doubt == AlarmSendDoubt.None
                )
                .Select(person => person.Label),
        ];
        string[] mayHaveRung = Labels(state, AlarmSendDoubt.MayHaveRung);
        string[] mayBeRinging = Labels(state, AlarmSendDoubt.MayBeRinging);

        // Someone listed who was never rung is said in words, whatever the rest
        // did.
        string notRungWords =
            notRung.Length == 0
                ? string.Empty
                : $" Not rung: {string.Join(", ", notRung)}.";
        notRungWords +=
            (
                mayHaveRung.Length == 0
                    ? string.Empty
                    : $" May have rung: {string.Join(", ", mayHaveRung)}."
            )
            + (
                mayBeRinging.Length == 0
                    ? string.Empty
                    : $" May be ringing; cancel failed: {string.Join(", ", mayBeRinging)}."
            );
        return state.Outcome switch
        {
            TestAlarmOutcome.Running => string.Create(
                CultureInfo.InvariantCulture,
                $"Waiting for acknowledgements: {acknowledged} of {total} so far.{notRungWords}"
            ),
            TestAlarmOutcome.AllAcknowledged => state.Cancelled
                ? "Stopped, with everyone acknowledged."
                : "Everyone acknowledged the test alarm.",
            TestAlarmOutcome.SomeAcknowledged => string.Create(
                CultureInfo.InvariantCulture,
                $"{acknowledged} of {total} acknowledged.{(silent.Length == 0 ? string.Empty : $" No acknowledgement from {string.Join(", ", silent)}.")}{notRungWords}"
            ),
            TestAlarmOutcome.NoneAcknowledged =>
                "Nobody acknowledged the test alarm." + notRungWords,
            _ => "The test alarm could not be delivered to anyone."
                + notRungWords,
        };
    }

    private static string Camel(string text) =>
        char.ToLowerInvariant(text[0]) + text[1..];
}
