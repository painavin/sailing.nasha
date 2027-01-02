/*
 * Module Name
 *
 *      ArchiveVerifyCommands.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 6.1
 *
 * Abstract
 *
 *      "NashaApp verify <file>": opens the archive read-only, runs the
 *      integrity check, recounts every table and prints the census. No
 *      network.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

internal static class ArchiveVerifyCommands
{
    public static Command Build(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Argument<string> file = new("file")
        {
            Description = "The archive file to check.",
        };
        Command verify = new(
            "verify",
            "Check an archive file: integrity check and counts against its manifest (no network)."
        )
        {
            file,
        };
        cli.SetVerbAction<ArchiveVerifyCommand>(
            verify,
            (command, parse, token) =>
                command.RunAsync(
                    new VerifyCommandOptions { File = parse.GetValue(file)! },
                    token
                ),
            writes: _ => false
        );
        return verify;
    }
}

internal sealed class ArchiveVerifyCommand(
    IArchiveFiles archiveFiles,
    ArchiveVerifier verifier,
    INashaConsole console
)
{
    public async Task<Result> RunAsync(
        VerifyCommandOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        string path = CliPaths.Expand(options.File);
        if (!File.Exists(path))
        {
            return Error.NotFound($"{path} is not a file.");
        }

        if (
            path.EndsWith(
                ArchiveFileFormat.UnfinishedSuffix,
                StringComparison.Ordinal
            )
        )
        {
            return Error.Validation(
                $"{path} is an unfinished export; it is refused."
            );
        }

        Result<IArchiveReader> opened = await archiveFiles.OpenAsync(
            path,
            cancellationToken
        );
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        await using IArchiveReader reader = opened.Value;
        ArchiveVerification found = await verifier.VerifyAsync(
            reader,
            cancellationToken
        );
        if (found.Manifest is { } manifest)
        {
            await console.Out.WriteLineAsync(
                $"{manifest.Format} version {manifest.Version}, vessel {manifest.VesselId}, exported from {manifest.ExportedFrom}, {manifest.FinishedAt:u}."
            );
            foreach (string note in manifest.ChangedDuringExport)
            {
                await console.Out.WriteLineAsync(
                    $"changed during the export: {note}"
                );
            }
        }

        ArchiveCounts counts = found.Counts;
        foreach (
            KeyValuePair<
                string,
                ArchiveContainerCount
            > pair in counts.Documents.OrderBy(
                pair => pair.Key,
                StringComparer.Ordinal
            )
        )
        {
            await ArchiveCensus.WriteAsync(
                console.Out,
                pair.Key,
                pair.Value.Count,
                pair.Value.Types
            );
        }

        await console.Out.WriteLineAsync(
            $"  files: {counts.Files} files, {counts.FileBytes} bytes"
        );
        await console.Out.WriteLineAsync(
            $"  settings: {counts.Settings}; audit entries: {counts.AuditEntries}"
        );

        if (found.Problems.Count == 0)
        {
            await console.Out.WriteLineAsync("0 problems.");
            return Result.Success();
        }

        foreach (string problem in found.Problems)
        {
            await console.Out.WriteLineAsync($"problem  {problem}");
        }

        return Error.Validation(
            $"The archive has {found.Problems.Count} problem(s)."
        );
    }
}
