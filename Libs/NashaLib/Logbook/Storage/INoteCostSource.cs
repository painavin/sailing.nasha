/*
 * Module Name
 *
 *      INoteCostSource.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 10
 *
 * Abstract
 *
 *      What the Money card reads from the logbook: every note that has a
 *      cost, with its date, for the projects of one kind. Implemented by the
 *      Cosmos, SQLite and in-memory logbook stores.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Logbook;

public interface INoteCostSource
{
    Task<IReadOnlyList<NoteCost>> ListNoteCostsAsync(
        string vesselId,
        ProjectKind kind,
        CancellationToken cancellationToken
    );
}
