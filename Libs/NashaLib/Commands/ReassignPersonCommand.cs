/*
 * Module Name
 *
 *      ReassignPersonCommand.cs
 *
 * Abstract
 *
 *      "NashaApp logbook reassign-person" (decision #62): moves one sign-in identity's work to another (same human, two accounts).
 *      assignedTo always moves; authorship stamps only with --include-authors; --retire-from then deletes the old person document.
 *      A dry run unless --apply; safe to run twice. Output is counts, masked emails and short id prefixes only.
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

using NashaLib.Directory;
using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;
using NashaLib.Storage.Cosmos;
using NashaLib.Users;

namespace NashaLib.Commands;

public sealed class ReassignPersonOptions(string from, string to)
{
    public string From { get; } = from;

    public string To { get; } = to;

    public bool IncludeAuthors { get; set; }

    public bool RetireFrom { get; set; }

    public bool Apply { get; set; }

    public string VesselId { get; set; } = Vessels.Nasha;
}

// Works on the raw documents, like migrate-statuses: only the named fields are touched, never an updated time.
internal sealed class ReassignPersonCommand(
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider timeProvider,
    ILogbookDocuments? documents = null)
{
    public const string VerbName = "reassign-person";

    private const int ShortIdLength = 8;

    private sealed record Side(string Id, string? DisplayName, string? MaskedEmail, StoredDocument? Document);

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        var from = new Option<string>("--from") { Description = "The old identity: email or object id.", Required = true };
        var to = new Option<string>("--to") { Description = "The identity that takes over: email or object id.", Required = true };
        var includeAuthors = new Option<bool>("--include-authors") { Description = "Also move who wrote notes and who created or edited records." };
        var retire = new Option<bool>("--retire-from") { Description = "Then delete the old person from the people list (refused while anything still points at them)." };
        var apply = new Option<bool>("--apply") { Description = "Write to the logbook. Without it nothing is written." };
        var vessel = new Option<string>("--vessel") { Description = "The vessel id.", DefaultValueFactory = _ => Vessels.Nasha };
        var verb = new Command(VerbName, "Move one person's projects and tasks to another sign-in (dry run unless --apply).")
        {
            from,
            to,
            includeAuthors,
            retire,
            apply,
            vessel,
        };
        cli.SetVerbAction<ReassignPersonCommand>(
            verb,
            (command, parseResult, cancellationToken) => command.RunAsync(
                new ReassignPersonOptions(parseResult.GetValue(from) ?? string.Empty, parseResult.GetValue(to) ?? string.Empty)
                {
                    IncludeAuthors = parseResult.GetValue(includeAuthors),
                    RetireFrom = parseResult.GetValue(retire),
                    Apply = parseResult.GetValue(apply),
                    VesselId = parseResult.GetValue(vessel) ?? Vessels.Nasha,
                },
                cancellationToken),
            writes: parseResult => parseResult.GetValue(apply));
        return verb;
    }

    public async Task<Result> RunAsync(ReassignPersonOptions options, CancellationToken cancellationToken)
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

        // People are portal-wide and live in the Nasha partition (decision #43).
        var people = await documents.QueryAsync(Vessels.Nasha, new LogbookQuery(LogbookQueryKind.People), cancellationToken);
        var from = Resolve("--from", options.From, people, mayBeGone: true);
        var to = Resolve("--to", options.To, people, mayBeGone: false);
        if (from.IsFailure)
        {
            return from.Error;
        }

        if (to.IsFailure)
        {
            return to.Error;
        }

        if (string.Equals(from.Value.Id, to.Value.Id, StringComparison.OrdinalIgnoreCase))
        {
            return Error.Validation("--from and --to are the same person; there is nothing to move.");
        }

        var stored = await documents.QueryAsync(options.VesselId, new LogbookQuery(LogbookQueryKind.All), cancellationToken);
        var plan = ReassignPersonRules.Plan([.. stored.Select(document => document.Body)], from.Value.Id, to.Value.Id, options.IncludeAuthors);
        var remaining = options.RetireFrom ? await RemainingAsync(options.VesselId, plan, stored, from.Value.Id, cancellationToken) : 0;

        await ReportAsync(options, from.Value, to.Value, plan, remaining);
        if (options.RetireFrom && remaining > 0 && options.Apply)
        {
            return Error.Validation($"Nothing was changed: {remaining} reference(s) to the old person would remain, so they can't be retired. Add --include-authors or check the other vessel.");
        }

        if (!options.Apply)
        {
            await console.Out.WriteLineAsync("Dry run: nothing was written. Add --apply to write.");
            return Result.Success();
        }

        var now = timeProvider.GetUtcNow();
        var etags = stored.ToDictionary(document => (string?)document.Body["id"] ?? string.Empty, document => document.ETag, StringComparer.Ordinal);
        foreach (var change in plan.Changes)
        {
            var written = await WriteAsync(options.VesselId, change, etags[change.DocumentId], now, cancellationToken);
            if (written.IsFailure)
            {
                return written;
            }
        }

        await console.Out.WriteLineAsync($"Applied: {plan.Changes.Count} document(s) changed.");
        return options.RetireFrom ? await RetireAsync(from.Value, now, cancellationToken) : Result.Success();
    }

    // An email is matched on the server and never echoed; an object id may have no person document left (a rerun after --retire-from).
    private static Result<Side> Resolve(string option, string text, IReadOnlyList<StoredDocument> people, bool mayBeGone)
    {
        if (text.Contains('@', StringComparison.Ordinal))
        {
            var email = PersonNames.NormalizeEmail(text);
            if (email is null)
            {
                return Error.Validation($"{option} is not a plain email address or an object id.");
            }

            var matches = people.Where(person => PersonNames.NormalizeEmail((string?)person.Body["email"]) == email).ToList();
            return matches.Count switch
            {
                0 => Error.NotFound($"{option}: no person has that email; people appear in the list after they sign in."),
                1 => Describe(matches[0]),
                _ => Error.Conflict($"{option}: several people have that email; use the object id."),
            };
        }

        if (!IdentityKey.TryParse(text, out var key))
        {
            return Error.Validation($"{option} is not a plain email address or an object id.");
        }

        var found = people.FirstOrDefault(person => string.Equals((string?)person.Body["objectId"], key.Value, StringComparison.OrdinalIgnoreCase));
        if (found is not null)
        {
            return Describe(found);
        }

        return mayBeGone
            ? new Side(key.Value, null, null, null)
            : Error.NotFound($"{option}: no person has that object id; they appear in the list after they sign in.");
    }

    private static Side Describe(StoredDocument person) => new(
        ((string?)person.Body["objectId"] ?? string.Empty).ToLowerInvariant(),
        (string?)person.Body["displayName"],
        UserRules.MaskEmail((string?)person.Body["email"]),
        person);

    // References left once the plan is applied here, plus what the other vessels still hold: the person is portal-wide.
    private async Task<int> RemainingAsync(string vesselId, ReassignPlan plan, IReadOnlyList<StoredDocument> stored, string fromId, CancellationToken cancellationToken)
    {
        var changed = plan.Changes.ToDictionary(change => change.DocumentId, change => change.Body, StringComparer.Ordinal);
        var here = stored.Select(document => changed.GetValueOrDefault((string?)document.Body["id"] ?? string.Empty) ?? document.Body);
        var total = ReassignPersonRules.References(here, fromId);
        foreach (var other in Vessels.All.Where(known => known != vesselId))
        {
            var otherStored = await documents!.QueryAsync(other, new LogbookQuery(LogbookQueryKind.All), cancellationToken);
            total += ReassignPersonRules.References(otherStored.Select(document => document.Body), fromId);
        }

        return total;
    }

    private async Task ReportAsync(ReassignPersonOptions options, Side from, Side to, ReassignPlan plan, int remaining)
    {
        var output = console.Out;
        await output.WriteLineAsync(options.Apply ? "Reassign summary" : "Dry run summary");
        await output.WriteLineAsync($"  From: {Label(from)}");
        await output.WriteLineAsync($"  To:   {Label(to)}");
        await output.WriteLineAsync($"  Vessel: {options.VesselId}");
        foreach (var key in new[] { "project.assignedTo", "task.assignedTo" })
        {
            await output.WriteLineAsync($"  {key}: {plan.Moved.GetValueOrDefault(key)}");
        }

        var authorKeys = new[] { "project", "task", "note" }.SelectMany(type => new[] { $"{type}.createdBy", $"{type}.updatedBy" }).ToList();
        if (options.IncludeAuthors)
        {
            await output.WriteLineAsync("  Authorship moved (--include-authors); authorRole is kept as stored");
            foreach (var key in authorKeys)
            {
                await output.WriteLineAsync($"  {key}: {plan.Moved.GetValueOrDefault(key)}");
            }
        }
        else
        {
            await output.WriteLineAsync($"  Authorship left alone: {authorKeys.Sum(key => plan.LeftAlone.GetValueOrDefault(key))} stamp(s); add --include-authors to move them");
            foreach (var key in authorKeys.Where(key => plan.LeftAlone.GetValueOrDefault(key) > 0))
            {
                await output.WriteLineAsync($"  {key}: {plan.LeftAlone[key]} left");
            }
        }

        await output.WriteLineAsync("  Updated times are not changed; one audit entry per document, field names only.");
        if (!options.RetireFrom)
        {
            return;
        }

        var verdict = remaining > 0
            ? $"REFUSED: {remaining} reference(s) to the old person would remain"
            : from.Document is null ? "nothing to do, the old person document is already gone" : "the old person document would be deleted";
        await output.WriteLineAsync($"  --retire-from: {verdict}");
    }

    private static string Label(Side side) =>
        $"{side.DisplayName ?? "(no person document)"}, {side.MaskedEmail ?? "(email unknown)"}, id {side.Id[..Math.Min(ShortIdLength, side.Id.Length)]}...";

    // X4: one entry per document; a failed append throws and stops the run.
    private async Task<Result> WriteAsync(string vesselId, PlannedReassignment change, string etag, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var replaced = await documents!.ReplaceAsync(vesselId, change.Body, etag, cancellationToken);
        if (replaced.Status != DocumentStatus.Ok)
        {
            return Error.Conflict($"A {change.Type} changed or vanished during the run ({replaced.Status}); run it again.");
        }

        var action = change.Type switch
        {
            CosmosDocumentMapping.ProjectType => AuditActions.ProjectUpdate,
            CosmosDocumentMapping.TaskType => AuditActions.TaskUpdate,
            _ => AuditActions.NoteUpdate,
        };
        await auditLog.AppendAsync(new AuditEntry(now, ImportActor.Id, vesselId, action, change.Type, change.RecordId, change.Fields), cancellationToken);
        return Result.Success();
    }

    // Reads every vessel afresh, so a document written since the plan still blocks the delete.
    private async Task<Result> RetireAsync(Side from, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (from.Document is null)
        {
            await console.Out.WriteLineAsync("Retire: the old person document is already gone.");
            return Result.Success();
        }

        var left = 0;
        foreach (var vesselId in Vessels.All)
        {
            var all = await documents!.QueryAsync(vesselId, new LogbookQuery(LogbookQueryKind.All), cancellationToken);
            left += ReassignPersonRules.References(all.Select(document => document.Body), from.Id);
        }

        if (left > 0)
        {
            return Error.Conflict($"The old person was not retired: {left} reference(s) to them remain.");
        }

        var deleted = await documents!.DeleteAsync(
            Vessels.Nasha, CosmosDocumentMapping.PersonDocumentId(from.Id), from.Document.ETag, cancellationToken);
        if (deleted.Status != DocumentStatus.Ok)
        {
            return Error.Conflict($"The old person changed or vanished during the run ({deleted.Status}); run it again.");
        }

        await auditLog.AppendAsync(
            new AuditEntry(now, ImportActor.Id, Vessels.Nasha, AuditActions.PersonRetire, "person", from.Id, ["document"]), cancellationToken);
        await console.Out.WriteLineAsync("Retired: the old person document was deleted.");
        return Result.Success();
    }
}
