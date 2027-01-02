/*
 * Module Name
 *
 *      BlobAuditImportTarget.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 9.2
 *      docs/architecture/export/sqlite-archive.md section 9.3
 *
 * Abstract
 *
 *      Imported audit entries in Azure: append blobs under imported/ in the
 *      `audit` container (never a day blob of the site's own log), written in
 *      blocks, then the search copy with the same entry id. Every blob
 *      failure throws; an index failure is an error result.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NashaLib.Export;

namespace NashaLib.Common;

internal sealed partial class BlobAuditImportTarget : IAuditImportTarget
{
    // Azure's limit for one append block.
    internal const int MaxBlockBytes = 4 * 1024 * 1024;

    private readonly BlobContainerClient _container;

    // The part each day last wrote to, so a long day does not walk its full
    // parts on every block.
    private readonly ConcurrentDictionary<string, int> _currentParts = new(
        StringComparer.Ordinal
    );

    private readonly IAuditIndex? _index;

    private readonly ILogger _logger;

    public BlobAuditImportTarget(
        BlobContainerClient container,
        IAuditIndex? index = null,
        ILogger? logger = null
    )
    {
        _container = container
            ?? throw new ArgumentNullException(nameof(container));
        _index = index;
        _logger = logger ?? NullLogger.Instance;
    }

    public async Task<IReadOnlySet<string>> ExistingEntryIdsAsync(
        string source,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        HashSet<string> ids = new(StringComparer.Ordinal);
        await foreach (
            BlobItem item in _container.GetBlobsAsync(
                BlobTraits.None,
                BlobStates.None,
                AuditImportNames.Prefix(source, vesselId),
                cancellationToken
            )
        )
        {
            BlobDownloadResult download = await _container
                .GetBlobClient(item.Name)
                .DownloadContentAsync(cancellationToken);
            foreach (
                AuditRecord record in BlobAuditSource.ParseLines(
                    download.Content.ToString(),
                    item.Name
                )
            )
            {
                ids.Add(record.EntryId);
            }
        }

        return ids;
    }

    public async Task AppendBatchAsync(
        string source,
        IReadOnlyList<AuditRecord> records,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(records);
        AuditImportNames.EnsureSafeSource(source);

        foreach (
            IGrouping<string, AuditRecord> day in records
                .OrderBy(record => record.Entry.At)
                .ThenBy(record => record.EntryId, StringComparer.Ordinal)
                .GroupBy(record =>
                    AuditImportNames.BlobName(
                        source,
                        record.Entry.VesselId,
                        record.Entry.At
                    )
                )
        )
        {
            foreach (byte[] block in Blocks(day))
            {
                await AppendBlockAsync(day.Key, block, cancellationToken);
            }
        }
    }

    public async Task<Result> IndexAsync(
        AuditRecord record,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(record);

        if (_index is null)
        {
            return Result.Success();
        }

        try
        {
            await _index.UpsertAsync(record, cancellationToken);
            return Result.Success();
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            LogIndexFailed(_logger, exception, record.EntryId);
            return Error.Busy(
                $"The search copy of entry {record.EntryId} was not written."
            );
        }
    }

    // Lines are packed until a block holds AuditBlockLines lines or would
    // pass the append block size.
    internal static IEnumerable<byte[]> Blocks(IEnumerable<AuditRecord> day)
    {
        List<byte> block = [];
        int lines = 0;
        foreach (AuditRecord record in day)
        {
            if (record.Imported is not { } mark)
            {
                throw new ArgumentException(
                    $"Entry {record.EntryId} has no import mark; only marked entries go under imported/."
                );
            }

            byte[] line = BlobAuditLog.LineFor(
                record.Entry,
                record.EntryId,
                mark
            );
            if (
                lines > 0
                && (
                    lines >= ArchiveFileFormat.AuditBlockLines
                    || block.Count + line.Length > MaxBlockBytes
                )
            )
            {
                yield return [.. block];
                block.Clear();
                lines = 0;
            }

            block.AddRange(line);
            lines++;
        }

        if (lines > 0)
        {
            yield return [.. block];
        }
    }

    private async Task AppendBlockAsync(
        string dayName,
        byte[] block,
        CancellationToken cancellationToken
    )
    {
        for (
            int part = _currentParts.TryGetValue(dayName, out int current)
                ? current
                : 0;
            part < BlobAuditLog.MaxPartsPerDay;
            part++
        )
        {
            try
            {
                await BlobAuditLog.AppendToPartAsync(
                    _container.GetAppendBlobClient(PartName(dayName, part)),
                    block,
                    cancellationToken
                );
                _currentParts[dayName] = part;
                return;
            }
            catch (RequestFailedException full)
                when (full.ErrorCode == BlobErrorCode.BlockCountExceedsLimit)
            {
                // This part is full: the next one.
            }
        }

        throw new InvalidOperationException(
            $"The imported audit log for {dayName} is full: {BlobAuditLog.MaxPartsPerDay} parts."
        );
    }

    // yyyy/MM/dd.jsonl becomes yyyy/MM/dd.<part>.jsonl.
    private static string PartName(string dayName, int part) =>
        part == 0
            ? dayName
            : string.Concat(
                dayName.AsSpan(0, dayName.Length - 6),
                $".{part}.jsonl"
            );

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Audit import: entry {EntryId} was recorded but its search copy was not written; run audit reindex --apply"
    )]
    private static partial void LogIndexFailed(
        ILogger logger,
        Exception exception,
        string entryId
    );
}
