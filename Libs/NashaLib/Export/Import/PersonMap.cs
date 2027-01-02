/*
 * Module Name
 *
 *      PersonMap.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 5.1
 *
 * Abstract
 *
 *      The people map: old person ids from the archive to new ids in the target tenant.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;

namespace NashaLib.Export;

public static class PersonMapFormat
{
    public const string Format = "nasha-person-map";

    public const int Version = 1;

    public const string MatchedByEmail = "email";

    public const string NotMatched = "none";
}

// NewId is null when the person is not matched: their work stays on the old id.
public sealed record PersonMapEntry(
    string OldId,
    string? NewId,
    string Name,
    string? Email,
    string MatchedBy
);

public sealed record PersonMapFile(
    string Format,
    int Version,
    string ArchiveVesselId,
    IReadOnlyList<PersonMapEntry> Entries
);
