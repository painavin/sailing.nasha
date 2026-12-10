/*
 * Module Name
 *
 *      ApiTiming.cs
 *
 * Abstract
 *
 *      Starts a RequestTimer for each API call and, when it ends, logs a structured warning for any call over
 *      SlowThreshold and an information line for the cold-start call. Hosts call Begin and Finish only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

using Microsoft.Extensions.Logging;

namespace NashaApi.Helpers;

public sealed class ApiTiming(TimeProvider clock, ProcessInfo process, ILogger<ApiTiming> logger)
{
    // The one place the slow-call threshold is set; the runbook names it and never repeats the number.
    public static readonly TimeSpan SlowThreshold = TimeSpan.FromSeconds(3);

    public RequestTimer Begin(string functionName)
    {
        ArgumentException.ThrowIfNullOrEmpty(functionName);
        return new RequestTimer(functionName, clock, process);
    }

    // The message prefixes ApiSlow and ApiColdStart are what the runbook's KQL matches on.
    public void Finish(RequestTimer timer, int statusCode)
    {
        ArgumentNullException.ThrowIfNull(timer);

        var elapsed = timer.Elapsed;
        var totalMs = (long)elapsed.TotalMilliseconds;
        var phases = timer.PhaseSummary();

        if (elapsed > SlowThreshold)
        {
            logger.LogWarning(
                "ApiSlow {FunctionName} took {TotalMs} ms (status {StatusCode}, coldStart {ColdStart}, processAgeMs {ProcessAgeMs}, phases {Phases})",
                timer.FunctionName, totalMs, statusCode, timer.IsColdStart, (long)process.Age.TotalMilliseconds, phases);
        }

        if (timer.ColdStart is { } coldStart)
        {
            logger.LogInformation(
                "ApiColdStart {FunctionName} first request of the process took {TotalMs} ms, {ColdStartMs} ms after process start (status {StatusCode}, phases {Phases})",
                timer.FunctionName, totalMs, (long)coldStart.TotalMilliseconds, statusCode, phases);
        }
    }
}
