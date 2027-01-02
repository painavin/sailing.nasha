/*
 * Module Name
 *
 *      ArchiveManifestBuilder.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4.1
 *
 * Abstract
 *
 *      Collects what each part wrote, then builds the manifest row: counts
 *      only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Export;

public sealed class ArchiveManifestBuilder(
    string vesselId,
    string exportedFrom,
    string archiveId,
    DateTimeOffset startedAt
)
{
    private readonly List<string> _changed = [];

    private ArchiveDocumentsCount? _documents;

    private ArchiveFilesCount? _files;

    private ArchiveSettingsCount? _settings;

    private ArchiveAuditCount? _audit;

    public string ArchiveId => archiveId;

    public void SetDocuments(ArchiveDocumentsCount documents) =>
        _documents = documents;

    public void SetFiles(ArchiveFilesCount files) => _files = files;

    public void SetSettings(ArchiveSettingsCount settings) =>
        _settings = settings;

    // The audit part fills this in (integration hook).
    public void SetAudit(ArchiveAuditCount audit) => _audit = audit;

    public void AddChangedDuringExport(string description) =>
        _changed.Add(description);

    public ArchiveFileManifest Build(DateTimeOffset finishedAt) =>
        new()
        {
            Format = ArchiveFileFormat.Format,
            Version = ArchiveFileFormat.Version,
            VesselId = vesselId,
            ExportedFrom = exportedFrom,
            ArchiveId = archiveId,
            StartedAt = startedAt,
            FinishedAt = finishedAt,
            Parts = new ArchiveManifestParts
            {
                Documents = _documents,
                Files = _files,
                Settings = _settings,
                Audit = _audit,
            },
            ChangedDuringExport = [.. _changed],
        };
}
