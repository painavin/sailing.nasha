/*
 * Module Name
 *
 *      IArchiveExporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 6
 *
 * Abstract
 *
 *      The export step of one part of an archive, and what it is given.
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
    // The archive being written; null when the settings part is exported
    // alone, to its own JSON file.
    public IArchiveWriter? Archive { get; init; }

    // The settings part alone: the file to write.
    public string? SettingsPath { get; init; }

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

public sealed record PartVerifyResult(
    string Part,
    bool Ok,
    IReadOnlyList<string> Problems
);

// Writes one part into the archive file and adds it to the manifest builder.
// A failure is a Result error: the run stops and the file stays unfinished.
public interface IArchiveExporter
{
    string Name { get; }

    Task<Result> ExportAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        CancellationToken cancellationToken
    );
}
