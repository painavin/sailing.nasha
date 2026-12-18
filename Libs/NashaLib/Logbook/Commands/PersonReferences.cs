/*
 * Module Name
 *
 *      PersonReferences.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      How many projects, tasks and notes of a vessel point at each person (by
 *      object id), read from the raw documents for `logbook people` and
 *      `logbook retire-person`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Logbook;

internal sealed record PersonReferences(int Projects, int Tasks, int Notes)
{
    public static readonly PersonReferences None = new(0, 0, 0);

    // Keyed by lower-case object id. A project or task counts for its assignee,
    // a note for its author.
    public static async Task<
        IReadOnlyDictionary<string, PersonReferences>
    > CountAsync(
        ILogbookDocuments documents,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        Dictionary<string, PersonReferences> counts = new(
            StringComparer.Ordinal
        );
        IReadOnlyList<StoredDocument> stored = await documents.QueryAsync(
            vesselId,
            new LogbookQuery(LogbookQueryKind.All),
            cancellationToken
        );
        foreach (StoredDocument document in stored)
        {
            string? type = (string?)
                document.Body[CosmosDocumentMapping.TypeProperty];
            string? personId = type switch
            {
                CosmosDocumentMapping.ProjectType
                or CosmosDocumentMapping.TaskType => (string?)
                    document.Body["assignedTo"],
                CosmosDocumentMapping.NoteType => (string?)
                    (document.Body["stamp"] as JsonObject)?["createdBy"],
                _ => null,
            };
            if (string.IsNullOrEmpty(personId))
            {
                continue;
            }

            string key = personId.ToLowerInvariant();
            PersonReferences current = counts.GetValueOrDefault(key, None);
            counts[key] = type switch
            {
                CosmosDocumentMapping.ProjectType => current with
                {
                    Projects = current.Projects + 1,
                },
                CosmosDocumentMapping.TaskType => current with
                {
                    Tasks = current.Tasks + 1,
                },
                _ => current with { Notes = current.Notes + 1 },
            };
        }

        return counts;
    }
}
