/*
 * Module Name
 *
 *      OwnerOnlyFile.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 8
 *
 * Abstract
 *
 *      Writes a file that holds personal data for its owner only (mode 0600
 *      on macOS and Linux), from the first byte.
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

namespace NashaLib.Export;

internal static class OwnerOnlyFile
{
    // A new file is created owner-only; an existing one is tightened after
    // the write. Missing folders are created.
    public static async Task WriteAsync(
        string path,
        byte[] bytes,
        CancellationToken cancellationToken
    )
    {
        string target = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        FileStreamOptions options = new()
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode =
                UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using (FileStream stream = new(target, options))
        {
            await stream.WriteAsync(bytes, cancellationToken);
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                target,
                UnixFileMode.UserRead | UnixFileMode.UserWrite
            );
        }
    }
}
