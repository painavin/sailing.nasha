/*
 * Module Name
 *
 *      IAuditImportTarget.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 9.3
 *
 * Abstract
 *
 *      Where imported audit entries go: blob then search copy, or SQLite rows.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Common;

public interface IAuditImportTarget
{
    // Every entry id already imported under this source, to skip a re-run.
    Task<IReadOnlySet<string>> ExistingEntryIdsAsync(
        string source,
        string vesselId,
        CancellationToken cancellationToken
    );

    // Writes the records (each carries its ImportMark) under the imported
    // area, never into a day blob. Throws on failure.
    Task AppendBatchAsync(
        string source,
        IReadOnlyList<AuditRecord> records,
        CancellationToken cancellationToken
    );

    // Writes the search copy with the same entry id. A failure is a Result
    // error, not an exception: the record is safe and the run goes on. A
    // target with no separate index answers success.
    Task<Result> IndexAsync(
        AuditRecord record,
        CancellationToken cancellationToken
    );
}
