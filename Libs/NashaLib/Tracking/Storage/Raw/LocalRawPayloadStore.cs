/*
 * Module Name
 *
 *      LocalRawPayloadStore.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      Raw payloads as files under a folder (`.nasha-data/localdb/raw`,
 *      gitignored), laid out as the names are. Written through a temporary file
 *      and moved into place without overwriting, then marked read-only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Tracking;

public sealed class LocalRawPayloadStore : RawPayloadStoreBase
{
    private readonly string _root;

    public LocalRawPayloadStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.GetFullPath(root);
    }

    protected override Task<bool> ExistsCoreAsync(
        string name,
        CancellationToken cancellationToken
    ) => Task.FromResult(File.Exists(FileFor(name)));

    protected override async Task<bool> CreateIfAbsentCoreAsync(
        string name,
        byte[] compressed,
        CancellationToken cancellationToken
    )
    {
        string path = FileFor(name);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllBytesAsync(temporary, compressed, cancellationToken);
        try
        {
            File.Move(temporary, path, overwrite: false);
        }
        catch (IOException) when (File.Exists(path))
        {
            File.Delete(temporary);
            return false;
        }

        File.SetAttributes(
            path,
            File.GetAttributes(path) | FileAttributes.ReadOnly
        );
        return true;
    }

    protected override Task<Stream?> OpenCoreAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        string path = FileFor(name);
        return Task.FromResult<Stream?>(
            File.Exists(path)
                ? new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    81920,
                    useAsync: true
                )
                : null
        );
    }

    // The root is already the `raw` folder, so the name's leading `raw/` is
    // dropped; the name has been checked, so it stays under the root.
    private string FileFor(string name) =>
        Path.Combine(
            _root,
            name["raw/".Length..].Replace('/', Path.DirectorySeparatorChar)
        );
}
