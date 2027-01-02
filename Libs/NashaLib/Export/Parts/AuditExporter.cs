/*
 * Module Name
 *
 *      AuditExporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 9.1
 *      docs/architecture/export/sqlite-archive.md section 4.1
 *
 * Abstract
 *
 *      The audit part of an export: the vessel's own entries as written,
 *      once each, into audit_entries. Never the sim vessel, never an entry
 *      this site imported from elsewhere. Reads only; the audit log is never
 *      written.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

internal sealed class AuditExporter(IAuditRecordSource source)
{
    public static bool IsExportable(string vesselId) =>
        Vessels.IsKnown(vesselId) && vesselId != Vessels.Sim;

    public async Task<Result<ArchiveAuditCount>> ExportAsync(
        IArchiveWriter writer,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(writer);

        if (!IsExportable(vesselId))
        {
            return Error.Validation(
                "vessel",
                $"The audit of vessel '{vesselId}' is not exported."
            );
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        List<AuditRecord> batch = [];
        DateTimeOffset? first = null;
        DateTimeOffset? last = null;
        await foreach (
            AuditRecord record in source.ReadAllAsync(
                vesselId,
                cancellationToken
            )
        )
        {
            // The imported/ area is another site's history, not ours.
            if (record.Imported is not null)
            {
                continue;
            }

            if (record.Entry.VesselId != vesselId)
            {
                return Error.Validation(
                    "audit",
                    $"Audit entry {record.EntryId} is filed under vessel '{vesselId}' but belongs to another; the export stopped."
                );
            }

            // A retried append can leave one line twice in a blob.
            if (!seen.Add(record.EntryId))
            {
                continue;
            }

            batch.Add(record);
            DateTimeOffset at = record.Entry.At;
            first = first is null || at < first ? at : first;
            last = last is null || at > last ? at : last;
            if (batch.Count >= ArchiveFileFormat.AuditBlockLines)
            {
                await writer.AddAuditEntriesAsync(batch, cancellationToken);
                batch = [];
            }
        }

        if (batch.Count > 0)
        {
            await writer.AddAuditEntriesAsync(batch, cancellationToken);
        }

        return new ArchiveAuditCount(seen.Count, first, last);
    }
}
