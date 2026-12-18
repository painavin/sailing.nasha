/*
 * Module Name
 *
 *      SqlitePostDocuments.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-storage.md section 3
 *      docs/architecture/content/post-storage.md section 6
 *
 * Abstract
 *
 *      IPostDocuments over a local SQLite file, so CosmosPostStore runs
 *      unchanged on Local. One row per post in its own table (the logbook's
 *      documents table never sees a post), a new random version on every write;
 *      a list reads the vessel's posts and filters them with PostListing.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NashaLib.Common;

namespace NashaLib.Content;

internal sealed class SqlitePostDocuments : IPostDocuments
{
    private readonly SqliteDatabase _database;

    private readonly SemaphoreSlim _tableGate = new(1, 1);

    private bool _tableReady;

    public SqlitePostDocuments(SqliteDatabase database)
    {
        _database = database
            ?? throw new ArgumentNullException(nameof(database));
    }

    public async Task<StoredPostDocument?> ReadAsync(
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
            "SELECT body, version FROM post_documents WHERE vessel_id = @vessel AND id = @id";
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue("@id", id);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        return await reader.ReadAsync(cancellationToken)
            ? ToStored(reader)
            : null;
    }

    public async Task<PostWriteStatus> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO post_documents (vessel_id, id, version, body) VALUES (@vessel, @id, @version, @body)
            ON CONFLICT (vessel_id, id) DO NOTHING
            """;
        AddParameters(command, vesselId, document, NewVersion());
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1
            ? PostWriteStatus.Ok
            : PostWriteStatus.AlreadyExists;
    }

    public async Task<PostWriteStatus> ReplaceAsync(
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
        command.CommandText =
            "UPDATE post_documents SET version = @version, body = @body WHERE vessel_id = @vessel AND id = @id AND version = @ifMatch";
        AddParameters(command, vesselId, document, NewVersion());
        command.Parameters.AddWithValue("@ifMatch", version);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 1)
        {
            return PostWriteStatus.Ok;
        }

        // Only to tell a lost race from a post that is gone; it decides nothing
        // about the write.
        await using SqliteCommand exists = connection.CreateCommand();
        exists.CommandText =
            "SELECT 1 FROM post_documents WHERE vessel_id = @vessel AND id = @id";
        exists.Parameters.AddWithValue("@vessel", vesselId);
        exists.Parameters.AddWithValue(
            "@id",
            document[PostDocumentMapping.IdProperty]!.GetValue<string>()
        );
        return await exists.ExecuteScalarAsync(cancellationToken) is null
            ? PostWriteStatus.NotFound
            : PostWriteStatus.VersionChanged;
    }

    public async Task<PostWriteStatus> DeleteAsync(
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
            "DELETE FROM post_documents WHERE vessel_id = @vessel AND id = @id";
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue("@id", id);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1
            ? PostWriteStatus.Ok
            : PostWriteStatus.NotFound;
    }

    public async Task<IReadOnlyList<JsonObject>> QueryAsync(
        PostQuery query,
        PostCursor? after,
        int take,
        CancellationToken cancellationToken
    )
    {
        List<JsonObject> all = [];
        await using SqliteConnection connection = await OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT body, version FROM post_documents WHERE vessel_id = @vessel";
        command.Parameters.AddWithValue("@vessel", query.VesselId);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            all.Add(ToStored(reader).Body);
        }

        return PostListing.Select(
            all,
            PostDocumentMapping.ToPost,
            query,
            after,
            take
        );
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
                    CREATE TABLE IF NOT EXISTS post_documents (
                        vessel_id TEXT NOT NULL,
                        id        TEXT NOT NULL,
                        version   TEXT NOT NULL,
                        body      TEXT NOT NULL,
                        PRIMARY KEY (vessel_id, id)
                    ) WITHOUT ROWID
                    """;
                await create.ExecuteNonQueryAsync(cancellationToken);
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

    private static StoredPostDocument ToStored(SqliteDataReader reader) =>
        new(
            JsonNode.Parse(reader.GetString(0)) as JsonObject
                ?? throw new JsonException(
                    "A stored post is not a JSON object."
                ),
            reader.GetString(1)
        );

    private static void AddParameters(
        SqliteCommand command,
        string vesselId,
        JsonObject document,
        string version
    )
    {
        command.Parameters.AddWithValue("@vessel", vesselId);
        command.Parameters.AddWithValue(
            "@id",
            document[PostDocumentMapping.IdProperty]!.GetValue<string>()
        );
        command.Parameters.AddWithValue("@version", version);
        command.Parameters.AddWithValue("@body", document.ToJsonString());
    }

    private static string NewVersion() => Guid.NewGuid().ToString("D");
}
