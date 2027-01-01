/*
 * Module Name
 *
 *      ReassignPersonCommand.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 3
 *      docs/architecture/notify/alarm-delivery.md section 6
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      "NashaApp logbook reassign-person": moves one sign-in identity's work to
 *      another (same human, two accounts). assignedTo always moves; authorship
 *      stamps only with --include-authors; --retire-from then deletes the old
 *      person document. --merge does it on every vessel and removes the old
 *      person only if nothing references them. Both removals refuse while the
 *      old person is on the alarm recipients list or holds a Pushover key or
 *      alert email. A dry run unless --apply; safe to run twice. Output is
 *      counts, emails and short id prefixes only.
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
using NashaLib.People;
using NashaLib.Settings;

namespace NashaLib.Logbook;

public sealed class ReassignPersonOptions(string from, string to)
{
    public string From { get; } = from;

    public string To { get; } = to;

    public bool IncludeAuthors { get; set; }

    public bool RetireFrom { get; set; }

    // Same human, two sign-ins: moves everything on every vessel, then removes
    // the old person document.
    public bool Merge { get; set; }

    public bool Apply { get; set; }

    public string VesselId { get; set; } = Vessels.Nasha;
}

// Works on the raw documents, like migrate-statuses: only the named fields are
// touched, never an updated time.
internal sealed class ReassignPersonCommand(
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider timeProvider,
    ILogbookDocuments? documents = null
)
{
    public const string VerbName = "reassign-person";

    private const int ShortIdLength = 8;

    // GetRoles records every sign-in, so an open session of the old account
    // recreates the person.
    private const string StaleSessionReminder =
        "Reminder: if the old sign-in's browser session is still open it will re-create this record; sign out of it first, or run this again.";

    private sealed record Side(
        string Id,
        string? DisplayName,
        string? Email,
        StoredDocument? Document
    );

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<string> from = new("--from")
        {
            Description = "The old identity: email or object id.",
            Required = true,
        };
        Option<string> to = new("--to")
        {
            Description = "The identity that takes over: email or object id.",
            Required = true,
        };
        Option<bool> includeAuthors = new("--include-authors")
        {
            Description =
                "Also move who wrote notes and who created or edited records.",
        };
        Option<bool> merge = new("--merge")
        {
            Description =
                "Same person, two sign-ins: move all work and authorship on every vessel, then delete the old person record (not with --retire-from, which deletes it too but moves one vessel).",
        };
        Option<bool> retire = new("--retire-from")
        {
            Description =
                "Then delete the old person from the people list (refused while anything still points at them, or while they are on the alarm recipients list or hold a Pushover key or alert email).",
        };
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
            "Move one person's projects and tasks to another sign-in (dry run unless --apply)."
        )
        {
            from,
            to,
            includeAuthors,
            retire,
            merge,
            apply,
            vessel,
        };
        cli.SetVerbAction<ReassignPersonCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    new ReassignPersonOptions(
                        parseResult.GetValue(from) ?? string.Empty,
                        parseResult.GetValue(to) ?? string.Empty
                    )
                    {
                        IncludeAuthors = parseResult.GetValue(includeAuthors),
                        RetireFrom = parseResult.GetValue(retire),
                        Merge = parseResult.GetValue(merge),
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
        ReassignPersonOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.Merge && options.RetireFrom)
        {
            return Error.Validation(
                "--merge and --retire-from can't be combined: both delete the old person record, and --merge also moves authorship on every vessel."
            );
        }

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

        // People are portal-wide and live in the Nasha partition.
        IReadOnlyList<StoredDocument> people = await documents.QueryAsync(
            Vessels.Nasha,
            new LogbookQuery(LogbookQueryKind.People),
            cancellationToken
        );
        Result<Side> from = Resolve(
            "--from",
            options.From,
            people,
            mayBeGone: true
        );
        Result<Side> to = Resolve("--to", options.To, people, mayBeGone: false);
        if (from.IsFailure)
        {
            return from.Error;
        }

        if (to.IsFailure)
        {
            return to.Error;
        }

        if (
            string.Equals(
                from.Value.Id,
                to.Value.Id,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return Error.Validation(
                "--from and --to are the same person; there is nothing to move."
            );
        }

        // A merge or retire deletes the old person, so it must not drop an
        // alarm channel or a list entry without Navin deciding.
        if (
            (options.Merge || options.RetireFrom)
            && from.Value.Document is not null
        )
        {
            Result<IReadOnlyList<string>> blockers = await AlertBlockersAsync(
                from.Value,
                cancellationToken
            );
            if (blockers.IsFailure)
            {
                return blockers.Error;
            }

            if (blockers.Value.Count > 0)
            {
                return Error.Validation(
                    $"Nothing was changed: the {(options.Merge ? "merge" : "retire")} is refused because the old person {string.Join(" and ", blockers.Value)}. Change the alert list or their alert fields yourself first (the Who is alerted card), then run it again."
                );
            }
        }

        bool includeAuthors = options.IncludeAuthors || options.Merge;
        List<Processed> processed = new();
        foreach (
            string vesselId in options.Merge ? Vessels.All : [options.VesselId]
        )
        {
            Result<IReadOnlyList<StoredDocument>> scanned = await ScanAsync(
                vesselId,
                options.Merge,
                cancellationToken
            );
            if (scanned.IsFailure)
            {
                return scanned.Error;
            }

            ReassignPlan plan = ReassignPersonRules.Plan(
                [.. scanned.Value.Select(document => document.Body)],
                from.Value.Id,
                to.Value.Id,
                includeAuthors
            );
            processed.Add(new Processed(vesselId, scanned.Value, plan));
        }

        bool removes = options.RetireFrom || options.Merge;
        int remaining = removes
            ? await RemainingAsync(processed, from.Value.Id, cancellationToken)
            : 0;
        foreach (Processed item in processed)
        {
            await ReportAsync(
                options,
                from.Value,
                to.Value,
                item,
                remaining,
                includeAuthors
            );
        }

        if (removes && remaining > 0 && options.Apply)
        {
            return Error.Validation(
                $"Nothing was changed: {remaining} reference(s) to the old person would remain, so the record can't be removed. Add --include-authors or check the other vessel."
            );
        }

        if (!options.Apply)
        {
            await console.Out.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to write."
            );
            return Result.Success();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        foreach (Processed item in processed)
        {
            Dictionary<string, string> etags = item.Stored.ToDictionary(
                document => (string?)document.Body["id"] ?? string.Empty,
                document => document.ETag,
                StringComparer.Ordinal
            );
            foreach (PlannedReassignment change in item.Plan.Changes)
            {
                Result written = await WriteAsync(
                    item.VesselId,
                    change,
                    etags[change.DocumentId],
                    now,
                    cancellationToken
                );
                if (written.IsFailure)
                {
                    return written;
                }
            }
        }

        await console.Out.WriteLineAsync(
            $"Applied: {processed.Sum(item => item.Plan.Changes.Count)} document(s) changed."
        );
        return removes
            ? await RetireAsync(
                from.Value,
                options.Merge,
                now,
                cancellationToken
            )
            : Result.Success();
    }

    // What would be lost by deleting this person: a place on the alarm
    // recipients list, a Pushover key or an alert email.
    private async Task<Result<IReadOnlyList<string>>> AlertBlockersAsync(
        Side from,
        CancellationToken cancellationToken
    )
    {
        PersonRecord record = CosmosDocumentMapping.ToPerson(
            from.Document!.Body
        );
        List<string> blockers = [];
        if (record.HasPushover)
        {
            blockers.Add("holds a Pushover key");
        }

        if (!string.IsNullOrEmpty(record.AlertEmail))
        {
            blockers.Add("holds an alert email");
        }

        SettingDefinition recipients = SettingsCatalog.All.Single(setting =>
            setting.Key == SettingKeys.AlertRecipients
        );
        Result<JsonObject?> read = await new CosmosSettingsStore(
            documents!
        ).ReadAsync(
            Vessels.Nasha,
            SettingDocuments.IdOf(recipients.Area),
            cancellationToken
        );
        if (read.IsFailure)
        {
            return read.Error;
        }

        JsonNode? stored = (read.Value?["values"] as JsonObject)?[
            SettingKeys.AlertRecipients
        ];
        if (
            stored is JsonArray list
            && list.Any(item =>
                item is JsonValue value
                && value.TryGetValue(out string? id)
                && string.Equals(
                    id,
                    from.Id,
                    StringComparison.OrdinalIgnoreCase
                )
            )
        )
        {
            blockers.Insert(0, "is on the alarm recipients list");
        }

        return Result.Success<IReadOnlyList<string>>(blockers);
    }

    private sealed record Processed(
        string VesselId,
        IReadOnlyList<StoredDocument> Stored,
        ReassignPlan Plan
    );

    // A merge must not guess: an unreadable vessel stops the run before
    // anything is written.
    private async Task<Result<IReadOnlyList<StoredDocument>>> ScanAsync(
        string vesselId,
        bool merge,
        CancellationToken cancellationToken
    )
    {
        if (!merge)
        {
            return Result<IReadOnlyList<StoredDocument>>.Success(
                await documents!.QueryAsync(
                    vesselId,
                    new LogbookQuery(LogbookQueryKind.All),
                    cancellationToken
                )
            );
        }

        try
        {
            return Result<IReadOnlyList<StoredDocument>>.Success(
                await documents!.QueryAsync(
                    vesselId,
                    new LogbookQuery(LogbookQueryKind.All),
                    cancellationToken
                )
            );
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            return Error.Conflict(
                $"Merge stopped, nothing was changed: vessel {vesselId} could not be read ({exception.GetType().Name}), so the old record can't be shown to be unused."
            );
        }
    }

    // An email is matched on the server and never echoed; an object id may have
    // no person document left (a rerun after --retire-from).
    private static Result<Side> Resolve(
        string option,
        string text,
        IReadOnlyList<StoredDocument> people,
        bool mayBeGone
    )
    {
        if (text.Contains('@', StringComparison.Ordinal))
        {
            string? email = PersonNames.NormalizeEmail(text);
            if (email is null)
            {
                return Error.Validation(
                    $"{option} is not a plain email address or an object id."
                );
            }

            List<StoredDocument> matches = people
                .Where(person =>
                    PersonNames.NormalizeEmail((string?)person.Body["email"])
                    == email
                )
                .ToList();
            return matches.Count switch
            {
                0 => Error.NotFound(
                    $"{option}: no person has that email; people appear in the list after they sign in."
                ),
                1 => Describe(matches[0]),
                _ => Error.Conflict(
                    $"{option}: several people have that email; use the object id."
                ),
            };
        }

        if (!IdentityKey.TryParse(text, out IdentityKey? key))
        {
            return Error.Validation(
                $"{option} is not a plain email address or an object id."
            );
        }

        StoredDocument? found = people.FirstOrDefault(person =>
            string.Equals(
                (string?)person.Body["objectId"],
                key.Value,
                StringComparison.OrdinalIgnoreCase
            )
        );
        if (found is not null)
        {
            return Describe(found);
        }

        return mayBeGone
            ? new Side(key.Value, null, null, null)
            : Error.NotFound(
                $"{option}: no person has that object id; they appear in the list after they sign in."
            );
    }

    private static Side Describe(StoredDocument person) =>
        new(
            (
                (string?)person.Body["objectId"] ?? string.Empty
            ).ToLowerInvariant(),
            (string?)person.Body["displayName"],
            (string?)person.Body["email"],
            person
        );

    // References left once the plans are applied, plus what vessels outside the
    // run still hold: the person is portal-wide.
    private async Task<int> RemainingAsync(
        IReadOnlyList<Processed> processed,
        string fromId,
        CancellationToken cancellationToken
    )
    {
        int total = 0;
        foreach (Processed item in processed)
        {
            Dictionary<string, JsonObject> changed =
                item.Plan.Changes.ToDictionary(
                    change => change.DocumentId,
                    change => change.Body,
                    StringComparer.Ordinal
                );
            total += ReassignPersonRules.References(
                item.Stored.Select(document =>
                    changed.GetValueOrDefault(
                        (string?)document.Body["id"] ?? string.Empty
                    ) ?? document.Body
                ),
                fromId
            );
        }

        foreach (
            string? other in Vessels.All.Where(known =>
                processed.All(item => item.VesselId != known)
            )
        )
        {
            IReadOnlyList<StoredDocument> otherStored =
                await documents!.QueryAsync(
                    other,
                    new LogbookQuery(LogbookQueryKind.All),
                    cancellationToken
                );
            total += ReassignPersonRules.References(
                otherStored.Select(document => document.Body),
                fromId
            );
        }

        return total;
    }

    private async Task ReportAsync(
        ReassignPersonOptions options,
        Side from,
        Side to,
        Processed item,
        int remaining,
        bool includeAuthors
    )
    {
        ReassignPlan plan = item.Plan;
        TextWriter output = console.Out;
        await output.WriteLineAsync(
            options.Apply ? "Reassign summary" : "Dry run summary"
        );
        await output.WriteLineAsync($"  From: {Label(from)}");
        await output.WriteLineAsync($"  To:   {Label(to)}");
        await output.WriteLineAsync($"  Vessel: {item.VesselId}");
        foreach (
            string? key in new[] { "project.assignedTo", "task.assignedTo" }
        )
        {
            await output.WriteLineAsync(
                $"  {key}: {plan.Moved.GetValueOrDefault(key)}"
            );
        }

        List<string> authorKeys = new[] { "project", "task", "note" }
            .SelectMany(type =>
                new[] { $"{type}.createdBy", $"{type}.updatedBy" }
            )
            .ToList();
        if (includeAuthors)
        {
            await output.WriteLineAsync(
                "  Authorship moved (--include-authors or --merge); authorRole is kept as stored"
            );
            foreach (string? key in authorKeys)
            {
                await output.WriteLineAsync(
                    $"  {key}: {plan.Moved.GetValueOrDefault(key)}"
                );
            }
        }
        else
        {
            await output.WriteLineAsync(
                $"  Authorship left alone: {authorKeys.Sum(key => plan.LeftAlone.GetValueOrDefault(key))} stamp(s); add --include-authors to move them"
            );
            foreach (
                string? key in authorKeys.Where(key =>
                    plan.LeftAlone.GetValueOrDefault(key) > 0
                )
            )
            {
                await output.WriteLineAsync(
                    $"  {key}: {plan.LeftAlone[key]} left"
                );
            }
        }

        await output.WriteLineAsync(
            "  Updated times are not changed; one audit entry per document, field names only."
        );
        if (!options.RetireFrom && !options.Merge)
        {
            return;
        }

        string verdict =
            remaining > 0
                ? $"REFUSED: {remaining} reference(s) to the old person would remain"
            : from.Document is null
                ? "nothing to do, the old person document is already gone"
            : "the old person document would be deleted";
        await output.WriteLineAsync(
            $"  {(options.Merge ? "--merge" : "--retire-from")}: {verdict}"
        );
    }

    private static string Label(Side side) =>
        $"{side.DisplayName ?? "(no person document)"}, {side.Email ?? "(email unknown)"}, id {side.Id[..Math.Min(ShortIdLength, side.Id.Length)]}...";

    // One entry per document; a failed append throws and stops the run.
    private async Task<Result> WriteAsync(
        string vesselId,
        PlannedReassignment change,
        string etag,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        DocumentWrite replaced = await documents!.ReplaceAsync(
            vesselId,
            change.Body,
            etag,
            cancellationToken
        );
        if (replaced.Status != DocumentStatus.Ok)
        {
            return Error.Conflict(
                $"A {change.Type} changed or vanished during the run ({replaced.Status}); run it again."
            );
        }

        string action = change.Type switch
        {
            CosmosDocumentMapping.ProjectType => AuditActions.ProjectUpdate,
            CosmosDocumentMapping.TaskType => AuditActions.TaskUpdate,
            _ => AuditActions.NoteUpdate,
        };
        await auditLog.AppendAsync(
            new AuditEntry(
                now,
                ImportActor.Id,
                vesselId,
                action,
                change.Type,
                change.RecordId,
                change.Fields
            )
            {
                ParentId =
                    change.Type == CosmosDocumentMapping.ProjectType
                        ? null
                        : (string?)change.Body["projectId"],
            },
            cancellationToken
        );
        return Result.Success();
    }

    // Reads every vessel afresh, so a document written since the plan still
    // blocks the delete.
    private async Task<Result> RetireAsync(
        Side from,
        bool merge,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (from.Document is null)
        {
            await console.Out.WriteLineAsync(
                $"{(merge ? "Merge" : "Retire")}: the old person document is already gone."
            );
            if (merge)
            {
                await console.Out.WriteLineAsync(StaleSessionReminder);
            }

            return Result.Success();
        }

        int left = 0;
        foreach (string vesselId in Vessels.All)
        {
            Result<IReadOnlyList<StoredDocument>> scanned = await ScanAsync(
                vesselId,
                merge,
                cancellationToken
            );
            if (scanned.IsFailure)
            {
                return scanned.Error;
            }

            IReadOnlyList<StoredDocument> all = scanned.Value;
            left += ReassignPersonRules.References(
                all.Select(document => document.Body),
                from.Id
            );
        }

        if (left > 0)
        {
            return Error.Conflict(
                $"The old person was not {(merge ? "merged" : "retired")}: {left} reference(s) to them remain, so the record was left in place."
            );
        }

        // Re-check right before the delete; a person or list change since the
        // first check must still refuse.
        Result<IReadOnlyList<string>> blockers = await AlertBlockersAsync(
            from,
            cancellationToken
        );
        if (blockers.IsFailure)
        {
            return blockers.Error;
        }

        if (blockers.Value.Count > 0)
        {
            return Error.Conflict(
                $"The old person was not {(merge ? "merged" : "retired")}: the old person {string.Join(" and ", blockers.Value)} now, so the record was left in place."
            );
        }

        DocumentWrite deleted = await documents!.DeleteAsync(
            Vessels.Nasha,
            CosmosDocumentMapping.PersonDocumentId(from.Id),
            from.Document.ETag,
            cancellationToken
        );
        if (deleted.Status != DocumentStatus.Ok)
        {
            return Error.Conflict(
                $"The old person changed or vanished during the run ({deleted.Status}); run it again."
            );
        }

        await auditLog.AppendAsync(
            new AuditEntry(
                now,
                ImportActor.Id,
                Vessels.Nasha,
                merge ? AuditActions.PersonMerge : AuditActions.PersonRetire,
                "person",
                from.Id,
                ["document"]
            ),
            cancellationToken
        );
        await console.Out.WriteLineAsync(
            merge
                ? "Merged: the old person document was deleted."
                : "Retired: the old person document was deleted."
        );
        if (merge)
        {
            await console.Out.WriteLineAsync(StaleSessionReminder);
        }

        return Result.Success();
    }
}
