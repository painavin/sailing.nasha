/*
 * Module Name
 *
 *      IArchiveExporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 11
 *
 * Abstract
 *
 *      The export and verify steps of one part of an archive, and what they are given.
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

public sealed class ExportContext
{
    // The new archive folder (named ...-unfinished until the manifest is
    // written).
    public required string Folder { get; init; }

    public required string VesselId { get; init; }

    public required NashaEnvironment Environment { get; init; }

    public required TimeProvider Clock { get; init; }

    // The audit actor: the Owner's object id on prod, local:<user> elsewhere.
    public required string Actor { get; init; }

    public required TextWriter Out { get; init; }

    // A single part named on the command line (export settings), else null.
    public string? OnlyPart { get; init; }

    // Settings only: write the catalog defaults, not the stored values.
    public bool Template { get; init; }
}

public sealed class VerifyContext
{
    public required string Folder { get; init; }

    public required ArchiveManifest Manifest { get; init; }

    public required TextWriter Out { get; init; }
}

public sealed record PartVerifyResult(
    string Part,
    bool Ok,
    IReadOnlyList<string> Problems
);

// Writes one part into the archive folder and adds it to the manifest builder.
// A failure is a Result error: the run stops and the folder stays unfinished.
public interface IArchiveExporter
{
    string Name { get; }

    Task<Result> ExportAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        CancellationToken cancellationToken
    );

    // Re-reads the part from the folder and checks it against the manifest.
    Task<PartVerifyResult> VerifyAsync(
        VerifyContext context,
        CancellationToken cancellationToken
    );
}
