/*
 * Module Name
 *
 *      ProcessApi.cs
 *
 * Abstract
 *
 *      The Process positions button (D8): Owner only, checked first on every call. Runs the same ProcessRunner the queue
 *      uses, as the signed-in owner, and answers in plain words with counts only: never a position, a zone or a time inside
 *      the log. A rebuild needs an explicit confirm, and a second one when it would make hidden passages visible again (S5); a live run answers 409.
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
using Microsoft.Extensions.Options;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;


namespace NashaApi.Apis;

public static class ProcessRoutes
{
    public const string Process = "tracking/process";

    public const string Last = "tracking/process/last";

    // Two booleans: a request body above this is refused unread.
    [FixedLimit(FixedLimitArea.Requests, "Largest body the Process positions call accepts", "bytes")]
    public const int MaxRequestBytes = 1024;
}

// ConfirmHidden (S5) accepts that hidden passages with no matching leg after a rebuild become visible again.
public sealed record ProcessPositionsRequest(bool Rebuild = false, bool Confirm = false, bool ConfirmHidden = false);

public sealed record ProcessStepResponse(string Name, string Status, IReadOnlyDictionary<string, int> Counts);

// Message is composed here from the counts, so both hosts and the page say the same thing.
public sealed record ProcessRunResponse(
    string Status,
    string Message,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    IReadOnlyList<ProcessStepResponse> Steps);

// LateGpsFixes: written GPS fixes older than the newest segment, which only a Rebuild reprocesses (a count, no time or place).
public sealed record ProcessLastResponse(ProcessRunResponse? Last, bool Running, bool Requested, string NextRun, int LateGpsFixes);

public sealed class ProcessApi(
    ProcessRunner runner,
    IProcessRunStore store,
    IOptionsMonitor<ProcessOptions> options,
    RoleGuard roleGuard,
    TimeProvider timeProvider)
{
    public const string ConfirmMessage = "A rebuild replaces every stored leg and stay, so it needs to be confirmed.";

    // The role check every call starts with, so a host can run it before reading a body.
    public Result<IReadOnlySet<Role>> CheckAccess(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return roleGuard.RequireRole(principal, Role.Owner);
    }

    public async Task<Result<ProcessRunResponse>> RunAsync(NashaPrincipal principal, ProcessPositionsRequest? request, CancellationToken cancellationToken)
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

        if (request.Rebuild && !request.Confirm)
        {
            return Error.Validation("confirm", ConfirmMessage);
        }

        // S5: say how many hidden passages, hidden Stays and Stay kinds the rebuild would lose before anything is changed.
        if (request.Rebuild && !request.ConfirmHidden)
        {
            Result<OwnerChoiceLoss> lost = await runner.PreviewHiddenLossAsync(Vessels.Nasha, cancellationToken);
            if (lost.IsFailure)
            {
                return lost.Error;
            }

            if (lost.Value.Total > 0)
            {
                return Error.Validation("confirmHidden", PassageLogProcessor.LossMessage(lost.Value));
            }
        }

        string actor = principal.User?.Value ?? throw new InvalidOperationException("A processing run reached the service without a signed-in actor.");
        Result<ProcessRunSummary> ran = await runner.RunAsync(
            Vessels.Nasha, new ProcessRunRequest(actor, ProcessRunSource.Button) { Rebuild = request.Rebuild, ConfirmHiddenLoss = request.ConfirmHidden }, cancellationToken);
        if (ran.IsFailure)
        {
            return ProcessRunner.AsBusy(ran.Error);
        }

        return ToResponse(ran.Value);
    }

    public async Task<Result<ProcessLastResponse>> LastAsync(NashaPrincipal principal, CancellationToken cancellationToken)
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<StoredRun?> read = await store.GetAsync(Vessels.Nasha, cancellationToken);
        if (read.IsFailure)
        {
            return read.Error;
        }

        TrackingRun? run = read.Value?.Run;
        bool running = run is { State: ProcessRunState.Running, LeaseUntil: { } until } && until > timeProvider.GetUtcNow();
        return new ProcessLastResponse(
            run?.LastSummary is { } summary ? ToResponse(summary) : null,
            running,
            run?.Requested ?? false,
            NextRunWords(options.CurrentValue.DelayMinutes),
            run?.LateGpsFixes ?? 0);
    }

    public static string NextRunWords(int delayMinutes) =>
        string.Create(CultureInfo.InvariantCulture, $"The next run starts about {delayMinutes} {Plural(delayMinutes, "minute")} after new positions arrive.");

    public static ProcessRunResponse ToResponse(ProcessRunSummary summary) => new(
        summary.Status.ToString().ToLowerInvariant(),
        Words(summary),
        summary.StartedAt.ToUniversalTime(),
        summary.FinishedAt.ToUniversalTime(),
        [.. summary.Steps.Select(step => new ProcessStepResponse(step.Name, step.Status.ToString().ToLowerInvariant(), step.Counts))]);

    // Counts and fixed phrases only: the runner's own messages are not passed on, so nothing a step said can reach the page.
    public static string Words(ProcessRunSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        IReadOnlyList<ProcessStepSummary> steps = summary.Steps;
        switch (summary.Status)
        {
            case ProcessRunStatus.Done:
                return DoneWords(steps);
            case ProcessRunStatus.Skipped:
                return ProcessRunner.NoPositionsMessage;
            case ProcessRunStatus.Stopped:
                int finished = steps.Count(step => step.Status is ProcessStepStatus.Done or ProcessStepStatus.Skipped);
                string where = finished == 0 ? "before the first step finished" : string.Create(CultureInfo.InvariantCulture, $"after step {finished} of 2");
                return $"Stopped {where} because the time ran out. Press Process positions again to do the rest.";
            default:
                return summary.FailedStep is { } failed
                    ? string.Create(CultureInfo.InvariantCulture, $"Failed at step {failed} ({steps[failed - 1].Name}).")
                        + (failed == 1 ? " Nothing was changed." : " The earlier steps are saved; the later ones did not run.")
                        + " Try again; if it keeps failing, use Rebuild."
                    : "The last run did not finish.";
        }
    }

    private static string DoneWords(IReadOnlyList<ProcessStepSummary> steps)
    {
        ProcessStepSummary? log = steps.FirstOrDefault(step => step.Name == ProcessRunner.PassageLogStep);
        int legs = log?.Counts.GetValueOrDefault("legs") ?? 0;
        int stays = log?.Counts.GetValueOrDefault("stays") ?? 0;
        string text = string.Create(CultureInfo.InvariantCulture, $"Done: {legs} {Plural(legs, "leg")} and {stays} {Plural(stays, "stay")}");
        int lost = log?.Counts.GetValueOrDefault("hiddenLost") ?? 0;
        if (lost > 0)
        {
            text += string.Create(CultureInfo.InvariantCulture, $"; {lost} hidden {Plural(lost, "passage")} had no matching leg (a leg over the same time is hidden in its place): check the passages and hide again any you want hidden");
        }

        text += "; stats updated.";
        return text;
    }

    private static string Plural(int count, string noun) => count == 1 ? noun : noun + "s";
}
