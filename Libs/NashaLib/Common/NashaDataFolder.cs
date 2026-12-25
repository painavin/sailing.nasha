/*
 * Module Name
 *
 *      NashaDataFolder.cs
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 8
 *
 * Abstract
 *
 *      The one private, git-ignored working folder (<repo root>/.nasha-data/,
 *      tech-stack section 8): local database, basemap files, settings exports.
 *      Finds the repository root and resolves relative and "~" paths for local
 *      hosts.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;

namespace NashaLib.Common;

public static class NashaDataFolder
{
    public const string Name = ".nasha-data";

    // The local database, raw payloads and media live here.
    public const string LocalDbName = "localdb";

    public const string BasemapRelative = Name + "/basemap";

    public const string SiteFilesRelative = Name + "/site-files";

    // The files of `export settings` and `import settings` (settings-<env>.json).
    public const string SettingsFolderName = "settings";

    // The folder that holds global.json, looked for from `start` upwards; null
    // when there is none (a published app).
    public static string? FindRepositoryRoot(string start)
    {
        ArgumentNullException.ThrowIfNull(start);

        for (
            DirectoryInfo? folder = new(start);
            folder is not null;
            folder = folder.Parent
        )
        {
            if (File.Exists(Path.Combine(folder.FullName, "global.json")))
            {
                return folder.FullName;
            }
        }

        return null;
    }

    public static string? FindRepositoryRoot() =>
        FindRepositoryRoot(Environment.CurrentDirectory)
        ?? FindRepositoryRoot(AppContext.BaseDirectory);

    // A leading "~" is the home folder; a relative path is under the repository
    // root; an absolute one is kept.
    public static string Resolve(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (
            path == "~"
            || path.StartsWith("~/", StringComparison.Ordinal)
            || path.StartsWith("~\\", StringComparison.Ordinal)
        )
        {
            return Path.GetFullPath(
                Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.UserProfile
                    ),
                    path.Length > 2 ? path[2..] : string.Empty
                )
            );
        }

        if (Path.IsPathRooted(path))
        {
            return Path.GetFullPath(path);
        }

        string root = FindRepositoryRoot()
            ?? throw new InvalidOperationException(
                $"Can't find the repository root (global.json) above '{Environment.CurrentDirectory}' to place '{path}'; set the path to an absolute one."
            );
        return Path.GetFullPath(Path.Combine(root, path));
    }
}
