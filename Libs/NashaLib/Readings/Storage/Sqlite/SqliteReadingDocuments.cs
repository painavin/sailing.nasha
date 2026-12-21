/*
 * Module Name
 *
 *      SqliteReadingDocuments.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 3
 *
 * Abstract
 *
 *      IReadingDocuments over the local SQLite file, in its own table that
 *      creates itself. A document with `ttl` gets an expiry; expired rows are
 *      deleted when the table is first opened and left out of every read, in
 *      place of Cosmos's time-to-live.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NashaLib.Common;

namespace NashaLib.Readings;

internal sealed class SqliteReadingDocuments : IReadingDocuments
{
    private readonly SqliteDatabase _database;

    private readonly TimeProvider _clock;

    private readonly SemaphoreSlim _tableGate = new(1, 1);

    private bool _tableReady;

    public SqliteReadingDocuments(SqliteDatabase database, TimeProvider clock)
    {
        _database = database
            ?? throw new ArgumentNullException(nameof(database));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<StoredReadingDocument?> ReadAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT body, version FROM reading_documents WHERE vessel_id = @vessel AND id = @id AND (expires_at IS NULL OR expires_at > @now)";
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@now", NowMs());
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        return await reader.ReadAsync(cancellationToken)
            ? ToStored(reader)
            : null;
    }

    public async Task<ReadingWriteStatus> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await OpenAsync(
            cancellationToken
        );

        // An expired row with the same id must not block a new one.
        await using SqliteCommand clear = connection.CreateCommand();
        clear.CommandText =
            "DELETE FROM reading_documents WHERE vessel_id = @vessel AND id = @id AND expires_at IS NOT NULL AND expires_at <= @now";
        clear.Parameters.AddWithValue("@vessel", vesselId);
        clear.Parameters.AddWithValue("@id", IdOf(document));
        clear.Parameters.AddWithValue("@now", NowMs());
        await clear.ExecuteNonQueryAsync(cancellationToken);

        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO reading_documents (vessel_id, id, version, type, series_id, at, expires_at, body)
            VALUES (@vessel, @id, @version, @type, @series, @at, @expires, @body)
            ON CONFLICT (vessel_id, id) DO NOTHING
            """;
        AddParameters(command, vesselId, document);
        command.Parameters.AddWithValue(
            "@expires",
            (object?)Expiry(document) ?? DBNull.Value
        );
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1
            ? ReadingWriteStatus.Ok
            : ReadingWriteStatus.AlreadyExists;
    }

    public async Task<ReadingWriteStatus> ReplaceAsync(
        string vesselId,
        JsonObject document,
        string version,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();

        // The expiry stays as it was.
        command.CommandText =
            "UPDATE reading_documents SET version = @version, body = @body, at = @at WHERE vessel_id = @vessel AND id = @id AND version = @ifMatch AND (expires_at IS NULL OR expires_at > @now)";
        AddParameters(command, vesselId, document);
        command.Parameters.AddWithValue("@ifMatch", version);
        command.Parameters.AddWithValue("@now", NowMs());
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 1)
        {
            return ReadingWriteStatus.Ok;
        }

        return
            await ReadAsync(vesselId, IdOf(document), cancellationToken) is null
            ? ReadingWriteStatus.NotFound
            : ReadingWriteStatus.VersionChanged;
    }

    public async Task<ReadingWriteStatus> DeleteAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "DELETE FROM reading_documents WHERE vessel_id = @vessel AND id = @id";
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue("@id", id);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1
            ? ReadingWriteStatus.Ok
            : ReadingWriteStatus.NotFound;
    }

    public async Task DeleteBatchAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    )
    {
        foreach (string id in ids)
        {
            await DeleteAsync(vesselId, id, cancellationToken);
        }
    }

    public async Task<IReadOnlyList<StoredReadingDocument>> QueryAsync(
        ReadingDocQuery query,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        StringBuilder text = new(
            "SELECT body, version FROM reading_documents WHERE vessel_id = @vessel AND (expires_at IS NULL OR expires_at > @now) AND type = @type"
        );
        command.Parameters.AddWithValue("@vessel", query.VesselId);
        command.Parameters.AddWithValue("@now", NowMs());
        bool readings = query.Kind != ReadingQueryKind.Series;
        command.Parameters.AddWithValue(
            "@type",
            readings
                ? ReadingDocumentMapping.ReadingType
                : ReadingDocumentMapping.SeriesType
        );
        if (readings)
        {
            text.Append(" AND series_id = @series");
            command.Parameters.AddWithValue("@series", query.SeriesId);
        }

        if (query.From is { } from)
        {
            text.Append(" AND at >= @from");
            command.Parameters.AddWithValue(
                "@from",
                from.ToUnixTimeMilliseconds()
            );
        }

        if (query.To is { } to)
        {
            text.Append(" AND at <= @to");
            command.Parameters.AddWithValue("@to", to.ToUnixTimeMilliseconds());
        }

        if (query.AfterAt is { } afterAt && query.AfterId is { } afterId)
        {
            text.Append(
                " AND (at < @afterAt OR (at = @afterAt AND id < @afterId))"
            );
            command.Parameters.AddWithValue(
                "@afterAt",
                afterAt.ToUnixTimeMilliseconds()
            );
            command.Parameters.AddWithValue("@afterId", afterId);
        }

        if (readings)
        {
            text.Append(" ORDER BY at DESC, id DESC");
        }

        text.Append(" LIMIT @limit");
        command.Parameters.AddWithValue("@limit", query.Limit);
        command.CommandText = text.ToString();
        List<StoredReadingDocument> found = [];
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            found.Add(ToStored(reader));
        }

        return found;
    }

    private async Task<SqliteConnection> OpenAsync(
        CancellationToken cancellationToken
    )
    {
        SqliteConnection connection = await _database.OpenAsync(
            cancellationToken
        );
        if (_tableReady)
        {
            return connection;
        }

        await _tableGate.WaitAsync(cancellationToken);
        try
        {
            if (!_tableReady)
            {
                await using SqliteCommand create = connection.CreateCommand();
                create.CommandText = """
                    CREATE TABLE IF NOT EXISTS reading_documents (
                        vessel_id  TEXT NOT NULL,
                        id         TEXT NOT NULL,
                        version    TEXT NOT NULL,
                        type       TEXT NOT NULL,
                        series_id  TEXT,
                        at         INTEGER,
                        expires_at INTEGER,
                        body       TEXT NOT NULL,
                        PRIMARY KEY (vessel_id, id)
                    ) WITHOUT ROWID;
                    CREATE INDEX IF NOT EXISTS reading_documents_series
                        ON reading_documents (vessel_id, series_id, at);
                    """;
                await create.ExecuteNonQueryAsync(cancellationToken);

                // The local stand-in for Cosmos's time-to-live.
                await using SqliteCommand sweep = connection.CreateCommand();
                sweep.CommandText =
                    "DELETE FROM reading_documents WHERE expires_at IS NOT NULL AND expires_at <= @now";
                sweep.Parameters.AddWithValue("@now", NowMs());
                await sweep.ExecuteNonQueryAsync(cancellationToken);
                _tableReady = true;
            }
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
        finally
        {
            _tableGate.Release();
        }

        return connection;
    }

    private long? Expiry(JsonObject document) =>
        document[ReadingDocumentMapping.TtlProperty] is { } ttl
            ? _clock
                .GetUtcNow()
                .AddSeconds(ttl.GetValue<int>())
                .ToUnixTimeMilliseconds()
            : null;

    private long NowMs() => _clock.GetUtcNow().ToUnixTimeMilliseconds();

    private static string IdOf(JsonObject document) =>
        document[ReadingDocumentMapping.IdProperty]!.GetValue<string>();

    private static StoredReadingDocument ToStored(SqliteDataReader reader) =>
        new(
            JsonNode.Parse(reader.GetString(0)) as JsonObject
                ?? throw new JsonException(
                    "A stored readings document is not a JSON object."
                ),
            reader.GetString(1)
        );

    private static void AddParameters(
        SqliteCommand command,
        string vesselId,
        JsonObject document
    )
    {
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue("@id", IdOf(document));
        command.Parameters.AddWithValue(
            "@version",
            Guid.NewGuid().ToString("D")
        );
        command.Parameters.AddWithValue(
            "@type",
            document[ReadingDocumentMapping.TypeProperty]!.GetValue<string>()
        );
        command.Parameters.AddWithValue(
            "@series",
            (object?)
                document[ReadingDocumentMapping.SeriesIdProperty]
                    ?.GetValue<string>()
                ?? DBNull.Value
        );
        command.Parameters.AddWithValue(
            "@at",
            (object?)
                document[ReadingDocumentMapping.AtProperty]?.GetValue<long>()
                ?? DBNull.Value
        );
        command.Parameters.AddWithValue("@body", document.ToJsonString());
    }
}
