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
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;


namespace NashaLib.Logbook;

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

        Option<bool> apply = new("--apply") { Description = "Write to the logbook. Without it nothing is written." };
        Option<string?> vessel = new("--vessel") { Description = "One vessel id (default: every vessel)." };
        Command verb = new(VerbName, "Rewrite stored ISO dates as epoch milliseconds (dry run unless --apply).")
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

        TextWriter output = console.Out;
        await output.WriteLineAsync(options.Apply ? "Date migration summary" : "Dry run summary");
        await output.WriteLineAsync("Warning: until --apply finishes, the app refuses to read a document that still holds ISO text, and Cosmos sorts numbers before text. Run it at a quiet time.");
        int conflicts = 0;
        foreach (string vesselId in options.VesselId is null ? Vessels.All : [options.VesselId])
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
        TextWriter output = console.Out;
        IReadOnlyList<StoredDocument> stored = await documents!.QueryAsync(vesselId, new LogbookQuery(LogbookQueryKind.All), cancellationToken);
        SortedDictionary<string, int> perType = new(StringComparer.Ordinal);
        SortedDictionary<string, int> perField = new(StringComparer.Ordinal);
        List<(StoredDocument Document, JsonObject Converted, int Values)> plan = new();
        int untouched = 0;
        foreach (StoredDocument document in stored)
        {
            JsonObject converted = (JsonObject)document.Body.DeepClone();
            Dictionary<string, int> fields = new(StringComparer.Ordinal);
            int changedValues = DateMigrationRules.Convert(converted, fields);
            if (changedValues == 0)
            {
                untouched++;
                continue;
            }

            plan.Add((document, converted, changedValues));
            string type = (string?)document.Body[CosmosDocumentMapping.TypeProperty] ?? "(no type)";
            perType[type] = perType.GetValueOrDefault(type) + 1;
            foreach ((string? field, int count) in fields)
            {
                perField[field] = perField.GetValueOrDefault(field) + count;
            }
        }

        string verb = apply ? "to convert" : "would convert";
        await output.WriteLineAsync($"  Vessel {vesselId}: {plan.Count} document(s) {verb}, {untouched} with no ISO date left.");
        foreach ((string? type, int count) in perType)
        {
            await output.WriteLineAsync($"    {type}: {count} document(s)");
        }

        foreach ((string? field, int count) in perField)
        {
            await output.WriteLineAsync($"    {field}: {count} value(s)");
        }

        if (!apply || plan.Count == 0)
        {
            return 0;
        }

        int done = 0;
        int values = 0;
        int conflicts = 0;
        try
        {
            foreach ((StoredDocument? document, JsonObject? converted, int count) in plan)
            {
                DocumentWrite replaced = await documents.ReplaceAsync(vesselId, converted, document.ETag, cancellationToken);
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

        int changed = 0;
        switch (node)
        {
            case JsonObject properties:
                foreach ((string? name, JsonNode? value) in properties.ToList())
                {
                    string childPath = path.Length == 0 ? name : $"{path}.{name}";
                    if (_textFields.Contains(name))
                    {
                        continue;
                    }

                    if (value is JsonValue text && text.TryGetValue<string>(out string? iso) && StoredInstant.IsStoredIso(iso))
                    {
                        properties[name] = StoredInstant.ToEpochMilliseconds(StoredInstant.ParseIso(iso));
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
                for (int itemIdx = 0; itemIdx < items.Count; itemIdx++)
                {
                    string itemPath = path + "[]";
                    if (items[itemIdx] is JsonValue text && text.TryGetValue<string>(out string? iso) && StoredInstant.IsStoredIso(iso))
                    {
                        items[itemIdx] = StoredInstant.ToEpochMilliseconds(StoredInstant.ParseIso(iso));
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
