/*
 * Module Name
 *
 *      ArchivePeople.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.2
 *
 * Abstract
 *
 *      The people an archive holds, as the entries the people map is built
 *      from.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

internal static class ArchivePeople
{
    public static async Task<IReadOnlyList<PersonMapEntry>> ReadAsync(
        IArchiveReader reader,
        ArchiveFileManifest manifest,
        CancellationToken cancellationToken
    )
    {
        List<PersonMapEntry> people = [];
        if (
            manifest.Parts.Documents?.Containers.ContainsKey(
                StorageOptions.LogbookContainer
            ) != true
        )
        {
            return people;
        }

        await foreach (
            ArchiveDocument document in reader.ReadDocumentsAsync(
                StorageOptions.LogbookContainer,
                cancellationToken
            )
        )
        {
            if (document.Type != "person")
            {
                continue;
            }

            JsonObject body = (JsonObject)JsonNode.Parse(document.Body)!;
            people.Add(
                new PersonMapEntry(
                    (string?)body["objectId"] ?? document.Id,
                    null,
                    (string?)body["displayName"] ?? string.Empty,
                    (string?)body["email"],
                    PersonMapFormat.NotMatched
                )
            );
        }

        return people;
    }
}
