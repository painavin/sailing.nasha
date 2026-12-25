/*
 * Module Name
 *
 *      ExportCommands.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 5
 *      docs/architecture/export/export-and-backups.md section 7
 *
 * Abstract
 *
 *      "NashaApp export [part]": writes the archive folder, or one part of
 *      it, with the manifest last. Prod needs the typed word and the owner
 *      sign-in, as for every sensitive read.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Export;

internal static class ExportCommands
{
    public static Command Build(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Argument<string?> part = new("part")
        {
            Description =
                "documents, files, settings or people. Omit it for the whole archive.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        part.AcceptOnlyFromAmong(ArchivePartNames.ExportOrder.ToArray());
        Option<string?> output = new("--out")
        {
            Description =
                "Where to write it: a new folder (a file for settings). Default: <repo>/.nasha-data/exports/, which is git-ignored.",
        };
        Option<bool> template = new("--template")
        {
            Description =
                "Settings only: write the catalog defaults, not the stored values.",
        };

        Command export = new(
            "export",
            "Write the data we create or receive to an archive folder (it holds personal data)."
        )
        {
            part,
            output,
            template,
        };
        // writes: true makes the production guard run the owner sign-in check;
        // the archive holds real positions, emails and zones.
        cli.SetVerbAction<ExportCommand>(
            export,
            (command, parse, token) =>
                command.RunAsync(
                    parse.GetValue(part),
                    parse.GetValue(output),
                    parse.GetValue(template),
                    token
                ),
            writes: _ => true
        );
        return export;
    }
}

internal sealed class ExportCommand(
    IEnumerable<IArchiveExporter> exporters,
    IExportContainerDiscovery discovery,
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider clock,
    IOptions<NashaOptions> nasha,
    IOptions<ProductionGuardOptions> guard,
    IOptions<StorageOptions> storage
)
{
    public const string ReadmeText = """
        SV Nasha export. THIS FOLDER IS SENSITIVE.

        It holds exact positions and tracks, privacy zones, the people list with
        email addresses, crew records, journal text and money. It is for the
        Owner only.

        - Never commit it, never upload it to a public place.
        - Keep it on an encrypted disk.

        What is here: manifest.json (counts and a SHA-256 of every part),
        data/ (one JSON document per line), files/ (the original files),
        settings.json, and people/ (readable copies; they are never imported).

        Check it without any network:   NashaApp verify <this folder>
        Restore it:                     NashaApp import <this folder>
        """;

    public async Task<Result> RunAsync(
        string? part,
        string? output,
        bool template,
        CancellationToken cancellationToken
    )
    {
        if (template && part != ArchivePartNames.Settings)
        {
            return Error.Validation(
                "--template is for settings only: NashaApp export settings --template."
            );
        }

        NashaEnvironment environment = nasha.Value.Environment;
        string vesselId = ArchiveFormat.DefaultVessel;
        DateTimeOffset startedAt = clock.GetUtcNow();
        string actor = SettingsCommands.ActorFor(nasha.Value, guard.Value);

        if (
            environment == NashaEnvironment.Local
            && StorageProviders.Resolve(
                storage.Value.Provider,
                NashaEnvironment.Local
            ) == StorageProvider.Memory
            && part is not ArchivePartNames.Settings
        )
        {
            await console.Out.WriteLineAsync(
                "warning  The Memory storage provider holds nothing between commands, so the archive will be empty. Set Nasha__Storage__Provider=Sqlite to export local data."
            );
        }

        if (
            part is null or ArchivePartNames.Documents or ArchivePartNames.Files
        )
        {
            Result<IReadOnlyList<string>> covered =
                await ExportCoverage.CheckContainersAsync(
                    discovery,
                    cancellationToken
                );
            if (covered.IsFailure)
            {
                return covered.Error;
            }

            foreach (string warning in covered.Value)
            {
                await console.Out.WriteLineAsync(warning);
            }
        }

        Result<string> target = ResolveTarget(
            part,
            output,
            environment,
            startedAt,
            vesselId
        );
        if (target.IsFailure)
        {
            return target.Error;
        }

        bool singleFile = part == ArchivePartNames.Settings;
        string finalPath = target.Value;
        string workPath = singleFile
            ? finalPath
            : finalPath + ArchiveFormat.UnfinishedSuffix;
        Result prepared = Prepare(singleFile, finalPath, workPath);
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        ArchiveManifestBuilder manifest = new(
            vesselId,
            environment.ToString().ToLowerInvariant(),
            startedAt
        );
        ExportContext context = new()
        {
            Folder = workPath,
            VesselId = vesselId,
            Environment = environment,
            Clock = clock,
            Actor = actor,
            Out = console.Out,
            OnlyPart = part,
            Template = template,
        };

        Result ran = await RunPartsAsync(
            part,
            context,
            manifest,
            cancellationToken
        );
        if (ran.IsFailure)
        {
            await console.Out.WriteLineAsync(StoppedText(singleFile, workPath));
            return ran;
        }

        ArchiveManifest built = manifest.Build(clock.GetUtcNow());
        if (!singleFile)
        {
            await ArchiveFiles.WriteManifestAsync(
                workPath,
                built,
                cancellationToken
            );
            ArchiveFiles.LockDown(workPath);
            if (Directory.Exists(finalPath))
            {
                Directory.Delete(finalPath);
            }

            Directory.Move(workPath, finalPath);
        }

        await auditLog.AppendAsync(
            AuditEntryOf(built, part, finalPath, actor, clock.GetUtcNow()),
            cancellationToken
        );
        await console.Out.WriteLineAsync($"Wrote {finalPath}");
        if (!singleFile)
        {
            foreach (string note in built.ChangedDuringExport)
            {
                await console.Out.WriteLineAsync(
                    $"changed during the export: {note}"
                );
            }

            await console.Out.WriteLineAsync(
                "The archive holds personal data: keep it in .nasha-data/ (git-ignored) or on an encrypted disk, and never publish it."
            );
        }

        return Result.Success();
    }

    private async Task<Result> RunPartsAsync(
        string? part,
        ExportContext context,
        ArchiveManifestBuilder manifest,
        CancellationToken cancellationToken
    )
    {
        IEnumerable<string> names = part is null
            ? ArchivePartNames.ExportOrder
            : [part];
        List<IArchiveExporter> chosen = [];
        foreach (string name in names)
        {
            IArchiveExporter? found = exporters.FirstOrDefault(exporter =>
                exporter.Name == name
            );
            if (found is null)
            {
                return Error.Validation(
                    $"No exporter is registered for the {name} part."
                );
            }

            chosen.Add(found);
        }

        try
        {
            if (part != ArchivePartNames.Settings)
            {
                await ArchiveFiles.WriteTextAsync(
                    Path.Combine(context.Folder, ArchiveFormat.ReadmeFile),
                    ReadmeText.Replace("\r\n", "\n") + "\n",
                    cancellationToken
                );
            }

            foreach (IArchiveExporter exporter in chosen)
            {
                await console.Out.WriteLineAsync(
                    $"Exporting {exporter.Name}..."
                );
                Result done = await exporter.ExportAsync(
                    context,
                    manifest,
                    cancellationToken
                );
                if (done.IsFailure)
                {
                    return done;
                }
            }
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            await console.Out.WriteLineAsync(
                StoppedText(part == ArchivePartNames.Settings, context.Folder)
            );
            await console.Error.WriteLineAsync(exception.Message);
            throw;
        }

        return Result.Success();
    }

    private static string StoppedText(bool singleFile, string path) =>
        singleFile
            ? $"The export stopped; {path} may be incomplete."
            : $"The export stopped. The folder is left as {path}; it has no manifest, so verify and import refuse it.";

    private static Result<string> ResolveTarget(
        string? part,
        string? output,
        NashaEnvironment environment,
        DateTimeOffset startedAt,
        string vesselId
    )
    {
        if (output is not null)
        {
            return CliPaths.Expand(output);
        }

        if (part == ArchivePartNames.Settings)
        {
            return
                SettingsFilePaths.DefaultExportPath(environment)
                    is { } settingsPath
                ? settingsPath
                : Error.Validation(
                    "Can't find the repository to place the default file in; pass --out."
                );
        }

        string? root = NashaDataFolder.FindRepositoryRoot();
        if (root is null)
        {
            return Error.Validation(
                "Can't find the repository to place the default folder in; pass --out."
            );
        }

        string stamp = startedAt.UtcDateTime.ToString(
            "yyyyMMdd'T'HHmmss'Z'",
            CultureInfo.InvariantCulture
        );
        return Path.Combine(
            root,
            NashaDataFolder.Name,
            ArchiveFormat.ExportsFolderName,
            $"nasha-export-{vesselId}-{stamp}"
        );
    }

    // A folder is never written into when it already holds anything.
    private static Result Prepare(
        bool singleFile,
        string finalPath,
        string workPath
    )
    {
        if (singleFile)
        {
            if (Directory.Exists(finalPath))
            {
                return Error.Validation(
                    $"{finalPath} is a folder; name a file."
                );
            }

            if (Path.GetDirectoryName(finalPath) is { Length: > 0 } parent)
            {
                ArchiveFiles.CreateFolder(parent);
            }

            return Result.Success();
        }

        if (File.Exists(finalPath) || IsNotEmpty(finalPath))
        {
            return Error.Validation(
                $"{finalPath} already exists and is not empty; choose a new folder."
            );
        }

        if (File.Exists(workPath) || Directory.Exists(workPath))
        {
            return Error.Validation(
                $"{workPath} is left from an export that failed; delete it first."
            );
        }

        ArchiveFiles.CreateFolder(workPath);
        return Result.Success();
    }

    private static bool IsNotEmpty(string folder) =>
        Directory.Exists(folder)
        && Directory.EnumerateFileSystemEntries(folder).Any();

    // Names and counts only, never content.
    private static AuditEntry AuditEntryOf(
        ArchiveManifest manifest,
        string? part,
        string path,
        string actor,
        DateTimeOffset at
    )
    {
        List<string> fields =
        [
            $"part={part ?? "all"}",
            $"exportedFrom={manifest.ExportedFrom}",
        ];
        foreach (
            KeyValuePair<string, ManifestContainer> pair in manifest.Containers
        )
        {
            fields.Add($"{pair.Key}={pair.Value.Count}");
        }

        if (manifest.Files.Sha256.Length > 0)
        {
            fields.Add($"files={manifest.Files.Count}");
            fields.Add($"bytes={manifest.Files.Bytes}");
        }

        if (manifest.ChangedDuringExport.Count > 0)
        {
            fields.Add(
                $"changedDuringExport={manifest.ChangedDuringExport.Count}"
            );
        }

        string target = Path.GetFileName(
            path.TrimEnd(Path.DirectorySeparatorChar)
        );
        return new AuditEntry(
            at,
            actor,
            manifest.VesselId,
            AuditActions.ExportRun,
            "export",
            target.Length > AuditLimits.MaxTargetIdLength
                ? target[..AuditLimits.MaxTargetIdLength]
                : target,
            fields
        );
    }
}
