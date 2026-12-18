/*
 * Module Name
 *
 *      MigrateStatusesCommand.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      "NashaApp logbook migrate-statuses": rewrites every project stored as
 *      InProgress or Testing as Active. A dry run unless --apply; safe to run
 *      twice. The typed reads no longer accept those names, so this works on
 *      the raw documents.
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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Logbook;

public sealed class MigrateStatusesOptions
{
    public bool Apply { get; set; }

    public string VesselId { get; set; } = Vessels.Nasha;
}

// Reads and rewrites the raw documents: the typed mapping refuses the retired
// names.
internal sealed class MigrateStatusesCommand(
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider timeProvider,
    ILogbookDocuments? documents = null
)
{
    public const string VerbName = "migrate-statuses";

    private static readonly string[] _retiredNames = ["InProgress", "Testing"];

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<bool> apply = new("--apply")
        {
            Description =
                "Write to the logbook. Without it nothing is written.",
        };
        Option<string> vessel = new("--vessel")
        {
            Description = "The vessel id.",
            DefaultValueFactory = _ => Vessels.Nasha,
        };
        Command verb = new(
            VerbName,
            "Rewrite projects stored as InProgress or Testing as Active (dry run unless --apply)."
        )
        {
            apply,
            vessel,
        };
        cli.SetVerbAction<MigrateStatusesCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    new MigrateStatusesOptions
                    {
                        Apply = parseResult.GetValue(apply),
                        VesselId = parseResult.GetValue(vessel)
                            ?? Vessels.Nasha,
                    },
                    cancellationToken
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );
        return verb;
    }

    public async Task<Result> RunAsync(
        MigrateStatusesOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Vessels.IsKnown(options.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        if (documents is null)
        {
            return Error.Validation(
                "This needs stored documents: use --env local with Nasha:Storage:Provider Sqlite, or --env prod."
            );
        }

        IReadOnlyList<StoredDocument> stored = await documents.QueryAsync(
            options.VesselId,
            new LogbookQuery(LogbookQueryKind.Projects),
            cancellationToken
        );
        List<(StoredDocument Document, string ProjectId, string Name)> legacy =
            new();
        int alreadyActive = 0;
        foreach (StoredDocument document in stored)
        {
            string name = (string?)document.Body["status"] ?? string.Empty;
            if (_retiredNames.Contains(name, StringComparer.Ordinal))
            {
                legacy.Add(
                    (
                        document,
                        (string?)document.Body["projectId"]
                            ?? throw new InvalidOperationException(
                                "A project document has no projectId."
                            ),
                        name
                    )
                );
            }
            else if (name == nameof(ProjectStatus.Active))
            {
                alreadyActive++;
            }
        }

        TextWriter output = console.Out;
        await output.WriteLineAsync(
            options.Apply ? "Status migration summary" : "Dry run summary"
        );
        foreach (string legacyName in _retiredNames)
        {
            await output.WriteLineAsync(
                $"  {legacyName}: {legacy.Count(item => item.Name == legacyName)}"
            );
        }

        await output.WriteLineAsync($"  Already Active: {alreadyActive}");
        if (!options.Apply)
        {
            await output.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to write."
            );
            return Result.Success();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        foreach (
            (StoredDocument? document, string? projectId, string _) in legacy
        )
        {
            Result result = await RewriteAsync(
                options.VesselId,
                document,
                projectId,
                now,
                cancellationToken
            );
            if (result.IsFailure)
            {
                return result.Error;
            }
        }

        await output.WriteLineAsync(
            $"Applied: {legacy.Count} projects set to Active."
        );
        return Result.Success();
    }

    // Only the status changes; the stamp is untouched so "Recently updated"
    // keeps its order.
    private async Task<Result> RewriteAsync(
        string vesselId,
        StoredDocument document,
        string projectId,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        JsonObject body = (JsonObject)document.Body.DeepClone();
        body["status"] = nameof(ProjectStatus.Active);
        DocumentWrite replaced = await documents!.ReplaceAsync(
            vesselId,
            body,
            document.ETag,
            cancellationToken
        );
        if (replaced.Status != DocumentStatus.Ok)
        {
            return Error.Conflict(
                $"Project {projectId} changed or vanished during the migration ({replaced.Status}); run it again."
            );
        }

        // One entry per project; a failed append throws and stops the run.
        await auditLog.AppendAsync(
            new AuditEntry(
                now,
                ImportActor.Id,
                vesselId,
                AuditActions.ProjectUpdate,
                "project",
                projectId,
                ["status"]
            ),
            cancellationToken
        );
        return Result.Success();
    }
}
