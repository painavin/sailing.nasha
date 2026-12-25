/*
 * Module Name
 *
 *      ArchiveManifest.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *
 * Abstract
 *
 *      manifest.json: what an archive holds, with counts, hashes and a census by type.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace NashaLib.Export;

// The census maps a document `type` to how many documents have it.
public sealed record ManifestContainer(
    string File,
    int Count,
    string Sha256,
    IReadOnlyDictionary<string, int> Types
);

public sealed record ManifestFiles(
    int Count,
    long Bytes,
    string Index,
    string Sha256
);

public sealed record ManifestFile(string File, string Sha256);

// One element of files-index.json, a JSON array sorted by Container, then Name
// (ordinal). The stored file is files/<Container>/<Name>.
public sealed record FilesIndexEntry(
    string Container,
    string Name,
    long Size,
    string Sha256,
    string? ContentType,
    IReadOnlyDictionary<string, string> Metadata
);

public sealed record ArchiveManifest(
    string Format,
    int Version,
    string VesselId,
    string ExportedFrom,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    IReadOnlyDictionary<string, ManifestContainer> Containers,
    ManifestFiles Files,
    ManifestFile? Settings,
    IReadOnlyDictionary<string, ManifestFile> People,
    IReadOnlyList<string> ChangedDuringExport
);

// Each exporter adds its part; the export writes the manifest last.
public sealed class ArchiveManifestBuilder(
    string vesselId,
    string exportedFrom,
    DateTimeOffset startedAt
)
{
    private readonly SortedDictionary<string, ManifestContainer> _containers =
        new(StringComparer.Ordinal);

    private readonly SortedDictionary<string, ManifestFile> _people = new(
        StringComparer.Ordinal
    );

    private readonly List<string> _changed = [];

    private ManifestFiles _files = new(0, 0, ArchiveFormat.FilesIndexFile, "");

    private ManifestFile? _settings;

    public void AddContainer(string name, ManifestContainer container) =>
        _containers[name] = container;

    public void SetFiles(ManifestFiles files) => _files = files;

    public void SetSettings(ManifestFile settings) => _settings = settings;

    public void AddPeopleFile(string path, ManifestFile file) =>
        _people[path] = file;

    public void AddChangedDuringExport(string description) =>
        _changed.Add(description);

    public ArchiveManifest Build(DateTimeOffset finishedAt) =>
        new(
            ArchiveFormat.Format,
            ArchiveFormat.Version,
            vesselId,
            exportedFrom,
            startedAt,
            finishedAt,
            new ReadOnlyDictionary<string, ManifestContainer>(_containers),
            _files,
            _settings,
            new ReadOnlyDictionary<string, ManifestFile>(_people),
            _changed.ToArray()
        );
}
