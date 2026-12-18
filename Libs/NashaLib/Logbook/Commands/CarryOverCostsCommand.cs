/*
 * Module Name
 *
 *      CarryOverCostsCommand.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      "NashaApp logbook carry-over-costs": moves each project's old stored
 *      actualCost into a note's cost and drops the legacy property. A dry run
 *      unless --apply; safe to run twice (the note id comes from the project
 *      id).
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
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Logbook;

public sealed class CarryOverCostsOptions
{
    public bool Apply { get; set; }

    public string VesselId { get; set; } = Vessels.Nasha;
}

// Reads the raw documents because the typed mapping ignores the legacy field;
// writes through the store and audit log like the API.
internal sealed class CarryOverCostsCommand(
    ILogbookStore store,
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider timeProvider,
    ILogbookDocuments? documents = null
)
{
    public const string VerbName = "carry-over-costs";

    public const string NoteText =
        "Cost carried over from the project's previous actual cost field.";

    private const string LegacyProperty = "actualCost";

    private sealed record Legacy(
        string ProjectId,
        decimal Amount,
        string Currency
    );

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
            "Carry each project's old actual cost over into a note's cost (dry run unless --apply)."
        )
        {
            apply,
            vessel,
        };
        cli.SetVerbAction<CarryOverCostsCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    new CarryOverCostsOptions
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

    // The same id for the same project, so a rerun finds the note it added.
    public static string NoteIdFor(string vesselId, string projectId) =>
        new Guid(
            SHA256
                .HashData(
                    Encoding.UTF8.GetBytes(
                        $"carry-over-cost:{vesselId}:{projectId}"
                    )
                )
                .AsSpan(0, 16)
        ).ToString("N");

    public async Task<Result> RunAsync(
        CarryOverCostsOptions options,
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
        List<Legacy> withCost = new();
        List<string> onlyClean = new();
        foreach (StoredDocument document in stored)
        {
            if (
                document.Body["money"] is not JsonObject money
                || !money.ContainsKey(LegacyProperty)
            )
            {
                continue;
            }

            string projectId = document.Body["projectId"]?.GetValue<string>()
                ?? throw new InvalidOperationException(
                    "A project document has no projectId."
                );
            decimal amount =
                money[LegacyProperty] is JsonValue value
                && value.TryGetValue<decimal>(out decimal parsed)
                    ? parsed
                    : 0m;
            if (amount > 0)
            {
                string currency =
                    money["currency"] is JsonValue code
                    && code.TryGetValue<string>(out string? text)
                        ? text
                        : ProjectMoney.DefaultCurrency;
                withCost.Add(new Legacy(projectId, amount, currency));
            }
            else
            {
                onlyClean.Add(projectId);
            }
        }

        HashSet<string> alreadyCarried = new(StringComparer.Ordinal);
        foreach (Legacy legacy in withCost)
        {
            Result<Versioned<ProjectNote>> existing = await store.GetNoteAsync(
                options.VesselId,
                legacy.ProjectId,
                NoteIdFor(options.VesselId, legacy.ProjectId),
                cancellationToken
            );
            if (existing.IsSuccess)
            {
                alreadyCarried.Add(legacy.ProjectId);
            }
            else if (existing.Error.Kind != ErrorKind.NotFound)
            {
                return existing.Error;
            }
        }

        await ReportAsync(
            withCost,
            onlyClean.Count,
            alreadyCarried.Count,
            options
        );
        if (!options.Apply)
        {
            await console.Out.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to write."
            );
            return Result.Success();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        foreach (Legacy legacy in withCost)
        {
            Result result = await CarryAsync(
                legacy,
                alreadyCarried.Contains(legacy.ProjectId),
                options.VesselId,
                now,
                cancellationToken
            );
            if (result.IsFailure)
            {
                return result.Error;
            }
        }

        foreach (string projectId in onlyClean)
        {
            Result result = await CleanAsync(
                options.VesselId,
                projectId,
                ["money"],
                now,
                cancellationToken
            );
            if (result.IsFailure)
            {
                return result.Error;
            }
        }

        await console.Out.WriteLineAsync(
            $"Applied: {withCost.Count - alreadyCarried.Count} notes added, {withCost.Count + onlyClean.Count} projects cleaned."
        );
        return Result.Success();
    }

    private async Task<Result> CarryAsync(
        Legacy legacy,
        bool noteExists,
        string vesselId,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (!noteExists)
        {
            AuditStamp stamp = new(ImportActor.Id, now, ImportActor.Id, now);
            ProjectNote note = new(
                NoteIdFor(vesselId, legacy.ProjectId),
                vesselId,
                legacy.ProjectId,
                NoteText,
                now,
                [],
                Role.Editor,
                stamp
            )
            {
                Cost = legacy.Amount,
            };
            Result<Versioned<ProjectNote>> created =
                await store.CreateNoteAsync(note, cancellationToken);
            if (created.IsFailure)
            {
                return created.Error;
            }
        }

        return await CleanAsync(
            vesselId,
            legacy.ProjectId,
            ["cost", "money"],
            now,
            cancellationToken
        );
    }

    // Rewrites the project as the typed model has it (no legacy property) with
    // its stamp untouched, so "Recently updated" keeps its order.
    private async Task<Result> CleanAsync(
        string vesselId,
        string projectId,
        string[] fields,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        Result<Versioned<Project>> found = await store.GetProjectAsync(
            vesselId,
            projectId,
            cancellationToken
        );
        if (found.IsFailure)
        {
            return found.Error;
        }

        Result<Versioned<Project>> replaced = await store.ReplaceProjectAsync(
            found.Value.Value,
            found.Value.ETag,
            cancellationToken
        );
        if (replaced.IsFailure)
        {
            return replaced.Error;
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
                fields
            ),
            cancellationToken
        );
        return Result.Success();
    }

    private async Task ReportAsync(
        List<Legacy> withCost,
        int onlyClean,
        int alreadyCarried,
        CarryOverCostsOptions options
    )
    {
        TextWriter output = console.Out;
        await output.WriteLineAsync(
            options.Apply ? "Carry-over summary" : "Dry run summary"
        );
        await output.WriteLineAsync(
            $"  Projects with a cost to carry over: {withCost.Count}"
        );
        foreach (
            IGrouping<string, Legacy>? group in withCost
                .GroupBy(item => item.Currency, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
        )
        {
            await output.WriteLineAsync(
                $"    {group.Key}: {group.Sum(item => item.Amount).ToString("0.00", CultureInfo.InvariantCulture)} over {group.Count()} project(s)"
            );
            if (group.Key != ProjectMoney.DefaultCurrency)
            {
                await output.WriteLineAsync(
                    $"    Warning: {group.Key} is not {ProjectMoney.DefaultCurrency}; the note's cost is in the project's currency."
                );
            }
        }

        await output.WriteLineAsync(
            $"  Only cleaned (zero or no cost, legacy field present): {onlyClean}"
        );
        await output.WriteLineAsync(
            $"  Already carried over (note exists): {alreadyCarried}"
        );
    }
}
