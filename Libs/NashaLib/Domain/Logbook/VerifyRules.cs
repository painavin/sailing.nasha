/*
 * Module Name
 *
 *      VerifyRules.cs
 *
 * Abstract
 *
 *      The read-only consistency checks behind "NashaApp logbook verify": raw stored documents in, a report of counts and ids out.
 *      Reports ids and counts only, never an email, name or note text.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

using NashaLib.Storage;
using NashaLib.Storage.Cosmos;

namespace NashaLib.Domain.Logbook;

// Problems count what is wrong; Notes carry informational counts that never fail the run.
public sealed record VerifyCheck(int Number, string Name, int Problems, IReadOnlyList<string> Examples, IReadOnlyList<string> Notes);

public sealed record VerifyReport(IReadOnlyList<VerifyCheck> Checks)
{
    public int Problems => Checks.Sum(check => check.Problems);
}

public static class VerifyRules
{
    public const int MaxExamples = 10;

    private static readonly string[] _knownTypes =
    [
        CosmosDocumentMapping.ProjectType,
        CosmosDocumentMapping.TaskType,
        CosmosDocumentMapping.NoteType,
        CosmosDocumentMapping.PersonType,
    ];

    private static readonly HashSet<string> _statuses = new(Enum.GetNames<ProjectStatus>(), StringComparer.Ordinal);

    // `otherPeople` are person ids held in another partition (people live in the Nasha vessel's, decision #43).
    public static VerifyReport Verify(string vesselId, IReadOnlyList<JsonObject> documents, IReadOnlyCollection<string>? otherPeople = null)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var people = new HashSet<string>(otherPeople ?? [], StringComparer.Ordinal);
        people.UnionWith(Of(documents, CosmosDocumentMapping.PersonType).Select(person => Text(person, "objectId") ?? string.Empty));
        var projects = Of(documents, CosmosDocumentMapping.ProjectType).ToList();
        var projectIds = projects.Select(project => Text(project, "projectId") ?? string.Empty).ToHashSet(StringComparer.Ordinal);

        return new VerifyReport(
        [
            ProjectStatuses(projects),
            Envelopes(vesselId, documents),
            Assignees(documents, projects, people),
            Parents(documents, projectIds),
            Money(documents, projects),
            Identifiers(documents),
            Dates(documents),
            People(documents),
        ]);
    }

    // 1: only the five current names; InProgress and Testing are the retired ones migrate-statuses rewrites (decision #54).
    private static VerifyCheck ProjectStatuses(List<JsonObject> projects)
    {
        var bad = projects.Where(project => Text(project, "status") is not { } status || !_statuses.Contains(status)).ToList();
        var legacy = bad.Count(project => Text(project, "status") is "InProgress" or "Testing");
        return Check(1, "Project statuses", bad.Select(IdOf), legacy > 0 ? [$"{legacy} use a retired name; run logbook migrate-statuses."] : []);
    }

    // 2: partition key and a known type, so nothing is invisible to the typed reads.
    private static VerifyCheck Envelopes(string vesselId, IReadOnlyList<JsonObject> documents)
    {
        var bad = documents.Where(document => Text(document, "vesselId") != vesselId || !_knownTypes.Contains(Text(document, "type") ?? string.Empty, StringComparer.Ordinal));
        var counts = documents.GroupBy(document => Text(document, "type") ?? "(none)", StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal);
        return Check(2, "Vessel id and document type", bad.Select(IdOf), [$"Documents: {documents.Count} ({string.Join(", ", counts.Select(group => $"{group.Key} {group.Count()}"))})"]);
    }

    // 3: owners must be known people; unowned projects and unassigned tasks are only counted.
    private static VerifyCheck Assignees(IReadOnlyList<JsonObject> documents, List<JsonObject> projects, HashSet<string> people)
    {
        var tasks = Of(documents, CosmosDocumentMapping.TaskType).ToList();
        var bad = projects.Concat(tasks).Where(item => Text(item, "assignedTo") is { Length: > 0 } owner && !people.Contains(owner.ToLowerInvariant()));
        var notes = new[]
        {
            $"Projects with no owner: {projects.Count(project => string.IsNullOrEmpty(Text(project, "assignedTo")))}",
            $"Tasks with no assignee: {tasks.Count(task => string.IsNullOrEmpty(Text(task, "assignedTo")))}",
        };
        return Check(3, "Owners and assignees resolve to a person", bad.Select(IdOf), notes);
    }

    // 4: a child with no project can't be reached from the site.
    private static VerifyCheck Parents(IReadOnlyList<JsonObject> documents, HashSet<string> projectIds)
    {
        var children = Of(documents, CosmosDocumentMapping.TaskType).Concat(Of(documents, CosmosDocumentMapping.NoteType));
        var orphans = children.Where(child => Text(child, "projectId") is not { } parent || !projectIds.Contains(parent));
        return Check(4, "Every task and note has its project", orphans.Select(IdOf), []);
    }

    // 5: the legacy actualCost is gone (decision #52); a budget or a note cost needs a currency, and neither is negative.
    private static VerifyCheck Money(IReadOnlyList<JsonObject> documents, List<JsonObject> projects)
    {
        var bad = new List<string>();
        var hasCurrency = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var project in projects)
        {
            var money = project["money"] as JsonObject;
            var currencySet = !string.IsNullOrEmpty(Text(money, "currency"));
            hasCurrency[Text(project, "projectId") ?? string.Empty] = currencySet;
            var budgetSet = money?["budget"] is not null;
            var budget = Number(money, "budget");
            if (money?.ContainsKey("actualCost") == true || (budgetSet && !currencySet) || budget < 0 || (budgetSet && budget is null))
            {
                bad.Add(IdOf(project));
            }
        }

        foreach (var note in Of(documents, CosmosDocumentMapping.NoteType).Where(note => note["cost"] is not null))
        {
            var cost = Number(note, "cost");
            var currencyKnown = Text(note, "projectId") is { } parent && hasCurrency.GetValueOrDefault(parent);
            if (cost is null || cost < 0 || !currencyKnown)
            {
                bad.Add(IdOf(note));
            }
        }

        return Check(5, "Money: no legacy cost, currency present, costs not negative", bad, []);
    }

    // 6: ids are unique in the partition, match their record id, and imported ones are 32-character hashes.
    private static VerifyCheck Identifiers(IReadOnlyList<JsonObject> documents)
    {
        var duplicates = documents.GroupBy(IdOf, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key);
        var mismatched = documents.Where(document => !IdMatchesRecord(document)).Select(IdOf);
        var badImports = documents.Where(IsImported).Where(document => !IsHashedId(document)).Select(IdOf);
        return Check(6, "Unique ids, imported ids deterministic", duplicates.Concat(mismatched).Concat(badImports).Distinct(StringComparer.Ordinal), []);
    }

    // 7: UTC timestamps that parse, created not after updated, and a count of Complete projects with no date (informational, decision #74).
    private static VerifyCheck Dates(IReadOnlyList<JsonObject> documents)
    {
        var bad = new List<string>();
        var undated = 0;
        foreach (var document in documents)
        {
            var stamp = document["stamp"] as JsonObject;
            var timestamps = new[]
            {
                Text(document, "recordedAt"), Text(document, "startDate"), Text(document, "completedDate"), Text(document, "dueDate"),
                Text(document, "lastSeen"), Text(stamp, "createdAt"), Text(stamp, "updatedAt"),
            };
            var unparsable = timestamps.Any(text => text is not null && !IsUtc(text));
            var outOfOrder = TryParse(Text(stamp, "createdAt"), out var created) && TryParse(Text(stamp, "updatedAt"), out var updated) && created > updated;
            if (Text(document, "type") == CosmosDocumentMapping.ProjectType
                && Text(document, "status") == nameof(ProjectStatus.Complete)
                && string.IsNullOrEmpty(Text(document, "completedDate")))
            {
                undated++;
            }

            if (unparsable || outOfOrder)
            {
                bad.Add(IdOf(document));
            }
        }

        // The app reads a missing completion date as the last update (CompletedAt), so this is only a count.
        return Check(7, "Timestamps are UTC, created not after updated", bad, undated > 0 ? [$"[INFO] Complete projects with no completed date: {undated} (the app uses the last update)"] : []);
    }

    // 8: the email is only tested for presence and never reported.
    private static VerifyCheck People(IReadOnlyList<JsonObject> documents)
    {
        var bad = Of(documents, CosmosDocumentMapping.PersonType).Where(person =>
            string.IsNullOrEmpty(Text(person, "vesselId"))
            || string.IsNullOrEmpty(Text(person, "objectId"))
            || IdOf(person) != CosmosDocumentMapping.PersonDocumentId(Text(person, "objectId") ?? string.Empty)
            || string.IsNullOrEmpty(Text(person, "email")));
        return Check(8, "People have a vessel id, object id and email", bad.Select(IdOf), []);
    }

    private static VerifyCheck Check(int number, string name, IEnumerable<string> ids, IEnumerable<string> notes)
    {
        var all = ids.ToList();
        return new VerifyCheck(number, name, all.Count, [.. all.Take(MaxExamples)], [.. notes]);
    }

    private static bool IdMatchesRecord(JsonObject document)
    {
        var projectId = Text(document, "projectId") ?? string.Empty;
        return Text(document, "type") switch
        {
            CosmosDocumentMapping.ProjectType => IdOf(document) == CosmosDocumentMapping.ProjectDocumentId(projectId),
            CosmosDocumentMapping.TaskType => IdOf(document) == CosmosDocumentMapping.TaskDocumentId(projectId, Text(document, "taskId") ?? string.Empty),
            CosmosDocumentMapping.NoteType => IdOf(document) == CosmosDocumentMapping.NoteDocumentId(projectId, Text(document, "noteId") ?? string.Empty),
            _ => true,
        };
    }

    private static bool IsImported(JsonObject document) =>
        Text(document["stamp"] as JsonObject, "createdBy") == ImportActor.Id
        && Text(document, "type") is CosmosDocumentMapping.ProjectType or CosmosDocumentMapping.NoteType;

    private static bool IsHashedId(JsonObject document)
    {
        var recordId = Text(document, Text(document, "type") == CosmosDocumentMapping.ProjectType ? "projectId" : "noteId") ?? string.Empty;
        return recordId.Length == 32 && recordId.All(char.IsAsciiHexDigitLower);
    }

    // The store writes yyyy-MM-ddTHH:mm:ss.fffffffZ; accept any ISO text that says it is UTC.
    private static bool IsUtc(string text) =>
        (text.EndsWith('Z') || text.EndsWith("+00:00", StringComparison.Ordinal)) && TryParse(text, out _);

    private static bool TryParse(string? text, out DateTimeOffset value)
    {
        value = default;
        return text is not null && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    private static IEnumerable<JsonObject> Of(IReadOnlyList<JsonObject> documents, string type) =>
        documents.Where(document => Text(document, "type") == type);

    private static string IdOf(JsonObject document) => Text(document, "id") ?? "(no id)";

    private static string? Text(JsonObject? document, string name) =>
        document?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static decimal? Number(JsonObject? document, string name) =>
        document?[name] is JsonValue value && value.TryGetValue<decimal>(out var number) ? number : null;
}
