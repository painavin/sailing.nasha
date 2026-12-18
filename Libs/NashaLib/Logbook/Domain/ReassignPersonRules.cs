/*
 * Module Name
 *
 *      ReassignPersonRules.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      Pure rules behind "NashaApp logbook reassign-person": raw stored
 *      documents in, the rewritten documents and per-field counts out. Only
 *      assignedTo and, when asked, the stamp's createdBy/updatedBy change;
 *      updated times never do.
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

namespace NashaLib.Logbook;

// Fields are the audit field names; Body is the whole document with them
// rewritten.
public sealed record PlannedReassignment(
    string DocumentId,
    string Type,
    string RecordId,
    JsonObject Body,
    IReadOnlyList<string> Fields
);

// Counts are keyed "{type}.{field}", for example "task.assignedTo" or
// "note.createdBy".
public sealed record ReassignPlan(
    IReadOnlyList<PlannedReassignment> Changes,
    IReadOnlyDictionary<string, int> Moved,
    IReadOnlyDictionary<string, int> LeftAlone
);

public static class ReassignPersonRules
{
    public const string AssignedTo = "assignedTo";

    public const string CreatedBy = "createdBy";

    public const string UpdatedBy = "updatedBy";

    private static readonly string[] _stamped =
    [
        CosmosDocumentMapping.ProjectType,
        CosmosDocumentMapping.TaskType,
        CosmosDocumentMapping.NoteType,
    ];

    private static readonly string[] _assigned =
    [
        CosmosDocumentMapping.ProjectType,
        CosmosDocumentMapping.TaskType,
    ];

    public static ReassignPlan Plan(
        IReadOnlyList<JsonObject> documents,
        string fromId,
        string toId,
        bool includeAuthors
    )
    {
        ArgumentNullException.ThrowIfNull(documents);

        List<PlannedReassignment> changes = new();
        SortedDictionary<string, int> moved = new(StringComparer.Ordinal);
        SortedDictionary<string, int> left = new(StringComparer.Ordinal);
        foreach (JsonObject document in documents)
        {
            string type = Text(document, "type") ?? string.Empty;
            JsonObject body = (JsonObject)document.DeepClone();
            List<string> fields = new();
            if (
                _assigned.Contains(type, StringComparer.Ordinal)
                && Is(Text(body, AssignedTo), fromId)
            )
            {
                body[AssignedTo] = toId;
                fields.Add(AssignedTo);
                Count(moved, type, AssignedTo);
            }

            if (
                _stamped.Contains(type, StringComparer.Ordinal)
                && body["stamp"] is JsonObject stamp
            )
            {
                foreach (
                    string? field in new[] { CreatedBy, UpdatedBy }.Where(
                        field => Is(Text(stamp, field), fromId)
                    )
                )
                {
                    if (includeAuthors)
                    {
                        stamp[field] = toId;
                        fields.Add(field);
                        Count(moved, type, field);
                    }
                    else
                    {
                        Count(left, type, field);
                    }
                }
            }

            if (fields.Count > 0)
            {
                string recordId = Text(document, type + "Id") ?? string.Empty;
                changes.Add(
                    new PlannedReassignment(
                        Text(document, "id") ?? string.Empty,
                        type,
                        recordId,
                        body,
                        fields
                    )
                );
            }
        }

        return new ReassignPlan(changes, moved, left);
    }

    // What still points at the person: assignments and stamps, so a retire can
    // be refused while any remain.
    public static int References(
        IEnumerable<JsonObject> documents,
        string personId
    ) =>
        documents.Sum(document =>
        {
            string type = Text(document, "type") ?? string.Empty;
            int assigned =
                _assigned.Contains(type, StringComparer.Ordinal)
                && Is(Text(document, AssignedTo), personId)
                    ? 1
                    : 0;
            JsonObject? stamp = _stamped.Contains(type, StringComparer.Ordinal)
                ? document["stamp"] as JsonObject
                : null;
            return assigned
                + new[] { CreatedBy, UpdatedBy }.Count(field =>
                    Is(Text(stamp, field), personId)
                );
        });

    private static void Count(
        SortedDictionary<string, int> counts,
        string type,
        string field
    )
    {
        string key = $"{type}.{field}";
        counts[key] = counts.GetValueOrDefault(key) + 1;
    }

    private static bool Is(string? stored, string personId) =>
        string.Equals(stored, personId, StringComparison.OrdinalIgnoreCase);

    private static string? Text(JsonObject? document, string name) =>
        document?[name] is JsonValue value
        && value.TryGetValue<string>(out string? text)
            ? text
            : null;
}
