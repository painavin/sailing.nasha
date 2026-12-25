/*
 * Module Name
 *
 *      ArchiveFiles.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 8
 *
 * Abstract
 *
 *      Creates the archive's folders and files for the Owner only (0700 and
 *      0600 on macOS and Linux) and reads and writes manifest.json.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

public static class ArchiveFiles
{
    public const UnixFileMode FolderMode =
        UnixFileMode.UserRead
        | UnixFileMode.UserWrite
        | UnixFileMode.UserExecute;

    public const UnixFileMode OwnerFileMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private static readonly UTF8Encoding _utf8 = new(false);

    public static void CreateFolder(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
            return;
        }

        Directory.CreateDirectory(path, FolderMode);
    }

    // A new file, owner-only from the first byte.
    public static FileStream CreateFile(string path)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } folder)
        {
            CreateFolder(folder);
        }

        FileStreamOptions options = new()
        {
            Mode = System.IO.FileMode.Create,
            Access = FileAccess.ReadWrite,
            Share = FileShare.Read,
            Options = FileOptions.Asynchronous,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = OwnerFileMode;
        }

        return new FileStream(path, options);
    }

    public static async Task WriteTextAsync(
        string path,
        string text,
        CancellationToken cancellationToken
    )
    {
        await using FileStream stream = CreateFile(path);
        await stream.WriteAsync(_utf8.GetBytes(text), cancellationToken);
    }

    // Tightens every folder and file under the archive, whatever wrote it.
    public static void LockDown(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(folder, FolderMode);
        foreach (
            string path in Directory.EnumerateFileSystemEntries(
                folder,
                "*",
                SearchOption.AllDirectories
            )
        )
        {
            File.SetUnixFileMode(
                path,
                Directory.Exists(path) ? FolderMode : OwnerFileMode
            );
        }
    }

    public static string Serialize<T>(T value) =>
        JsonSerializer.Serialize(value, ArchiveJson.Options) + "\n";

    public static Task WriteManifestAsync(
        string folder,
        ArchiveManifest manifest,
        CancellationToken cancellationToken
    ) =>
        WriteTextAsync(
            Path.Combine(folder, ArchiveFormat.ManifestFile),
            Serialize(manifest),
            cancellationToken
        );

    // A folder with no manifest is an unfinished export: refused, as is a
    // file of another format or version.
    public static async Task<Result<ArchiveManifest>> ReadManifestAsync(
        string folder,
        CancellationToken cancellationToken
    )
    {
        string path = Path.Combine(folder, ArchiveFormat.ManifestFile);
        if (!File.Exists(path))
        {
            return Error.Validation(
                $"{folder} has no {ArchiveFormat.ManifestFile}: it is not an export, or the export did not finish."
            );
        }

        ArchiveManifest? manifest;
        try
        {
            await using FileStream stream = File.OpenRead(path);
            manifest = await JsonSerializer.DeserializeAsync<ArchiveManifest>(
                stream,
                ArchiveJson.Options,
                cancellationToken
            );
        }
        catch (JsonException exception)
        {
            return Error.Validation(
                $"{ArchiveFormat.ManifestFile} cannot be read: {exception.Message}"
            );
        }

        if (manifest is null || manifest.Format != ArchiveFormat.Format)
        {
            return Error.Validation(
                $"The manifest's format is \"{manifest?.Format}\", not \"{ArchiveFormat.Format}\"."
            );
        }

        if (manifest.Version != ArchiveFormat.Version)
        {
            return Error.Validation(
                $"The archive is version {manifest.Version}; this tool reads version {ArchiveFormat.Version}."
            );
        }

        if (CheckManifestPaths(manifest) is { } unsafePath)
        {
            return Error.Validation(unsafePath);
        }

        return FindLink(folder) is { } link
            ? Error.Validation(
                $"{link} is a link; an archive holds only plain files and folders."
            )
            : manifest;
    }

    // Every path the manifest names is the one the exporter writes: a
    // manifest cannot point outside the archive folder.
    public static string? CheckManifestPaths(ArchiveManifest manifest)
    {
        foreach (
            (string name, ManifestContainer container) in manifest.Containers
        )
        {
            if (
                name.Length == 0
                || name.Contains('/')
                || name.Contains('\\')
                || name is "." or ".."
                || container.File != ArchiveFormat.DataFile(name)
            )
            {
                return $"The manifest names an unexpected data file for {name}: {container.File}.";
            }
        }

        if (manifest.Files.Index != ArchiveFormat.FilesIndexFile)
        {
            return $"The manifest names an unexpected files index: {manifest.Files.Index}.";
        }

        if (
            manifest.Settings is { } settings
            && settings.File != ArchiveFormat.SettingsFile
        )
        {
            return $"The manifest names an unexpected settings file: {settings.File}.";
        }

        foreach (string path in manifest.People.Keys)
        {
            if (
                !path.StartsWith(
                    ArchiveFormat.PeopleFolder + "/",
                    StringComparison.Ordinal
                ) || UnsafeBlobName(path) is not null
            )
            {
                return $"The manifest names an unexpected people file: {path}.";
            }
        }

        return null;
    }

    // A name or relative path is safe when no segment is empty, "." or "..".
    // Two dots inside a segment ("a..b.jpg") are fine.
    public static string? UnsafeBlobName(string name)
    {
        if (name.Length == 0 || name.StartsWith('/') || name.Contains('\\'))
        {
            return "its name is empty, absolute or has a backslash";
        }

        return name.Split('/')
            .Any(part => part.Length == 0 || part is "." or "..")
            ? "its name has an empty, . or .. part"
            : null;
    }

    // The first link (symlink or reparse point) in or under the folder.
    public static string? FindLink(string folder)
    {
        if (
            new DirectoryInfo(folder).Attributes.HasFlag(
                FileAttributes.ReparsePoint
            )
        )
        {
            return folder;
        }

        foreach (
            string path in Directory.EnumerateFileSystemEntries(
                folder,
                "*",
                new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    AttributesToSkip = 0,
                }
            )
        )
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            {
                return Path.GetRelativePath(folder, path);
            }
        }

        return null;
    }

    // Empty files hash: valid only when there is no files part at all.
    public static string? CheckFilesPartPresence(
        string folder,
        ManifestFiles files
    )
    {
        if (files.Sha256.Length > 0)
        {
            return null;
        }

        return
            files.Count == 0
            && files.Bytes == 0
            && !File.Exists(Path.Combine(folder, files.Index))
            && !Directory.Exists(
                Path.Combine(folder, ArchiveFormat.FilesFolder)
            )
            ? null
            : $"The manifest has no SHA-256 for {files.Index}, but the archive lists or holds files.";
    }

    // SHA-256 of a file already in the archive; null when it is missing.
    public static async Task<string?> HashFileAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        if (!File.Exists(path))
        {
            return null;
        }

        await using FileStream stream = File.OpenRead(path);
        return Convert.ToHexStringLower(
            await System.Security.Cryptography.SHA256.HashDataAsync(
                stream,
                cancellationToken
            )
        );
    }
}
