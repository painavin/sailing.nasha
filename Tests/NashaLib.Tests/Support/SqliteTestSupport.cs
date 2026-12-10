/*
 * Module Name
 *
 *      SqliteTestSupport.cs
 *
 * Abstract
 *
 *      A temporary SQLite file for a test class (decision #48), deleted with its -wal and -shm files afterwards.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;

using NashaLib.Storage;
using NashaLib.Storage.Sqlite;

namespace NashaLib.Tests;

internal sealed class TempSqliteFile : IDisposable
{
    public TempSqliteFile()
    {
        Folder = Path.Combine(Path.GetTempPath(), $"nasha-sqlite-{Guid.NewGuid():N}");
        DatabasePath = Path.Combine(Folder, "nasha.db");
    }

    public string Folder { get; }

    public string DatabasePath { get; }

    public SqliteDatabase NewDatabase() => new(DatabasePath);

    public void Dispose()
    {
        if (System.IO.Directory.Exists(Folder))
        {
            System.IO.Directory.Delete(Folder, recursive: true);
        }
    }
}
