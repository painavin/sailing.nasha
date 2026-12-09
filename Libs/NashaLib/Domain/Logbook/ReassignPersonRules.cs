/*
 * Module Name
 *
 *      ReassignPersonRules.cs
 *
 * Abstract
 *
 *      Pure rules behind "NashaApp logbook reassign-person" (decision #62): raw stored documents in, the rewritten documents and
 *      per-field counts out. Only assignedTo and, when asked, the stamp's createdBy/updatedBy change; updated times never do.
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

using NashaLib.Storage.Cosmos;

namespace NashaLib.Domain.Logbook;

// Fields are the audit field names; Body is the whole document with them rewritten.
public sealed record PlannedReassignment(string DocumentId, string Type, string RecordId, JsonObject Body, IReadOnlyList<string> Fields);

// Counts are keyed "{type}.{field}", for example "task.assignedTo" or "note.createdBy".
public sealed record ReassignPlan(
    IReadOnlyList<PlannedReassignment> Changes,
    IReadOnlyDictionary<string, int> Moved,
    IReadOnlyDictionary<string, int> LeftAlone);

public static class ReassignPersonRules
{
    public const string AssignedTo = "assignedTo";

    public const string CreatedBy = "createdBy";

    public const string UpdatedBy = "updatedBy";

    private static readonly string[] _stamped =
        [CosmosDocumentMapping.ProjectType, CosmosDocumentMapping.TaskType, CosmosDocumentMapping.NoteType];

    private static readonly string[] _assigned = [CosmosDocumentMapping.ProjectType, CosmosDocumentMapping.TaskType];

    public static ReassignPlan Plan(IReadOnlyList<JsonObject> documents, string fromId, string toId, bool includeAuthors)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var changes = new List<PlannedReassignment>();
        var moved = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var left = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var document in documents)
        {
            var type = Text(document, "type") ?? string.Empty;
            var body = (JsonObject)document.DeepClone();
            var fields = new List<string>();
            if (_assigned.Contains(type, StringComparer.Ordinal) && Is(Text(body, AssignedTo), fromId))
            {
                body[AssignedTo] = toId;
                fields.Add(AssignedTo);
                Count(moved, type, AssignedTo);
            }

            if (_stamped.Contains(type, StringComparer.Ordinal) && body["stamp"] is JsonObject stamp)
            {
                foreach (var field in new[] { CreatedBy, UpdatedBy }.Where(field => Is(Text(stamp, field), fromId)))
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
                var recordId = Text(document, type + "Id") ?? string.Empty;
                changes.Add(new PlannedReassignment(Text(document, "id") ?? string.Empty, type, recordId, body, fields));
            }
        }

        return new ReassignPlan(changes, moved, left);
    }

    // What still points at the person: assignments and stamps, so a retire can be refused while any remain.
    public static int References(IEnumerable<JsonObject> documents, string personId) =>
        documents.Sum(document =>
        {
            var type = Text(document, "type") ?? string.Empty;
            var assigned = _assigned.Contains(type, StringComparer.Ordinal) && Is(Text(document, AssignedTo), personId) ? 1 : 0;
            var stamp = _stamped.Contains(type, StringComparer.Ordinal) ? document["stamp"] as JsonObject : null;
            return assigned + new[] { CreatedBy, UpdatedBy }.Count(field => Is(Text(stamp, field), personId));
        });

    private static void Count(SortedDictionary<string, int> counts, string type, string field)
    {
        var key = $"{type}.{field}";
        counts[key] = counts.GetValueOrDefault(key) + 1;
    }

    private static bool Is(string? stored, string personId) => string.Equals(stored, personId, StringComparison.OrdinalIgnoreCase);

    private static string? Text(JsonObject? document, string name) =>
        document?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
