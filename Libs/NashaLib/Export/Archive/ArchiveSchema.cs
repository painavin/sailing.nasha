/*
 * Module Name
 *
 *      ArchiveSchema.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4.1
 *
 * Abstract
 *
 *      The SQL of the archive file, and the call that makes an empty one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.Data.Sqlite;

namespace NashaLib.Export;

public static class ArchiveSchema
{
    // Anything in a file that is not in this list is refused by the reader.
    public const string Sql = """
        CREATE TABLE manifest (
            id   INTEGER PRIMARY KEY CHECK (id = 1),
            json TEXT NOT NULL
        );
        CREATE TABLE documents (
            container TEXT NOT NULL,
            vessel_id TEXT NOT NULL,
            id        TEXT NOT NULL,
            type      TEXT NOT NULL,
            body      TEXT NOT NULL,
            PRIMARY KEY (container, vessel_id, id)
        ) WITHOUT ROWID;
        CREATE INDEX documents_by_type
            ON documents (container, vessel_id, type);
        CREATE TABLE settings (
            key  TEXT NOT NULL PRIMARY KEY,
            body TEXT NOT NULL
        ) WITHOUT ROWID;
        CREATE TABLE files (
            container    TEXT NOT NULL,
            name         TEXT NOT NULL,
            content_type TEXT NULL,
            metadata     TEXT NOT NULL,
            size         INTEGER NOT NULL,
            sha256       TEXT NOT NULL,
            PRIMARY KEY (container, name)
        ) WITHOUT ROWID;
        CREATE TABLE file_chunks (
            container TEXT NOT NULL,
            name      TEXT NOT NULL,
            seq       INTEGER NOT NULL,
            data      BLOB NOT NULL,
            PRIMARY KEY (container, name, seq)
        ) WITHOUT ROWID;
        CREATE TABLE audit_entries (
            vessel_id      TEXT NOT NULL,
            entry_id       TEXT NOT NULL,
            at             INTEGER NOT NULL,
            actor          TEXT NOT NULL,
            action         TEXT NOT NULL,
            target_type    TEXT NOT NULL,
            target_id      TEXT NOT NULL,
            parent_id      TEXT NULL,
            changed_fields TEXT NOT NULL,
            PRIMARY KEY (vessel_id, entry_id)
        ) WITHOUT ROWID;
        """;

    public static void Create(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            $"PRAGMA application_id = {ArchiveFileFormat.ApplicationId};"
            + $"PRAGMA user_version = {ArchiveFileFormat.Version};"
            + "PRAGMA journal_mode = DELETE;"
            + "PRAGMA foreign_keys = ON;"
            + Sql;
        command.ExecuteNonQuery();
    }
}
