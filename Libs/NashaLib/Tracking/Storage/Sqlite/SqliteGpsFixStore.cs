/*
 * Module Name
 *
 *      SqliteGpsFixStore.cs
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 8
 *
 * Abstract
 *
 *      IGpsFixStore on Local's SQLite file: the `gps_fixes` table, one row per
 *      GPS fix with the document as its body. The primary key is vessel, day
 *      and id, matching the Cosmos partition and item id.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NashaLib.Common;

namespace NashaLib.Tracking;

internal sealed class SqliteGpsFixStore : IGpsFixStore, IGpsFixReplacer
{
    private readonly SqliteDatabase _database;

    public SqliteGpsFixStore(SqliteDatabase database)
    {
        _database = database
            ?? throw new ArgumentNullException(nameof(database));
    }

    public async Task<Result> CheckReadyAsync(
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        return Result.Success();
    }

    public async Task<Result<GpsFixWriteCounts>> WriteAsync(
        IReadOnlyList<GpsFix> gpsFixes,
        CancellationToken cancellationToken
    )
    {
        if (GpsFixStoreChecks.CheckBatch(gpsFixes) is { } error)
        {
            return error;
        }

        int written = 0;
        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteTransaction transaction = (SqliteTransaction)
            await connection.BeginTransactionAsync(cancellationToken);
        foreach (GpsFix gpsFix in gpsFixes)
        {
            GpsFixDocument document = GpsFixDocument.From(gpsFix);
            await using SqliteCommand command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR IGNORE INTO gps_fixes (vessel_id, day, id, source, time_ms, body)
                VALUES (@vessel, @day, @id, @source, @time, @body)
                """;
            command.Parameters.AddWithValue("@vessel", document.VesselId);
            command.Parameters.AddWithValue("@day", document.Day);
            command.Parameters.AddWithValue("@id", document.Id);
            command.Parameters.AddWithValue("@source", document.Source);
            command.Parameters.AddWithValue("@time", document.Time);
            command.Parameters.AddWithValue("@body", document.ToJson());
            written += await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new GpsFixWriteCounts(written, gpsFixes.Count - written);
    }

    public async Task<Result<IReadOnlyList<GpsFix>>> ReadAsync(
        GpsFixRangeQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT body FROM gps_fixes
            WHERE vessel_id = @vessel AND time_ms >= @from AND time_ms < @to AND (@source IS NULL OR source = @source)
            ORDER BY time_ms, id
            """;
        command.Parameters.AddWithValue("@vessel", query.VesselId);
        command.Parameters.AddWithValue(
            "@from",
            query.From.ToUnixTimeMilliseconds()
        );
        command.Parameters.AddWithValue(
            "@to",
            query.To.ToUnixTimeMilliseconds()
        );
        command.Parameters.AddWithValue(
            "@source",
            (object?)query.Source ?? DBNull.Value
        );

        List<GpsFix> found = new();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            found.Add(GpsFixDocument.FromJson(reader.GetString(0)).ToGpsFix());
        }

        return found;
    }

    public async Task<Result<GpsFixTimeBounds?>> TimeBoundsAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT MIN(time_ms), MAX(time_ms) FROM gps_fixes
            WHERE vessel_id = @vessel
            """;
        command.Parameters.AddWithValue("@vessel", vesselId);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        await reader.ReadAsync(cancellationToken);
        return reader.IsDBNull(0)
            ? null
            : new GpsFixTimeBounds(
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1))
            );
    }

    public async Task<Result<int>> CountUpToAsync(
        string vesselId,
        DateTimeOffset end,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM gps_fixes
            WHERE vessel_id = @vessel AND time_ms <= @end
            """;
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue("@end", end.ToUnixTimeMilliseconds());
        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture
        );
    }

    public async Task<Result<IReadOnlyList<GpsFixCount>>> CountAsync(
        string vesselId,
        string? source,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT source, day, COUNT(*) FROM gps_fixes
            WHERE vessel_id = @vessel AND (@source IS NULL OR source = @source)
            GROUP BY source, day ORDER BY source, day
            """;
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue(
            "@source",
            (object?)source ?? DBNull.Value
        );

        List<GpsFixCount> counts = new();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            counts.Add(
                new GpsFixCount(
                    vesselId,
                    reader.GetString(0),
                    reader.GetString(1),
                    Convert.ToInt32(
                        reader.GetInt64(2),
                        CultureInfo.InvariantCulture
                    )
                )
            );
        }

        return counts;
    }

    public async Task<Result<int>> DeleteVesselAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        if (GpsFixStoreChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "DELETE FROM gps_fixes WHERE vessel_id = @vessel";
        command.Parameters.AddWithValue("@vessel", vesselId);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<Result> ReplaceAsync(
        IReadOnlyList<GpsFix> gpsFixes,
        CancellationToken cancellationToken
    )
    {
        if (GpsFixStoreChecks.CheckBatch(gpsFixes) is { } error)
        {
            return error;
        }

        await using SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        await using SqliteTransaction transaction = (SqliteTransaction)
            await connection.BeginTransactionAsync(cancellationToken);
        foreach (GpsFix gpsFix in gpsFixes)
        {
            GpsFixDocument document = GpsFixDocument.From(gpsFix);
            await using SqliteCommand command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR REPLACE INTO gps_fixes (vessel_id, day, id, source, time_ms, body)
                VALUES (@vessel, @day, @id, @source, @time, @body)
                """;
            command.Parameters.AddWithValue("@vessel", document.VesselId);
            command.Parameters.AddWithValue("@day", document.Day);
            command.Parameters.AddWithValue("@id", document.Id);
            command.Parameters.AddWithValue("@source", document.Source);
            command.Parameters.AddWithValue("@time", document.Time);
            command.Parameters.AddWithValue("@body", document.ToJson());
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }
}
