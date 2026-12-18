/*
 * Module Name
 *
 *      LocalMediaStore.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      Local media files: one file per blob under a root folder
 *      (`.nasha-data/localdb/media`), laid out as the blob names are
 *      (`<vessel>/<note>/<attachment>`). Written through a temporary file, so a
 *      half-written upload is never read.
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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;

namespace NashaLib.Common;

public sealed class LocalMediaStore : LocalMediaStoreBase
{
    private readonly string _root;

    public LocalMediaStore(
        string root,
        TimeProvider timeProvider,
        IOptionsMonitor<MediaOptions> options
    )
        : base(timeProvider, options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.GetFullPath(root);
    }

    public override Task DeletePrefixAsync(
        string prefix,
        CancellationToken cancellationToken
    )
    {
        CheckPrefix(prefix);

        string folder = FileFor(prefix.TrimEnd('/'));
        if (System.IO.Directory.Exists(folder))
        {
            System.IO.Directory.Delete(folder, recursive: true);
        }

        return Task.CompletedTask;
    }

    // A name that isn't a media blob name (a leftover .tmp, a stray file) is
    // skipped, never reported or deleted.
    public override async IAsyncEnumerable<MediaBlobEntry> ListAsync(
        string prefix,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        if (!System.IO.Directory.Exists(_root))
        {
            yield break;
        }

        foreach (
            string path in System.IO.Directory.EnumerateFiles(
                _root,
                "*",
                SearchOption.AllDirectories
            )
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = Path.GetRelativePath(_root, path)
                .Replace(Path.DirectorySeparatorChar, '/');
            if (
                name.StartsWith(prefix, StringComparison.Ordinal)
                && MediaBlobNames.IsValid(name)
            )
            {
                FileInfo info = new(path);
                yield return new MediaBlobEntry(
                    name,
                    new DateTimeOffset(info.CreationTimeUtc, TimeSpan.Zero),
                    info.Length
                );
            }
        }

        await Task.CompletedTask;
    }

    protected override async Task StoreAsync(
        string blobName,
        byte[] bytes,
        CancellationToken cancellationToken
    )
    {
        string path = FileFor(blobName);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllBytesAsync(temporary, bytes, cancellationToken);
        File.Move(temporary, path, overwrite: true);
    }

    protected override async Task<byte[]?> LoadAsync(
        string blobName,
        CancellationToken cancellationToken
    )
    {
        string path = FileFor(blobName);
        return File.Exists(path)
            ? await File.ReadAllBytesAsync(path, cancellationToken)
            : null;
    }

    protected override Task<bool> RemoveAsync(
        string blobName,
        CancellationToken cancellationToken
    )
    {
        string path = FileFor(blobName);
        if (!File.Exists(path))
        {
            return Task.FromResult(false);
        }

        File.Delete(path);
        return Task.FromResult(true);
    }

    // CheckName has already limited names to `vessel/32 hex/32 hex`, so this
    // stays under the root.
    private string FileFor(string blobName) =>
        Path.Combine(_root, blobName.Replace('/', Path.DirectorySeparatorChar));
}
