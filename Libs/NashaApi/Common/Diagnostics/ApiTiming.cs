/*
 * Module Name
 *
 *      ApiTiming.cs
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 8
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      Starts a RequestTimer for each API call and, when it ends, logs a
 *      structured warning for any call over SlowThreshold and an information
 *      line for the cold-start call. Hosts call Begin and Finish only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.Extensions.Logging;
using NashaLib.Settings;

namespace NashaApi.Helpers;

public sealed class ApiTiming(
    TimeProvider clock,
    ProcessInfo process,
    ILogger<ApiTiming> logger
)
{
    // The one place the slow-call threshold is set; observability section 8
    // names it and never repeats the number.
    [FixedLimit(
        FixedLimitArea.Requests,
        "An API call slower than this is logged as slow"
    )]
    public static readonly TimeSpan SlowThreshold = TimeSpan.FromSeconds(3);

    public RequestTimer Begin(string functionName)
    {
        ArgumentException.ThrowIfNullOrEmpty(functionName);
        return new RequestTimer(functionName, clock, process);
    }

    // The message prefixes ApiSlow and ApiColdStart are what the KQL of
    // observability section 8 matches on.
    public void Finish(RequestTimer timer, int statusCode)
    {
        ArgumentNullException.ThrowIfNull(timer);

        TimeSpan elapsed = timer.Elapsed;
        long totalMs = (long)elapsed.TotalMilliseconds;
        string phases = timer.PhaseSummary();

        if (elapsed > SlowThreshold)
        {
            logger.LogWarning(
                "ApiSlow {FunctionName} took {TotalMs} ms (status {StatusCode}, coldStart {ColdStart}, processAgeMs {ProcessAgeMs}, phases {Phases})",
                timer.FunctionName,
                totalMs,
                statusCode,
                timer.IsColdStart,
                (long)process.Age.TotalMilliseconds,
                phases
            );
        }

        if (timer.ColdStart is { } coldStart)
        {
            logger.LogInformation(
                "ApiColdStart {FunctionName} first request of the process took {TotalMs} ms, {ColdStartMs} ms after process start (status {StatusCode}, phases {Phases})",
                timer.FunctionName,
                totalMs,
                (long)coldStart.TotalMilliseconds,
                statusCode,
                phases
            );
        }

        LogOutcome(timer, statusCode, totalMs);
    }

    // One line for every refused or failed call, so the error a person saw can
    // be matched to a reason. 401 and 403 are warnings (someone is somewhere
    // they shouldn't be); the other 4xx are information.
    private void LogOutcome(RequestTimer timer, int statusCode, long totalMs)
    {
        if (statusCode < 400)
        {
            return;
        }

        LogLevel level = statusCode is 401 or 403 or >= 500
            ? LogLevel.Warning
            : LogLevel.Information;
        RequestRefusal? refusal = timer.Refusal;
        logger.Log(
            level,
            "ApiOutcome {FunctionName} {Outcome} status {StatusCode} kind {ErrorKind} fields {Fields} reason {Reason} took {TotalMs} ms",
            timer.FunctionName,
            refusal is null ? "failed" : "refused",
            statusCode,
            refusal?.Kind.ToString() ?? "None",
            refusal?.Fields ?? string.Empty,
            refusal?.Reason ?? string.Empty,
            totalMs
        );
    }
}
