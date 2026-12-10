/*
 * Module Name
 *
 *      SqliteFixStore.cs
 *
 * Abstract
 *
 *      IFixStore on Local's SQLite file (decision #48): the `fixes` table, one row per fix with the document as its body.
 *      The primary key is vessel, day and id, matching the Cosmos partition and item id.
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

using NashaLib.Domain.Tracking;

namespace NashaLib.Storage.Sqlite;

internal sealed class SqliteFixStore : IFixStore
{
    private readonly SqliteDatabase _database;

    public SqliteFixStore(SqliteDatabase database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    public async Task<Result> CheckReadyAsync(CancellationToken cancellationToken)
    {
        await using var connection = await _database.OpenAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<FixWriteCounts>> WriteAsync(IReadOnlyList<PositionFix> fixes, CancellationToken cancellationToken)
    {
        if (FixStoreChecks.CheckBatch(fixes) is { } error)
        {
            return error;
        }

        var written = 0;
        await using var connection = await _database.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        foreach (var fix in fixes)
        {
            var document = FixDocument.From(fix);
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR IGNORE INTO fixes (vessel_id, day, id, source, time_ms, body)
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
        return new FixWriteCounts(written, fixes.Count - written);
    }

    public async Task<Result<IReadOnlyList<PositionFix>>> ReadAsync(FixRangeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var connection = await _database.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT body FROM fixes
            WHERE vessel_id = @vessel AND time_ms >= @from AND time_ms < @to AND (@source IS NULL OR source = @source)
            ORDER BY time_ms, id
            """;
        command.Parameters.AddWithValue("@vessel", query.VesselId);
        command.Parameters.AddWithValue("@from", query.From.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("@to", query.To.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("@source", (object?)query.Source ?? DBNull.Value);

        var found = new List<PositionFix>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            found.Add(FixDocument.FromJson(reader.GetString(0)).ToFix());
        }

        return found;
    }

    public async Task<Result<IReadOnlyList<FixCount>>> CountAsync(string vesselId, string? source, CancellationToken cancellationToken)
    {
        await using var connection = await _database.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT source, day, COUNT(*) FROM fixes
            WHERE vessel_id = @vessel AND (@source IS NULL OR source = @source)
            GROUP BY source, day ORDER BY source, day
            """;
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue("@source", (object?)source ?? DBNull.Value);

        var counts = new List<FixCount>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            counts.Add(new FixCount(vesselId, reader.GetString(0), reader.GetString(1), Convert.ToInt32(reader.GetInt64(2), CultureInfo.InvariantCulture)));
        }

        return counts;
    }

    public async Task<Result<int>> DeleteVesselAsync(string vesselId, CancellationToken cancellationToken)
    {
        if (FixStoreChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        await using var connection = await _database.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM fixes WHERE vessel_id = @vessel";
        command.Parameters.AddWithValue("@vessel", vesselId);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
