/*
 * Module Name
 *
 *      BlobAuditLog.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/common/storage.md section 2
 *      docs/architecture/boat/vessels.md section 2
 *      docs/architecture/common/audit-search.md section 3
 *
 * Abstract
 *
 *      The audit log in Azure: the write-once `audit` container, one append
 *      blob per vessel and UTC day (`nasha/2026/12/08.jsonl`), one JSON line
 *      per entry. The container's immutability policy lets blocks be appended
 *      but never changed or deleted. Every blob failure throws. The search
 *      index copy is written after the blob; if it fails the entry is still
 *      recorded, the failure is logged as an error and a reindex repairs it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NashaLib.Logbook;
using NashaLib.Settings;

namespace NashaLib.Common;

internal sealed partial class BlobAuditLog : IAuditLog
{
    public const string ContentType = "application/x-ndjson";

    // An append blob holds at most 50,000 blocks (one per entry); a full day
    // carries on in 08.1.jsonl, 08.2.jsonl...
    [FixedLimit(
        FixedLimitArea.Audit,
        "Most files one day of the audit log may spill into",
        "files"
    )]
    internal const int MaxPartsPerDay = 100;

    private readonly BlobContainerClient _container;

    // The part each day last wrote to, so a busy day doesn't walk its full
    // parts on every append.
    private readonly ConcurrentDictionary<string, int> _currentParts = new(
        StringComparer.Ordinal
    );

    private readonly IAuditIndex? _index;

    private readonly ILogger _logger;

    public BlobAuditLog(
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

    // Per vessel, so a sale's export (object ids replaced) reads only the
    // boat's blobs, and the simulator's stay apart.
    public static string BlobNameFor(AuditEntry entry, int part = 0)
    {
        ArgumentNullException.ThrowIfNull(entry);

        DateTimeOffset day = entry.At.ToUniversalTime();
        return part == 0
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{entry.VesselId}/{day:yyyy'/'MM'/'dd}.jsonl"
            )
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{entry.VesselId}/{day:yyyy'/'MM'/'dd}.{part}.jsonl"
            );
    }

    // The entry id is fixed before the first attempt, so a line written twice
    // by a retry can be told apart from two edits.
    // An imported entry's mark sits beside entryId, never inside the entry.
    public static byte[] LineFor(
        AuditEntry entry,
        string entryId,
        ImportMark? imported = null
    )
    {
        JsonObject json = JsonSerializer
            .SerializeToNode(entry, StorageJson.Options)
            ?.AsObject()
            ?? throw new InvalidOperationException(
                "An audit entry serialised to nothing."
            );
        json.Insert(0, "entryId", entryId);
        if (imported is not null)
        {
            json.Insert(
                1,
                "imported",
                JsonSerializer.SerializeToNode(imported, StorageJson.Options)
            );
        }

        // Compact JSON escapes any newline inside a value, so one entry is
        // always exactly one line.
        byte[] line = JsonSerializer.SerializeToUtf8Bytes(
            json,
            StorageJson.Options
        );
        Array.Resize(ref line, line.Length + 1);
        line[^1] = (byte)'\n';
        return line;
    }

    public async Task AppendAsync(
        AuditEntry entry,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.EnsureValid();

        string entryId = LogbookIds.NewId();
        await AppendToBlobAsync(
            entry,
            LineFor(entry, entryId),
            cancellationToken
        );
        await IndexAsync(entry, entryId, cancellationToken);
    }

    // The record: a failure here throws and fails the request.
    private async Task AppendToBlobAsync(
        AuditEntry entry,
        byte[] line,
        CancellationToken cancellationToken
    )
    {
        string day = BlobNameFor(entry);
        for (
            int part = _currentParts.TryGetValue(day, out int current)
                ? current
                : 0;
            part < MaxPartsPerDay;
            part++
        )
        {
            try
            {
                await AppendToPartAsync(
                    _container.GetAppendBlobClient(BlobNameFor(entry, part)),
                    line,
                    cancellationToken
                );
                _currentParts[day] = part;
                return;
            }
            catch (RequestFailedException full)
                when (full.ErrorCode == BlobErrorCode.BlockCountExceedsLimit)
            {
                // This part is full: the next one.
            }
        }

        throw new InvalidOperationException(
            $"The audit log for {day} is full: {MaxPartsPerDay} parts of 50,000 entries."
        );
    }

    // The blob is written, so the entry is recorded: an index failure is an
    // error in the log (never the values), not a failed request.
    private async Task IndexAsync(
        AuditEntry entry,
        string entryId,
        CancellationToken cancellationToken
    )
    {
        if (_index is null)
        {
            return;
        }

        try
        {
            await _index.UpsertAsync(
                new AuditRecord(entryId, entry),
                cancellationToken
            );
        }
        catch (Exception exception)
        {
            LogIndexFailed(
                _logger,
                exception,
                entry.Action,
                entry.TargetType,
                entry.TargetId
            );
        }
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Audit: the entry was recorded but its search copy was not written ({Action} of {TargetType} {TargetId}); run audit reindex"
    )]
    private static partial void LogIndexFailed(
        ILogger logger,
        Exception exception,
        string action,
        string targetType,
        string targetId
    );

    internal static async Task AppendToPartAsync(
        AppendBlobClient blob,
        byte[] line,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await AppendLineAsync(blob, line, cancellationToken);
        }
        catch (RequestFailedException missing)
            when (missing.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            // The part's first entry. CreateIfNotExists is safe when another
            // append creates it at the same time.
            await blob.CreateIfNotExistsAsync(
                new AppendBlobCreateOptions
                {
                    HttpHeaders = new BlobHttpHeaders
                    {
                        ContentType = ContentType,
                    },
                },
                cancellationToken
            );
            await AppendLineAsync(blob, line, cancellationToken);
        }
    }

    private static async Task AppendLineAsync(
        AppendBlobClient blob,
        byte[] line,
        CancellationToken cancellationToken
    )
    {
        using MemoryStream content = new(line, writable: false);
        await blob.AppendBlockAsync(
            content,
            new AppendBlobAppendBlockOptions(),
            cancellationToken
        );
    }
}
