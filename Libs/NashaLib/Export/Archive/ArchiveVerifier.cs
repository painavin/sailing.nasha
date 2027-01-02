/*
 * Module Name
 *
 *      ArchiveVerifier.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4.2
 *
 * Abstract
 *
 *      Checks an opened archive: SQLite's integrity check, the manifest row,
 *      its format and version, and every count in it against the tables
 *      again. The one check behind verify, the import and import people-map.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Export;

// Manifest is null for an unfinished export.
public sealed record ArchiveVerification(
    ArchiveFileManifest? Manifest,
    ArchiveCounts Counts,
    IReadOnlyList<string> Problems
)
{
    public bool IsValid => Problems.Count == 0;
}

public sealed class ArchiveVerifier
{
    public async Task<ArchiveVerification> VerifyAsync(
        IArchiveReader reader,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(reader);

        List<string> problems = [];
        string integrity = await reader.IntegrityCheckAsync(cancellationToken);
        if (integrity != "ok")
        {
            problems.Add($"SQLite integrity check: {integrity}");
        }

        ArchiveFileManifest? manifest = await reader.ReadManifestAsync(
            cancellationToken
        );
        ArchiveCounts counts = await reader.CountAsync(cancellationToken);
        problems.AddRange(counts.Problems);
        if (manifest is null)
        {
            problems.Add("There is no manifest row: an unfinished export.");
        }
        else if (manifest.Format != ArchiveFileFormat.Format)
        {
            problems.Add(
                $"The manifest's format is \"{manifest.Format}\", not \"{ArchiveFileFormat.Format}\"."
            );
        }
        else if (manifest.Version != ArchiveFileFormat.Version)
        {
            problems.Add(
                $"The archive is version {manifest.Version}; this tool reads version {ArchiveFileFormat.Version}."
            );
        }
        else
        {
            Compare(manifest.Parts, counts, problems);
        }

        return new ArchiveVerification(manifest, counts, problems);
    }

    private static void Compare(
        ArchiveManifestParts parts,
        ArchiveCounts counts,
        List<string> problems
    )
    {
        IReadOnlyDictionary<string, ArchiveContainerCount> expected = parts
            .Documents
            ?.Containers
            ?? new Dictionary<string, ArchiveContainerCount>();
        foreach (
            string container in expected
                .Keys.Union(counts.Documents.Keys)
                .Order(StringComparer.Ordinal)
        )
        {
            expected.TryGetValue(container, out ArchiveContainerCount? said);
            counts.Documents.TryGetValue(
                container,
                out ArchiveContainerCount? found
            );
            if ((said?.Count ?? 0) != (found?.Count ?? 0))
            {
                problems.Add(
                    $"documents in {container}: the manifest says "
                        + $"{said?.Count ?? 0}, the file holds "
                        + $"{found?.Count ?? 0}"
                );
            }

            foreach (
                string type in (said?.Types.Keys ?? Enumerable.Empty<string>())
                    .Union(found?.Types.Keys ?? Enumerable.Empty<string>())
                    .Order(StringComparer.Ordinal)
            )
            {
                int saidType = said?.Types.GetValueOrDefault(type) ?? 0;
                int foundType = found?.Types.GetValueOrDefault(type) ?? 0;
                if (saidType != foundType)
                {
                    problems.Add(
                        $"{container} {type} documents: the manifest says "
                            + $"{saidType}, the file holds {foundType}"
                    );
                }
            }
        }

        Differ(problems, "files", parts.Files?.Count ?? 0, counts.Files);
        Differ(
            problems,
            "file bytes",
            parts.Files?.Bytes ?? 0,
            counts.FileBytes
        );
        Differ(
            problems,
            "settings",
            parts.Settings?.Count ?? 0,
            counts.Settings
        );
        Differ(
            problems,
            "audit entries",
            parts.Audit?.Count ?? 0,
            counts.AuditEntries
        );
    }

    private static void Differ(
        List<string> problems,
        string what,
        long said,
        long found
    )
    {
        if (said != found)
        {
            problems.Add(
                $"{what}: the manifest says {said}, the file holds {found}"
            );
        }
    }
}
