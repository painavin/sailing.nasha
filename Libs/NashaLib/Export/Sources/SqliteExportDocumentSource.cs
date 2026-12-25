/*
 * Module Name
 *
 *      SqliteExportDocumentSource.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *
 * Abstract
 *
 *      The documents of one container in the Local SQLite file, one table
 *      per container, read in id order. A table not made yet is empty.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NashaLib.Common;

namespace NashaLib.Export;

// The tables are the stores' own (SqliteDatabase, SqliteReadingDocuments,
// SqlitePostDocuments, SqliteGpsFixStore).
internal static class SqliteExportQueries
{
    public static readonly SqliteExportQuery Logbook = new(
        "documents",
        "SELECT body FROM documents WHERE vessel_id = @vessel ORDER BY id",
        "SELECT COUNT(*) FROM documents WHERE vessel_id = @vessel"
    );

    public static readonly SqliteExportQuery Content = new(
        "post_documents",
        "SELECT body FROM post_documents WHERE vessel_id = @vessel ORDER BY id",
        "SELECT COUNT(*) FROM post_documents WHERE vessel_id = @vessel"
    );

    // Expired rows are gone from Cosmos too, so they are not exported.
    public static readonly SqliteExportQuery Readings = new(
        "reading_documents",
        "SELECT body FROM reading_documents WHERE vessel_id = @vessel AND (expires_at IS NULL OR expires_at > @now) ORDER BY id",
        "SELECT COUNT(*) FROM reading_documents WHERE vessel_id = @vessel AND (expires_at IS NULL OR expires_at > @now)"
    );

    public static readonly SqliteExportQuery Telemetry = new(
        "gps_fixes",
        "SELECT body FROM gps_fixes WHERE vessel_id = @vessel ORDER BY day, id",
        "SELECT COUNT(*) FROM gps_fixes WHERE vessel_id = @vessel"
    );
}

internal sealed record SqliteExportQuery(
    string Table,
    string Select,
    string Count
);

internal sealed class SqliteExportDocumentSource(
    string containerName,
    SqliteExportQuery query,
    SqliteDatabase database,
    TimeProvider clock
) : IExportDocumentSource
{
    public string ContainerName => containerName;

    public async Task<int> CountAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await database.OpenAsync(
            cancellationToken
        );
        if (!await TableExistsAsync(connection, cancellationToken))
        {
            return 0;
        }

        await using SqliteCommand command = Command(
            connection,
            query.Count,
            vesselId
        );
        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken)
        );
    }

    public async IAsyncEnumerable<ExportDocument> ReadAsync(
        string vesselId,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await database.OpenAsync(
            cancellationToken
        );
        if (!await TableExistsAsync(connection, cancellationToken))
        {
            yield break;
        }

        await using SqliteCommand command = Command(
            connection,
            query.Select,
            vesselId
        );
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            yield return ExportDocuments.From(reader.GetString(0));
        }
    }

    private SqliteCommand Command(
        SqliteConnection connection,
        string text,
        string vesselId
    )
    {
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = text;
        command.Parameters.AddWithValue("@vessel", vesselId);
        if (text.Contains("@now", StringComparison.Ordinal))
        {
            command.Parameters.AddWithValue(
                "@now",
                clock.GetUtcNow().ToUnixTimeMilliseconds()
            );
        }

        return command;
    }

    private async Task<bool> TableExistsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = @name";
        command.Parameters.AddWithValue("@name", query.Table);
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }
}
