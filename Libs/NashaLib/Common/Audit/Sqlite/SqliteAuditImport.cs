/*
 * Module Name
 *
 *      SqliteAuditImport.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 9.1
 *      docs/architecture/export/sqlite-archive.md section 9.3
 *
 * Abstract
 *
 *      Local's audit_log as an import target (rows with the `imported` mark,
 *      the search copy is the row itself) and as the export source (the
 *      vessel's own rows only).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace NashaLib.Common;

internal sealed class SqliteAuditImportTarget : IAuditImportTarget
{
    private readonly SqliteDatabase _database;

    public SqliteAuditImportTarget(SqliteDatabase database)
    {
        _database = database
            ?? throw new ArgumentNullException(nameof(database));
    }

    public async Task<IReadOnlySet<string>> ExistingEntryIdsAsync(
        string source,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        AuditImportNames.EnsureSafeSource(source);

        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT entry_id FROM audit_log
            WHERE vessel_id = @vessel
              AND json_extract(imported, '$.source') = @source
            """;
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue("@source", source);
        HashSet<string> ids = new(StringComparer.Ordinal);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    // One transaction per batch. An id that is already a row must be this
    // source's own earlier import; anything else is a clash and throws.
    public async Task AppendBatchAsync(
        string source,
        IReadOnlyList<AuditRecord> records,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(records);
        AuditImportNames.EnsureSafeSource(source);

        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteTransaction transaction = (SqliteTransaction)
            await connection.BeginTransactionAsync(cancellationToken);
        foreach (AuditRecord record in records)
        {
            if (record.Imported?.Source != source)
            {
                throw new ArgumentException(
                    $"Entry {record.EntryId} has no import mark for {source}."
                );
            }

            if (
                !await InsertAsync(
                    connection,
                    transaction,
                    record,
                    cancellationToken
                )
            )
            {
                await EnsureSameImportAsync(
                    connection,
                    transaction,
                    record,
                    source,
                    cancellationToken
                );
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    // The row is the search copy.
    public Task<Result> IndexAsync(
        AuditRecord record,
        CancellationToken cancellationToken
    ) => Task.FromResult(Result.Success());

    private static async Task<bool> InsertAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        AuditRecord record,
        CancellationToken cancellationToken
    )
    {
        AuditEntry entry = record.Entry;
        await using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR IGNORE INTO audit_log (entry_id, at, actor, vessel_id, action, target_type, target_id, parent_id, changed_fields, imported)
            VALUES (@entryId, @at, @actor, @vessel, @action, @targetType, @targetId, @parentId, @fields, @imported)
            """;
        command.Parameters.AddWithValue("@entryId", record.EntryId);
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
        command.Parameters.AddWithValue("@targetId", entry.TargetId);
        command.Parameters.AddWithValue(
            "@parentId",
            (object?)entry.ParentId ?? DBNull.Value
        );
        command.Parameters.AddWithValue(
            "@fields",
            JsonSerializer.Serialize(entry.ChangedFields, StorageJson.Options)
        );
        command.Parameters.AddWithValue(
            "@imported",
            JsonSerializer.Serialize(record.Imported, StorageJson.Options)
        );
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private static async Task EnsureSameImportAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        AuditRecord record,
        string source,
        CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "SELECT json_extract(imported, '$.source') FROM audit_log WHERE entry_id = @entryId";
        command.Parameters.AddWithValue("@entryId", record.EntryId);
        object? existing = await command.ExecuteScalarAsync(cancellationToken);
        if (existing is not string existingSource || existingSource != source)
        {
            throw new InvalidOperationException(
                $"Audit entry id {record.EntryId} is already in the log and is not an import from {source}."
            );
        }
    }
}

// The vessel's own rows, oldest first: what the audit export reads.
internal sealed class SqliteAuditSource : IAuditRecordSource
{
    private readonly SqliteDatabase _database;

    public SqliteAuditSource(SqliteDatabase database)
    {
        _database = database
            ?? throw new ArgumentNullException(nameof(database));
    }

    public async IAsyncEnumerable<AuditRecord> ReadAllAsync(
        string vesselId,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"""
            {SqliteAuditLog.SelectColumns} FROM audit_log
            WHERE vessel_id = @vessel AND imported IS NULL ORDER BY seq
            """;
        command.Parameters.AddWithValue("@vessel", vesselId);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            yield return SqliteAuditLog.ReadRecord(reader);
        }
    }
}
