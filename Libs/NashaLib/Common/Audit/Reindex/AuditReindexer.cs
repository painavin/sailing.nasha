/*
 * Module Name
 *
 *      AuditReindexer.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 4
 *      docs/architecture/export/sqlite-archive.md section 9.4
 *
 * Abstract
 *
 *      Reads every entry from the audit blobs, the vessel's own and the
 *      imported/ area, and upserts it into the search index. Reads the blobs
 *      only, never writes or deletes one. An upsert by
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
using NashaLib.Export;

namespace NashaLib.Common;

// Every entry of one vessel in the record, oldest blob first.
internal interface IAuditRecordSource
{
    IAsyncEnumerable<AuditRecord> ReadAllAsync(
        string vesselId,
        CancellationToken cancellationToken
    );
}

// The entries another site's archive brought in, under imported/.
internal interface IAuditImportedSource
{
    IAsyncEnumerable<AuditRecord> ReadImportedAsync(
        string vesselId,
        CancellationToken cancellationToken
    );
}

// Read and Distinct count the vessel's own entries; the imported ones are
// counted apart, and Written covers both.
internal sealed record AuditReindexReport(int Read, int Distinct, int Written)
{
    public int ImportedRead { get; init; }

    public int ImportedDistinct { get; init; }
}

internal sealed class AuditReindexer(
    IAuditRecordSource source,
    IAuditIndex index,
    IAuditImportedSource? imported = null
)
{
    public async Task<AuditReindexReport> RunAsync(
        string vesselId,
        bool apply,
        CancellationToken cancellationToken
    )
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        (int read, int distinct, int written) = await ReindexAsync(
            source.ReadAllAsync(vesselId, cancellationToken),
            seen,
            apply,
            cancellationToken
        );
        (int importedRead, int importedDistinct, int importedWritten) = imported
            is null
            ? (0, 0, 0)
            : await ReindexAsync(
                imported.ReadImportedAsync(vesselId, cancellationToken),
                seen,
                apply,
                cancellationToken
            );
        return new AuditReindexReport(read, distinct, written + importedWritten)
        {
            ImportedRead = importedRead,
            ImportedDistinct = importedDistinct,
        };
    }

    private async Task<(int Read, int Distinct, int Written)> ReindexAsync(
        IAsyncEnumerable<AuditRecord> records,
        HashSet<string> seen,
        bool apply,
        CancellationToken cancellationToken
    )
    {
        int read = 0;
        int distinct = 0;
        int written = 0;
        await foreach (AuditRecord record in records)
        {
            read++;

            // A retried append can leave the same line twice in a blob.
            if (!seen.Add(record.EntryId))
            {
                continue;
            }

            distinct++;
            if (apply)
            {
                await index.UpsertAsync(record, cancellationToken);
                written++;
            }
        }

        return (read, distinct, written);
    }
}

internal sealed class BlobAuditSource(BlobContainerClient container)
    : IAuditRecordSource,
        IAuditImportedSource
{
    // The vessel's own blobs only: the imported/ area has a different first
    // segment, so it is never in this list.
    public IAsyncEnumerable<AuditRecord> ReadAllAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) => ReadBlobsAsync($"{vesselId}/", _ => true, cancellationToken);

    // imported/<source>/<vessel>/yyyy/MM/dd.jsonl: the vessel is the third
    // segment, so the listing is by imported/ and kept by name.
    public IAsyncEnumerable<AuditRecord> ReadImportedAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        ReadBlobsAsync(
            ArchiveFileFormat.ImportedPrefix,
            name =>
                name.Split('/') is [_, _, { } vessel, ..] && vessel == vesselId,
            cancellationToken
        );

    private async IAsyncEnumerable<AuditRecord> ReadBlobsAsync(
        string prefix,
        Func<string, bool> keep,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        // The index orders by each entry's own time, so the blob order here
        // does not matter.
        await foreach (
            BlobItem item in container.GetBlobsAsync(
                BlobTraits.None,
                BlobStates.None,
                prefix,
                cancellationToken
            )
        )
        {
            if (!keep(item.Name))
            {
                continue;
            }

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
            ImportMark? imported = json["imported"] is { } mark
                ? mark.Deserialize<ImportMark>(StorageJson.Options)
                    ?? throw new InvalidDataException("bad imported mark")
                : null;
            return new AuditRecord(entryId, entry) { Imported = imported };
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
