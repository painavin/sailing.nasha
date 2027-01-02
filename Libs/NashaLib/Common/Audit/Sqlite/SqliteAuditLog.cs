/*
 * Module Name
 *
 *      SqliteAuditLog.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/tech-stack.md section 8
 *      docs/architecture/common/audit-search.md section 2
 *      docs/architecture/export/sqlite-archive.md section 9.2
 *
 * Abstract
 *
 *      The audit log on Local's SQLite file: one row per entry, with its own
 *      entryId, under the same limits as BlobAuditLog. Searchable
 *      through the table's indexes. Append only by convention; unlike the
 *      write-once blob container nothing enforces it. An entry imported from
 *      another site's archive carries its ImportMark in the `imported` column
 *      (NULL for the site's own); a Local file made before the column exists
 *      must be deleted.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NashaLib.Logbook;

namespace NashaLib.Common;

internal sealed class SqliteAuditLog : IAuditLog, IAuditSearch
{
    private readonly SqliteDatabase _database;

    public SqliteAuditLog(SqliteDatabase database)
    {
        _database = database
            ?? throw new ArgumentNullException(nameof(database));
    }

    public async Task AppendAsync(
        AuditEntry entry,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.EnsureValid();

        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO audit_log (entry_id, at, actor, vessel_id, action, target_type, target_id, parent_id, changed_fields)
            VALUES (@entryId, @at, @actor, @vessel, @action, @targetType, @targetId, @parentId, @fields)
            """;
        command.Parameters.AddWithValue("@entryId", LogbookIds.NewId());
        command.Parameters.AddWithValue(
            "@at",
            StoredInstant
                .ToEpochMilliseconds(entry.At)
                .ToString(CultureInfo.InvariantCulture)
        );
        command.Parameters.AddWithValue("@actor", entry.Actor);
        command.Parameters.AddWithValue("@vessel", entry.VesselId);
        command.Parameters.AddWithValue("@action", entry.Action);
        command.Parameters.AddWithValue("@targetType", entry.TargetType);
        command.Parameters.AddWithValue(
            "@targetId",
            entry.TargetId ?? string.Empty
        );
        command.Parameters.AddWithValue(
            "@parentId",
            (object?)entry.ParentId ?? DBNull.Value
        );
        command.Parameters.AddWithValue(
            "@fields",
            JsonSerializer.Serialize(entry.ChangedFields, StorageJson.Options)
        );
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // In append order; for tests and a look at the file, since nothing in the
    // app reads the log back.
    internal async Task<
        IReadOnlyList<(string EntryId, AuditEntry Entry)>
    > ReadAllAsync(CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"{SelectColumns} FROM audit_log ORDER BY seq";
        List<(string, AuditEntry)> entries = new();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            AuditRecord record = ReadRecord(reader);
            entries.Add((record.EntryId, record.Entry));
        }

        return entries;
    }

    public async Task<Result<AuditPage>> SearchAsync(
        AuditQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        Result valid = query.Validate();
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        List<string> where = ["vessel_id = @vessel"];
        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.Parameters.AddWithValue("@vessel", query.VesselId);
        AddEquals(command, where, "action", "@action", query.Action);
        AddEquals(command, where, "target_type", "@tt", query.TargetType);
        AddEquals(command, where, "target_id", "@tid", query.TargetId);
        AddEquals(command, where, "parent_id", "@pid", query.ParentId);
        AddEquals(command, where, "actor", "@actor", query.Actor);
        if (query.ActionPrefix is not null)
        {
            // substr, not LIKE: the prefix may hold % or _.
            where.Add("substr(action, 1, length(@prefix)) = @prefix");
            command.Parameters.AddWithValue("@prefix", query.ActionPrefix);
        }

        if (query.RelatedTo is not null)
        {
            where.Add("(target_id = @rel OR parent_id = @rel)");
            command.Parameters.AddWithValue("@rel", query.RelatedTo);
        }

        // The column is epoch milliseconds as 13-digit text, so text order is
        // time order.
        if (query.From is { } from)
        {
            where.Add("at >= @from");
            command.Parameters.AddWithValue("@from", EpochText(from));
        }

        if (query.To is { } to)
        {
            where.Add("at <= @to");
            command.Parameters.AddWithValue("@to", EpochText(to));
        }

        if (
            query.Cursor is not null
            && AuditCursor.TryDecode(
                query.Cursor,
                out (long AtMs, string EntryId) position
            )
        )
        {
            where.Add("(at < @cat OR (at = @cat AND entry_id < @cid))");
            command.Parameters.AddWithValue(
                "@cat",
                position.AtMs.ToString(CultureInfo.InvariantCulture)
            );
            command.Parameters.AddWithValue("@cid", position.EntryId);
        }

        command.CommandText =
            $"{SelectColumns} FROM audit_log WHERE {string.Join(" AND ", where)} "
            + "ORDER BY at DESC, entry_id DESC LIMIT @limit";
        command.Parameters.AddWithValue("@limit", query.PageSize + 1);
        List<AuditRecord> records = [];
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            records.Add(ReadRecord(reader));
        }

        if (records.Count <= query.PageSize)
        {
            return new AuditPage(records, null);
        }

        records.RemoveAt(records.Count - 1);
        return new AuditPage(records, AuditCursor.Encode(records[^1]));
    }

    internal const string SelectColumns =
        "SELECT entry_id, at, actor, vessel_id, action, target_type, target_id, parent_id, changed_fields, imported";

    private static string EpochText(DateTimeOffset at) =>
        StoredInstant
            .ToEpochMilliseconds(at)
            .ToString(CultureInfo.InvariantCulture);

    private static void AddEquals(
        SqliteCommand command,
        List<string> where,
        string column,
        string parameter,
        string? value
    )
    {
        if (value is null)
        {
            return;
        }

        where.Add($"{column} = {parameter}");
        command.Parameters.AddWithValue(parameter, value);
    }

    internal static AuditRecord ReadRecord(SqliteDataReader reader) =>
        new(
            reader.GetString(0),
            new AuditEntry(
                StoredInstant.ParseColumn(
                    reader.GetString(1),
                    $"audit_log.at of entry {reader.GetString(0)}"
                ),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                JsonSerializer.Deserialize<string[]>(
                    reader.GetString(8),
                    StorageJson.Options
                ) ?? []
            )
            {
                ParentId = reader.IsDBNull(7) ? null : reader.GetString(7),
            }
        )
        {
            Imported = reader.IsDBNull(9)
                ? null
                : JsonSerializer.Deserialize<ImportMark>(
                    reader.GetString(9),
                    StorageJson.Options
                ),
        };
}
