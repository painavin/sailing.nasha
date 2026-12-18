/*
 * Module Name
 *
 *      VisitRollup.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *
 * Abstract
 *
 *      The nightly timer, 00:10 UTC: adds the complete days not yet added
 *      to the lifetime visit totals. It only drives VisitRollupService.
 *      NashaWeb has no timers; locally use `NashaApp job run VisitRollup`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Functions.Worker;
using NashaLib.Common;
using NashaLib.Common.Visits;

namespace NashaFn.Timers;

public sealed class VisitRollup(VisitRollupService service)
{
    public const string Schedule = "0 10 0 * * *";

    [Function(nameof(VisitRollup))]
    public async Task Run(
        [TimerTrigger(Schedule)] TimerInfo timer,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(timer);

        Result<VisitRollupOutcome> rolled = await service.RunAsync(
            cancellationToken
        );
        if (rolled.IsFailure)
        {
            // Fails the run so Application Insights shows it; the next run
            // catches the missed day up.
            throw new InvalidOperationException(
                $"The visit roll-up failed: {rolled.Error.Message}"
            );
        }
    }
}
