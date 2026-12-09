/*
 * Module Name
 *
 *      MigrateStatusesCommand.cs
 *
 * Abstract
 *
 *      "NashaApp logbook migrate-statuses" (decision #54): rewrites every project stored as InProgress or Testing as Active.
 *      A dry run unless --apply; safe to run twice. Delete it with the compatibility window once every environment has run it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

namespace NashaLib.Commands;

public sealed class MigrateStatusesOptions
{
    public bool Apply { get; set; }

    public string VesselId { get; set; } = Vessels.Nasha;
}

// Reads the raw documents because the typed mapping already shows both legacy names as Active.
internal sealed class MigrateStatusesCommand(
    ILogbookStore store,
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider timeProvider,
    ILogbookDocuments? documents = null)
{
    public const string VerbName = "migrate-statuses";

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        var apply = new Option<bool>("--apply") { Description = "Write to the logbook. Without it nothing is written." };
        var vessel = new Option<string>("--vessel") { Description = "The vessel id.", DefaultValueFactory = _ => Vessels.Nasha };
        var verb = new Command(VerbName, "Rewrite projects stored as InProgress or Testing as Active (dry run unless --apply).")
        {
            apply,
            vessel,
        };
        cli.SetVerbAction<MigrateStatusesCommand>(
            verb,
            (command, parseResult, cancellationToken) => command.RunAsync(
                new MigrateStatusesOptions { Apply = parseResult.GetValue(apply), VesselId = parseResult.GetValue(vessel) ?? Vessels.Nasha },
                cancellationToken),
            writes: parseResult => parseResult.GetValue(apply));
        return verb;
    }

    public async Task<Result> RunAsync(MigrateStatusesOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Vessels.IsKnown(options.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        if (documents is null)
        {
            return Error.Validation("This needs stored documents: use --env local with Nasha:Storage:Provider Sqlite, or --env prod.");
        }

        var stored = await documents.QueryAsync(options.VesselId, new LogbookQuery(LogbookQueryKind.Projects), cancellationToken);
        var legacy = new List<(string ProjectId, string Name)>();
        var alreadyActive = 0;
        foreach (var document in stored)
        {
            var name = (string?)document.Body["status"] ?? string.Empty;
            if (ProjectStatusStorage.IsLegacy(name))
            {
                legacy.Add(((string?)document.Body["projectId"] ?? throw new InvalidOperationException("A project document has no projectId."), name));
            }
            else if (name == nameof(ProjectStatus.Active))
            {
                alreadyActive++;
            }
        }

        var output = console.Out;
        await output.WriteLineAsync(options.Apply ? "Status migration summary" : "Dry run summary");
        foreach (var legacyName in ProjectStatusStorage.LegacyActiveNames)
        {
            await output.WriteLineAsync($"  {legacyName}: {legacy.Count(item => item.Name == legacyName)}");
        }

        await output.WriteLineAsync($"  Already Active: {alreadyActive}");
        if (!options.Apply)
        {
            await output.WriteLineAsync("Dry run: nothing was written. Add --apply to write.");
            return Result.Success();
        }

        var now = timeProvider.GetUtcNow();
        foreach (var (projectId, _) in legacy)
        {
            var result = await RewriteAsync(options.VesselId, projectId, now, cancellationToken);
            if (result.IsFailure)
            {
                return result.Error;
            }
        }

        await output.WriteLineAsync($"Applied: {legacy.Count} projects set to Active.");
        return Result.Success();
    }

    // The typed read shows Active and the write stores it; the stamp is untouched so "Recently updated" keeps its order.
    private async Task<Result> RewriteAsync(string vesselId, string projectId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var found = await store.GetProjectAsync(vesselId, projectId, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var replaced = await store.ReplaceProjectAsync(found.Value.Value, found.Value.ETag, cancellationToken);
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        // X4: one entry per project; a failed append throws and stops the run.
        await auditLog.AppendAsync(
            new AuditEntry(now, ImportActor.Id, vesselId, AuditActions.ProjectUpdate, "project", projectId, ["status"]), cancellationToken);
        return Result.Success();
    }
}
