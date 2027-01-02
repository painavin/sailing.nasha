/*
 * Module Name
 *
 *      FilesExporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4.1
 *      docs/architecture/export/export-and-backups.md section 4.1
 *
 * Abstract
 *
 *      The files part: every blob of media, raw and site, streamed into the
 *      archive in chunks with its size, SHA-256, content type and metadata.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

internal sealed class FilesExporter(IExportBlobs blobs) : IArchiveExporter
{
    private sealed class Totals
    {
        public int Count { get; set; }

        public long Bytes { get; set; }
    }

    public string Name => ArchivePartNames.Files;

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
            return Error.Validation("The files part needs an archive.");
        }

        Totals totals = new();
        foreach (string container in ExportCatalog.Included(CatalogStore.Blob))
        {
            Result done = await ExportContainerAsync(
                context,
                manifest,
                container,
                totals,
                cancellationToken
            );
            if (done.IsFailure)
            {
                return done;
            }
        }

        manifest.SetFiles(new ArchiveFilesCount(totals.Count, totals.Bytes));
        await context.Out.WriteLineAsync(
            $"  files: {totals.Count} files, {totals.Bytes} bytes"
        );
        return Result.Success();
    }

    private async Task<Result> ExportContainerAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        string container,
        Totals totals,
        CancellationToken cancellationToken
    )
    {
        List<ExportBlob> listed = [];
        await foreach (
            ExportBlob blob in blobs.ListAsync(container, cancellationToken)
        )
        {
            listed.Add(blob);
        }

        listed.Sort(
            (left, right) => string.CompareOrdinal(left.Name, right.Name)
        );
        foreach (ExportBlob blob in listed)
        {
            if (ArchiveBlobNames.Unsafe(blob.Name) is { } why)
            {
                return Error.Validation(
                    $"{container}/{blob.Name} cannot be written to an archive: {why}."
                );
            }

            ArchiveFileInfo? written = await CopyAsync(
                context,
                manifest,
                blob,
                cancellationToken
            );
            if (written is not null)
            {
                totals.Count++;
                totals.Bytes += written.Size;
            }
        }

        // Blobs added, removed or resized while the run went on.
        Dictionary<string, long> now = [];
        await foreach (
            ExportBlob blob in blobs.ListAsync(container, cancellationToken)
        )
        {
            now[blob.Name] = blob.Size;
        }

        foreach (ExportBlob blob in listed)
        {
            if (!now.TryGetValue(blob.Name, out long size))
            {
                manifest.AddChangedDuringExport(
                    $"{container}/{blob.Name} was removed during the export"
                );
            }
            else if (size != blob.Size)
            {
                manifest.AddChangedDuringExport(
                    $"{container}/{blob.Name} changed size during the export"
                );
            }
        }

        foreach (
            string name in now.Keys.Except(listed.Select(blob => blob.Name))
        )
        {
            manifest.AddChangedDuringExport(
                $"{container}/{name} was added during the export and is not in this archive"
            );
        }

        return Result.Success();
    }

    // Null when the blob vanished between the listing and the read.
    private async Task<ArchiveFileInfo?> CopyAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        ExportBlob blob,
        CancellationToken cancellationToken
    )
    {
        Stream source;
        try
        {
            source = await blobs.OpenReadAsync(blob, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            manifest.AddChangedDuringExport(
                $"{blob.Container}/{blob.Name} was removed during the export"
            );
            return null;
        }

        await using (source)
        {
            ArchiveFileInfo stored = await context.Archive!.AddFileAsync(
                blob.Container,
                blob.Name,
                blob.ContentType,
                new SortedDictionary<string, string>(
                    blob.Metadata.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value
                    ),
                    StringComparer.Ordinal
                ),
                source,
                cancellationToken
            );
            if (stored.Size != blob.Size)
            {
                manifest.AddChangedDuringExport(
                    $"{blob.Container}/{blob.Name} was {blob.Size} bytes when listed and {stored.Size} when read"
                );
            }

            return stored;
        }
    }
}
