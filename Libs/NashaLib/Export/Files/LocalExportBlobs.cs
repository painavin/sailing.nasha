/*
 * Module Name
 *
 *      LocalExportBlobs.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *
 * Abstract
 *
 *      The Local blobs: folders under .nasha-data. A content type and
 *      metadata, which a file has no place for, go in a small file in
 *      .export-meta beside the folder's files.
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
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Export;

// Root is the container's folder; Prefix is what its blob names start with
// but its files do not (raw: "raw/").
internal sealed record LocalBlobRoot(string Root, string Prefix = "");

internal sealed class LocalExportBlobs(
    IReadOnlyDictionary<string, LocalBlobRoot> roots
) : IExportBlobs
{
    internal const string MetaFolder = ".export-meta";

    private sealed record Sidecar(
        string? ContentType,
        Dictionary<string, string> Metadata
    );

    public async IAsyncEnumerable<ExportBlob> ListAsync(
        string container,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        LocalBlobRoot root = RootOf(container);
        if (!Directory.Exists(root.Root))
        {
            yield break;
        }

        List<string> names = [];
        foreach (
            string path in Directory.EnumerateFiles(
                root.Root,
                "*",
                SearchOption.AllDirectories
            )
        )
        {
            string relative = Path.GetRelativePath(root.Root, path)
                .Replace(Path.DirectorySeparatorChar, '/');
            if (
                !relative.StartsWith(MetaFolder + "/", StringComparison.Ordinal)
                && !relative.EndsWith(".tmp", StringComparison.Ordinal)
            )
            {
                names.Add(root.Prefix + relative);
            }
        }

        names.Sort(StringComparer.Ordinal);
        foreach (string name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExportBlob? blob = await FindAsync(
                container,
                name,
                cancellationToken
            );
            if (blob is not null)
            {
                yield return blob;
            }
        }
    }

    public Task<Stream> OpenReadAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    )
    {
        string path = FileOf(blob.Container, blob.Name);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"{blob.Container}/{blob.Name} is gone."
            );
        }

        return Task.FromResult<Stream>(
            new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                useAsync: true
            )
        );
    }

    public async Task<ExportBlob?> FindAsync(
        string container,
        string name,
        CancellationToken cancellationToken
    )
    {
        string path = FileOf(container, name);
        if (!File.Exists(path))
        {
            return null;
        }

        Sidecar? sidecar = null;
        string meta = MetaOf(container, name);
        if (File.Exists(meta))
        {
            await using FileStream stream = File.OpenRead(meta);
            sidecar = await JsonSerializer.DeserializeAsync<Sidecar>(
                stream,
                ArchiveJson.Options,
                cancellationToken
            );
        }

        return new ExportBlob(
            container,
            name,
            new FileInfo(path).Length,
            sidecar?.ContentType,
            new SortedDictionary<string, string>(
                sidecar?.Metadata ?? [],
                StringComparer.Ordinal
            )
        );
    }

    public async Task UploadAsync(
        ExportBlob blob,
        Stream content,
        CancellationToken cancellationToken
    )
    {
        string path = FileOf(blob.Container, blob.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await using (FileStream stream = File.Create(temporary))
        {
            await content.CopyToAsync(stream, cancellationToken);
        }

        // A raw payload is read-only once written.
        if (File.Exists(path))
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        File.Move(temporary, path, overwrite: true);

        string meta = MetaOf(blob.Container, blob.Name);
        if (blob.ContentType is null && blob.Metadata.Count == 0)
        {
            if (File.Exists(meta))
            {
                File.Delete(meta);
            }

            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(meta)!);
        await File.WriteAllTextAsync(
            meta,
            JsonSerializer.Serialize(
                new Sidecar(
                    blob.ContentType,
                    new Dictionary<string, string>(blob.Metadata)
                ),
                ArchiveJson.Options
            ),
            cancellationToken
        );
    }

    public async Task<string> HashAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    )
    {
        await using Stream stream = await OpenReadAsync(
            blob,
            cancellationToken
        );
        return Convert.ToHexStringLower(
            await SHA256.HashDataAsync(stream, cancellationToken)
        );
    }

    private LocalBlobRoot RootOf(string container) =>
        roots.TryGetValue(container, out LocalBlobRoot? root)
            ? root
            : throw new InvalidOperationException(
                $"There is no local folder for the {container} container."
            );

    // The name has been checked by the exporter and the importer, so it
    // stays under the root.
    private string FileOf(string container, string name)
    {
        LocalBlobRoot root = RootOf(container);
        string relative = name.StartsWith(root.Prefix, StringComparison.Ordinal)
            ? name[root.Prefix.Length..]
            : name;
        return Path.Combine(
            root.Root,
            relative.Replace('/', Path.DirectorySeparatorChar)
        );
    }

    private string MetaOf(string container, string name) =>
        Path.Combine(
            RootOf(container).Root,
            MetaFolder,
            Path.GetRelativePath(
                RootOf(container).Root,
                FileOf(container, name)
            ) + ".json"
        );
}
