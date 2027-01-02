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
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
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

            JsonObject body = ParseBody(document.Body)
                ?? throw new InvalidDataException(
                    $"The person document {document.Id} is not a JSON object."
                );
            people.Add(
                new PersonMapEntry(
                    (string?)body["objectId"] ?? Unprefixed(document.Id),
                    null,
                    (string?)body["displayName"] ?? string.Empty,
                    (string?)body["email"],
                    PersonMapFormat.NotMatched
                )
            );
        }

        return people;
    }

    private static string Unprefixed(string id) =>
        id.StartsWith(PersonPrefix, StringComparison.Ordinal)
            ? id[PersonPrefix.Length..]
            : id;

    private static JsonObject? ParseBody(string body)
    {
        try
        {
            return JsonNode.Parse(body) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private const string PersonPrefix = "person:";
}
