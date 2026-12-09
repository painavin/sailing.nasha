/*
 * Module Name
 *
 *      SqliteAuditLog.cs
 *
 * Abstract
 *
 *      The audit log on Local's SQLite file (X4, decision #48): one row per entry, with its own entryId, under the
 *      same limits as BlobAuditLog. Append only by convention; unlike the write-once blob container nothing enforces it.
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

using NashaLib.Domain.Logbook;
using NashaLib.Storage.Blob;

namespace NashaLib.Storage.Sqlite;

internal sealed class SqliteAuditLog : IAuditLog
{
    private readonly SqliteDatabase _database;

    public SqliteAuditLog(SqliteDatabase database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    public async Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.EnsureValid();

        await using var connection = await _database.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO audit_log (entry_id, at, actor, vessel_id, action, target_type, target_id, changed_fields)
            VALUES (@entryId, @at, @actor, @vessel, @action, @targetType, @targetId, @fields)
            """;
        command.Parameters.AddWithValue("@entryId", LogbookIds.NewId());
        command.Parameters.AddWithValue("@at", entry.At.ToUniversalTime().ToString(UtcDateTimeOffsetConverter.Format, CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@actor", entry.Actor);
        command.Parameters.AddWithValue("@vessel", entry.VesselId);
        command.Parameters.AddWithValue("@action", entry.Action);
        command.Parameters.AddWithValue("@targetType", entry.TargetType);
        command.Parameters.AddWithValue("@targetId", entry.TargetId ?? string.Empty);
        command.Parameters.AddWithValue("@fields", JsonSerializer.Serialize(entry.ChangedFields, StorageJson.Options));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // In append order; for tests and a look at the file, since nothing in the app reads the log back.
    internal async Task<IReadOnlyList<(string EntryId, AuditEntry Entry)>> ReadAllAsync(CancellationToken cancellationToken)
    {
        await using var connection = await _database.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT entry_id, at, actor, vessel_id, action, target_type, target_id, changed_fields FROM audit_log ORDER BY seq";
        var entries = new List<(string, AuditEntry)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            entries.Add((
                reader.GetString(0),
                new AuditEntry(
                    DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6),
                    JsonSerializer.Deserialize<string[]>(reader.GetString(7), StorageJson.Options) ?? [])));
        }

        return entries;
    }
}
