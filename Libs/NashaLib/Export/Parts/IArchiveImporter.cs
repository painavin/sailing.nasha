/*
 * Module Name
 *
 *      IArchiveImporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 5
 *
 * Abstract
 *
 *      The import steps of one part of an archive: the dry run, the apply and the read-back.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

public sealed class ImportContext
{
    public required string Folder { get; init; }

    public required ArchiveManifest Manifest { get; init; }

    // The vessel id in the target: the archive's own, or --as-vessel.
    public required string TargetVesselId { get; init; }

    public required NashaEnvironment Environment { get; init; }

    public required TimeProvider Clock { get; init; }

    public required string Actor { get; init; }

    public required TextWriter Out { get; init; }

    public bool Apply { get; init; }

    // Different documents or files in the target are replaced, not refused.
    public bool Overwrite { get; init; }

    // From --person-map; null when none was given.
    public PersonMapFile? PersonMap { get; init; }

    // A single part named on the command line (import settings), else null.
    public string? OnlyPart { get; init; }

    public bool RewritesVessel => TargetVesselId != Manifest.VesselId;
}

// One line of the dry-run report: how many items are new, the same or
// different in the target.
public sealed record PlanCount(string Item, int New, int Same, int Different);

public sealed record PartImportPlan(
    string Part,
    IReadOnlyList<PlanCount> Counts,
    // At most ExportOptions.MaxListedDifferences ids of different items.
    IReadOnlyList<string> Different,
    // Items tied to the old tenant that the Owner should look at.
    IReadOnlyList<string> Notes
);

public sealed record PartImportOutcome(
    string Part,
    int Written,
    int Skipped,
    IReadOnlyList<string> Notes
);

// The import runs every importer's plan first and refuses the whole archive
// on one error; only then, with Apply, does it call ApplyAsync in order.
public interface IArchiveImporter
{
    string Name { get; }

    Task<Result<PartImportPlan>> PlanAsync(
        ImportContext context,
        CancellationToken cancellationToken
    );

    Task<Result<PartImportOutcome>> ApplyAsync(
        ImportContext context,
        CancellationToken cancellationToken
    );

    // The verify pass after an apply: reads the target back and compares it
    // with the archive. Problems are differences; none means "0 differences".
    Task<PartVerifyResult> VerifyAppliedAsync(
        ImportContext context,
        CancellationToken cancellationToken
    );
}
