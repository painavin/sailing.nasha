/*
 * Module Name
 *
 *      ArchiveImportRunner.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md sections 5 and 7
 *
 * Abstract
 *
 *      Runs an import: checks the archive, plans every part, refuses on one error, applies in order, audits and verifies.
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
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.People;

namespace NashaLib.Export;

public sealed class ImportRequest(string path, NashaEnvironment environment)
{
    public string Path { get; } = path;

    public NashaEnvironment Environment { get; } = environment;

    public string? Part { get; init; }

    public bool Apply { get; init; }

    public bool Overwrite { get; init; }

    public string? AsVessel { get; init; }

    public string? PersonMapPath { get; init; }

    public required string Actor { get; init; }
}

public sealed class ArchiveImportRunner(
    IEnumerable<IArchiveImporter> importers,
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider clock,
    IPeopleDirectory? people = null
)
{
    public const string ConfirmationWord = "yes";

    private const int HashPrefixLength = 16;

    public async Task<Result> RunAsync(
        ImportRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        string path = CliPaths.Expand(request.Path);
        Result<ImportContext> prepared = await PrepareAsync(
            request,
            path,
            cancellationToken
        );
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        ImportContext context = prepared.Value;
        List<IArchiveImporter> chosen = [];
        foreach (string part in ArchivePartNames.ImportOrder)
        {
            if (
                (request.Part is not null && request.Part != part)
                || (
                    part == ArchivePartNames.Settings
                    && request.Part is null
                    && context.Manifest.Settings is null
                )
            )
            {
                continue;
            }

            IArchiveImporter? importer = importers.FirstOrDefault(found =>
                found.Name == part
            );
            if (importer is null)
            {
                return Error.Validation(
                    $"There is no importer for \"{part}\"."
                );
            }

            chosen.Add(importer);
        }

        int[] totals = new int[2];
        Result refused = await PlanAsync(
            context,
            chosen,
            totals,
            cancellationToken
        );
        if (refused.IsFailure)
        {
            return refused;
        }

        if (!request.Apply)
        {
            await console.Out.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to write."
            );
            return Result.Success();
        }

        Result confirmed = await ConfirmAsync(
            context,
            totals,
            cancellationToken
        );
        if (confirmed.IsFailure)
        {
            return confirmed;
        }

        List<string> changed = [];
        string? stoppedIn = null;
        try
        {
            foreach (IArchiveImporter importer in chosen)
            {
                stoppedIn = importer.Name;
                Result<PartImportOutcome> outcome = await importer.ApplyAsync(
                    context,
                    cancellationToken
                );
                if (outcome.IsFailure)
                {
                    await console.Out.WriteLineAsync(
                        $"Stopped in {importer.Name}: {outcome.Error.Message} Running the import again is safe: what is already written is skipped."
                    );
                    return outcome.Error;
                }

                await console.Out.WriteLineAsync(
                    $"{importer.Name}: {outcome.Value.Written} written, {outcome.Value.Skipped} left as they were."
                );
                foreach (string note in outcome.Value.Notes)
                {
                    await console.Out.WriteLineAsync($"  note: {note}");
                }

                changed.Add($"{importer.Name}.written={outcome.Value.Written}");
                stoppedIn = null;
            }
        }
        finally
        {
            // A run that stops part-way has still written: it is audited too.
            if (stoppedIn is not null)
            {
                changed.Add("failed=true");
                changed.Add($"stoppedIn={stoppedIn}");
                await AuditAsync(
                    context,
                    path,
                    changed,
                    CancellationToken.None
                );
            }
        }

        await AuditAsync(context, path, changed, cancellationToken);
        return await VerifyAsync(context, chosen, cancellationToken);
    }

    private async Task<Result<ImportContext>> PrepareAsync(
        ImportRequest request,
        string path,
        CancellationToken cancellationToken
    )
    {
        if (request.AsVessel is not null && !Vessels.IsKnown(request.AsVessel))
        {
            return Error.NotFound("There is no such vessel to import into.");
        }

        DateTimeOffset now = clock.GetUtcNow();
        ArchiveManifest manifest;
        if (request.Part == ArchivePartNames.Settings)
        {
            if (!File.Exists(path))
            {
                return Error.NotFound($"File not found: {path}");
            }

            manifest = new ArchiveManifest(
                ArchiveFormat.Format,
                ArchiveFormat.Version,
                request.AsVessel ?? ArchiveFormat.DefaultVessel,
                request.Environment.ToString().ToLowerInvariant(),
                now,
                now,
                new Dictionary<string, ManifestContainer>(),
                new ManifestFiles(
                    0,
                    0,
                    ArchiveFormat.FilesIndexFile,
                    string.Empty
                ),
                null,
                new Dictionary<string, ManifestFile>(),
                []
            );
        }
        else
        {
            if (!Directory.Exists(path))
            {
                return Error.NotFound($"Archive folder not found: {path}");
            }

            Result<ArchiveManifest> read = await ArchiveFiles.ReadManifestAsync(
                path,
                cancellationToken
            );
            if (read.IsFailure)
            {
                return read.Error;
            }

            manifest = read.Value;
            IReadOnlyList<string> problems = await ImportArchive.CheckAsync(
                path,
                manifest,
                cancellationToken
            );
            if (problems.Count > 0)
            {
                foreach (string problem in problems)
                {
                    await console.Out.WriteLineAsync($"  problem  {problem}");
                }

                return Error.Validation(
                    $"The archive was refused with {problems.Count} problem(s); nothing was written."
                );
            }

            await console.Out.WriteLineAsync(
                $"Archive of vessel {manifest.VesselId} from {manifest.ExportedFrom}, exported {manifest.FinishedAt:u}: every hash matches."
            );
        }

        PersonMapFile? map = null;
        if (request.PersonMapPath is not null)
        {
            Result<PersonMapFile> read = await PersonMapRules.ReadAsync(
                CliPaths.Expand(request.PersonMapPath),
                manifest.VesselId,
                cancellationToken
            );
            if (read.IsFailure)
            {
                return read.Error;
            }

            map = read.Value;
            Result checkedMap = await CheckMapAsync(
                map,
                path,
                manifest,
                request.Part,
                cancellationToken
            );
            if (checkedMap.IsFailure)
            {
                return checkedMap.Error;
            }
        }

        string current = request.Environment.ToString().ToLowerInvariant();
        if (
            !string.Equals(
                manifest.ExportedFrom,
                current,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            await console.Out.WriteLineAsync(
                $"warning  The archive was exported from \"{manifest.ExportedFrom}\" but this run is --env {current}."
            );
        }

        return Result.Success(
            new ImportContext
            {
                Folder = path,
                Manifest = manifest,
                TargetVesselId = request.AsVessel ?? manifest.VesselId,
                Environment = request.Environment,
                Clock = clock,
                Actor = request.Actor,
                Out = console.Out,
                Apply = request.Apply,
                Overwrite = request.Overwrite,
                PersonMap = map,
                OnlyPart = request.Part,
            }
        );
    }

    // A map is applied entry by entry, so it must not chain or swap, and its
    // new ids must be real people.
    private async Task<Result> CheckMapAsync(
        PersonMapFile map,
        string path,
        ArchiveManifest manifest,
        string? part,
        CancellationToken cancellationToken
    )
    {
        HashSet<string>? known = null;
        if (people is not null)
        {
            known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (
                PortalPerson person in await people.ListAsync(cancellationToken)
            )
            {
                known.Add(person.ObjectId);
            }

            if (
                part != ArchivePartNames.Settings
                && manifest.Containers.TryGetValue(
                    "logbook",
                    out ManifestContainer? logbook
                )
            )
            {
                await foreach (
                    ExportDocument document in ImportArchive.ReadDocumentsAsync(
                        path,
                        logbook,
                        cancellationToken
                    )
                )
                {
                    if (document.Type == "person")
                    {
                        known.Add(document.Id.Replace("person:", ""));
                    }
                }
            }
        }

        IReadOnlyList<string> problems = PersonMapRules.Problems(map, known);
        foreach (string problem in problems)
        {
            await console.Out.WriteLineAsync($"  problem  {problem}");
        }

        return problems.Count == 0
            ? Result.Success()
            : Error.Validation(
                $"The people map was refused with {problems.Count} problem(s); nothing was written."
            );
    }

    // totals gets the new and the different items of every part.
    private async Task<Result> PlanAsync(
        ImportContext context,
        IReadOnlyList<IArchiveImporter> chosen,
        int[] totals,
        CancellationToken cancellationToken
    )
    {
        int different = 0;
        foreach (IArchiveImporter importer in chosen)
        {
            Result<PartImportPlan> planned = await importer.PlanAsync(
                context,
                cancellationToken
            );
            if (planned.IsFailure)
            {
                return planned.Error;
            }

            PartImportPlan plan = planned.Value;
            await console.Out.WriteLineAsync(plan.Part);
            foreach (PlanCount count in plan.Counts)
            {
                await console.Out.WriteLineAsync(
                    $"  {count.Item, -12} new {count.New, 7}  same {count.Same, 7}  different {count.Different, 5}"
                );
                different += count.Different;
                totals[0] += count.New;
                totals[1] += count.Different;
            }

            foreach (string id in plan.Different)
            {
                await console.Out.WriteLineAsync($"  different  {id}");
            }

            foreach (string note in plan.Notes)
            {
                await console.Out.WriteLineAsync($"  note: {note}");
            }
        }

        if (different > 0 && !context.Overwrite)
        {
            return Error.Validation(
                $"{different} item(s) in the target differ from the archive; nothing was written. Add --overwrite to let the archive win for those, or check them first."
            );
        }

        return Result.Success();
    }

    private async Task<Result> ConfirmAsync(
        ImportContext context,
        int[] totals,
        CancellationToken cancellationToken
    )
    {
        // The settings part keeps its own rule: the prod word and the owner
        // check, no extra yes.
        if (
            context.Environment != NashaEnvironment.Prod
            || context.TargetVesselId != ArchiveFormat.DefaultVessel
            || context.OnlyPart == ArchivePartNames.Settings
        )
        {
            return Result.Success();
        }

        if (!console.IsInputInteractive)
        {
            return Error.Forbidden(
                "Writing to the real vessel on production needs a typed confirmation, but input is redirected."
            );
        }

        string source = context.Manifest.ExportedFrom;
        await console.Out.WriteLineAsync(
            $"This writes to PRODUCTION data of vessel {context.TargetVesselId}: {totals[0]} new and {totals[1]} different item(s), archive from \"{source}\", --overwrite {(context.Overwrite ? "ON (the archive wins)" : "off")}."
        );
        if (
            !string.Equals(
                source,
                NashaEnvironment.Prod.ToString(),
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            await console.Out.WriteLineAsync(
                $"WARNING: the archive is NOT from production (it is from \"{source}\")."
            );
        }

        await console.Out.WriteAsync(
            $"Type '{ConfirmationWord}' to continue: "
        );
        string? answer = await console.ReadLineAsync(cancellationToken);
        return string.Equals(
            answer?.Trim(),
            ConfirmationWord,
            StringComparison.Ordinal
        )
            ? Result.Success()
            : Error.Forbidden(
                "The import was not confirmed; nothing was done."
            );
    }

    private async Task AuditAsync(
        ImportContext context,
        string path,
        List<string> changed,
        CancellationToken cancellationToken
    )
    {
        if (context.OnlyPart == ArchivePartNames.Settings)
        {
            // The settings part writes its own setting entries.
            return;
        }

        if (context.Overwrite)
        {
            changed.Add("overwrite");
        }

        if (context.RewritesVessel)
        {
            changed.Add("as-vessel");
        }

        if (context.PersonMap is not null)
        {
            changed.Add("person-map");
        }

        string hash = await ArchiveFiles.HashFileAsync(
            Path.Combine(path, ArchiveFormat.ManifestFile),
            cancellationToken
        ) ?? string.Empty;
        await auditLog.AppendAsync(
            new AuditEntry(
                clock.GetUtcNow(),
                context.Actor,
                context.TargetVesselId,
                AuditActions.ImportRun,
                "archive",
                hash[..Math.Min(hash.Length, HashPrefixLength)],
                changed
            ),
            cancellationToken
        );
    }

    private async Task<Result> VerifyAsync(
        ImportContext context,
        IReadOnlyList<IArchiveImporter> chosen,
        CancellationToken cancellationToken
    )
    {
        int differences = 0;
        foreach (IArchiveImporter importer in chosen)
        {
            PartVerifyResult result = await importer.VerifyAppliedAsync(
                context,
                cancellationToken
            );
            foreach (string problem in result.Problems)
            {
                await console.Out.WriteLineAsync($"  difference  {problem}");
            }

            differences += result.Problems.Count;
        }

        if (differences == 0)
        {
            await console.Out.WriteLineAsync("Verify: 0 differences.");
            return Result.Success();
        }

        return Error.Validation(
            $"Verify found differences ({differences} listed); the target does not match the archive."
        );
    }
}
