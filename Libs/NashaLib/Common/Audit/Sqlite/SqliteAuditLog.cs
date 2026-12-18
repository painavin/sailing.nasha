/*
 * Module Name
 *
 *      SqliteAuditLog.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/tech-stack.md section 8
 *
 * Abstract
 *
 *      The audit log on Local's SQLite file: one row per entry, with its own
 *      entryId, under the same limits as BlobAuditLog. Append only by
 *      convention; unlike the write-once blob container nothing enforces it.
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

internal sealed class SqliteAuditLog : IAuditLog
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
            INSERT INTO audit_log (entry_id, at, actor, vessel_id, action, target_type, target_id, changed_fields)
            VALUES (@entryId, @at, @actor, @vessel, @action, @targetType, @targetId, @fields)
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
        command.CommandText =
            "SELECT entry_id, at, actor, vessel_id, action, target_type, target_id, changed_fields FROM audit_log ORDER BY seq";
        List<(string, AuditEntry)> entries = new();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            entries.Add(
                (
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
                            reader.GetString(7),
                            StorageJson.Options
                        ) ?? []
                    )
                )
            );
        }

        return entries;
    }
}
