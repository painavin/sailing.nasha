/*
 * Module Name
 *
 *      SettingsExporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 11
 *      docs/architecture/settings/settings.md section 11
 *
 * Abstract
 *
 *      The settings part of an archive: settings.json, the validated
 *      nasha-settings file. On its own (export settings) it writes to the
 *      path given. The file is Owner-only and holds personal data.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Export;

public sealed class SettingsExporter(SettingsTransfer transfer)
    : IArchiveExporter
{
    private static readonly UTF8Encoding _utf8 = new(false);

    public string Name => ArchivePartNames.Settings;

    public async Task<Result> ExportAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(manifest);

        bool alone = context.OnlyPart == Name;
        string target = alone
            ? context.Folder
            : Path.Combine(context.Folder, ArchiveFormat.SettingsFile);
        Result<SettingsExport> exported = await transfer.ExportAsync(
            context.Template,
            context.Environment.ToString().ToLowerInvariant(),
            cancellationToken
        );
        if (exported.IsFailure)
        {
            return exported.Error;
        }

        byte[] bytes = _utf8.GetBytes(exported.Value.Text);
        await OwnerOnlyFile.WriteAsync(target, bytes, cancellationToken);
        if (!alone)
        {
            manifest.SetSettings(
                new ManifestFile(
                    ArchiveFormat.SettingsFile,
                    ArchiveJson.Sha256Hex(bytes)
                )
            );
        }

        string kind = context.Template ? "catalog defaults" : "current values";
        await context.Out.WriteLineAsync(
            $"Wrote {target}: {exported.Value.Exported} settings ({kind})."
        );
        await context.Out.WriteLineAsync(
            $"Skipped {exported.Value.Skipped} rows that cannot be set here (facts, actions, links, coming soon, read-only)."
        );
        await context.Out.WriteLineAsync(
            "The file holds personal data (locations, emails): keep it in .nasha-data/ (git-ignored) or outside the repository."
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
        string path = Path.Combine(context.Folder, ArchiveFormat.SettingsFile);
        if (context.Manifest.Settings is null)
        {
            problems.Add("The manifest names no settings file.");
        }
        else if (!File.Exists(path))
        {
            problems.Add($"{ArchiveFormat.SettingsFile} is missing.");
        }
        else
        {
            byte[] bytes = await File.ReadAllBytesAsync(
                path,
                cancellationToken
            );
            if (
                !string.Equals(
                    ArchiveJson.Sha256Hex(bytes),
                    context.Manifest.Settings.Sha256,
                    StringComparison.Ordinal
                )
            )
            {
                problems.Add(
                    $"{ArchiveFormat.SettingsFile} does not match the manifest's SHA-256."
                );
            }
            else
            {
                foreach (
                    SettingsFileProblem problem in transfer
                        .Parse(bytes)
                        .Problems
                )
                {
                    problems.Add(
                        problem.Key.Length == 0
                            ? problem.Reason
                            : $"{problem.Key}: {problem.Reason}"
                    );
                }
            }
        }

        return new PartVerifyResult(Name, problems.Count == 0, problems);
    }
}
