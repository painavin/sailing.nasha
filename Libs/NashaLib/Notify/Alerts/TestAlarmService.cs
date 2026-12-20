/*
 * Module Name
 *
 *      TestAlarmService.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 10
 *
 * Abstract
 *
 *      Drives the test alarm state machine: checks every recipient's Pushover
 *      key (nothing is sent), rings everyone with a working subscription at
 *      once at emergency priority, emails the ones with an alert email
 *      (information only), then follows the receipts until all are acknowledged
 *      or the time runs out and cancels the rest. One test at a time, with a
 *      cool-down. Polling happens when the Owner's page asks (GET) and from a
 *      once-a-minute timer in NashaFn; locally there is no timer, so the page
 *      does it. Audit entries name people only. Nothing here swallows a
 *      failure: a failed check, send, read or cancel is shown to the Owner.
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
using Microsoft.Extensions.Logging;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Notify;

public static class TestAlarmLimits
{
    [FixedLimit(
        FixedLimitArea.Requests,
        "How long after one test alarm finishes the next one may be sent",
        "seconds"
    )]
    public const int CooldownSeconds = 120;

    [FixedLimit(
        FixedLimitArea.Requests,
        "How many finished test alarms are kept to show",
        "tests"
    )]
    public const int HistoryKept = 5;

    [FixedLimit(
        FixedLimitArea.Audit,
        "Longest person name written to the audit log for a test alarm",
        "characters"
    )]
    public const int MaxAuditName = 40;
}

public static class TestAlarmAudit
{
    public const string Sent = "alert.test.sent";

    public const string Result = "alert.test.result";

    public const string TargetType = "alert-test";
}

public sealed class TestAlarmService(
    IAlertRecipients recipients,
    IPushoverClient pushover,
    IAlertMailer mailer,
    ISettingsReader settings,
    ITestAlarmStore store,
    IAuditLog audit,
    TimeProvider timeProvider,
    ILogger<TestAlarmService> logger
)
{
    public const string Title = "SV Nasha test alarm";

    public const string Body =
        "This is a TEST alarm from SV Nasha. Nothing is wrong. Please acknowledge it so we know your phone rang.";

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<Result<TestAlarmRecord>> StartAsync(
        string actor,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            Result<StoredTestAlarm?> read = await store.GetAsync(
                Vessels.Nasha,
                cancellationToken
            );
            if (read.IsFailure)
            {
                return read.Error;
            }

            StoredTestAlarm? stored = read.Value;
            if (stored?.Record.Current is { } existing)
            {
                // A test whose time has passed finishes now, so it never blocks
                // the next one.
                Result<StoredTestAlarm> advanced = await AdvanceStoredAsync(
                    stored,
                    cancellationToken
                );
                if (advanced.IsFailure)
                {
                    return advanced.Error;
                }

                stored = advanced.Value;
                existing = stored.Record.Current!;
                DateTimeOffset now = timeProvider.GetUtcNow();
                if (!existing.State.IsFinished)
                {
                    return Error.Busy(
                        "A test alarm is already running. Wait for it to finish."
                    );
                }

                if (existing.CancelPendingPersonIds.Count > 0)
                {
                    return Error.Busy(
                        "The last test alarm was stopped, but a phone may still be ringing: the cancel is being tried again. Wait a few minutes."
                    );
                }

                // A finish time in the future (the clock went back) is not a
                // reason to block for longer than the cool-down.
                TimeSpan since =
                    now
                    - existing.State.FinishedAt.GetValueOrDefault(
                        DateTimeOffset.MinValue
                    );
                TimeSpan cooldown = TimeSpan.FromSeconds(
                    TestAlarmLimits.CooldownSeconds
                );
                if (since >= TimeSpan.Zero && since < cooldown)
                {
                    int wait = (int)
                        Math.Ceiling((cooldown - since).TotalSeconds);
                    return Error.RateLimited(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"The last test alarm only just finished. Wait {wait} more seconds before sending another."
                        )
                    );
                }
            }

            return await StartNewAsync(actor, stored, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    // The running test and the last results; a running test is advanced first,
    // so the answer is as current as Pushover's receipts.
    public async Task<Result<TestAlarmRecord>> GetAsync(
        CancellationToken cancellationToken
    )
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Result<StoredTestAlarm?> read = await store.GetAsync(
                Vessels.Nasha,
                cancellationToken
            );
            if (read.IsFailure)
            {
                return read.Error;
            }

            if (read.Value is not { } stored)
            {
                return new TestAlarmRecord(Vessels.Nasha);
            }

            Result<StoredTestAlarm> advanced = await AdvanceStoredAsync(
                stored,
                cancellationToken
            );
            return advanced.IsFailure ? advanced.Error : advanced.Value.Record;
        }
        finally
        {
            _gate.Release();
        }
    }

    // For the timer: the same advance with nothing to answer.
    public async Task<Result> AdvanceAsync(CancellationToken cancellationToken)
    {
        Result<TestAlarmRecord> advanced = await GetAsync(cancellationToken);
        return advanced.IsFailure ? advanced.Error : Result.Success();
    }

    private async Task<Result<TestAlarmRecord>> StartNewAsync(
        string actor,
        StoredTestAlarm? previous,
        CancellationToken cancellationToken
    )
    {
        // Unset or empty recipients throw here, loudly and by design (open item
        // 40).
        SettingsSnapshot snapshot = await settings.GetAsync(cancellationToken);
        snapshot.Effective(SettingKeys.AlertRecipients);
        TimeSpan escalate = TimeSpan.FromMinutes(
            snapshot.Get<int>(SettingKeys.AlertEscalateMinutes)
        );

        Result<AlertRecipientList> listed =
            await recipients.ListWithSkippedAsync(cancellationToken);
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        // Before anything is sent, every key is checked; a dead one is cleared
        // and named, and nobody is rung with it.
        List<AlertRecipient> working = new();
        List<string> cleared = new();
        List<AlarmPerson> notRung =
        [
            .. listed.Value.Skipped.Select(skip => new AlarmPerson(
                skip.PersonId,
                skip.DisplayName
            )
            {
                State = AlarmPersonState.Failed,
                Failure = skip.Reason,
            }),
        ];
        foreach (AlertRecipient recipient in listed.Value.Recipients)
        {
            if (string.IsNullOrWhiteSpace(recipient.PushoverKey))
            {
                working.Add(recipient);
                continue;
            }

            Result<PushoverUserCheck> check = await pushover.ValidateAsync(
                recipient.PushoverKey,
                cancellationToken
            );
            if (check.IsFailure)
            {
                return Error.Conflict(
                    $"The test alarm was not sent, because Pushover could not check the subscriptions: {check.Error.Message}"
                );
            }

            if (check.Value.Valid)
            {
                working.Add(recipient);
                continue;
            }

            Result removed = await recipients.ClearPushoverKeyAsync(
                recipient.PersonId,
                "Pushover says the key is no longer valid (checked before a test alarm).",
                cancellationToken
            );
            if (removed.IsFailure)
            {
                return Error.Conflict(
                    $"The test alarm was not sent: the dead Pushover subscription of {recipient.DisplayName} could not be cleared ({removed.Error.Message})."
                );
            }

            cleared.Add(recipient.DisplayName);
            notRung.Add(
                new AlarmPerson(recipient.PersonId, recipient.DisplayName)
                {
                    State = AlarmPersonState.Failed,
                    Failure =
                        "Their Pushover subscription no longer worked and was removed.",
                }
            );
            working.Add(recipient with { PushoverKey = null });
        }

        List<AlertRecipient> ringing =
        [
            .. working.Where(recipient =>
                !string.IsNullOrWhiteSpace(recipient.PushoverKey)
            ),
        ];
        if (ringing.Count == 0)
        {
            string clearedNote =
                cleared.Count == 0
                    ? string.Empty
                    : $" The Pushover subscription of {string.Join(", ", cleared)} no longer works and was removed; they need to subscribe again.";
            return Error.Validation(
                "Nobody on the alert list has a working Pushover subscription, so no test alarm was sent."
                    + clearedNote
            );
        }

        EmergencyTiming timing = EmergencyTiming.For(escalate);
        DateTimeOffset now = timeProvider.GetUtcNow();
        string id = Guid.NewGuid().ToString("N");
        Result<TestAlarmStep> started = TestAlarmMachine.Start(
            id,
            [
                .. ringing.Select(recipient => new AlarmPerson(
                    recipient.PersonId,
                    recipient.DisplayName
                )),
            ],
            now,
            timing.Expire
        );
        if (started.IsFailure)
        {
            return started.Error;
        }

        // Everyone listed who was not rung stays in the run as Failed, so the
        // outcome can never be all acknowledged without them.
        DateTimeOffset startedAt = started.Value.State.StartedAt;
        TestAlarmState withSkipped = started.Value.State with
        {
            People =
            [
                .. started.Value.State.People,
                .. notRung.Select(person =>
                    person with
                    {
                        EndedAt = startedAt,
                    }
                ),
            ],
        };
        // They get the information email only; the page says "email only, not
        // rung" and the outcome ignores them.
        HashSet<string> clearedIds =
        [
            .. notRung.Select(person => person.PersonId),
        ];
        string[] emailOnly =
        [
            .. working
                .Where(recipient =>
                    string.IsNullOrWhiteSpace(recipient.PushoverKey)
                    && !string.IsNullOrWhiteSpace(recipient.AlertEmail)
                    && !clearedIds.Contains(recipient.PersonId)
                )
                .Select(recipient => recipient.DisplayName),
        ];
        TestAlarmRun run = new(withSkipped, actor)
        {
            ClearedNames = [.. cleared],
            EmailOnlyNames = emailOnly,
        };
        List<TestAlarmSummary> history = [.. (previous?.Record.History ?? [])];
        if (previous?.Record.Current is { State.IsFinished: true } finished)
        {
            history.Insert(
                0,
                Summarise(finished.State) with
                {
                    EmailOnlyNames = finished.EmailOnlyNames,
                }
            );
        }

        TestAlarmRecord record = new(Vessels.Nasha)
        {
            Current = run,
            History = [.. history.Take(TestAlarmLimits.HistoryKept)],
        };
        Result<StoredTestAlarm> saved = await SaveAsync(
            record,
            previous?.ETag,
            cancellationToken
        );
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        string etag = saved.Value.ETag;
        try
        {
            await audit.AppendAsync(
                SentEntry(run, ringing, working, cleared, now),
                cancellationToken
            );
        }
        catch
        {
            // Nothing was sent: close the record so it does not sit "running",
            // then fail loudly.
            TestAlarmStep stopped = TestAlarmMachine.Apply(
                run.State,
                new AlarmCancel(),
                timeProvider.GetUtcNow()
            );
            await store.TryWriteAsync(
                Vessels.Nasha,
                record with
                {
                    Current = run with
                    {
                        State = stopped.State,
                        ResultAudited = true,
                    },
                },
                etag,
                CancellationToken.None
            );
            throw;
        }

        // The phones first, one send each; every outcome is stored as it
        // happens, and a phone is never left ringing with no record.
        RingContext ring = new(
            run,
            started.Value with
            {
                State = withSkipped,
            },
            record,
            etag
        );
        // Every tag is built first: a bad id stops the run before anyone rings.
        Dictionary<string, string> tags = new(StringComparer.Ordinal);
        foreach (AlertRecipient recipient in ringing)
        {
            try
            {
                tags[recipient.PersonId] = TagOf(id, recipient.PersonId);
            }
            catch (ArgumentException)
            {
                return await AbortAsync(
                    ring.Run,
                    $"the id of {recipient.DisplayName} cannot be used as a tag",
                    null
                );
            }
        }

        foreach (AlertRecipient recipient in ringing)
        {
            string? abortReason;
            try
            {
                abortReason = await RingOneAsync(
                    recipient,
                    id,
                    tags[recipient.PersonId],
                    timing,
                    ring,
                    cleared,
                    cancellationToken
                );
            }
            catch (OperationCanceledException)
            {
                // The client went away mid-run: cancel what has rung, then let
                // the cancellation go on.
                await AbortAsync(
                    ring.Run,
                    "the request was cancelled",
                    ring.InFlightTag
                );
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    "Test alarm step threw {ExceptionType}.",
                    exception.GetType().Name
                );
                return await AbortAsync(
                    ring.Run,
                    $"a step failed unexpectedly ({exception.GetType().Name})",
                    ring.InFlightTag
                );
            }

            if (abortReason is not null)
            {
                return await AbortAsync(
                    ring.Run,
                    abortReason,
                    ring.InFlightTag
                );
            }
        }

        run = ring.Run;
        record = ring.Record;
        etag = ring.ETag;
        run = run with
        {
            Emails = await SendEmailsAsync(working, cancellationToken),
        };
        Result<StoredTestAlarm> final = await SaveWithRetryAsync(
            record with
            {
                Current = run,
            },
            etag,
            stored =>
                stored.Record.Current is { } current && current.State.Id == id
                    ? stored.Record with
                    {
                        Current = current with
                        {
                            Emails = run.Emails,
                            ClearedNames = run.ClearedNames,
                            Problems =
                            [
                                .. current.Problems.Union(run.Problems),
                            ],
                        },
                    }
                    : null,
            cancellationToken
        );
        if (final.IsFailure)
        {
            return final.Error;
        }

        return await FinishIfDoneAsync(final.Value, cancellationToken);
    }

    private sealed class RingContext(
        TestAlarmRun run,
        TestAlarmStep step,
        TestAlarmRecord record,
        string etag
    )
    {
        public TestAlarmRun Run { get; set; } = run;

        public TestAlarmStep Step { get; set; } = step;

        public TestAlarmRecord Record { get; set; } = record;

        public string ETag { get; set; } = etag;

        // Set from the start of a send until it answers; still set when it is
        // cut off or throws, so the abort cancels that one person's tag.
        public string? InFlightTag { get; set; }
    }

    // One person: send, apply, clear a dead key, save. The context is updated
    // before each later I/O, so a throw leaves it holding every receipt rung so
    // far. Returns the reason to abort, or null to go on.
    private async Task<string?> RingOneAsync(
        AlertRecipient recipient,
        string id,
        string tag,
        EmergencyTiming timing,
        RingContext ring,
        List<string> cleared,
        CancellationToken cancellationToken
    )
    {
        AlarmEvent outcome;
        string? fatal = null;
        string? doubtProblem = null;
        try
        {
            ring.InFlightTag = tag;
            (outcome, fatal, doubtProblem) = await SendOneAsync(
                recipient,
                tag,
                timing,
                cancellationToken
            );
            ring.InFlightTag = null;
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            logger.LogError(
                "Test alarm send threw {ExceptionType}.",
                exception.GetType().Name
            );
            outcome = new AlarmSendFailed(
                recipient.PersonId,
                "The send failed unexpectedly."
            );
            fatal = $"a send failed unexpectedly ({exception.GetType().Name})";
        }

        if (fatal is not null)
        {
            return fatal;
        }

        ring.Step = TestAlarmMachine.Apply(
            ring.Step.State,
            outcome,
            timeProvider.GetUtcNow()
        );
        ring.Run = ring.Run with
        {
            State = ring.Step.State,
            Problems = AddProblem([.. ring.Run.Problems], doubtProblem),
        };
        if (outcome is AlarmSendFailed { KeyInvalid: true })
        {
            Result removed = await recipients.ClearPushoverKeyAsync(
                recipient.PersonId,
                "Pushover refused the key when a test alarm was sent.",
                cancellationToken
            );
            cleared.Add(recipient.DisplayName);
            ring.Run = ring.Run with
            {
                Problems = AddProblem(
                    [.. ring.Run.Problems],
                    removed.IsFailure
                        ? $"The dead Pushover subscription of {recipient.DisplayName} could not be cleared: {removed.Error.Message}"
                        : null
                ),
            };
        }

        ring.Run = ring.Run with { ClearedNames = [.. cleared] };
        TestAlarmRun sentRun = ring.Run;
        AlarmEvent applied = outcome;
        Result<StoredTestAlarm> progress = await SaveWithRetryAsync(
            ring.Record with
            {
                Current = sentRun,
            },
            ring.ETag,
            stored =>
                stored.Record.Current is { } current && current.State.Id == id
                    ? stored.Record with
                    {
                        Current = current with
                        {
                            State = TestAlarmMachine
                                .Apply(
                                    current.State,
                                    applied,
                                    timeProvider.GetUtcNow()
                                )
                                .State,
                            ClearedNames = sentRun.ClearedNames,
                            Problems =
                            [
                                .. current.Problems.Union(sentRun.Problems),
                            ],
                        },
                    }
                    : null,
            cancellationToken
        );
        if (progress.IsFailure)
        {
            return $"its record could not be saved ({progress.Error.Message})";
        }

        ring.ETag = progress.Value.ETag;
        ring.Record = progress.Value.Record;

        // Build on what is stored now, so a poll the timer wrote in between is
        // kept.
        ring.Step = ring.Step with { State = ring.Record.Current!.State };
        ring.Run = ring.Run with
        {
            State = ring.Step.State,
            Problems = [.. ring.Record.Current.Problems],
        };
        foreach (
            CancelReceiptAction cancel in ring.Step.Actions.OfType<CancelReceiptAction>()
        )
        {
            ring.Run = ring.Run with
            {
                Problems = AddProblem(
                    [.. ring.Run.Problems],
                    await CancelProblemAsync(cancel, cancellationToken)
                ),
            };
        }

        // The timer finished the run between a failed save and the retry: the
        // rebuild dropped the machine's cancel, so this receipt is cancelled
        // here.
        if (
            outcome is AlarmSent { Receipt: { } receipt } sent
            && ring.Step.State.People.FirstOrDefault(person =>
                person.PersonId == sent.PersonId
            )?.Receipt != receipt
        )
        {
            ring.Run = ring.Run with
            {
                Problems = AddProblem(
                    [.. ring.Run.Problems],
                    await CancelProblemAsync(
                        new CancelReceiptAction(sent.PersonId, receipt),
                        cancellationToken
                    )
                ),
            };
        }

        return null;
    }

    // Save; if that fails or is Busy, read what is stored now, rebuild the
    // change on top of it (never over it) and try once more.
    private async Task<Result<StoredTestAlarm>> SaveWithRetryAsync(
        TestAlarmRecord record,
        string? etag,
        Func<StoredTestAlarm, TestAlarmRecord?> rebuild,
        CancellationToken cancellationToken
    )
    {
        Result<StoredTestAlarm> first = await SaveAsync(
            record,
            etag,
            cancellationToken
        );
        if (first.IsSuccess)
        {
            return first;
        }

        Result<StoredTestAlarm?> reread = await store.GetAsync(
            Vessels.Nasha,
            cancellationToken
        );
        if (
            reread.IsFailure
            || reread.Value is not { } current
            || rebuild(current) is not { } merged
        )
        {
            return first;
        }

        return await SaveAsync(merged, current.ETag, cancellationToken);
    }

    // A phone is ringing and the record cannot say so: cancel every receipt of
    // this run, close the record if that can be done, audit it, and fail
    // loudly. Nothing here may stop the audit: a store that throws only means
    // the record stays as it was.
    private async Task<Error> AbortAsync(
        TestAlarmRun local,
        string reason,
        string? inFlightTag
    )
    {
        CancellationToken none = CancellationToken.None;
        DateTimeOffset now = timeProvider.GetUtcNow();
        TestAlarmStep stopped = TestAlarmMachine.Apply(
            local.State,
            new AlarmCancel(),
            now
        );
        List<string> problems = [.. local.Problems];
        List<string> notCancelledIds = new();
        foreach (
            CancelReceiptAction cancel in stopped.Actions.OfType<CancelReceiptAction>()
        )
        {
            string? problem;
            try
            {
                problem = await CancelProblemAsync(cancel, none);
            }
            catch (Exception exception)
            {
                logger.LogError(
                    "Test alarm cancel threw {ExceptionType}.",
                    exception.GetType().Name
                );
                problem =
                    $"A receipt could not be cancelled, so a phone may keep ringing until it runs out ({exception.GetType().Name}).";
            }

            if (problem is not null)
            {
                notCancelledIds.Add(cancel.PersonId);
                AddProblem(problems, problem);
            }
        }

        // A send cut off or thrown has no receipt; its own tag reaches it,
        // and no other person's receipt.
        string tagResult = string.Empty;
        if (inFlightTag is not null)
        {
            string? tagProblem;
            try
            {
                tagProblem = await CancelByTagProblemAsync(inFlightTag, none);
            }
            catch (Exception exception)
            {
                logger.LogError(
                    "Test alarm cancel by tag threw {ExceptionType}.",
                    exception.GetType().Name
                );
                tagProblem = TagCancelFailed(exception.GetType().Name);
            }

            tagResult = tagProblem is null
                ? "cancelled by tag"
                : "cancel by tag failed";
            AddProblem(problems, tagProblem);
        }

        AddProblem(problems, $"The test alarm was stopped because {reason}.");
        TestAlarmRun closed = local with
        {
            State = stopped.State,
            Problems = problems,
            ResultAudited = true,
            CancelPendingPersonIds = notCancelledIds,
            CancelRetriedAt = notCancelledIds.Count > 0 ? now : null,
        };
        bool stored = false;
        try
        {
            stored = await CloseRecordAsync(closed, local.State.Id, now, none);
        }
        catch (Exception exception)
        {
            logger.LogError(
                "Test alarm close threw {ExceptionType}.",
                exception.GetType().Name
            );
        }

        // Written after the receipts are cancelled, so a failing audit log
        // cannot leave a phone ringing; it still throws, loudly.
        await audit.AppendAsync(
            AbortEntry(closed, now, notCancelledIds.Count, tagResult),
            none
        );
        string tail =
            notCancelledIds.Count == 0
                ? "Every phone that had rung was told to stop."
                : $"{notCancelledIds.Count} receipt(s) could not be cancelled, so a phone may keep ringing until it runs out; the cancel is tried again.";
        if (tagResult == "cancel by tag failed")
        {
            tail +=
                " A send was cut off and its cancel by tag failed, so a phone may be ringing with no receipt.";
        }

        string kept = stored
            ? string.Empty
            : " The record itself could not be updated.";
        return Error.Conflict(
            $"The test alarm was stopped because {reason}. {tail}{kept}"
        );
    }

    // Two tries; never over a record that now holds a different run.
    private async Task<bool> CloseRecordAsync(
        TestAlarmRun closed,
        string runId,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        Result<StoredTestAlarm?> reread = await store.GetAsync(
            Vessels.Nasha,
            cancellationToken
        );
        for (
            int attemptIdx = 0;
            attemptIdx < 2 && reread.IsSuccess && reread.Value is { } current;
            attemptIdx++
        )
        {
            if (current.Record.Current is { } live && live.State.Id != runId)
            {
                return false;
            }

            TestAlarmRun merged = current.Record.Current is { } same
                ? closed with
                {
                    State = TestAlarmMachine
                        .Apply(same.State, new AlarmCancel(), now)
                        .State,
                }
                : closed;
            Result<bool> written = await store.TryWriteAsync(
                Vessels.Nasha,
                current.Record with
                {
                    Current = merged,
                },
                current.ETag,
                cancellationToken
            );
            if (written.IsSuccess && written.Value)
            {
                return true;
            }

            reread = await store.GetAsync(Vessels.Nasha, cancellationToken);
        }

        return false;
    }

    // Fatal: the secret store or the token could not be used, so no one else
    // could be rung either.
    private async Task<(
        AlarmEvent Event,
        string? Fatal,
        string? Problem
    )> SendOneAsync(
        AlertRecipient recipient,
        string tag,
        EmergencyTiming timing,
        CancellationToken cancellationToken
    )
    {
        PushoverMessage message = new(recipient.PushoverKey!, Body)
        {
            Title = Title,
            Priority = PushoverPriority.Emergency,
            Retry = timing.Retry,
            Expire = timing.Expire,
            Tag = tag,
        };
        Result<PushoverSent> sent = await pushover.SendAsync(
            message,
            cancellationToken
        );
        if (sent.IsFailure)
        {
            PushoverFailureKind? kind = PushoverErrors.KindOf(sent.Error);
            logger.LogWarning("Test alarm send failed ({Kind}).", kind);
            string text = sent.Error.Message;
            AlarmSendDoubt doubt = AlarmSendDoubt.None;
            string? problem = null;
            if (kind == PushoverFailureKind.Unavailable)
            {
                // Unknown outcome: Pushover may have accepted it. Cancel this
                // person's tag only, and never hide the failure above.
                string? tagProblem = await CancelByTagProblemAsync(
                    tag,
                    CancellationToken.None
                );
                doubt = tagProblem is null
                    ? AlarmSendDoubt.MayHaveRung
                    : AlarmSendDoubt.MayBeRinging;
                text = tagProblem is null
                    ? $"{text} It may have rung; it was cancelled by tag."
                    : $"{text} It may be ringing; cancel failed.";
                problem = tagProblem;
            }

            AlarmEvent failed = new AlarmSendFailed(
                recipient.PersonId,
                text,
                kind == PushoverFailureKind.InvalidUserKey,
                doubt
            );
            return (
                failed,
                kind == PushoverFailureKind.TokenMissing
                    ? $"the Pushover token could not be used ({sent.Error.Message})"
                    : null,
                problem
            );
        }

        return (
            new AlarmSent(recipient.PersonId, sent.Value.Receipt),
            null,
            null
        );
    }

    // One tag per person per run: a cancel by tag must reach only the send
    // in doubt. Pushover documents no tag limits, so be conservative.
    public const int MaxTagLength = 80;

    public static string TagOf(string runId, string personId)
    {
        string tag = $"test-{runId}-{personId}";
        if (
            tag.Length > MaxTagLength
            || !IsTagPart(runId)
            || !IsTagPart(personId)
        )
        {
            throw new ArgumentException(
                "A message tag takes only letters, digits, hyphens and "
                    + $"underscores, at most {MaxTagLength} characters in all."
            );
        }

        return tag;
    }

    private static bool IsTagPart(string part) =>
        part.Length > 0
        && part.All(letter =>
            char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_'
        );

    private static string TagCancelFailed(string why) =>
        $"A phone may be ringing with no receipt; cancel by tag failed: {why}";

    private async Task<string?> CancelByTagProblemAsync(
        string tag,
        CancellationToken cancellationToken
    )
    {
        Result cancelled = await pushover.CancelByTagAsync(
            tag,
            cancellationToken
        );
        return cancelled.IsFailure
            ? TagCancelFailed(cancelled.Error.Message)
            : null;
    }

    private async Task<IReadOnlyList<TestAlarmEmailResult>> SendEmailsAsync(
        IReadOnlyList<AlertRecipient> people,
        CancellationToken cancellationToken
    )
    {
        List<TestAlarmEmailResult> results = new();
        foreach (
            AlertRecipient recipient in people.Where(person =>
                !string.IsNullOrWhiteSpace(person.AlertEmail)
            )
        )
        {
            AlertEmail email = new(
                recipient.AlertEmail!,
                Title,
                "A test alarm was sent to the phones of the people on the SV Nasha alert list. Nothing is wrong.\n\nThis email is for information only: it cannot be acknowledged, and a real alarm is never sent by email alone."
            );
            Result sent = await mailer.SendAsync(email, cancellationToken);
            results.Add(
                new TestAlarmEmailResult(
                    recipient.PersonId,
                    recipient.DisplayName,
                    sent.IsSuccess,
                    sent.IsSuccess ? null : sent.Error.Message
                )
            );
            if (sent.IsFailure)
            {
                logger.LogWarning(
                    "Test alarm email failed ({Kind}).",
                    sent.Error.Kind
                );
            }
        }

        return results;
    }

    private async Task<Result<StoredTestAlarm>> AdvanceStoredAsync(
        StoredTestAlarm stored,
        CancellationToken cancellationToken
    )
    {
        if (stored.Record.Current is not { } run)
        {
            return stored;
        }

        if (run.State.IsFinished)
        {
            if (run.CancelPendingPersonIds.Count > 0)
            {
                Result<StoredTestAlarm> retried = await RetryCancelsAsync(
                    stored,
                    run,
                    cancellationToken
                );
                if (retried.IsFailure)
                {
                    return retried.Error;
                }

                stored = retried.Value;
            }

            Result<TestAlarmRecord> done = await FinishIfDoneAsync(
                stored,
                cancellationToken
            );
            return done.IsFailure
                ? done.Error
                : await ReloadAsync(stored, cancellationToken);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        TestAlarmState state = run.State;
        List<string> problems = [.. run.Problems];
        List<AlarmAction> actions = new();

        IReadOnlyList<AlarmAction> due = TestAlarmMachine.PollsDue(state, now);
        foreach (PollReceiptAction poll in due.OfType<PollReceiptAction>())
        {
            Result<PushoverReceipt> receipt = await pushover.GetReceiptAsync(
                poll.Receipt,
                cancellationToken
            );
            if (receipt.IsFailure)
            {
                AddProblem(
                    problems,
                    $"Pushover's receipt could not be read, so an acknowledgement may be missing here: {receipt.Error.Message}"
                );
                continue;
            }

            TestAlarmStep polled = TestAlarmMachine.Apply(
                state,
                new AlarmPolled(
                    poll.PersonId,
                    receipt.Value.Acknowledged,
                    receipt.Value.AcknowledgedAt,
                    receipt.Value.Expired
                ),
                now
            );
            state = polled.State;
            actions.AddRange(polled.Actions);
        }

        if (due.Count > 0)
        {
            // A poll round counts even when a read failed, so a failing
            // Pushover is not hammered faster than the limit.
            state = state with
            {
                LastPollAt = state.LastEventAt > now ? state.LastEventAt : now,
            };
        }

        TestAlarmStep ended = TestAlarmMachine.Apply(
            state,
            new AlarmTimeout(),
            now
        );
        state = ended.State;
        actions.AddRange(ended.Actions);

        // Nothing was due and nothing ended: no write, so a page that looks
        // every few seconds costs nothing.
        if (due.Count == 0 && !state.IsFinished)
        {
            return stored;
        }

        TestAlarmRun updated = run with { State = state, Problems = problems };
        foreach (
            CancelReceiptAction cancel in actions.OfType<CancelReceiptAction>()
        )
        {
            updated = updated with
            {
                Problems = AddProblem(
                    [.. updated.Problems],
                    await CancelProblemAsync(cancel, cancellationToken)
                ),
            };
        }

        Result<StoredTestAlarm> saved = await SaveAsync(
            stored.Record with
            {
                Current = updated,
            },
            stored.ETag,
            cancellationToken
        );
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        Result<TestAlarmRecord> finished = await FinishIfDoneAsync(
            saved.Value,
            cancellationToken
        );
        return finished.IsFailure
            ? finished.Error
            : await ReloadAsync(saved.Value, cancellationToken);
    }

    // An aborted run whose cancel failed: try again no faster than the poll
    // limit, until the receipt's own expiry; then audit the outcome once.
    private async Task<Result<StoredTestAlarm>> RetryCancelsAsync(
        StoredTestAlarm stored,
        TestAlarmRun run,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (
            run.CancelRetriedAt is { } last
            && now >= last
            && now - last < TimeSpan.FromSeconds(PushoverLimits.MinPollSeconds)
        )
        {
            return stored;
        }

        CancelRetryPlan plan = TestAlarmMachine.RetryCancels(
            run.State,
            run.CancelPendingPersonIds,
            now
        );
        List<string> stillPending = new();
        List<string> problems = [.. run.Problems];
        int cancelledNow = 0;
        foreach (CancelReceiptAction cancel in plan.Retry)
        {
            string? problem;
            try
            {
                problem = await CancelProblemAsync(cancel, cancellationToken);
            }
            catch (Exception exception)
                when (exception is not OperationCanceledException)
            {
                logger.LogError(
                    "Test alarm cancel retry threw {ExceptionType}.",
                    exception.GetType().Name
                );
                problem =
                    $"A receipt could not be cancelled, so a phone may keep ringing until it runs out ({exception.GetType().Name}).";
            }

            if (problem is null)
            {
                cancelledNow++;
            }
            else
            {
                stillPending.Add(cancel.PersonId);
                AddProblem(problems, problem);
            }
        }

        // Past the expiry the receipt is over by itself: stop retrying, and say
        // so once in the audit.
        int totalCancelled = run.CancelRetriedOk + cancelledNow;
        bool finished = stillPending.Count == 0 || plan.Retry.Count == 0;
        if (finished)
        {
            await audit.AppendAsync(
                CancelRetryEntry(
                    run,
                    totalCancelled,
                    plan.GivenUp.Count + stillPending.Count,
                    now
                ),
                cancellationToken
            );
        }

        TestAlarmRun updated = run with
        {
            CancelPendingPersonIds = finished ? [] : stillPending,
            CancelRetriedAt = now,
            CancelRetriedOk = finished ? 0 : totalCancelled,
            Problems = problems,
        };
        return await SaveAsync(
            stored.Record with
            {
                Current = updated,
            },
            stored.ETag,
            cancellationToken
        );
    }

    // The result entry is written once, after the test is finished; if it
    // cannot be written the call fails and the next one tries again.
    private async Task<Result<TestAlarmRecord>> FinishIfDoneAsync(
        StoredTestAlarm stored,
        CancellationToken cancellationToken
    )
    {
        if (
            stored.Record.Current
            is not { State.IsFinished: true, ResultAudited: false } run
        )
        {
            return stored.Record;
        }

        await audit.AppendAsync(ResultEntry(run), cancellationToken);
        TestAlarmRecord marked = stored.Record with
        {
            Current = run with { ResultAudited = true },
        };
        Result<StoredTestAlarm> saved = await SaveAsync(
            marked,
            stored.ETag,
            cancellationToken
        );
        return saved.IsFailure ? saved.Error : saved.Value.Record;
    }

    private async Task<Result<StoredTestAlarm>> ReloadAsync(
        StoredTestAlarm fallback,
        CancellationToken cancellationToken
    )
    {
        Result<StoredTestAlarm?> read = await store.GetAsync(
            Vessels.Nasha,
            cancellationToken
        );
        return read.IsFailure ? read.Error : read.Value ?? fallback;
    }

    private async Task<Result<StoredTestAlarm>> SaveAsync(
        TestAlarmRecord record,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        Result<bool> written = await store.TryWriteAsync(
            Vessels.Nasha,
            record,
            ifMatch,
            cancellationToken
        );
        if (written.IsFailure)
        {
            return written.Error;
        }

        if (!written.Value)
        {
            return Error.Busy(
                "The test alarm was changed by another request at the same moment. Look again in a few seconds."
            );
        }

        Result<StoredTestAlarm?> reread = await store.GetAsync(
            Vessels.Nasha,
            cancellationToken
        );
        if (reread.IsFailure)
        {
            return reread.Error;
        }

        return reread.Value is { } current
            ? current
            : Error.Conflict(
                "The test alarm record could not be read back after it was saved."
            );
    }

    private async Task<string?> CancelProblemAsync(
        CancelReceiptAction action,
        CancellationToken cancellationToken
    )
    {
        Result cancelled = await pushover.CancelAsync(
            action.Receipt,
            cancellationToken
        );
        return cancelled.IsFailure
            ? $"A receipt could not be cancelled, so a phone may keep ringing until it runs out: {cancelled.Error.Message}"
            : null;
    }

    private static List<string> AddProblem(List<string> problems, string? text)
    {
        if (
            text is not null
            && !problems.Contains(text, StringComparer.Ordinal)
            && problems.Count < 10
        )
        {
            problems.Add(text);
        }

        return problems;
    }

    public static TestAlarmSummary Summarise(TestAlarmState state) =>
        new(
            state.Id,
            state.StartedAt,
            state.FinishedAt,
            state.Outcome,
            state.Cancelled,
            [
                .. state.People.Select(person => new TestAlarmPersonSummary(
                    person.Label,
                    person.State,
                    person.SentAt,
                    person.AcknowledgedAt,
                    person.Failure
                )),
            ]
        );

    private static AuditEntry SentEntry(
        TestAlarmRun run,
        IReadOnlyList<AlertRecipient> ringing,
        IReadOnlyList<AlertRecipient> all,
        IReadOnlyList<string> cleared,
        DateTimeOffset at
    )
    {
        List<string> fields = new();
        fields.AddRange(
            ringing.Select(recipient => Field("rang", recipient.DisplayName))
        );
        fields.AddRange(
            all.Where(recipient =>
                    !string.IsNullOrWhiteSpace(recipient.AlertEmail)
                )
                .Select(recipient => Field("emailed", recipient.DisplayName))
        );
        fields.AddRange(cleared.Select(name => Field("key cleared", name)));
        return new AuditEntry(
            at,
            run.StartedBy,
            Vessels.Nasha,
            TestAlarmAudit.Sent,
            TestAlarmAudit.TargetType,
            run.State.Id,
            Cap(fields)
        );
    }

    private static AuditEntry AbortEntry(
        TestAlarmRun run,
        DateTimeOffset at,
        int notCancelled,
        string tagResult
    )
    {
        List<string> fields =
        [
            "outcome: Aborted, the run could not be recorded or continued",
            $"receipts not cancelled: {notCancelled}",
        ];
        if (tagResult.Length > 0)
        {
            fields.Add($"a send was in flight: {tagResult}");
        }

        fields.AddRange(
            run.State.People.Select(person =>
                Field(
                    person.State == AlarmPersonState.Acknowledged
                            ? "acknowledged"
                        : person.SentAt is null ? "never rung"
                        : "stopped",
                    person.Label
                )
            )
        );
        return new AuditEntry(
            at,
            run.StartedBy,
            Vessels.Nasha,
            TestAlarmAudit.Result,
            TestAlarmAudit.TargetType,
            run.State.Id,
            Cap(fields)
        );
    }

    private static AuditEntry CancelRetryEntry(
        TestAlarmRun run,
        int cancelledLater,
        int neverCancelled,
        DateTimeOffset at
    ) =>
        new(
            at,
            run.StartedBy,
            Vessels.Nasha,
            TestAlarmAudit.Result,
            TestAlarmAudit.TargetType,
            run.State.Id,
            [
                "outcome: Cancel retry finished",
                $"receipts cancelled on retry: {cancelledLater}",
                $"receipts not cancelled before they expired: {neverCancelled}",
            ]
        );

    private AuditEntry ResultEntry(TestAlarmRun run)
    {
        List<string> fields = [$"outcome: {run.State.Outcome}"];
        foreach (AlarmPerson person in run.State.People)
        {
            fields.Add(
                Field(
                    person.State switch
                    {
                        AlarmPersonState.Acknowledged => "acknowledged",
                        AlarmPersonState.Failed => person.Doubt switch
                        {
                            AlarmSendDoubt.MayHaveRung => "may have rung",
                            AlarmSendDoubt.MayBeRinging =>
                                "may be ringing, cancel failed",
                            _ => "failed",
                        },
                        _ => "not acknowledged",
                    },
                    person.Label
                )
            );
        }

        fields.AddRange(
            run.Emails.Where(email => !email.Sent)
                .Select(email => Field("email failed", email.Label))
        );
        return new AuditEntry(
            run.State.FinishedAt ?? timeProvider.GetUtcNow(),
            run.StartedBy,
            Vessels.Nasha,
            TestAlarmAudit.Result,
            TestAlarmAudit.TargetType,
            run.State.Id,
            Cap(fields)
        );
    }

    private static string Field(string what, string name)
    {
        string shown =
            name.Length > TestAlarmLimits.MaxAuditName
                ? name[..TestAlarmLimits.MaxAuditName]
                : name;
        return $"{what}: {shown}";
    }

    private static List<string> Cap(List<string> fields) =>
        [
            .. fields
                .Take(AuditLimits.MaxChangedFields)
                .Select(field =>
                    field.Length > AuditLimits.MaxFieldNameLength
                        ? field[..AuditLimits.MaxFieldNameLength]
                        : field
                ),
        ];
}
