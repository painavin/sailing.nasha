/*
 * Module Name
 *
 *      ExportCommands.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 6
 *      docs/architecture/export/export-and-backups.md section 7
 *
 * Abstract
 *
 *      "NashaApp export [part]": writes the archive file, or one part of
 *      it, with the manifest row last. Prod needs the typed word and the owner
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
                "settings, documents, files or audit. Omit it for the whole archive.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        part.AcceptOnlyFromAmong(ArchivePartNames.ExportOrder.ToArray());
        Option<string?> output = new("--out")
        {
            Description =
                "Where to write it: a new .sqlite file (a JSON file for settings). Default: <repo>/.nasha-data/exports/, which is git-ignored.",
        };
        Option<bool> template = new("--template")
        {
            Description =
                "Settings only: write the catalog defaults, not the stored values.",
        };

        Command export = new(
            "export",
            "Write the data we create or receive to one SQLite archive file (it holds personal data)."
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
                    new ExportCommandOptions
                    {
                        Part = parse.GetValue(part),
                        Out = parse.GetValue(output),
                        Template = parse.GetValue(template),
                        Environment = parse.GetValue(cli.EnvOption),
                    },
                    token
                ),
            writes: _ => true
        );
        return export;
    }
}

internal sealed class ExportCommand(
    IArchiveFiles archiveFiles,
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
    public async Task<Result> RunAsync(
        ExportCommandOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        string? part = options.Part;
        if (options.Template && part != ArchivePartNames.Settings)
        {
            return Error.Validation(
                "--template is for settings only: NashaApp export settings --template."
            );
        }

        NashaEnvironment environment = options.Environment;
        string vesselId = ArchiveFileFormat.DefaultVessel;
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
            options.Out,
            environment,
            startedAt,
            vesselId
        );
        if (target.IsFailure)
        {
            return target.Error;
        }

        return part == ArchivePartNames.Settings
            ? await ExportSettingsFileAsync(
                options,
                target.Value,
                actor,
                cancellationToken
            )
            : await ExportArchiveAsync(
                options,
                target.Value,
                vesselId,
                startedAt,
                actor,
                cancellationToken
            );
    }

    // The settings part alone is the small JSON file a person edits.
    private async Task<Result> ExportSettingsFileAsync(
        ExportCommandOptions options,
        string path,
        string actor,
        CancellationToken cancellationToken
    )
    {
        if (Directory.Exists(path))
        {
            return Error.Validation($"{path} is a folder; name a file.");
        }

        if (Path.GetDirectoryName(path) is { Length: > 0 } parent)
        {
            Directory.CreateDirectory(parent);
        }

        ExportContext context = new()
        {
            SettingsPath = path,
            VesselId = ArchiveFileFormat.DefaultVessel,
            Environment = options.Environment,
            Clock = clock,
            Actor = actor,
            Out = console.Out,
            OnlyPart = ArchivePartNames.Settings,
            Template = options.Template,
        };
        Result ran = await RunPartsAsync(
            ArchivePartNames.Settings,
            context,
            new ArchiveManifestBuilder(
                context.VesselId,
                string.Empty,
                string.Empty,
                clock.GetUtcNow()
            ),
            cancellationToken
        );
        if (ran.IsFailure)
        {
            await console.Out.WriteLineAsync(
                $"The export stopped; {path} may be incomplete."
            );
            return ran;
        }

        await console.Out.WriteLineAsync($"Wrote {path}");
        return Result.Success();
    }

    private async Task<Result> ExportArchiveAsync(
        ExportCommandOptions options,
        string path,
        string vesselId,
        DateTimeOffset startedAt,
        string actor,
        CancellationToken cancellationToken
    )
    {
        Result<IArchiveWriter> created = await archiveFiles.CreateAsync(
            path,
            cancellationToken
        );
        if (created.IsFailure)
        {
            return created.Error;
        }

        await using IArchiveWriter writer = created.Value;
        ArchiveManifestBuilder manifest = new(
            vesselId,
            options.Environment.ToString().ToLowerInvariant(),
            Guid.NewGuid().ToString(),
            startedAt
        );
        ExportContext context = new()
        {
            Archive = writer,
            VesselId = vesselId,
            Environment = options.Environment,
            Clock = clock,
            Actor = actor,
            Out = console.Out,
            OnlyPart = options.Part,
        };
        Result ran = await RunPartsAsync(
            options.Part,
            context,
            manifest,
            cancellationToken
        );
        if (ran.IsFailure)
        {
            await console.Out.WriteLineAsync(StoppedText(writer.Path));
            return ran;
        }

        ArchiveFileManifest built = manifest.Build(clock.GetUtcNow());
        Result<string> sealedPath = await writer.SealAsync(
            built,
            cancellationToken
        );
        if (sealedPath.IsFailure)
        {
            await console.Out.WriteLineAsync(StoppedText(writer.Path));
            return sealedPath.Error;
        }

        await auditLog.AppendAsync(
            AuditEntryOf(
                built,
                options.Part,
                sealedPath.Value,
                actor,
                clock.GetUtcNow()
            ),
            cancellationToken
        );
        await console.Out.WriteLineAsync($"Wrote {sealedPath.Value}");
        foreach (string note in built.ChangedDuringExport)
        {
            await console.Out.WriteLineAsync(
                $"changed during the export: {note}"
            );
        }

        await console.Out.WriteLineAsync(
            "The archive holds personal data: keep it in .nasha-data/ (git-ignored) or on an encrypted disk, and never publish it."
        );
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
                StoppedText(context.Archive?.Path ?? context.SettingsPath!)
            );
            await console.Error.WriteLineAsync(exception.Message);
            throw;
        }

        return Result.Success();
    }

    private static string StoppedText(string path) =>
        $"The export stopped. The file is left as {path}; it has no manifest row, so verify and import refuse it.";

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
            string expanded = CliPaths.Expand(output);
            return new FileInfo(expanded).LinkTarget is not null
                ? Error.Validation(
                    $"{expanded} is a symbolic link; pass a plain file path."
                )
                : expanded;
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
                "Can't find the repository to place the default file in; pass --out."
            );
        }

        string stamp = startedAt.UtcDateTime.ToString(
            "yyyyMMdd'T'HHmmss'Z'",
            CultureInfo.InvariantCulture
        );
        return Path.Combine(
            root,
            NashaDataFolder.Name,
            ArchiveFileFormat.ExportsFolderName,
            $"nasha-export-{vesselId}-{stamp}{ArchiveFileFormat.FileExtension}"
        );
    }

    // Names and counts only, never content.
    private static AuditEntry AuditEntryOf(
        ArchiveFileManifest manifest,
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
            KeyValuePair<string, ArchiveContainerCount> pair in manifest
                .Parts
                .Documents
                ?.Containers
                ?? new Dictionary<string, ArchiveContainerCount>()
        )
        {
            fields.Add($"{pair.Key}={pair.Value.Count}");
        }

        if (manifest.Parts.Files is { } files)
        {
            fields.Add($"files={files.Count}");
            fields.Add($"bytes={files.Bytes}");
        }

        if (manifest.Parts.Settings is { } settings)
        {
            fields.Add($"settings={settings.Count}");
        }

        if (manifest.Parts.Audit is { } audit)
        {
            fields.Add($"audit={audit.Count}");
        }

        if (manifest.ChangedDuringExport.Count > 0)
        {
            fields.Add(
                $"changedDuringExport={manifest.ChangedDuringExport.Count}"
            );
        }

        string target = Path.GetFileName(path);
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
