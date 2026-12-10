/*
 * Module Name
 *
 *      MigrateDatesCommand.cs
 *
 * Abstract
 *
 *      "NashaApp logbook migrate-dates" (decision #81): rewrites every stored date that is still fixed-width ISO text as UTC epoch
 *      milliseconds. A dry run unless --apply; idempotent, so a failed or partial run is finished by running it again.
 *      Works on the raw documents, so fields added later are covered; see docs/runbooks/migrate-dates.md.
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
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;
using NashaLib.Storage.Cosmos;

namespace NashaLib.Commands;

public sealed class MigrateDatesOptions
{
    public bool Apply { get; set; }

    // Null is every known vessel.
    public string? VesselId { get; set; }
}

internal sealed class MigrateDatesCommand(
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider timeProvider,
    ILogbookDocuments? documents = null)
{
    public const string VerbName = "migrate-dates";

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        var apply = new Option<bool>("--apply") { Description = "Write to the logbook. Without it nothing is written." };
        var vessel = new Option<string?>("--vessel") { Description = "One vessel id (default: every vessel)." };
        var verb = new Command(VerbName, "Rewrite stored ISO dates as epoch milliseconds (dry run unless --apply).")
        {
            apply,
            vessel,
        };
        cli.SetVerbAction<MigrateDatesCommand>(
            verb,
            (command, parseResult, cancellationToken) => command.RunAsync(
                new MigrateDatesOptions { Apply = parseResult.GetValue(apply), VesselId = parseResult.GetValue(vessel) },
                cancellationToken),
            writes: parseResult => parseResult.GetValue(apply));
        return verb;
    }

    public async Task<Result> RunAsync(MigrateDatesOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.VesselId is not null && !Vessels.IsKnown(options.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        if (documents is null)
        {
            return Error.Validation("This needs stored documents: use --env local with Nasha:Storage:Provider Sqlite, or --env prod.");
        }

        var output = console.Out;
        await output.WriteLineAsync(options.Apply ? "Date migration summary" : "Dry run summary");
        await output.WriteLineAsync("Warning: while --apply runs, lists ordered by a date can briefly sort wrongly (Cosmos sorts numbers before text). Run it at a quiet time, with the code that reads both forms already deployed.");
        var conflicts = 0;
        foreach (var vesselId in options.VesselId is null ? Vessels.All : [options.VesselId])
        {
            conflicts += await RunVesselAsync(vesselId, options.Apply, cancellationToken);
        }

        if (!options.Apply)
        {
            await output.WriteLineAsync("Dry run: nothing was written. Add --apply to write.");
            return Result.Success();
        }

        await output.WriteLineAsync("Reminder: until every instance runs the code that writes epoch milliseconds, run it again; a rerun changes only what is left.");
        return conflicts == 0 ? Result.Success() : Error.Conflict($"{conflicts} document(s) changed or vanished during the migration; run it again.");
    }

    private async Task<int> RunVesselAsync(string vesselId, bool apply, CancellationToken cancellationToken)
    {
        var output = console.Out;
        var stored = await documents!.QueryAsync(vesselId, new LogbookQuery(LogbookQueryKind.All), cancellationToken);
        var perType = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var perField = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var plan = new List<(StoredDocument Document, JsonObject Converted, int Values)>();
        var untouched = 0;
        foreach (var document in stored)
        {
            var converted = (JsonObject)document.Body.DeepClone();
            var fields = new Dictionary<string, int>(StringComparer.Ordinal);
            var changedValues = DateMigrationRules.Convert(converted, fields);
            if (changedValues == 0)
            {
                untouched++;
                continue;
            }

            plan.Add((document, converted, changedValues));
            var type = (string?)document.Body[CosmosDocumentMapping.TypeProperty] ?? "(no type)";
            perType[type] = perType.GetValueOrDefault(type) + 1;
            foreach (var (field, count) in fields)
            {
                perField[field] = perField.GetValueOrDefault(field) + count;
            }
        }

        var verb = apply ? "to convert" : "would convert";
        await output.WriteLineAsync($"  Vessel {vesselId}: {plan.Count} document(s) {verb}, {untouched} with no ISO date left.");
        foreach (var (type, count) in perType)
        {
            await output.WriteLineAsync($"    {type}: {count} document(s)");
        }

        foreach (var (field, count) in perField)
        {
            await output.WriteLineAsync($"    {field}: {count} value(s)");
        }

        if (!apply || plan.Count == 0)
        {
            return 0;
        }

        var done = 0;
        var values = 0;
        var conflicts = 0;
        try
        {
            foreach (var (document, converted, count) in plan)
            {
                var replaced = await documents.ReplaceAsync(vesselId, converted, document.ETag, cancellationToken);
                if (replaced.Status == DocumentStatus.Ok)
                {
                    done++;
                    values += count;
                }
                else
                {
                    conflicts++;
                }
            }
        }
        finally
        {
            // X4: one entry per vessel per run, counts only, even when the run stopped part way; a failed append throws.
            if (done > 0)
            {
                await auditLog.AppendAsync(
                    new AuditEntry(
                        timeProvider.GetUtcNow(),
                        ImportActor.Id,
                        vesselId,
                        AuditActions.LogbookDatesMigrate,
                        "logbook",
                        "dates",
                        [$"documents:{done.ToString(CultureInfo.InvariantCulture)}", $"values:{values.ToString(CultureInfo.InvariantCulture)}"]),
                    CancellationToken.None);
            }
        }

        await output.WriteLineAsync($"    Applied: {done} document(s) rewritten, {conflicts} changed or vanished meanwhile.");
        return conflicts;
    }
}

// Pure: finds the ISO text of exactly the stored format and swaps it for epoch milliseconds.
internal static class DateMigrationRules
{
    // Identifiers and free text, never dates, even if a value happens to look like one.
    private static readonly HashSet<string> _textFields = new(StringComparer.Ordinal)
    {
        "id", "projectId", "taskId", "noteId", "vesselId", "objectId", "assignedTo", "createdBy", "updatedBy", "type", "_etag",
        "text", "title", "name", "displayName", "email", "description", "fileName", "blobName", "contentType", "url", "label", "reason",
    };

    // Returns how many values changed; the count per field path (array positions dropped) goes in fields.
    public static int Convert(JsonNode? node, Dictionary<string, int> fields, string path = "")
    {
        ArgumentNullException.ThrowIfNull(fields);

        var changed = 0;
        switch (node)
        {
            case JsonObject properties:
                foreach (var (name, value) in properties.ToList())
                {
                    var childPath = path.Length == 0 ? name : $"{path}.{name}";
                    if (_textFields.Contains(name))
                    {
                        continue;
                    }

                    if (value is JsonValue text && text.TryGetValue<string>(out var iso) && StoredInstant.IsStoredIso(iso))
                    {
                        properties[name] = StoredInstant.ToEpochMilliseconds(StoredInstant.ParseColumn(iso));
                        fields[childPath] = fields.GetValueOrDefault(childPath) + 1;
                        changed++;
                    }
                    else
                    {
                        changed += Convert(value, fields, childPath);
                    }
                }

                break;
            case JsonArray items:
                for (var itemIdx = 0; itemIdx < items.Count; itemIdx++)
                {
                    var itemPath = path + "[]";
                    if (items[itemIdx] is JsonValue text && text.TryGetValue<string>(out var iso) && StoredInstant.IsStoredIso(iso))
                    {
                        items[itemIdx] = StoredInstant.ToEpochMilliseconds(StoredInstant.ParseColumn(iso));
                        fields[itemPath] = fields.GetValueOrDefault(itemPath) + 1;
                        changed++;
                    }
                    else
                    {
                        changed += Convert(items[itemIdx], fields, itemPath);
                    }
                }

                break;
        }

        return changed;
    }
}
