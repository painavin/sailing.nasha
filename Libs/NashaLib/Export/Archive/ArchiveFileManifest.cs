/*
 * Module Name
 *
 *      ArchiveFileManifest.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4.1
 *
 * Abstract
 *
 *      The manifest row of an archive file: counts, never checksums.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Export;

public sealed record ArchiveFileManifest
{
    public required string Format { get; init; }

    public required int Version { get; init; }

    public required string VesselId { get; init; }

    public required string ExportedFrom { get; init; }

    // Random, made when the export starts; an imported audit entry's mark
    // carries it.
    public required string ArchiveId { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required DateTimeOffset FinishedAt { get; init; }

    public required ArchiveManifestParts Parts { get; init; }

    // Ids whose count moved while the export ran (the coverage checks).
    public IReadOnlyList<string> ChangedDuringExport { get; init; } = [];
}

// A part that was not exported is null.
public sealed record ArchiveManifestParts
{
    public ArchiveDocumentsCount? Documents { get; init; }

    public ArchiveFilesCount? Files { get; init; }

    public ArchiveSettingsCount? Settings { get; init; }

    public ArchiveAuditCount? Audit { get; init; }
}

public sealed record ArchiveContainerCount(
    int Count,
    IReadOnlyDictionary<string, int> Types
);

public sealed record ArchiveDocumentsCount(
    IReadOnlyDictionary<string, ArchiveContainerCount> Containers,
    IReadOnlyDictionary<string, int> LeftOut
);

public sealed record ArchiveFilesCount(int Count, long Bytes);

public sealed record ArchiveSettingsCount(int Count);

public sealed record ArchiveAuditCount(
    int Count,
    DateTimeOffset? First,
    DateTimeOffset? Last
);
