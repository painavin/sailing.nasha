/*
 * Module Name
 *
 *      IAuditSearch.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 2
 *      docs/architecture/common/storage.md section 2
 *
 * Abstract
 *
 *      The read side of the audit log: a filter, a newest-first page and an
 *      opaque cursor. The blobs stay the record; this reads the copy each
 *      store keeps for searching (a Cosmos index in Azure, the table or the
 *      list locally).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Settings;

namespace NashaLib.Common;

// One entry as stored, with the id its blob line and its index copy share.
public sealed record AuditRecord(string EntryId, AuditEntry Entry)
{
    // Set on an entry that came in from another site's archive.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImportMark? Imported { get; init; }
}

public sealed record AuditPage(
    IReadOnlyList<AuditRecord> Records,
    string? NextCursor
);

// Every text filter is an exact match except ActionPrefix. RelatedTo matches
// an entry whose target or whose parent (the project) is that id.
public sealed record AuditQuery(string VesselId)
{
    public DateTimeOffset? From { get; init; }

    public DateTimeOffset? To { get; init; }

    public string? Action { get; init; }

    public string? ActionPrefix { get; init; }

    public string? TargetType { get; init; }

    public string? TargetId { get; init; }

    public string? ParentId { get; init; }

    public string? RelatedTo { get; init; }

    public string? Actor { get; init; }

    public int PageSize { get; init; } = AuditLimits.DefaultSearchPageSize;

    public string? Cursor { get; init; }

    // Each store runs this first, so a bad filter is refused the same way
    // everywhere.
    public Result Validate()
    {
        if (!Vessels.IsKnown(VesselId))
        {
            return Error.Validation("vessel", "There is no such vessel.");
        }

        if (PageSize is < 1 or > AuditLimits.MaxSearchPageSize)
        {
            return Error.Validation(
                "pageSize",
                $"The page size must be from 1 to {AuditLimits.MaxSearchPageSize}."
            );
        }

        if (From is { } from && To is { } to && from > to)
        {
            return Error.Validation("from", "From must not be after to.");
        }

        if (Action is not null && ActionPrefix is not null)
        {
            return Error.Validation(
                "action",
                "Give an action or an action prefix, not both."
            );
        }

        foreach (
            (string name, string? value) in new (string, string?)[]
            {
                ("action", Action),
                ("actionPrefix", ActionPrefix),
                ("targetType", TargetType),
                ("targetId", TargetId),
                ("parentId", ParentId),
                ("relatedTo", RelatedTo),
                ("actor", Actor),
            }
        )
        {
            if (value is { Length: 0 })
            {
                return Error.Validation(name, $"{name} must not be empty.");
            }

            if (value is { Length: > AuditLimits.MaxTargetIdLength })
            {
                return Error.Validation(name, $"{name} is too long.");
            }
        }

        if (Cursor is not null && !AuditCursor.TryDecode(Cursor, out _))
        {
            return Error.Validation("cursor", "The cursor is not valid.");
        }

        return Result.Success();
    }
}

// The position after the last entry of a page: its time and entry id, the same
// two values every store orders by.
public static class AuditCursor
{
    public static string Encode(AuditRecord last)
    {
        ArgumentNullException.ThrowIfNull(last);

        string text = string.Create(
            CultureInfo.InvariantCulture,
            $"{StoredInstant.ToEpochMilliseconds(last.Entry.At)}|{last.EntryId}"
        );
        return Convert
            .ToBase64String(Encoding.UTF8.GetBytes(text))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static bool TryDecode(
        string? cursor,
        out (long AtMs, string EntryId) position
    )
    {
        position = default;
        if (
            string.IsNullOrEmpty(cursor)
            || cursor.Length > AuditLimits.MaxCursorLength
        )
        {
            return false;
        }

        string padded = cursor.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(
            padded.Length + ((4 - (padded.Length % 4)) % 4),
            '='
        );
        byte[] bytes = new byte[padded.Length];
        if (!Convert.TryFromBase64String(padded, bytes, out int written))
        {
            return false;
        }

        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes, 0, written);
        }
        catch (ArgumentException)
        {
            return false;
        }

        int bar = text.IndexOf('|', StringComparison.Ordinal);
        if (
            bar < 1
            || bar == text.Length - 1
            || !long.TryParse(
                text.AsSpan(0, bar),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out long atMs
            )
        )
        {
            return false;
        }

        position = (atMs, text[(bar + 1)..]);
        return true;
    }

    // A record is after the cursor in newest-first order when it is older, or
    // the same time with a smaller id.
    public static bool IsAfter(
        long atMs,
        string entryId,
        (long AtMs, string EntryId) cursor
    ) =>
        atMs < cursor.AtMs
        || (
            atMs == cursor.AtMs
            && string.CompareOrdinal(entryId, cursor.EntryId) < 0
        );
}

public interface IAuditSearch
{
    // Newest first. Failures that are the caller's (a bad filter or cursor)
    // come back as Validation; a store failure throws.
    Task<Result<AuditPage>> SearchAsync(
        AuditQuery query,
        CancellationToken cancellationToken
    );
}

// The copy of an entry a search reads. An upsert by entry id, so writing one
// twice, or reindexing, never doubles it.
public interface IAuditIndex
{
    Task UpsertAsync(AuditRecord record, CancellationToken cancellationToken);
}
