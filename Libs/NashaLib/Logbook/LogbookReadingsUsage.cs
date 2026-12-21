/*
 * Module Name
 *
 *      LogbookReadingsUsage.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 3
 *      docs/architecture/readings/readings.md section 4
 *
 * Abstract
 *
 *      The logbook's answer to Readings: how many maintenance jobs, of any
 *      status, follow a series. One count query; nothing is stored for it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Readings;

namespace NashaLib.Logbook;

public sealed class LogbookReadingsUsage(ILogbookStore store) : IReadingsUsage
{
    public Task<int> CountUsersAsync(
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    ) =>
        store.CountProjectsAsync(
            vesselId,
            ProjectFilter.Any with
            {
                Kind = ProjectKind.Maintenance,
                MeterId = seriesId,
            },
            cancellationToken
        );
}
