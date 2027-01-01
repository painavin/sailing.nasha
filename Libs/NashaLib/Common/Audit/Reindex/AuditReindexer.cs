/*
 * Module Name
 *
 *      AuditReindexer.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 4
 *
 * Abstract
 *
 *      Reads every entry from the audit blobs and upserts it into the search
 *      index. Reads the blobs only, never writes or deletes one. An upsert by
 *      entry id, so running it twice, or over entries already indexed, changes
 *      nothing. A dry run reads and counts without writing.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace NashaLib.Common;

// Every entry of one vessel in the record, oldest blob first.
internal interface IAuditRecordSource
{
    IAsyncEnumerable<AuditRecord> ReadAllAsync(
        string vesselId,
        CancellationToken cancellationToken
    );
}

internal sealed record AuditReindexReport(int Read, int Distinct, int Written);

internal sealed class AuditReindexer(
    IAuditRecordSource source,
    IAuditIndex index
)
{
    public async Task<AuditReindexReport> RunAsync(
        string vesselId,
        bool apply,
        CancellationToken cancellationToken
    )
    {
        int read = 0;
        int written = 0;
        HashSet<string> seen = new(StringComparer.Ordinal);
        await foreach (
            AuditRecord record in source.ReadAllAsync(
                vesselId,
                cancellationToken
            )
        )
        {
            read++;

            // A retried append can leave the same line twice in a blob.
            if (!seen.Add(record.EntryId))
            {
                continue;
            }

            if (apply)
            {
                await index.UpsertAsync(record, cancellationToken);
                written++;
            }
        }

        return new AuditReindexReport(read, seen.Count, written);
    }
}

internal sealed class BlobAuditSource(BlobContainerClient container)
    : IAuditRecordSource
{
    public async IAsyncEnumerable<AuditRecord> ReadAllAsync(
        string vesselId,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        // The index orders by each entry's own time, so the blob order here
        // does not matter.
        await foreach (
            BlobItem item in container.GetBlobsAsync(
                BlobTraits.None,
                BlobStates.None,
                $"{vesselId}/",
                cancellationToken
            )
        )
        {
            BlobDownloadResult download = await container
                .GetBlobClient(item.Name)
                .DownloadContentAsync(cancellationToken);
            foreach (
                AuditRecord record in ParseLines(
                    download.Content.ToString(),
                    item.Name
                )
            )
            {
                yield return record;
            }
        }
    }

    // A line that isn't an entry stops the reindex with the blob and line
    // number, never skipped: the index must not silently miss a record.
    internal static IEnumerable<AuditRecord> ParseLines(
        string text,
        string blobName
    )
    {
        string[] lines = text.Split('\n');
        for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
        {
            if (lines[lineIdx].Length == 0)
            {
                continue;
            }

            yield return ParseLine(lines[lineIdx], blobName, lineIdx + 1);
        }
    }

    private static AuditRecord ParseLine(
        string line,
        string blobName,
        int lineNumber
    )
    {
        try
        {
            JsonObject json =
                JsonNode.Parse(line) as JsonObject
                ?? throw new InvalidDataException("not an object");
            string entryId = (string?)json["entryId"]
                ?? throw new InvalidDataException("no entryId");
            AuditEntry entry = json.Deserialize<AuditEntry>(StorageJson.Options)
                ?? throw new InvalidDataException("no entry");
            entry.EnsureValid();
            return new AuditRecord(entryId, entry);
        }
        catch (Exception exception)
            when (exception
                    is JsonException
                        or InvalidDataException
                        or ArgumentException
                        or FormatException
            )
        {
            throw new InvalidDataException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Audit blob {blobName} line {lineNumber} isn't a valid entry: {exception.Message}"
                ),
                exception
            );
        }
    }
}
