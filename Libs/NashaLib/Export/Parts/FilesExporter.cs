/*
 * Module Name
 *
 *      FilesExporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *      docs/architecture/export/export-and-backups.md section 4.1
 *
 * Abstract
 *
 *      The files part: every blob of media, raw and site, streamed to
 *      files/<container>/<name> with its SHA-256, size, content type and
 *      metadata in files-index.json.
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
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

internal sealed class FilesExporter(IExportBlobs blobs) : IArchiveExporter
{
    private const int BufferSize = 81920;

    public string Name => ArchivePartNames.Files;

    public async Task<Result> ExportAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(manifest);

        List<FilesIndexEntry> index = [];
        foreach (string container in ExportCatalog.Included(CatalogStore.Blob))
        {
            Result done = await ExportContainerAsync(
                context,
                manifest,
                container,
                index,
                cancellationToken
            );
            if (done.IsFailure)
            {
                return done;
            }
        }

        index.Sort(
            (left, right) =>
            {
                int byContainer = string.CompareOrdinal(
                    left.Container,
                    right.Container
                );
                return byContainer != 0
                    ? byContainer
                    : string.CompareOrdinal(left.Name, right.Name);
            }
        );
        string text = ArchiveFiles.Serialize(index);
        string indexPath = Path.Combine(
            context.Folder,
            ArchiveFormat.FilesIndexFile
        );
        await ArchiveFiles.WriteTextAsync(indexPath, text, cancellationToken);
        manifest.SetFiles(
            new ManifestFiles(
                index.Count,
                index.Sum(entry => entry.Size),
                ArchiveFormat.FilesIndexFile,
                (
                    await ArchiveFiles.HashFileAsync(
                        indexPath,
                        cancellationToken
                    )
                )!
            )
        );
        await context.Out.WriteLineAsync(
            $"  files: {index.Count} files, {index.Sum(entry => entry.Size)} bytes"
        );
        return Result.Success();
    }

    public async Task<PartVerifyResult> VerifyAsync(
        VerifyContext context,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);

        List<string> problems = [];
        ManifestFiles expected = context.Manifest.Files;
        if (expected.Sha256.Length == 0)
        {
            if (
                ArchiveFiles.CheckFilesPartPresence(context.Folder, expected) is
                { } missingHash
            )
            {
                problems.Add(missingHash);
            }

            return new PartVerifyResult(Name, problems.Count == 0, problems);
        }

        string indexPath = Path.Combine(context.Folder, expected.Index);
        string? indexHash = await ArchiveFiles.HashFileAsync(
            indexPath,
            cancellationToken
        );
        if (indexHash != expected.Sha256)
        {
            problems.Add(
                $"{expected.Index} is missing or does not match its SHA-256 in the manifest."
            );
            return new PartVerifyResult(Name, false, problems);
        }

        List<FilesIndexEntry> index;
        try
        {
            await using FileStream stream = File.OpenRead(indexPath);
            index = await JsonSerializer.DeserializeAsync<
                List<FilesIndexEntry>
            >(stream, ArchiveJson.Options, cancellationToken) ?? [];
        }
        catch (JsonException exception)
        {
            problems.Add(
                $"{expected.Index} cannot be read: {exception.Message}"
            );
            return new PartVerifyResult(Name, false, problems);
        }

        if (index.Count != expected.Count)
        {
            problems.Add(
                $"{expected.Index} lists {index.Count} files, the manifest says {expected.Count}."
            );
        }

        if (index.Sum(entry => entry.Size) != expected.Bytes)
        {
            problems.Add(
                $"{expected.Index} adds up to {index.Sum(entry => entry.Size)} bytes, the manifest says {expected.Bytes}."
            );
        }

        HashSet<string> listed = new(StringComparer.Ordinal);
        foreach (FilesIndexEntry entry in index)
        {
            string relative = ArchiveFormat.FilePath(
                entry.Container,
                entry.Name
            );
            listed.Add(relative);
            string path = Path.Combine(context.Folder, relative);
            if (!File.Exists(path))
            {
                problems.Add($"{relative} is missing.");
            }
            else if (new FileInfo(path).Length != entry.Size)
            {
                problems.Add($"{relative} is not {entry.Size} bytes.");
            }
            else if (
                await ArchiveFiles.HashFileAsync(path, cancellationToken)
                != entry.Sha256
            )
            {
                problems.Add($"{relative} does not match its SHA-256.");
            }
        }

        string filesRoot = Path.Combine(
            context.Folder,
            ArchiveFormat.FilesFolder
        );
        if (Directory.Exists(filesRoot))
        {
            foreach (
                string path in Directory.EnumerateFiles(
                    filesRoot,
                    "*",
                    SearchOption.AllDirectories
                )
            )
            {
                string relative = Path.GetRelativePath(context.Folder, path)
                    .Replace(Path.DirectorySeparatorChar, '/');
                if (!listed.Contains(relative))
                {
                    problems.Add($"{relative} is not in {expected.Index}.");
                }
            }
        }

        await context.Out.WriteLineAsync(
            $"  files: {index.Count} files, {index.Sum(entry => entry.Size)} bytes"
        );
        return new PartVerifyResult(Name, problems.Count == 0, problems);
    }

    private async Task<Result> ExportContainerAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        string container,
        List<FilesIndexEntry> index,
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
            if (UnsafeName(blob.Name) is { } why)
            {
                return Error.Validation(
                    $"{container}/{blob.Name} cannot be written to a folder: {why}."
                );
            }

            FilesIndexEntry? written = await CopyAsync(
                context,
                manifest,
                blob,
                cancellationToken
            );
            if (written is not null)
            {
                index.Add(written);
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
    private async Task<FilesIndexEntry?> CopyAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        ExportBlob blob,
        CancellationToken cancellationToken
    )
    {
        string path = Path.Combine(
            context.Folder,
            ArchiveFormat.FilePath(blob.Container, blob.Name)
        );
        long size = 0;
        string sha256;
        try
        {
            await using Stream source = await blobs.OpenReadAsync(
                blob,
                cancellationToken
            );
            using IncrementalHash hash = IncrementalHash.CreateHash(
                HashAlgorithmName.SHA256
            );
            await using FileStream target = ArchiveFiles.CreateFile(path);
            byte[] buffer = new byte[BufferSize];
            int read;
            while (
                (read = await source.ReadAsync(buffer, cancellationToken)) > 0
            )
            {
                hash.AppendData(buffer, 0, read);
                await target.WriteAsync(
                    buffer.AsMemory(0, read),
                    cancellationToken
                );
                size += read;
            }

            sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        catch (FileNotFoundException)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            manifest.AddChangedDuringExport(
                $"{blob.Container}/{blob.Name} was removed during the export"
            );
            return null;
        }

        if (size != blob.Size)
        {
            manifest.AddChangedDuringExport(
                $"{blob.Container}/{blob.Name} was {blob.Size} bytes when listed and {size} when read"
            );
        }

        return new FilesIndexEntry(
            blob.Container,
            blob.Name,
            size,
            sha256,
            blob.ContentType,
            new SortedDictionary<string, string>(
                blob.Metadata.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value
                ),
                StringComparer.Ordinal
            )
        );
    }

    private static string? UnsafeName(string name) =>
        ArchiveFiles.UnsafeBlobName(name);
}
