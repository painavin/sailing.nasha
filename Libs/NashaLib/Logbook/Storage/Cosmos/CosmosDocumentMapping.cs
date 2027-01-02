/*
 * Module Name
 *
 *      CosmosDocumentMapping.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/logbook/logbook.md section 4
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      How projects, tasks and notes are stored in the `logbook` container: the
 *      record's own JSON, flat, with an envelope of `id` (unique within the
 *      vessel's partition), `type` and the record's id under its own name. A
 *      project being deleted also carries `deleting` and the If-Match that
 *      authorised it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using NashaLib.Common;
using NashaLib.People;

namespace NashaLib.Logbook;

internal static class CosmosDocumentMapping
{
    public const string ProjectType = "project";

    public const string TaskType = "task";

    public const string NoteType = "note";

    public const string PersonType = "person";

    public const string IdProperty = "id";

    public const string VesselIdProperty = "vesselId";

    public const string TypeProperty = "type";

    public const string DeletingProperty = "deleting";

    public const string DeleteIfMatchProperty = "deleteIfMatch";

    // Separates the parts of a document id, so no record id may contain it.
    private const char Separator = ':';

    // Cosmos refuses the first four in an id; the last is our separator.
    // IsValidId also refuses spaces and control characters.
    private static readonly char[] _forbiddenIdCharacters =
    [
        '/',
        '\\',
        '?',
        '#',
        Separator,
    ];

    public const int MaxIdLength = 100;

    public static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id)
        && id.Length <= MaxIdLength
        && id.IndexOfAny(_forbiddenIdCharacters) < 0
        && !id.Any(character =>
            char.IsControl(character) || char.IsWhiteSpace(character)
        );

    // Tasks and notes are keyed by their project too, as the in-memory store
    // is, so ids only need be unique per project.
    public static string ProjectDocumentId(string projectId) =>
        $"{ProjectType}{Separator}{projectId}";

    public static string TaskDocumentId(string projectId, string taskId) =>
        $"{TaskType}{Separator}{projectId}{Separator}{taskId}";

    public static string NoteDocumentId(string projectId, string noteId) =>
        $"{NoteType}{Separator}{projectId}{Separator}{noteId}";

    // People are portal-wide, so they sit in the Nasha vessel's partition, with
    // no project.
    public static string PersonDocumentId(string objectId) =>
        $"{PersonType}{Separator}{objectId}";

    public static JsonObject ToDocument(PersonRecord person)
    {
        ArgumentNullException.ThrowIfNull(person);
        JsonObject document = Envelope(
            PersonDocumentId(person.Id),
            PersonType,
            "objectId",
            person.Id,
            person
        );

        // The container's partition key is /vesselId; a document without it is
        // refused (400) on create.
        document[VesselIdProperty] = Vessels.Nasha;
        return document;
    }

    public static PersonRecord ToPerson(JsonObject document) =>
        FromDocument<PersonRecord>(document, PersonType, "objectId");

    public static JsonObject ToDocument(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Envelope(
            ProjectDocumentId(project.Id),
            ProjectType,
            "projectId",
            project.Id,
            project
        );
    }

    public static JsonObject ToDocument(ProjectTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return Envelope(
            TaskDocumentId(task.ProjectId, task.Id),
            TaskType,
            "taskId",
            task.Id,
            task
        );
    }

    public static JsonObject ToDocument(ProjectNote note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return Envelope(
            NoteDocumentId(note.ProjectId, note.Id),
            NoteType,
            "noteId",
            note.Id,
            note
        );
    }

    public static Project ToProject(JsonObject document) =>
        FromDocument<Project>(document, ProjectType, "projectId");

    public static ProjectTask ToTask(JsonObject document) =>
        FromDocument<ProjectTask>(document, TaskType, "taskId");

    public static ProjectNote ToNote(JsonObject document) =>
        FromDocument<ProjectNote>(document, NoteType, "noteId");

    // From the ProjectRows projection (not a whole document).
    public static ProjectRow ToProjectRow(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new ProjectRow(
            Text(row, "projectId"),
            Enum.Parse<ProjectStatus>(Text(row, "status")),
            Enum.Parse<ProjectPriority>(Text(row, "priority")),
            Instant(row, "updatedAt")
                ?? throw new InvalidDataException(
                    "A logbook row has no 'updatedAt'."
                ),
            Instant(row, "completedDate")
        );
    }

    public static string ProjectIdOf(JsonObject row) => Text(row, "projectId");

    // A filter sees one kind (no kind stored: Project) and, if it names one,
    // one series; no filter sees everything. The in-memory queries of the
    // SQLite store and the test fake use it, as Cosmos's text does.
    public static bool MatchesKindAndSeries(
        JsonObject body,
        ProjectFilter? filter
    )
    {
        ArgumentNullException.ThrowIfNull(body);

        if (filter is null)
        {
            return true;
        }

        ProjectKind kind =
            body["kind"] is JsonValue value
            && value.TryGetValue(out string? name)
            && Enum.TryParse(name, out ProjectKind parsed)
                ? parsed
                : ProjectKind.Project;
        return kind == filter.Kind
            && (
                filter.SeriesId is null
                || (string?)body["maintenance"]?["seriesId"] == filter.SeriesId
            )
            && (
                filter.MeterId is null
                || (string?)body["maintenance"]?["meterId"] == filter.MeterId
            );
    }

    // From the NoteTallies projection: the attachments' kind and money flag are
    // all it needs.
    public static IReadOnlyList<NoteAttachment> AttachmentsOf(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return row["attachments"] is JsonArray attachments
            ?
            [
                .. attachments.Select(attachment =>
                    Deserialize<NoteAttachment>(
                        attachment,
                        $"a note of projectId {Text(row, "projectId")}"
                    )
                    ?? throw new InvalidDataException(
                        "A note's attachment is empty."
                    )
                ),
            ]
            : [];
    }

    // From the NoteTallies projection; notes written before logbook section 5
    // have no cost. From the NoteSearchRows projection; a note with no text has
    // "" here.
    public static string NoteTextOf(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return
            row["text"] is JsonValue text
            && text.TryGetValue<string>(out string? value)
            ? value
            : string.Empty;
    }

    // From the NoteCosts projection; text in the field throws, naming it.
    public static DateTimeOffset RecordedAtOf(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return StoredInstant.ReadField(
            row["recordedAt"],
            ProjectIdOf(row),
            "recordedAt"
        )
            ?? throw new InvalidDataException(
                $"A note of projectId {ProjectIdOf(row)} has no recordedAt."
            );
    }

    // From the NoteCosts projection; null when the cost counts on recordedAt.
    public static DateTimeOffset? SpentOnOf(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return StoredInstant.ReadField(
            row["spentOn"],
            ProjectIdOf(row),
            "spentOn"
        );
    }

    public static decimal? CostOf(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return
            row["cost"] is JsonValue cost
            && cost.TryGetValue<decimal>(out decimal value)
            ? value
            : null;
    }

    private static string Text(JsonObject row, string name) =>
        row[name] is JsonValue value
        && value.TryGetValue<string>(out string? text)
            ? text
            : throw new InvalidDataException($"A logbook row has no '{name}'.");

    // Epoch milliseconds only; absent or null is null, text throws naming the
    // project and field.
    private static DateTimeOffset? Instant(JsonObject row, string name) =>
        StoredInstant.ReadField(
            row[name],
            $"projectId {Text(row, "projectId")}",
            name
        );

    public static bool IsDeleting(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document[DeletingProperty] is JsonValue deleting
            && deleting.TryGetValue<bool>(out bool value)
            && value;
    }

    public static string? DeleteAuthorisedBy(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return
            document[DeleteIfMatchProperty] is JsonValue ifMatch
            && ifMatch.TryGetValue<string>(out string? value)
            ? value
            : null;
    }

    // The stored project, marked: reads answer 404 from here on, and only the
    // If-Match that started it counts as its delete.
    public static JsonObject MarkDeleting(JsonObject stored, string ifMatch)
    {
        ArgumentNullException.ThrowIfNull(stored);
        JsonObject marked = new();
        foreach (
            (string? name, JsonNode? value) in stored.Where(property =>
                !IsSystemProperty(property.Key)
            )
        )
        {
            marked[name] = value?.DeepClone();
        }

        marked[DeletingProperty] = true;
        marked[DeleteIfMatchProperty] = ifMatch;
        return marked;
    }

    private static JsonObject Envelope<T>(
        string documentId,
        string type,
        string recordIdName,
        string recordId,
        T record
    )
    {
        JsonObject body = JsonSerializer
            .SerializeToNode(record, StorageJson.Options)
            ?.AsObject()
            ?? throw new InvalidOperationException(
                $"{typeof(T).Name} serialised to nothing."
            );
        body.Remove(IdProperty);

        JsonObject document = new()
        {
            [IdProperty] = documentId,
            [TypeProperty] = type,
            [recordIdName] = recordId,
        };
        foreach ((string? name, JsonNode? value) in body.ToList())
        {
            // A record field named like the envelope would be overwritten or
            // misread: a bug, so stop.
            if (
                document.ContainsKey(name)
                || name is DeletingProperty or DeleteIfMatchProperty
                || IsSystemProperty(name)
            )
            {
                throw new InvalidOperationException(
                    $"{typeof(T).Name}.{name} collides with the logbook document envelope."
                );
            }

            body.Remove(name);
            document[name] = value;
        }

        return document;
    }

    // A date the converter refused is reported with the document it is in;
    // never swallowed.
    private static T? Deserialize<T>(JsonNode? node, string where)
    {
        try
        {
            return node.Deserialize<T>(StorageJson.Options);
        }
        catch (JsonException refused)
        {
            throw new InvalidDataException(
                $"In {where} at {refused.Path}: {refused.Message}",
                refused
            );
        }
    }

    private static T FromDocument<T>(
        JsonObject document,
        string expectedType,
        string recordIdName
    )
    {
        ArgumentNullException.ThrowIfNull(document);

        string? type =
            document[TypeProperty] is JsonValue typeValue
            && typeValue.TryGetValue<string>(out string? text)
                ? text
                : null;
        if (type != expectedType)
        {
            throw new InvalidDataException(
                $"Logbook document {document[IdProperty]} is a '{type}', not a '{expectedType}'."
            );
        }

        JsonObject body = new();
        foreach ((string? name, JsonNode? value) in document)
        {
            if (
                name
                    is IdProperty
                        or TypeProperty
                        or DeletingProperty
                        or DeleteIfMatchProperty
                || IsSystemProperty(name)
            )
            {
                continue;
            }

            body[name == recordIdName ? IdProperty : name] = value?.DeepClone();
        }

        return Deserialize<T>(body, $"document {document[IdProperty]}")
            ?? throw new InvalidDataException(
                $"Logbook document {document[IdProperty]} is empty."
            );
    }

    // Cosmos's own properties (_rid, _self, _etag, _attachments, _ts).
    private static bool IsSystemProperty(string name) => name.StartsWith('_');
}
