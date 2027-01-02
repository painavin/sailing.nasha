/*
 * Module Name
 *
 *      AuditPartExporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 9.1
 *
 * Abstract
 *
 *      The audit part as an archive part: runs AuditExporter and records its
 *      count in the manifest. The simulated vessel is never exported.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

internal sealed class AuditPartExporter(Lazy<IAuditRecordSource> source)
    : IArchiveExporter
{
    public string Name => ArchivePartNames.Audit;

    public async Task<Result> ExportAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(manifest);

        if (context.Archive is null)
        {
            return Error.Validation("The audit part needs an archive.");
        }

        if (!AuditExporter.IsExportable(context.VesselId))
        {
            // Named on its own, the part is refused; in a whole export it
            // is left out and the archive has no audit part.
            if (context.OnlyPart is not null)
            {
                return Error.Validation(
                    $"The audit of vessel '{context.VesselId}' is not exported."
                );
            }

            await context.Out.WriteLineAsync(
                $"  audit: not exported for vessel {context.VesselId}."
            );
            return Result.Success();
        }

        Result<ArchiveAuditCount> done = await new AuditExporter(
            source.Value
        ).ExportAsync(context.Archive, context.VesselId, cancellationToken);
        if (done.IsFailure)
        {
            return done.Error;
        }

        manifest.SetAudit(done.Value);
        await context.Out.WriteLineAsync(
            $"  audit: {done.Value.Count} entries"
        );
        return Result.Success();
    }
}
