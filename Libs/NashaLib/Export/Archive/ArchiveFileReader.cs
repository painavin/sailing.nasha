/*
 * Module Name
 *
 *      ArchiveFileReader.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4
 *
 * Abstract
 *
 *      Reads an opened archive file in key order; a file comes back as a
 *      seekable stream that holds one chunk at a time.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NashaLib.Common;

namespace NashaLib.Export;

internal sealed class ArchiveFileReader : IArchiveReader
{
    // A list of problems longer than this is cut and the rest counted.
    private const int MaxProblems = 100;

    private readonly SqliteConnection _connection;

    public ArchiveFileReader(SqliteConnection connection, string path)
    {
        _connection = connection;
        Path = path;
    }

    public string Path { get; }

    public async Task<ArchiveFileManifest?> ReadManifestAsync(
        CancellationToken cancellationToken
    )
    {
        string? json = await ScalarAsync<string>(
            "SELECT json FROM manifest WHERE id = 1",
            cancellationToken
        );
        if (json is null)
        {
            return null;
        }

        ArchiveFileManifest manifest =
            JsonSerializer.Deserialize<ArchiveFileManifest>(
                json,
                ArchiveFileStore.Json
            ) ?? throw new InvalidDataException("The manifest row is empty.");
        if (
            manifest.Format != ArchiveFileFormat.Format
            || manifest.Version != ArchiveFileFormat.Version
        )
        {
            throw new InvalidDataException(
                $"The manifest says {manifest.Format} version "
                    + $"{manifest.Version}; this tool reads "
                    + $"{ArchiveFileFormat.Format} version "
                    + $"{ArchiveFileFormat.Version}."
            );
        }

        return manifest;
    }

    public async IAsyncEnumerable<ArchiveDocument> ReadDocumentsAsync(
        string? container,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText =
            "SELECT container, vessel_id, id, type, body FROM documents "
            + "WHERE $c IS NULL OR container = $c "
            + "ORDER BY container, vessel_id, id";
        command.Parameters.AddWithValue(
            "$c",
            (object?)container ?? DBNull.Value
        );
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            yield return new ArchiveDocument(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4)
            );
        }
    }

    public async IAsyncEnumerable<ArchiveFileInfo> ReadFileIndexAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText =
            "SELECT container, name, content_type, metadata, size, sha256 "
            + "FROM files ORDER BY container, name";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            yield return ToFileInfo(reader);
        }
    }

    public async Task<Stream> OpenFileAsync(
        string container,
        string name,
        CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText =
            "SELECT size FROM files WHERE container = $c AND name = $n";
        command.Parameters.AddWithValue("$c", container);
        command.Parameters.AddWithValue("$n", name);
        object? size = await command.ExecuteScalarAsync(cancellationToken);
        if (size is null)
        {
            throw new FileNotFoundException(
                $"The archive has no file {container}/{name}."
            );
        }

        return new ArchiveFileStream(
            _connection,
            container,
            name,
            Convert.ToInt64(size)
        );
    }

    public async IAsyncEnumerable<ArchiveSettingRow> ReadSettingsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "SELECT key, body FROM settings ORDER BY key";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            yield return new ArchiveSettingRow(
                reader.GetString(0),
                reader.GetString(1)
            );
        }
    }

    public async IAsyncEnumerable<AuditRecord> ReadAuditEntriesAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText =
            "SELECT vessel_id, entry_id, at, actor, action, target_type, "
            + "target_id, parent_id, changed_fields FROM audit_entries "
            + "ORDER BY vessel_id, entry_id";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            string[] fields = JsonSerializer.Deserialize<string[]>(
                reader.GetString(8),
                ArchiveFileStore.Json
            ) ?? [];
            yield return new AuditRecord(
                reader.GetString(1),
                new AuditEntry(
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2)),
                    reader.GetString(3),
                    reader.GetString(0),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6),
                    fields
                )
                {
                    ParentId = reader.IsDBNull(7) ? null : reader.GetString(7),
                }
            );
        }
    }

    public async Task<ArchiveCounts> CountAsync(
        CancellationToken cancellationToken
    )
    {
        Dictionary<string, Dictionary<string, int>> types = new(
            StringComparer.Ordinal
        );
        await using (SqliteCommand command = _connection.CreateCommand())
        {
            command.CommandText =
                "SELECT container, type, COUNT(*) FROM documents "
                + "GROUP BY container, type ORDER BY container, type";
            await using SqliteDataReader reader =
                await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                string container = reader.GetString(0);
                if (
                    !types.TryGetValue(
                        container,
                        out Dictionary<string, int>? ofContainer
                    )
                )
                {
                    ofContainer = new Dictionary<string, int>(
                        StringComparer.Ordinal
                    );
                    types[container] = ofContainer;
                }

                ofContainer[reader.GetString(1)] = reader.GetInt32(2);
            }
        }

        SortedDictionary<string, ArchiveContainerCount> documents = new(
            StringComparer.Ordinal
        );
        foreach (
            (string container, Dictionary<string, int> ofContainer) in types
        )
        {
            documents[container] = new ArchiveContainerCount(
                ofContainer.Values.Sum(),
                ofContainer
            );
        }

        return new ArchiveCounts(
            documents,
            await ScalarAsync<int>(
                "SELECT COUNT(*) FROM files",
                cancellationToken
            ),
            await ScalarAsync<long>(
                "SELECT COALESCE(SUM(size), 0) FROM files",
                cancellationToken
            ),
            await ScalarAsync<int>(
                "SELECT COUNT(*) FROM settings",
                cancellationToken
            ),
            await ScalarAsync<int>(
                "SELECT COUNT(*) FROM audit_entries",
                cancellationToken
            ),
            await ChunkProblemsAsync(cancellationToken)
        );
    }

    public async Task<string> IntegrityCheckAsync(
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await ScalarAsync<string>(
                "PRAGMA integrity_check;",
                cancellationToken
            ) ?? "no answer";
        }
        catch (SqliteException exception)
        {
            return exception.Message;
        }
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    private async Task<IReadOnlyList<string>> ChunkProblemsAsync(
        CancellationToken cancellationToken
    )
    {
        List<string> problems = [];
        int more = 0;
        await using (SqliteCommand command = _connection.CreateCommand())
        {
            // The chunks must be seq 0..n-1 and add up to the listed size.
            command.CommandText = """
                SELECT f.container, f.name, f.size, COUNT(c.seq),
                    COALESCE(SUM(LENGTH(c.data)), 0),
                    COALESCE(MIN(c.seq), 0), COALESCE(MAX(c.seq), -1)
                FROM files f LEFT JOIN file_chunks c
                    ON c.container = f.container AND c.name = f.name
                GROUP BY f.container, f.name
                """;
            await using SqliteDataReader reader =
                await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                long size = reader.GetInt64(2);
                long count = reader.GetInt64(3);
                long total = reader.GetInt64(4);
                bool whole =
                    total == size
                    && reader.GetInt64(5) == 0
                    && reader.GetInt64(6) == count - 1
                    && (size == 0) == (count == 0);
                if (!whole)
                {
                    Add(
                        problems,
                        ref more,
                        $"file {reader.GetString(0)}/{reader.GetString(1)} "
                            + $"lists {size} bytes but its {count} chunks "
                            + $"hold {total} or are not in sequence"
                    );
                }
            }
        }

        await using (SqliteCommand command = _connection.CreateCommand())
        {
            command.CommandText = """
                SELECT DISTINCT c.container, c.name FROM file_chunks c
                WHERE NOT EXISTS (
                    SELECT 1 FROM files f
                    WHERE f.container = c.container AND f.name = c.name)
                ORDER BY c.container, c.name
                """;
            await using SqliteDataReader reader =
                await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                Add(
                    problems,
                    ref more,
                    $"chunks of {reader.GetString(0)}/{reader.GetString(1)} "
                        + "have no files row"
                );
            }
        }

        if (more > 0)
        {
            problems.Add($"and {more} more file problems");
        }

        return problems;
    }

    private static void Add(List<string> problems, ref int more, string problem)
    {
        if (problems.Count < MaxProblems)
        {
            problems.Add(problem);
        }
        else
        {
            more++;
        }
    }

    private async Task<T?> ScalarAsync<T>(
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        object? value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull
            ? default
            : (T)Convert.ChangeType(value, typeof(T));
    }

    private static ArchiveFileInfo ToFileInfo(SqliteDataReader reader)
    {
        SortedDictionary<string, string> metadata = new(
            JsonSerializer.Deserialize<Dictionary<string, string>>(
                reader.GetString(3),
                ArchiveFileStore.Json
            ) ?? [],
            StringComparer.Ordinal
        );
        return new ArchiveFileInfo(
            reader.GetString(0),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            metadata,
            reader.GetInt64(4),
            reader.GetString(5)
        );
    }
}
