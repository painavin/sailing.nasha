/*
 * Module Name
 *
 *      ArchiveFileStore.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4
 *
 * Abstract
 *
 *      Creates an archive file (mode 0600, unfinished name) and opens one
 *      read-only, refusing anything that is not exactly the archive schema.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NashaLib.Common;

namespace NashaLib.Export;

public sealed class ArchiveFileStore : IArchiveFiles
{
    internal static readonly JsonSerializerOptions Json = new(
        JsonSerializerDefaults.Web
    );

    private static readonly Lazy<IReadOnlyDictionary<string, string>> _schema =
        new(ReadReferenceSchema);

    public async Task<Result<IArchiveWriter>> CreateAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();

        string finalPath = Path.GetFullPath(path);
        string unfinished = finalPath + ArchiveFileFormat.UnfinishedSuffix;
        if (File.Exists(finalPath))
        {
            return Error.Conflict(
                $"{finalPath} already exists: delete it or pick another name."
            );
        }

        if (File.Exists(unfinished))
        {
            return Error.Conflict(
                $"{unfinished} is left from an earlier export: delete it."
            );
        }

        string? folder = Path.GetDirectoryName(finalPath);
        if (!string.IsNullOrEmpty(folder))
        {
            CreateFolder(folder);
        }

        // 0600 from the first byte: SQLite then writes into this file, and
        // its journal copies the mode.
        FileStreamOptions options = new()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode =
                UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (FileStream created = new(unfinished, options)) { }

        SqliteConnection connection = new(
            ConnectionString(unfinished, SqliteOpenMode.ReadWrite)
        );
        try
        {
            await connection.OpenAsync(cancellationToken);
            ArchiveSchema.Create(connection);
            await using SqliteCommand sync = connection.CreateCommand();
            sync.CommandText = "PRAGMA synchronous = FULL;";
            await sync.ExecuteNonQueryAsync(cancellationToken);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        return new ArchiveFileWriter(connection, unfinished, finalPath);
    }

    public async Task<Result<IArchiveReader>> OpenAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string full = Path.GetFullPath(path);
        if (full.EndsWith(ArchiveFileFormat.UnfinishedSuffix))
        {
            return Error.Validation(
                "An unfinished export is not an archive: delete it and export again."
            );
        }

        if (!File.Exists(full))
        {
            return Error.NotFound($"There is no archive file at {full}.");
        }

        SqliteConnection connection = new(
            ConnectionString(full, SqliteOpenMode.ReadOnly)
        );
        try
        {
            await connection.OpenAsync(cancellationToken);
            string? refusal = await RefusalAsync(connection, cancellationToken);
            if (refusal is not null)
            {
                await connection.DisposeAsync();
                return Error.Validation(refusal);
            }
        }
        catch (SqliteException)
        {
            // A file that is not a database fails on its first statement.
            await connection.DisposeAsync();
            return Error.Validation(
                "The file is not an SV Nasha archive: it is not a readable "
                    + "SQLite database."
            );
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        return new ArchiveFileReader(connection, full);
    }

    private static void CreateFolder(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
            return;
        }

        Directory.CreateDirectory(
            folder,
            UnixFileMode.UserRead
                | UnixFileMode.UserWrite
                | UnixFileMode.UserExecute
        );
    }

    internal static string ConnectionString(string path, SqliteOpenMode mode) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
        }.ToString();

    private static async Task<string?> RefusalAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken
    )
    {
        long applicationId = await PragmaAsync(
            connection,
            "application_id",
            cancellationToken
        );
        if (applicationId != ArchiveFileFormat.ApplicationId)
        {
            return "The file is not an SV Nasha archive (another "
                + "application_id).";
        }

        long version = await PragmaAsync(
            connection,
            "user_version",
            cancellationToken
        );
        if (version != ArchiveFileFormat.Version)
        {
            return $"The archive is format version {version}; this tool "
                + $"reads version {ArchiveFileFormat.Version}.";
        }

        // Every object must be in the schema with its exact SQL: an extra
        // table, view or trigger, or an altered table, is refused.
        Dictionary<string, string> found = [];
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT type, name, sql FROM sqlite_master "
            + "WHERE name NOT LIKE 'sqlite\\_autoindex\\_%' ESCAPE '\\'";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            string key = reader.GetString(0) + " " + reader.GetString(1);
            found[key] = reader.IsDBNull(2)
                ? string.Empty
                : reader.GetString(2);
        }

        foreach ((string key, string sql) in found)
        {
            if (
                !_schema.Value.TryGetValue(key, out string? expected)
                || expected != sql
            )
            {
                return $"The archive holds {key}, which is not in the archive "
                    + "schema.";
            }
        }

        foreach (string key in _schema.Value.Keys)
        {
            if (!found.ContainsKey(key))
            {
                return $"The archive lacks {key}.";
            }
        }

        return null;
    }

    private static async Task<long> PragmaAsync(
        SqliteConnection connection,
        string name,
        CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"PRAGMA {name};";
        return Convert.ToInt64(
            await command.ExecuteScalarAsync(cancellationToken)
        );
    }

    private static Dictionary<string, string> ReadReferenceSchema()
    {
        using SqliteConnection connection = new(
            "Data Source=:memory:;Pooling=False"
        );
        connection.Open();
        ArchiveSchema.Create(connection);
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT type, name, sql FROM sqlite_master "
            + "WHERE sql IS NOT NULL";
        using SqliteDataReader reader = command.ExecuteReader();
        Dictionary<string, string> schema = [];
        while (reader.Read())
        {
            schema[reader.GetString(0) + " " + reader.GetString(1)] =
                reader.GetString(2);
        }

        return schema;
    }
}
