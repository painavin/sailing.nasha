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
using System.Linq;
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

        Result<SettingsExport> exported = await transfer.ExportAsync(
            context.Template,
            context.Environment.ToString().ToLowerInvariant(),
            cancellationToken
        );
        if (exported.IsFailure)
        {
            return exported.Error;
        }

        string target;
        if (context.Archive is null)
        {
            target = context.SettingsPath
                ?? throw new InvalidOperationException(
                    "The settings part needs a file or an archive."
                );
            await OwnerOnlyFile.WriteAsync(
                target,
                _utf8.GetBytes(exported.Value.Text),
                cancellationToken
            );
        }
        else
        {
            IReadOnlyList<ArchiveSettingRow> rows = SettingsTransfer.RowsOf(
                exported.Value.Text
            );
            await context.Archive.AddSettingsAsync(rows, cancellationToken);
            manifest.SetSettings(new ArchiveSettingsCount(rows.Count));
            target = context.Archive.Path;
        }

        string kind = context.Template ? "catalog defaults" : "current values";
        await context.Out.WriteLineAsync(
            $"Wrote {target}: {exported.Value.Exported} settings ({kind})."
        );
        await context.Out.WriteLineAsync(
            $"Skipped {exported.Value.Skipped} rows that cannot be set here (facts, actions, links, coming soon, read-only, set by hand)."
        );
        if (exported.Value.SetByHand.Count > 0)
        {
            await context.Out.WriteLineAsync(
                SettingsImporter.SetByHandLines(
                    "Left out on purpose (set these by hand in the new site):",
                    exported.Value.SetByHand
                )
            );
        }
        await context.Out.WriteLineAsync(
            "The file holds personal data (locations, emails): keep it in .nasha-data/ (git-ignored) or outside the repository."
        );
        return Result.Success();
    }
}
