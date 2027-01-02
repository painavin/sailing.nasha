/*
 * Module Name
 *
 *      PersonMapRules.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md sections 7.2 and 7.4
 *
 * Abstract
 *
 *      Applies a people map to documents: moves assignedTo and the authors to the new ids, with the reassign-person rules.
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
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaLib.Export;

public sealed class PersonMapRules
{
    private readonly IReadOnlyList<PersonMapEntry> _moves;

    public PersonMapRules(PersonMapFile map)
    {
        ArgumentNullException.ThrowIfNull(map);

        // An entry with no new id leaves that person's work on the old id.
        _moves =
        [
            .. map.Entries.Where(entry =>
                !string.IsNullOrEmpty(entry.NewId)
                && !string.Equals(
                    entry.NewId,
                    entry.OldId,
                    StringComparison.OrdinalIgnoreCase
                )
            ),
        ];
    }

    public bool IsEmpty => _moves.Count == 0;

    public IReadOnlyList<PersonMapEntry> Moves => _moves;

    // Problems that make the map unsafe to apply: an old id listed twice, a
    // new id that is itself moved away (a chain or a swap), or a new id that
    // is no person in the target or the archive.
    public static IReadOnlyList<string> Problems(
        PersonMapFile map,
        IReadOnlySet<string>? knownIds
    )
    {
        ArgumentNullException.ThrowIfNull(map);

        List<string> problems = [];
        PersonMapEntry[] moves =
        [
            .. map.Entries.Where(entry =>
                !string.IsNullOrEmpty(entry.NewId)
                && !string.Equals(
                    entry.NewId,
                    entry.OldId,
                    StringComparison.OrdinalIgnoreCase
                )
            ),
        ];
        foreach (
            IGrouping<string, PersonMapEntry> group in map
                .Entries.GroupBy(
                    entry => entry.OldId,
                    StringComparer.OrdinalIgnoreCase
                )
                .Where(group => group.Count() > 1)
        )
        {
            problems.Add($"{group.Key} is listed more than once.");
        }

        foreach (PersonMapEntry entry in moves)
        {
            if (
                moves.Any(other =>
                    string.Equals(
                        other.OldId,
                        entry.NewId,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
            )
            {
                problems.Add(
                    $"{entry.OldId} -> {entry.NewId}: {entry.NewId} is moved away too (a chain or a swap)."
                );
            }
            else if (knownIds is not null && !knownIds.Contains(entry.NewId!))
            {
                problems.Add(
                    $"{entry.OldId} -> {entry.NewId}: {entry.NewId} is no person in the target or the archive."
                );
            }
        }

        return problems;
    }

    public static async Task<Result<PersonMapFile>> ReadAsync(
        string path,
        string? archiveVesselId,
        CancellationToken cancellationToken
    )
    {
        if (!File.Exists(path))
        {
            return Error.NotFound($"The people map {path} does not exist.");
        }

        try
        {
            await using FileStream stream = File.OpenRead(path);
            PersonMapFile? map =
                await JsonSerializer.DeserializeAsync<PersonMapFile>(
                    stream,
                    ArchiveJson.Options,
                    cancellationToken
                );
            if (
                map is null
                || map.Format != PersonMapFormat.Format
                || map.Version != PersonMapFormat.Version
            )
            {
                return Error.Validation(
                    $"The people map must be a {PersonMapFormat.Format} file of version {PersonMapFormat.Version}."
                );
            }

            // reassign-people has no archive, so it passes no vessel.
            if (
                archiveVesselId is not null
                && !string.Equals(
                    map.ArchiveVesselId,
                    archiveVesselId,
                    StringComparison.Ordinal
                )
            )
            {
                return Error.Validation(
                    $"The people map is for the vessel \"{map.ArchiveVesselId}\", the archive is \"{archiveVesselId}\"."
                );
            }

            return Result.Success(map);
        }
        catch (JsonException exception)
        {
            return Error.Validation(
                $"The people map cannot be read: {exception.Message}"
            );
        }
    }

    // The new id for a person the map moves, else null.
    public string? NewIdOf(string oldId) =>
        _moves
            .FirstOrDefault(entry =>
                string.Equals(
                    entry.OldId,
                    oldId,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            ?.NewId;

    // Alert recipients are a list of person ids: moved ids replace old ones,
    // without duplicates. Null when nothing changed.
    public JsonArray? MapRecipients(JsonArray recipients)
    {
        ArgumentNullException.ThrowIfNull(recipients);

        List<string> ids = [];
        bool changed = false;
        foreach (JsonNode? item in recipients)
        {
            string id = item?.GetValue<string>() ?? string.Empty;
            string mapped = NewIdOf(id) ?? id;
            changed |= mapped != id;
            if (!ids.Contains(mapped, StringComparer.OrdinalIgnoreCase))
            {
                ids.Add(mapped);
            }
        }

        return changed ? [.. ids.Select(id => (JsonNode)id)] : null;
    }

    // The document with every moved person replaced; the same document when
    // nothing is. Updated times never change.
    public JsonObject Apply(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);

        JsonObject current = document;
        foreach (PersonMapEntry entry in _moves)
        {
            current = ApplyOne(current, entry);
        }

        return current;
    }

    // Per moved person, the documents that name them, counted by type. No
    // person record is counted: those are never rewritten.
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Count(
        IEnumerable<JsonObject> documents
    )
    {
        ArgumentNullException.ThrowIfNull(documents);

        Dictionary<string, SortedDictionary<string, int>> counts = new(
            StringComparer.OrdinalIgnoreCase
        );
        foreach (JsonObject document in documents)
        {
            string type = (string?)document["type"] ?? string.Empty;
            if (type == CosmosDocumentMapping.PersonType)
            {
                continue;
            }

            foreach (PersonMapEntry entry in _moves)
            {
                if (JsonNode.DeepEquals(document, ApplyOne(document, entry)))
                {
                    continue;
                }

                if (
                    !counts.TryGetValue(
                        entry.OldId,
                        out SortedDictionary<string, int>? byType
                    )
                )
                {
                    byType = new SortedDictionary<string, int>(
                        StringComparer.Ordinal
                    );
                    counts[entry.OldId] = byType;
                }

                byType[type] = byType.GetValueOrDefault(type) + 1;
            }
        }

        return counts.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyDictionary<string, int>)pair.Value,
            StringComparer.OrdinalIgnoreCase
        );
    }

    private static JsonObject ApplyOne(JsonObject current, PersonMapEntry entry)
    {
        string type = (string?)current["type"] ?? string.Empty;
        if (
            type
            is CosmosDocumentMapping.ProjectType
                or CosmosDocumentMapping.TaskType
                or CosmosDocumentMapping.NoteType
        )
        {
            ReassignPlan plan = ReassignPersonRules.Plan(
                [current],
                entry.OldId,
                entry.NewId!,
                includeAuthors: true
            );
            return plan.Changes.Count > 0 ? plan.Changes[0].Body : current;
        }

        return Replace(current, entry);
    }

    // Other kinds (posts, readings): the same three fields where they sit.
    private static JsonObject Replace(JsonObject document, PersonMapEntry entry)
    {
        JsonObject copy = (JsonObject)document.DeepClone();
        List<JsonObject> holders = [copy];
        if (copy["stamp"] is JsonObject stamp)
        {
            holders.Add(stamp);
        }

        foreach (JsonObject holder in holders)
        {
            foreach (string field in _fields)
            {
                if (
                    holder[field] is JsonValue value
                    && value.TryGetValue(out string? stored)
                    && string.Equals(
                        stored,
                        entry.OldId,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    holder[field] = entry.NewId;
                }
            }
        }

        return copy;
    }

    private static readonly string[] _fields =
    [
        ReassignPersonRules.AssignedTo,
        ReassignPersonRules.CreatedBy,
        ReassignPersonRules.UpdatedBy,
    ];
}
