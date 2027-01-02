/*
 * Module Name
 *
 *      AuditPartImporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 9.3
 *
 * Abstract
 *
 *      The audit part as an archive part: the plan is AuditImporter's dry
 *      run, the apply its real run, paced on Azure and checked for write
 *      permission first. A missing search copy ends the run red.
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
using Microsoft.Extensions.Logging;
using NashaLib.Common;

namespace NashaLib.Export;

internal sealed class AuditPartImporter(
    // Lazy: a settings-only import never resolves the audit store.
    Lazy<IAuditImportTarget> target,
    RequestUnitPacer pacer,
    IBlobPermissionReader? permissions = null,
    ILogger<AuditPartImporter>? logger = null
) : IArchiveImporter
{
    public string Name => ArchivePartNames.Audit;

    public async Task<Result<PartImportPlan>> PlanAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        Result<AuditImportReport> run = await RunAsync(
            context,
            apply: false,
            cancellationToken
        );
        if (run.IsFailure)
        {
            return run.Error;
        }

        AuditImportReport report = run.Value;
        List<string> notes = [];
        if (report.SkippedBecause is { } why)
        {
            notes.Add(why);
            return new PartImportPlan(Name, [], [], notes);
        }

        notes.Add(
            $"The imported entries go under {report.Prefix} and cannot be removed for the retention period."
        );
        if (
            report.Written > 0
            && permissions is not null
            && context.Environment != NashaEnvironment.Local
        )
        {
            BlobWriteCheck check = await permissions.CheckWriteAsync(
                [StorageOptions.AuditContainer],
                cancellationToken
            );
            if (check.Missing.Count > 0)
            {
                return Error.Forbidden(
                    $"The signed-in account cannot write blobs ({BlobPermissionRules.WriteAction}) to the {StorageOptions.AuditContainer} container; it needs Storage Blob Data Contributor on it (docs/guides/deploy.md). Nothing was written."
                );
            }
        }

        return new PartImportPlan(
            Name,
            [new PlanCount("entries", report.Written, report.Skipped, 0)],
            [],
            notes
        );
    }

    public async Task<Result<PartImportOutcome>> ApplyAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        Result<AuditImportReport> run = await RunAsync(
            context,
            apply: true,
            cancellationToken
        );
        if (run.IsFailure)
        {
            return run.Error;
        }

        AuditImportReport report = run.Value;
        List<string> notes = [];
        if (report.SkippedBecause is { } why)
        {
            notes.Add(why);
        }

        foreach (string entryId in report.IndexMissingIds)
        {
            notes.Add($"search copy not written: {entryId}");
        }

        return new PartImportOutcome(
            Name,
            report.Written,
            report.Skipped,
            notes
        )
        {
            Counts = report.Counts,
            Failure = report.Status.IsFailure ? report.Status.Error : null,
        };
    }

    public async Task<PartVerifyResult> VerifyAppliedAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        // Everything is in the target when a dry run finds nothing to write.
        Result<AuditImportReport> run = await RunAsync(
            context,
            apply: false,
            cancellationToken
        );
        List<string> problems = [];
        if (run.IsFailure)
        {
            problems.Add(run.Error.Message);
        }
        else if (run.Value.Written > 0)
        {
            problems.Add(
                $"{run.Value.Written} audit entries are missing in the target"
            );
        }

        return new PartVerifyResult(Name, problems.Count == 0, problems);
    }

    private async Task<Result<AuditImportReport>> RunAsync(
        ImportContext context,
        bool apply,
        CancellationToken cancellationToken
    ) =>
        await new AuditImporter(
            target.Value,
            context.Clock,
            logger
        ).ImportAsync(
            context.Archive!,
            new AuditImportOptions
            {
                Source = context.SourceName,
                TargetVesselId = context.TargetVesselId,
                Apply = apply,
                // The RU pacing is for Cosmos; Local has nothing to pace.
                Pace =
                    context.Environment == NashaEnvironment.Local
                        ? null
                        : pacer.AfterRequestAsync,
            },
            cancellationToken
        );
}
