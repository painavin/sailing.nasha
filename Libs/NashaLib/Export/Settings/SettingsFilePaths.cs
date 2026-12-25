/*
 * Module Name
 *
 *      SettingsFilePaths.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 11
 *
 * Abstract
 *
 *      Where the settings part's own file goes when no path is given.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.IO;
using NashaLib.Common;

namespace NashaLib.Export;

internal static class SettingsFilePaths
{
    // Null when no repository is found above the working folder or the app's
    // folder.
    public static string? DefaultExportPath(NashaEnvironment environment) =>
        NashaDataFolder.FindRepositoryRoot() is { } root
            ? Path.Combine(
                root,
                NashaDataFolder.Name,
                NashaDataFolder.SettingsFolderName,
                $"settings-{environment.ToString().ToLowerInvariant()}.json"
            )
            : null;
}
