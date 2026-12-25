/*
 * Module Name
 *
 *      ArchiveVerifyCommands.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 5
 *
 * Abstract
 *
 *      "NashaApp verify <folder>": reads the folder only, re-hashes every
 *      part against the manifest and prints the census. No network.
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

        Argument<string> folder = new("folder")
        {
            Description = "The export folder to check.",
        };
        Command verify = new(
            "verify",
            "Check an export folder against its manifest (no network)."
        )
        {
            folder,
        };
        cli.SetVerbAction<ArchiveVerifyCommand>(
            verify,
            (command, parse, token) =>
                command.RunAsync(parse.GetValue(folder)!, token),
            writes: _ => false
        );
        return verify;
    }
}

internal sealed class ArchiveVerifyCommand(
    IEnumerable<IArchiveExporter> exporters,
    INashaConsole console
)
{
    public async Task<Result> RunAsync(
        string folder,
        CancellationToken cancellationToken
    )
    {
        string path = CliPaths.Expand(folder);
        if (!Directory.Exists(path))
        {
            return Error.NotFound($"{path} is not a folder.");
        }

        Result<ArchiveManifest> read = await ArchiveFiles.ReadManifestAsync(
            path,
            cancellationToken
        );
        if (read.IsFailure)
        {
            return read.Error;
        }

        ArchiveManifest manifest = read.Value;
        await console.Out.WriteLineAsync(
            $"{ArchiveFormat.Format} version {manifest.Version}, vessel {manifest.VesselId}, exported from {manifest.ExportedFrom}, {manifest.FinishedAt:u}."
        );
        VerifyContext context = new()
        {
            Folder = path,
            Manifest = manifest,
            Out = console.Out,
        };
        List<string> problems = [];
        foreach (string name in ArchivePartNames.ExportOrder)
        {
            // A part that was not exported has nothing to check; people is
            // always checked, for files the manifest does not list.
            if (name != ArchivePartNames.People && !IsPresent(manifest, name))
            {
                continue;
            }

            IArchiveExporter? exporter = exporters.FirstOrDefault(found =>
                found.Name == name
            );
            if (exporter is null)
            {
                if (IsPresent(manifest, name))
                {
                    problems.Add($"{name}: no checker is registered.");
                }

                continue;
            }

            PartVerifyResult result = await exporter.VerifyAsync(
                context,
                cancellationToken
            );
            problems.AddRange(
                result.Problems.Select(problem => $"{result.Part}: {problem}")
            );
        }

        foreach (string note in manifest.ChangedDuringExport)
        {
            await console.Out.WriteLineAsync(
                $"changed during the export: {note}"
            );
        }

        if (problems.Count == 0)
        {
            await console.Out.WriteLineAsync("0 problems.");
            return Result.Success();
        }

        foreach (string problem in problems)
        {
            await console.Out.WriteLineAsync($"problem  {problem}");
        }

        return Error.Validation(
            $"The archive has {problems.Count} problem(s)."
        );
    }

    private static bool IsPresent(ArchiveManifest manifest, string part) =>
        part switch
        {
            ArchivePartNames.Documents => manifest.Containers.Count > 0,
            ArchivePartNames.Files => manifest.Files.Sha256.Length > 0,
            ArchivePartNames.Settings => manifest.Settings is not null,
            _ => manifest.People.Count > 0,
        };
}
