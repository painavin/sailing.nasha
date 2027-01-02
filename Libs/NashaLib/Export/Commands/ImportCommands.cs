/*
 * Module Name
 *
 *      ImportCommands.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md sections 5 and 5.1
 *
 * Abstract
 *
 *      The archive verbs added to the existing import command: import [part] path, and import people-map.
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
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.People;
using NashaLib.Settings;

namespace NashaLib.Export;

internal static class ImportCommands
{
    public const string PeopleMapVerb = "people-map";

    public static void AddTo(Command import, NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(import);
        ArgumentNullException.ThrowIfNull(cli);

        Argument<string[]> target = new("target")
        {
            Description =
                "[settings|documents|files] <path>: the archive folder, or the settings file with the settings part.",
            Arity = new ArgumentArity(1, 2),
        };
        Option<bool> apply = new("--apply")
        {
            Description = "Write. Without it nothing is written.",
        };
        Option<string?> asVessel = new("--as-vessel")
        {
            Description = "Import as this vessel id (nasha or sim).",
        };
        Option<string?> personMap = new("--person-map")
        {
            Description =
                "Move the old people's work to the new ids in this map.",
        };
        Option<bool> overwrite = new("--overwrite")
        {
            Description =
                "Let the archive win where the target holds something different.",
        };
        import.Arguments.Add(target);
        import.Options.Add(apply);
        import.Options.Add(asVessel);
        import.Options.Add(personMap);
        import.Options.Add(overwrite);
        cli.SetVerbAction<ImportCommand>(
            import,
            (command, parse, token) =>
                command.RunAsync(
                    parse.GetValue(target) ?? [],
                    new ImportCommandOptions
                    {
                        Apply = parse.GetValue(apply),
                        AsVessel = parse.GetValue(asVessel),
                        PersonMap = parse.GetValue(personMap),
                        Overwrite = parse.GetValue(overwrite),
                        Environment = parse.GetValue(cli.EnvOption),
                    },
                    token
                ),
            writes: _ => true
        );

        Argument<string> folder = new("folder")
        {
            Description = "The archive folder.",
        };
        Option<string?> output = new("--out")
        {
            Description =
                "Where to write the map. Default: <repo>/.nasha-data/exports/people-map.json.",
        };
        Command map = new(
            PeopleMapVerb,
            "Match the archive's former people to the people who signed in here, by email, and write a map file."
        )
        {
            folder,
            output,
        };
        cli.SetVerbAction<PeopleMapCommand>(
            map,
            (command, parse, token) =>
                command.RunAsync(
                    parse.GetRequiredValue(folder),
                    parse.GetValue(output),
                    token
                ),
            // Reads people's emails from the target: the owner check on Prod.
            writes: _ => true
        );
        import.Subcommands.Add(map);
    }
}

internal sealed class ImportCommandOptions
{
    public bool Apply { get; init; }

    public string? AsVessel { get; init; }

    public string? PersonMap { get; init; }

    // Names the source site for the audit prefix; default <exportedFrom>-<vessel>.
    public string? SourceName { get; init; }

    public bool Overwrite { get; init; }

    public NashaEnvironment Environment { get; init; }
}

internal sealed class ImportCommand(
    ArchiveImportRunner runner,
    INashaConsole console,
    IOptions<NashaOptions> nasha,
    IOptions<ProductionGuardOptions> guard,
    IOptions<StorageOptions> storage
)
{
    private static readonly string[] _parts =
    [
        ArchivePartNames.Settings,
        ArchivePartNames.Documents,
        ArchivePartNames.Files,
    ];

    public async Task<Result> RunAsync(
        IReadOnlyList<string> target,
        ImportCommandOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        string? part = target.Count == 2 ? target[0] : null;
        string path = target[^1];
        if (part == ArchivePartNames.People)
        {
            return Error.Validation(
                "The people part is export only: it is never read back."
            );
        }

        if (part is not null && !_parts.Contains(part))
        {
            return Error.Validation(
                $"\"{part}\" is not a part to import: use settings, documents or files, or no part for the whole archive."
            );
        }

        if (
            options.Environment == NashaEnvironment.Local
            && StorageProviders.Resolve(
                storage.Value.Provider,
                NashaEnvironment.Local
            ) == StorageProvider.Memory
            && part != ArchivePartNames.Settings
        )
        {
            await console.Out.WriteLineAsync(
                "warning  The Memory storage provider forgets everything when this command ends. Set Nasha__Storage__Provider=Sqlite to keep an import."
            );
        }

        return await runner.RunAsync(
            new ImportRequest(path, options.Environment)
            {
                Part = part,
                Apply = options.Apply,
                Overwrite = options.Overwrite,
                AsVessel = options.AsVessel,
                PersonMapPath = options.PersonMap,
                Actor = SettingsCommands.ActorFor(nasha.Value, guard.Value),
            },
            cancellationToken
        );
    }
}

internal sealed class PeopleMapCommand(
    IPeopleDirectory directory,
    INashaConsole console
)
{
    public async Task<Result> RunAsync(
        string folder,
        string? output,
        CancellationToken cancellationToken
    )
    {
        string path = CliPaths.Expand(folder);
        if (!Directory.Exists(path))
        {
            return Error.NotFound($"Archive folder not found: {path}");
        }

        Result<ArchiveManifest> manifest = await ArchiveFiles.ReadManifestAsync(
            path,
            cancellationToken
        );
        if (manifest.IsFailure)
        {
            return manifest.Error;
        }

        if (
            !manifest.Value.Containers.TryGetValue(
                "logbook",
                out ManifestContainer? logbook
            )
        )
        {
            return Error.Validation("The archive has no logbook container.");
        }

        List<PersonMapEntry> former = [];
        await foreach (
            ExportDocument document in ImportArchive.ReadDocumentsAsync(
                path,
                logbook,
                cancellationToken
            )
        )
        {
            if (document.Type != "person")
            {
                continue;
            }

            JsonObject body = (JsonObject)JsonNode.Parse(document.Json)!;
            former.Add(
                new PersonMapEntry(
                    (string?)body["objectId"] ?? document.Id,
                    null,
                    (string?)body["displayName"] ?? string.Empty,
                    (string?)body["email"],
                    PersonMapFormat.NotMatched
                )
            );
        }

        PersonMapFile map = PersonMapBuilder.Build(
            manifest.Value.VesselId,
            former,
            await directory.ListAsync(cancellationToken)
        );
        string? target = output is not null
            ? CliPaths.Expand(output)
            : DefaultPath();
        if (target is null)
        {
            return Error.Validation(
                "Can't find the repository to place the default file in; pass --out."
            );
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await File.WriteAllTextAsync(
            target,
            JsonSerializer.Serialize(map, ArchiveJson.Options) + "\n",
            cancellationToken
        );
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                target,
                UnixFileMode.UserRead | UnixFileMode.UserWrite
            );
        }

        foreach (PersonMapEntry entry in map.Entries)
        {
            await console.Out.WriteLineAsync(
                entry.NewId is null
                    ? $"  no match   {entry.Name} ({entry.Email ?? "no email"}): stays a former person"
                    : $"  matched    {entry.Name} ({entry.Email}) by {entry.MatchedBy}"
            );
        }

        await console.Out.WriteLineAsync(
            $"Wrote {target}: {map.Entries.Count(entry => entry.NewId is not null)} matched, {map.Entries.Count(entry => entry.NewId is null)} not. Read it, correct it, then use --person-map."
        );
        await console.Out.WriteLineAsync(
            "The map holds names and emails: keep it in .nasha-data/ (git-ignored)."
        );
        return Result.Success();
    }

    private static string? DefaultPath() =>
        NashaDataFolder.FindRepositoryRoot() is { } root
            ? Path.Combine(
                root,
                NashaDataFolder.Name,
                ArchiveFormat.ExportsFolderName,
                "people-map.json"
            )
            : null;
}
