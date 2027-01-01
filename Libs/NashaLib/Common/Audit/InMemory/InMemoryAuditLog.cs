/*
 * Module Name
 *
 *      InMemoryAuditLog.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/common/audit-search.md section 2
 *
 * Abstract
 *
 *      The in-memory audit log used locally and in tests, searchable.
 *
 * Author
 *
 *      Navin Pai
 *
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Logbook;

namespace NashaLib.Common;

public sealed class InMemoryAuditLog : IAuditLog, IAuditSearch
{
    private readonly Lock _gate = new();

    private readonly List<AuditRecord> _records = [];

    public IReadOnlyList<AuditEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _records.Select(record => record.Entry)];
            }
        }
    }

    public Task AppendAsync(
        AuditEntry entry,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.EnsureValid();

        lock (_gate)
        {
            _records.Add(new AuditRecord(LogbookIds.NewId(), entry));
        }

        return Task.CompletedTask;
    }

    public Task<Result<AuditPage>> SearchAsync(
        AuditQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        Result valid = query.Validate();
        if (valid.IsFailure)
        {
            return Task.FromResult<Result<AuditPage>>(valid.Error);
        }

        AuditRecord[] all;
        lock (_gate)
        {
            all = [.. _records];
        }

        return Task.FromResult<Result<AuditPage>>(
            AuditPaging.Page(all.Where(record => Matches(record, query)), query)
        );
    }

    private static bool Matches(AuditRecord record, AuditQuery query)
    {
        AuditEntry entry = record.Entry;
        return entry.VesselId == query.VesselId
            && (query.From is null || entry.At >= query.From)
            && (query.To is null || entry.At <= query.To)
            && (query.Action is null || entry.Action == query.Action)
            && (
                query.ActionPrefix is null
                || entry.Action.StartsWith(
                    query.ActionPrefix,
                    StringComparison.Ordinal
                )
            )
            && (
                query.TargetType is null || entry.TargetType == query.TargetType
            )
            && (query.TargetId is null || entry.TargetId == query.TargetId)
            && (query.ParentId is null || entry.ParentId == query.ParentId)
            && (
                query.RelatedTo is null
                || entry.TargetId == query.RelatedTo
                || entry.ParentId == query.RelatedTo
            )
            && (query.Actor is null || entry.Actor == query.Actor);
    }
}

// Newest first, ties by entry id, cut after the cursor.
internal static class AuditPaging
{
    public static AuditPage Page(
        IEnumerable<AuditRecord> matching,
        AuditQuery query
    )
    {
        IEnumerable<AuditRecord> ordered = matching
            .OrderByDescending(record =>
                StoredInstant.ToEpochMilliseconds(record.Entry.At)
            )
            .ThenByDescending(record => record.EntryId, StringComparer.Ordinal);
        if (
            query.Cursor is not null
            && AuditCursor.TryDecode(
                query.Cursor,
                out (long AtMs, string EntryId) position
            )
        )
        {
            ordered = ordered.Where(record =>
                AuditCursor.IsAfter(
                    StoredInstant.ToEpochMilliseconds(record.Entry.At),
                    record.EntryId,
                    position
                )
            );
        }

        List<AuditRecord> page = [.. ordered.Take(query.PageSize + 1)];
        if (page.Count <= query.PageSize)
        {
            return new AuditPage(page, null);
        }

        page.RemoveAt(page.Count - 1);
        return new AuditPage(page, AuditCursor.Encode(page[^1]));
    }
}
