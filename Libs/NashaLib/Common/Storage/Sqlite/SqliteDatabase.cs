/*
 * Module Name
 *
 *      SqliteDatabase.cs
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 8
 *
 * Abstract
 *
 *      The local SQLite file behind the Local stores (documents, audit log,
 *      GPS fixes, secrets and files): Local only, so NashaWeb and NashaApp can
 *      share data that survives a restart. One short-lived connection per operation (no pool, so the file
 *      can be deleted any time); WAL and a busy timeout let two processes use
 *      it at once.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NashaLib.Settings;

namespace NashaLib.Common;

internal sealed class SqliteDatabase
{
    // How long a writer waits for another process's write to finish.
    [FixedLimit(
        FixedLimitArea.Retries,
        "How long a writer waits for another process's write in the local database"
    )]
    internal static readonly TimeSpan BusyTimeout = TimeSpan.FromSeconds(30);

    // The repo's solution file marks its root.
    private const string RootMarker = "Nasha.sln";

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS documents (
            vessel_id  TEXT NOT NULL,
            id         TEXT NOT NULL,
            type       TEXT NOT NULL,
            project_id TEXT NULL,
            etag       TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            body       TEXT NOT NULL,
            PRIMARY KEY (vessel_id, id)
        ) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS documents_by_type ON documents (vessel_id, type, project_id);
        CREATE TABLE IF NOT EXISTS audit_log (
            seq            INTEGER PRIMARY KEY AUTOINCREMENT,
            entry_id       TEXT NOT NULL UNIQUE,
            at             TEXT NOT NULL,
            actor          TEXT NOT NULL,
            vessel_id      TEXT NOT NULL,
            action         TEXT NOT NULL,
            target_type    TEXT NOT NULL,
            target_id      TEXT NOT NULL,
            parent_id      TEXT NULL,
            changed_fields TEXT NOT NULL,
            imported       TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS audit_by_time ON audit_log (vessel_id, at DESC, entry_id DESC);
        CREATE INDEX IF NOT EXISTS audit_by_target ON audit_log (vessel_id, target_id, at DESC);
        CREATE INDEX IF NOT EXISTS audit_by_parent ON audit_log (vessel_id, parent_id, at DESC);
        CREATE INDEX IF NOT EXISTS audit_by_action ON audit_log (vessel_id, action, at DESC);
        CREATE TABLE IF NOT EXISTS gps_fixes (
            vessel_id TEXT NOT NULL,
            day       TEXT NOT NULL,
            id        TEXT NOT NULL,
            source    TEXT NOT NULL,
            time_ms   INTEGER NOT NULL,
            body      TEXT NOT NULL,
            PRIMARY KEY (vessel_id, day, id)
        ) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS gps_fixes_by_time ON gps_fixes (vessel_id, time_ms);
        CREATE TABLE IF NOT EXISTS secrets (
            name       TEXT NOT NULL PRIMARY KEY,
            value      TEXT NOT NULL,
            updated_at TEXT NOT NULL
        ) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS blobs (
            container    TEXT NOT NULL,
            name         TEXT NOT NULL,
            content_type TEXT NULL,
            metadata     TEXT NOT NULL,
            size         INTEGER NOT NULL,
            upload_id    TEXT NOT NULL,
            updated_at   INTEGER NOT NULL,
            PRIMARY KEY (container, name)
        ) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS blob_chunks (
            upload_id TEXT NOT NULL,
            seq       INTEGER NOT NULL,
            data      BLOB NOT NULL,
            staged_at INTEGER NOT NULL,
            PRIMARY KEY (upload_id, seq)
        );
        """;

    private readonly string _connectionString;

    private readonly SemaphoreSlim _schemaGate = new(1, 1);

    private bool _ready;

    public SqliteDatabase(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        Path = System.IO.Path.GetFullPath(path);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = (int)BusyTimeout.TotalSeconds,
        }.ToString();
    }

    public string Path { get; }

    // A relative path is under the repo root (found from the working folder,
    // then the app's folder), so every host agrees.
    public static string ResolvePath(
        string path,
        string workingDirectory,
        string appDirectory
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (System.IO.Path.IsPathRooted(path))
        {
            return path;
        }

        string root = FindRoot(workingDirectory)
            ?? FindRoot(appDirectory)
            ?? throw new InvalidOperationException(
                $"Can't find the repo root ({RootMarker}) above '{workingDirectory}' to place '{path}'; set {StorageOptions.SectionName}:{nameof(StorageOptions.SqlitePath)} to an absolute path."
            );
        return System.IO.Path.Combine(root, path);
    }

    public async Task<SqliteConnection> OpenAsync(
        CancellationToken cancellationToken
    )
    {
        await EnsureSchemaAsync(cancellationToken);
        return await OpenRawAsync(cancellationToken);
    }

    private async Task EnsureSchemaAsync(CancellationToken cancellationToken)
    {
        if (_ready)
        {
            return;
        }

        await _schemaGate.WaitAsync(cancellationToken);
        try
        {
            if (_ready)
            {
                return;
            }

            if (System.IO.Path.GetDirectoryName(Path) is { Length: > 0 } folder)
            {
                System.IO.Directory.CreateDirectory(folder);
            }

            await using SqliteConnection connection = await OpenRawAsync(
                cancellationToken
            );
            // WAL is stored in the file, so it only needs setting once; readers
            // then don't block the writer.
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL;" + Schema;
            await command.ExecuteNonQueryAsync(cancellationToken);
            _ready = true;
        }
        finally
        {
            _schemaGate.Release();
        }
    }

    private async Task<SqliteConnection> OpenRawAsync(
        CancellationToken cancellationToken
    )
    {
        SqliteConnection connection = new(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText =
                $"PRAGMA busy_timeout={(int)BusyTimeout.TotalMilliseconds};";
            await command.ExecuteNonQueryAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static string? FindRoot(string start)
    {
        for (
            DirectoryInfo? folder = new(start);
            folder is not null;
            folder = folder.Parent
        )
        {
            if (
                File.Exists(System.IO.Path.Combine(folder.FullName, RootMarker))
            )
            {
                return folder.FullName;
            }
        }

        return null;
    }
}
