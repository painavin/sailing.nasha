/*
 * Module Name
 *
 *      VerifyRules.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/logbook/logbook.md section 4
 *
 * Abstract
 *
 *      The read-only consistency checks behind "NashaApp logbook verify": raw
 *      stored documents in, a report of counts and ids out. Reports ids and
 *      counts only, never an email, name or note text.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using NashaLib.Common;
using NashaLib.Inventory;

namespace NashaLib.Logbook;

// Problems count what is wrong; Notes carry informational counts that never
// fail the run.
public sealed record VerifyCheck(
    int Number,
    string Name,
    int Problems,
    IReadOnlyList<string> Examples,
    IReadOnlyList<string> Notes
);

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
        NashaLib.Tracking.LifetimeStats.DocumentType,
        RetiredPublicPassagesType,
        NashaLib.Tracking.Segment.DocumentType,
        NashaLib.Tracking.TrackingRun.DocumentType,
        // Written by the settings store (SettingDocuments) and the test alarm
        // (TestAlarmRecord); a Domain file cannot name those types.
        "setting",
        "test-alarm",
        "spare",
    ];

    // No longer written (computed at request time); an old stored one is
    // still a known type.
    private const string RetiredPublicPassagesType = "public-passages";

    private static readonly HashSet<string> _statuses = new(
        Enum.GetNames<ProjectStatus>(),
        StringComparer.Ordinal
    );

    // `otherPeople` are person ids held in another partition (people live in
    // the Nasha vessel's, people section 1).
    public static VerifyReport Verify(
        string vesselId,
        IReadOnlyList<JsonObject> documents,
        IReadOnlyCollection<string>? otherPeople = null
    )
    {
        ArgumentNullException.ThrowIfNull(documents);

        HashSet<string> people = new(otherPeople ?? [], StringComparer.Ordinal);
        people.UnionWith(
            Of(documents, CosmosDocumentMapping.PersonType)
                .Select(person => Text(person, "objectId") ?? string.Empty)
        );
        List<JsonObject> projects = Of(
                documents,
                CosmosDocumentMapping.ProjectType
            )
            .ToList();
        HashSet<string> projectIds = projects
            .Select(project => Text(project, "projectId") ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);

        return new VerifyReport([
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

    // 1: only the five current names; InProgress and Testing are the retired
    // ones migrate-statuses rewrites.
    private static VerifyCheck ProjectStatuses(List<JsonObject> projects)
    {
        List<JsonObject> bad = projects
            .Where(project =>
                Text(project, "status") is not { } status
                || !_statuses.Contains(status)
            )
            .ToList();
        int legacy = bad.Count(project =>
            Text(project, "status") is "InProgress" or "Testing"
        );
        return Check(
            1,
            "Project statuses",
            bad.Select(IdOf),
            legacy > 0
                ?
                [
                    $"{legacy} use a retired name; run logbook migrate-statuses.",
                ]
                : []
        );
    }

    // 2: partition key and a known type, so nothing is invisible to the typed
    // reads.
    private static VerifyCheck Envelopes(
        string vesselId,
        IReadOnlyList<JsonObject> documents
    )
    {
        IEnumerable<JsonObject> bad = documents.Where(document =>
            Text(document, "vesselId") != vesselId
            || !_knownTypes.Contains(
                Text(document, "type") ?? string.Empty,
                StringComparer.Ordinal
            )
        );
        IOrderedEnumerable<IGrouping<string, JsonObject>> counts = documents
            .GroupBy(
                document => Text(document, "type") ?? "(none)",
                StringComparer.Ordinal
            )
            .OrderBy(group => group.Key, StringComparer.Ordinal);
        return Check(
            2,
            "Vessel id and document type",
            bad.Select(IdOf),
            [
                $"Documents: {documents.Count} ({string.Join(", ", counts.Select(group => $"{group.Key} {group.Count()}"))})",
            ]
        );
    }

    // 3: owners must be known people; unowned projects and unassigned tasks are
    // only counted.
    private static VerifyCheck Assignees(
        IReadOnlyList<JsonObject> documents,
        List<JsonObject> projects,
        HashSet<string> people
    )
    {
        List<JsonObject> tasks = Of(documents, CosmosDocumentMapping.TaskType)
            .ToList();
        IEnumerable<JsonObject> bad = projects
            .Concat(tasks)
            .Where(item =>
                Text(item, "assignedTo") is { Length: > 0 } owner
                && !people.Contains(owner.ToLowerInvariant())
            );
        string[] notes = new[]
        {
            $"Projects with no owner: {projects.Count(project => string.IsNullOrEmpty(Text(project, "assignedTo")))}",
            $"Tasks with no assignee: {tasks.Count(task => string.IsNullOrEmpty(Text(task, "assignedTo")))}",
        };
        return Check(
            3,
            "Owners and assignees resolve to a person",
            bad.Select(IdOf),
            notes
        );
    }

    // 4: a child with no project can't be reached from the site.
    private static VerifyCheck Parents(
        IReadOnlyList<JsonObject> documents,
        HashSet<string> projectIds
    )
    {
        IEnumerable<JsonObject> children = Of(
                documents,
                CosmosDocumentMapping.TaskType
            )
            .Concat(Of(documents, CosmosDocumentMapping.NoteType));
        IEnumerable<JsonObject> orphans = children.Where(child =>
            Text(child, "projectId") is not { } parent
            || !projectIds.Contains(parent)
        );
        return Check(
            4,
            "Every task and note has its project",
            orphans.Select(IdOf),
            []
        );
    }

    // 5: the legacy actualCost is gone, and neither a budget nor a note cost
    // is negative.
    private static VerifyCheck Money(
        IReadOnlyList<JsonObject> documents,
        List<JsonObject> projects
    )
    {
        List<string> bad = new();
        foreach (JsonObject project in projects)
        {
            JsonObject? money = project["money"] as JsonObject;
            bool budgetSet = money?["budget"] is not null;
            decimal? budget = Number(money, "budget");
            if (
                money?.ContainsKey("actualCost") == true
                || budget < 0
                || (budgetSet && budget is null)
            )
            {
                bad.Add(IdOf(project));
            }
        }

        foreach (
            JsonObject? note in Of(documents, CosmosDocumentMapping.NoteType)
                .Where(note => note["cost"] is not null)
        )
        {
            decimal? cost = Number(note, "cost");
            if (
                cost is null
                || cost < 0
                || cost > LogbookLimits.MaxNoteCost
                || decimal.Round(cost.Value, 2) != cost
            )
            {
                bad.Add(IdOf(note));
            }
        }

        // A spent-on date needs a cost, is from 1900 and is no later than a
        // day past the note's last write (the bound it was checked against).
        foreach (
            JsonObject note in Of(documents, CosmosDocumentMapping.NoteType)
                .Where(note => note["spentOn"] is not null)
        )
        {
            if (
                !StoredInstant.TryRead(
                    note["spentOn"],
                    out DateTimeOffset spent
                )
                || note["cost"] is null
                || spent < LogbookLimits.EarliestSpentOn
                || (
                    StoredInstant.TryRead(
                        (note["stamp"] as JsonObject)?["updatedAt"],
                        out DateTimeOffset written
                    )
                    && spent > written + LogbookLimits.SpentOnAllowance
                )
            )
            {
                bad.Add(IdOf(note));
            }
        }

        // A spare's price: a Tool's or Equipment's only, 0 to the limit, two decimals.
        foreach (
            JsonObject spare in Of(documents, "spare")
                .Where(spare => spare["paid"] is not null)
        )
        {
            decimal? paid = Number(spare, "paid");
            if (
                Text(spare, "kind")
                    is not (
                        nameof(SpareKind.Tool)
                        or nameof(SpareKind.Equipment)
                    )
                || paid is null
                || paid < 0
                || paid > SpareLimits.MaxPaid
                || decimal.Round(paid.Value, 2) != paid
            )
            {
                bad.Add(IdOf(spare));
            }
        }

        return Check(5, "Money: no legacy cost, costs not negative", bad, []);
    }

    // 6: ids are unique in the partition, match their record id, and imported
    // ones are 32-character hashes.
    private static VerifyCheck Identifiers(IReadOnlyList<JsonObject> documents)
    {
        IEnumerable<string> duplicates = documents
            .GroupBy(IdOf, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key);
        IEnumerable<string> mismatched = documents
            .Where(document => !IdMatchesRecord(document))
            .Select(IdOf);
        IEnumerable<string> badImports = documents
            .Where(IsImported)
            .Where(document => !IsHashedId(document))
            .Select(IdOf);
        return Check(
            6,
            "Unique ids, imported ids deterministic",
            duplicates
                .Concat(mismatched)
                .Concat(badImports)
                .Distinct(StringComparer.Ordinal),
            []
        );
    }

    // 7: every date is epoch milliseconds (old ISO text is a problem,
    // time-and-dates section 1), created not after updated, and a count of
    // Complete projects with no date (informational, logbook section 4).
    private static VerifyCheck Dates(IReadOnlyList<JsonObject> documents)
    {
        List<string> bad = new();
        int undated = 0;
        int leftoverIso = 0;
        foreach (JsonObject document in documents)
        {
            JsonObject? stamp = document["stamp"] as JsonObject;
            bool hasIso = HoldsIsoText(document);
            if (hasIso)
            {
                leftoverIso++;
            }

            bool unparsable = _dateFields.Any(name =>
                !IsUtcDate(
                    name is "createdAt" or "updatedAt"
                        ? stamp?[name]
                        : document[name]
                )
            );
            bool outOfOrder =
                StoredInstant.TryRead(
                    stamp?["createdAt"],
                    out DateTimeOffset created
                )
                && StoredInstant.TryRead(
                    stamp?["updatedAt"],
                    out DateTimeOffset updated
                )
                && created > updated;
            if (
                Text(document, "type") == CosmosDocumentMapping.ProjectType
                && Text(document, "status") == nameof(ProjectStatus.Complete)
                && (
                    document["completedDate"] is null
                    || Text(document, "completedDate") == string.Empty
                )
            )
            {
                undated++;
            }

            if (hasIso || unparsable || outOfOrder)
            {
                bad.Add(IdOf(document));
            }
        }

        // The app reads a missing completion date as the last update
        // (CompletedAt), so this is only a count.
        List<string> notes = new();
        if (leftoverIso > 0)
        {
            notes.Add(
                $"{leftoverIso} document(s) still hold old ISO date text, which the app refuses to read: rewrite or re-import them"
            );
        }

        if (undated > 0)
        {
            notes.Add(
                $"[INFO] Complete projects with no completed date: {undated} (the app uses the last update)"
            );
        }

        return Check(
            7,
            "Timestamps are UTC, created not after updated",
            bad,
            notes
        );
    }

    // Identifiers and free text, never dates, even if a value happens to look
    // like one.
    private static readonly HashSet<string> _textFields = new(
        StringComparer.Ordinal
    )
    {
        "id",
        "projectId",
        "taskId",
        "noteId",
        "vesselId",
        "objectId",
        "assignedTo",
        "createdBy",
        "updatedBy",
        "type",
        "_etag",
        "text",
        "title",
        "name",
        "displayName",
        "email",
        "description",
        "fileName",
        "blobName",
        "contentType",
        "url",
        "label",
        "reason",
    };

    // Old fixed-width ISO text at any depth, so a date inside an attachment
    // counts.
    private static bool HoldsIsoText(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject properties:
                foreach ((string name, JsonNode? value) in properties)
                {
                    if (!_textFields.Contains(name) && HoldsIsoText(value))
                    {
                        return true;
                    }
                }

                return false;
            case JsonArray items:
                return items.Any(HoldsIsoText);
            case JsonValue text:
                return text.TryGetValue<string>(out string? iso)
                    && StoredInstant.IsStoredIso(iso);
            default:
                return false;
        }
    }

    // 8: the email is only tested for presence and never reported.
    private static VerifyCheck People(IReadOnlyList<JsonObject> documents)
    {
        IEnumerable<JsonObject> bad = Of(
                documents,
                CosmosDocumentMapping.PersonType
            )
            .Where(person =>
                string.IsNullOrEmpty(Text(person, "vesselId"))
                || string.IsNullOrEmpty(Text(person, "objectId"))
                || IdOf(person)
                    != CosmosDocumentMapping.PersonDocumentId(
                        Text(person, "objectId") ?? string.Empty
                    )
                || string.IsNullOrEmpty(Text(person, "email"))
            );
        return Check(
            8,
            "People have a vessel id, object id and email",
            bad.Select(IdOf),
            []
        );
    }

    private static VerifyCheck Check(
        int number,
        string name,
        IEnumerable<string> ids,
        IEnumerable<string> notes
    )
    {
        List<string> all = ids.ToList();
        return new VerifyCheck(
            number,
            name,
            all.Count,
            [.. all.Take(MaxExamples)],
            [.. notes]
        );
    }

    private static bool IdMatchesRecord(JsonObject document)
    {
        string projectId = Text(document, "projectId") ?? string.Empty;
        return Text(document, "type") switch
        {
            CosmosDocumentMapping.ProjectType => IdOf(document)
                == CosmosDocumentMapping.ProjectDocumentId(projectId),
            CosmosDocumentMapping.TaskType => IdOf(document)
                == CosmosDocumentMapping.TaskDocumentId(
                    projectId,
                    Text(document, "taskId") ?? string.Empty
                ),
            CosmosDocumentMapping.NoteType => IdOf(document)
                == CosmosDocumentMapping.NoteDocumentId(
                    projectId,
                    Text(document, "noteId") ?? string.Empty
                ),
            _ => true,
        };
    }

    private static bool IsImported(JsonObject document) =>
        Text(document["stamp"] as JsonObject, "createdBy") == ImportActor.Id
        && Text(document, "type")
            is CosmosDocumentMapping.ProjectType
                or CosmosDocumentMapping.NoteType;

    private static bool IsHashedId(JsonObject document)
    {
        string recordId = Text(
            document,
            Text(document, "type") == CosmosDocumentMapping.ProjectType
                ? "projectId"
                : "noteId"
        ) ?? string.Empty;
        return recordId.Length == 32 && recordId.All(char.IsAsciiHexDigitLower);
    }

    private static readonly string[] _dateFields =
    [
        "recordedAt",
        "startDate",
        "completedDate",
        "dueDate",
        "lastSeen",
        "createdAt",
        "updatedAt",
        "purchasedAt",
        "lastUsedAt",
        "spentOn",
    ];

    // A stored date is epoch milliseconds; absent is fine, any text (old ISO
    // included) is not.
    private static bool IsUtcDate(JsonNode? node) =>
        node is null || StoredInstant.TryRead(node, out _);

    private static IEnumerable<JsonObject> Of(
        IReadOnlyList<JsonObject> documents,
        string type
    ) => documents.Where(document => Text(document, "type") == type);

    private static string IdOf(JsonObject document) =>
        Text(document, "id") ?? "(no id)";

    private static string? Text(JsonObject? document, string name) =>
        document?[name] is JsonValue value
        && value.TryGetValue<string>(out string? text)
            ? text
            : null;

    private static decimal? Number(JsonObject? document, string name) =>
        document?[name] is JsonValue value
        && value.TryGetValue<decimal>(out decimal number)
            ? number
            : null;
}
