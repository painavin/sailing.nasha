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

    // --source-name; null means <exportedFrom>-<vessel>.
    public string? SourceName { get; init; }

    public required string Actor { get; init; }
}

public sealed class ArchiveImportRunner(
    IEnumerable<IArchiveImporter> importers,
    IArchiveFiles archiveFiles,
    ArchiveVerifier verifier,
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider clock,
    IPeopleDirectory? people = null,
    IImportAccounts? accounts = null
)
{
    public const string ConfirmationWord = "yes";

    private const int ArchiveIdPrefixLength = 16;

    private const int ShortIdLength = 8;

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
        await using IAsyncDisposable? archive = context.Archive;
        List<IArchiveImporter> chosen = [];
        foreach (string part in ArchivePartNames.ImportOrder)
        {
            if (
                (request.Part is not null && request.Part != part)
                || (
                    request.Part is null
                    && !HasPart(context.Manifest.Parts, part)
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

        int[] totals = new int[3];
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
            if (context.OnlyPart != ArchivePartNames.Settings)
            {
                foreach (string line in ImportReminders.Lines)
                {
                    await console.Out.WriteLineAsync(line);
                }
            }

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
        Result made = await CreateAccountsAsync(
            context,
            path,
            changed,
            cancellationToken
        );
        if (made.IsFailure)
        {
            return made;
        }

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

                string written = $"{importer.Name}.written";
                if (!outcome.Value.Counts.ContainsKey(written))
                {
                    changed.Add($"{written}={outcome.Value.Written}");
                }

                foreach (
                    KeyValuePair<string, int> count in outcome.Value.Counts
                )
                {
                    changed.Add($"{count.Key}={count.Value}");
                }

                if (outcome.Value.Failure is { } failure)
                {
                    await console.Out.WriteLineAsync(
                        $"Stopped in {importer.Name}: {failure.Message}"
                    );
                    return failure;
                }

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
        ArchiveFileManifest manifest;
        IArchiveReader? reader = null;
        if (request.Part == ArchivePartNames.Settings)
        {
            if (!File.Exists(path))
            {
                return Error.NotFound($"File not found: {path}");
            }

            manifest = new ArchiveFileManifest
            {
                Format = ArchiveFileFormat.Format,
                Version = ArchiveFileFormat.Version,
                VesselId = request.AsVessel ?? ArchiveFileFormat.DefaultVessel,
                ExportedFrom = request
                    .Environment.ToString()
                    .ToLowerInvariant(),
                ArchiveId = string.Empty,
                StartedAt = now,
                FinishedAt = now,
                Parts = new ArchiveManifestParts(),
            };
        }
        else
        {
            Result<(
                IArchiveReader Reader,
                ArchiveFileManifest Manifest
            )> opened = await OpenCheckedAsync(path, cancellationToken);
            if (opened.IsFailure)
            {
                return opened.Error;
            }

            reader = opened.Value.Reader;
            manifest = opened.Value.Manifest;
            await console.Out.WriteLineAsync(
                $"Archive of vessel {manifest.VesselId} from {manifest.ExportedFrom}, exported {manifest.FinishedAt:u}: every count matches."
            );
        }

        Result<ImportContext> context = await FinishPrepareAsync(
            request,
            path,
            manifest,
            reader,
            cancellationToken
        );
        if (context.IsFailure && reader is not null)
        {
            await reader.DisposeAsync();
        }

        return context;
    }

    private async Task<Result<ImportContext>> FinishPrepareAsync(
        ImportRequest request,
        string path,
        ArchiveFileManifest manifest,
        IArchiveReader? reader,
        CancellationToken cancellationToken
    )
    {
        PersonMapFile? map = null;
        AccountStep? accountStep = null;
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
                reader,
                manifest,
                cancellationToken
            );
            if (checkedMap.IsFailure)
            {
                return checkedMap.Error;
            }
        }
        else if (
            reader is not null
            && accounts is not null
            && request.Environment == NashaEnvironment.Prod
            && request.Part is null or ArchivePartNames.Documents
        )
        {
            Result<AccountStep?> planned = await PlanAccountsAsync(
                reader,
                manifest,
                cancellationToken
            );
            if (planned.IsFailure)
            {
                return planned.Error;
            }

            accountStep = planned.Value;
            map = accountStep?.Map;
        }
        else if (reader is not null && people is not null)
        {
            Result<PersonMapFile?> built = await BuildMapAsync(
                reader,
                manifest,
                cancellationToken
            );
            if (built.IsFailure)
            {
                return built.Error;
            }

            map = built.Value;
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
                Archive = reader,
                SettingsPath = reader is null ? path : null,
                Manifest = manifest,
                SourceName = request.SourceName
                    ?? $"{manifest.ExportedFrom}-{manifest.VesselId}",
                TargetVesselId = request.AsVessel ?? manifest.VesselId,
                Environment = request.Environment,
                Clock = clock,
                Actor = request.Actor,
                Out = console.Out,
                Apply = request.Apply,
                Overwrite = request.Overwrite,
                PersonMap = map,
                ImportedAt = clock.GetUtcNow(),
                AccountPlan = accountStep?.Plan,
                TenantName = accountStep?.TenantName,
                DisabledPersonIds = accountStep?.DisabledIds
                    ?? new HashSet<string>(),
                OnlyPart = request.Part,
            }
        );
    }

    private static bool HasPart(ArchiveManifestParts parts, string name) =>
        name switch
        {
            ArchivePartNames.Documents => parts.Documents is not null,
            ArchivePartNames.Files => parts.Files is not null,
            ArchivePartNames.Settings => parts.Settings is not null,
            ArchivePartNames.Audit => parts.Audit is not null,
            _ => false,
        };

    // Opens the file read-only and refuses it unless it is whole: a manifest
    // row, this format and version, counts that match, a clean integrity
    // check. Nothing is read into the target before this passes.
    private async Task<
        Result<(IArchiveReader Reader, ArchiveFileManifest Manifest)>
    > OpenCheckedAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return Error.NotFound($"Archive file not found: {path}");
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

        IArchiveReader reader = opened.Value;
        try
        {
            ArchiveVerification found = await verifier.VerifyAsync(
                reader,
                cancellationToken
            );
            if (found.Manifest is { } manifest && found.Problems.Count == 0)
            {
                return (reader, manifest);
            }

            foreach (string problem in found.Problems)
            {
                await console.Out.WriteLineAsync($"  problem  {problem}");
            }

            await reader.DisposeAsync();
            return Error.Validation(
                $"The archive was refused with {found.Problems.Count} problem(s); nothing was written."
            );
        }
        catch
        {
            await reader.DisposeAsync();
            throw;
        }
    }

    private sealed record AccountStep(
        ImportAccountPlan Plan,
        string TenantName,
        PersonMapFile Map,
        IReadOnlySet<string> DisabledIds
    );

    // Lists what the import would do about accounts: every person in the
    // archive needs one, and a person with no email stops the import. The
    // dry run's map carries ids that are never written.
    private static async Task<
        Result<IReadOnlyList<PersonMapEntry>>
    > ReadPeopleAsync(
        IArchiveReader reader,
        ArchiveFileManifest manifest,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return Result.Success(
                await ArchivePeople.ReadAsync(
                    reader,
                    manifest,
                    cancellationToken
                )
            );
        }
        catch (InvalidDataException failure)
        {
            return Error.Validation($"{failure.Message} Nothing was written.");
        }
    }

    private async Task<Result<AccountStep?>> PlanAccountsAsync(
        IArchiveReader reader,
        ArchiveFileManifest manifest,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlyList<PersonMapEntry>> read = await ReadPeopleAsync(
            reader,
            manifest,
            cancellationToken
        );
        if (read.IsFailure)
        {
            return read.Error;
        }

        IReadOnlyList<PersonMapEntry> archivePeople = read.Value;
        if (archivePeople.Count == 0)
        {
            return Result.Success<AccountStep?>(null);
        }

        ImportAccountList listed;
        try
        {
            listed = await accounts!.ListAsync(cancellationToken);
        }
        catch (ImportAccountsException exception)
        {
            return Error.Conflict(exception.Message);
        }

        ImportAccountPlan plan = ImportAccountPlan.Create(
            archivePeople,
            listed.Accounts
        );
        await console.Out.WriteLineAsync(
            $"Accounts in tenant {listed.TenantName}: {plan.Matched.Count} matched by email, {plan.ToCreate.Count} to create (disabled, no invitation), {plan.AlreadyHere} already here with the same id."
        );
        foreach (PersonMapEntry person in plan.Matched)
        {
            await console.Out.WriteLineAsync(
                $"  matched  {person.Name} ({Short(person.OldId)}) -> {Short(person.NewId!)}"
            );
        }

        foreach (PersonMapEntry person in plan.ToCreate)
        {
            await console.Out.WriteLineAsync(
                $"  create   {person.Name} ({Short(person.OldId)}), {person.Email}"
            );
        }

        foreach (PersonMapEntry person in plan.NoEmail)
        {
            await console.Out.WriteLineAsync(
                $"  problem  {person.Name} ({Short(person.OldId)}) has no email in the archive, so no account can be made for them."
            );
        }

        foreach (PersonMapEntry person in plan.Ambiguous)
        {
            await console.Out.WriteLineAsync(
                $"  problem  {person.Name} ({Short(person.OldId)}): more than one account here has their email."
            );
        }

        if (plan.Blocked)
        {
            return Error.Validation(
                $"{plan.NoEmail.Count + plan.Ambiguous.Count} person(s) cannot get an account; nothing was written."
            );
        }

        Dictionary<string, string> pending = plan.ToCreate.ToDictionary(
            person => person.OldId,
            _ => Guid.NewGuid().ToString(),
            StringComparer.Ordinal
        );
        PersonMapFile map = plan.ToMap(manifest.VesselId, pending);
        Result mapChecked = await CheckMapAsync(
            map,
            null,
            manifest,
            cancellationToken,
            map.Entries.Select(entry => entry.NewId!)
        );
        if (mapChecked.IsFailure)
        {
            return mapChecked.Error;
        }

        HashSet<string> disabled = new(
            plan.DisabledMatched,
            StringComparer.OrdinalIgnoreCase
        );
        disabled.UnionWith(pending.Values);
        return Result.Success<AccountStep?>(
            new AccountStep(plan, listed.TenantName, map, disabled)
        );
    }

    // After every check and before any write: creates the accounts the plan
    // named, disabled and uninvited, then swaps the dry run's ids for the real
    // ones. A tenant write, so it has its own typed confirmation.
    private async Task<Result> CreateAccountsAsync(
        ImportContext context,
        string path,
        List<string> changed,
        CancellationToken cancellationToken
    )
    {
        if (context.AccountPlan is not { ToCreate.Count: > 0 } plan)
        {
            return Result.Success();
        }

        if (!console.IsInputInteractive)
        {
            return Error.Forbidden(
                "Creating accounts in the tenant needs a typed confirmation, but input is redirected."
            );
        }

        await console.Out.WriteLineAsync(
            $"This creates {plan.ToCreate.Count} DISABLED account(s) in the tenant {context.TenantName}, with no invitation. Accounts are never deleted by the import."
        );
        await console.Out.WriteAsync(
            $"Type '{ConfirmationWord}' to continue: "
        );
        string? answer = await console.ReadLineAsync(cancellationToken);
        if (
            !string.Equals(
                answer?.Trim(),
                ConfirmationWord,
                StringComparison.Ordinal
            )
        )
        {
            return Error.Forbidden(
                "The accounts were not confirmed; nothing was done."
            );
        }

        Dictionary<string, string> created = new(StringComparer.Ordinal);
        try
        {
            foreach (PersonMapEntry person in plan.ToCreate)
            {
                created[person.OldId] = await accounts!.CreateDisabledAsync(
                    person.Email!,
                    person.Name,
                    cancellationToken
                );
            }
        }
        catch (Exception exception)
        {
            if (created.Count > 0)
            {
                changed.Add($"accounts.created={created.Count}");
                changed.Add("failed=true");
                changed.Add("stoppedIn=accounts");
                await AuditAsync(
                    context,
                    path,
                    changed,
                    CancellationToken.None
                );
            }

            if (
                exception
                is not (ImportAccountsException or EntraDirectoryException)
            )
            {
                throw;
            }

            return Error.Conflict(
                $"{exception.Message} {created.Count} of {plan.ToCreate.Count} account(s) were created; running the import again is safe, existing accounts are matched by email."
            );
        }

        context.PersonMap = plan.ToMap(context.Manifest.VesselId, created);
        HashSet<string> disabled = new(
            plan.DisabledMatched,
            StringComparer.OrdinalIgnoreCase
        );
        disabled.UnionWith(created.Values);
        context.DisabledPersonIds = disabled;
        changed.Add($"accounts.created={created.Count}");
        await console.Out.WriteLineAsync(
            $"Created {created.Count} disabled account(s)."
        );
        return Result.Success();
    }

    // The map the import builds itself from the people who have signed in
    // to the target; the report shows it, --apply uses it.
    private async Task<Result<PersonMapFile?>> BuildMapAsync(
        IArchiveReader reader,
        ArchiveFileManifest manifest,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlyList<PersonMapEntry>> read = await ReadPeopleAsync(
            reader,
            manifest,
            cancellationToken
        );
        if (read.IsFailure)
        {
            return read.Error;
        }

        IReadOnlyList<PersonMapEntry> archivePeople = read.Value;
        if (archivePeople.Count == 0)
        {
            return Result.Success<PersonMapFile?>(null);
        }

        PersonMapReport report = await PersonMapBuilder.BuildAsync(
            manifest.VesselId,
            archivePeople,
            people!,
            cancellationToken
        );
        foreach (string line in report.Lines())
        {
            await console.Out.WriteLineAsync(line);
        }

        Result checkedMap = await CheckMapAsync(
            report.Map,
            reader,
            manifest,
            cancellationToken
        );
        return checkedMap.IsFailure
            ? checkedMap.Error
            : Result.Success<PersonMapFile?>(report.Map);
    }

    // A map is applied entry by entry, so it must not chain or swap, and its
    // new ids must be real people.
    private async Task<Result> CheckMapAsync(
        PersonMapFile map,
        IArchiveReader? reader,
        ArchiveFileManifest manifest,
        CancellationToken cancellationToken,
        IEnumerable<string>? ownNewIds = null
    )
    {
        HashSet<string>? known = null;
        if (people is not null)
        {
            known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            known.UnionWith(ownNewIds ?? []);
            foreach (
                PortalPerson person in await people.ListAsync(cancellationToken)
            )
            {
                known.Add(person.ObjectId);
            }

            if (
                reader is not null
                && manifest.Parts.Documents?.Containers.ContainsKey(
                    StorageOptions.LogbookContainer
                ) == true
            )
            {
                await foreach (
                    ArchiveDocument document in reader.ReadDocumentsAsync(
                        StorageOptions.LogbookContainer,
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
                if (plan.Part == ArchivePartNames.Audit)
                {
                    totals[2] += count.New;
                }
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
            $"This writes to PRODUCTION data of vessel {context.TargetVesselId}: {totals[0]} new and {totals[1]} different item(s){(totals[2] > 0 ? $", of them {totals[2]} audit entries, which can never be removed for the retention period" : string.Empty)}, archive from \"{source}\", --overwrite {(context.Overwrite ? "ON (the archive wins)" : "off")}."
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

        string archiveId = context.Manifest.ArchiveId;
        await auditLog.AppendAsync(
            new AuditEntry(
                clock.GetUtcNow(),
                context.Actor,
                context.TargetVesselId,
                AuditActions.ImportRun,
                "archive",
                archiveId[..Math.Min(archiveId.Length, ArchiveIdPrefixLength)],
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

    private static string Short(string id) =>
        id[..Math.Min(ShortIdLength, id.Length)];
}
