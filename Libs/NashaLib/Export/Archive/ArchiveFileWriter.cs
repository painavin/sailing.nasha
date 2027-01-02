/*
 * Module Name
 *
 *      ArchiveFileWriter.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4
 *
 * Abstract
 *
 *      Writes the unfinished archive file in short transactions; a file is
 *      streamed in chunks and never held whole in memory.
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
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NashaLib.Common;

namespace NashaLib.Export;

internal sealed class ArchiveFileWriter : IArchiveWriter
{
    private readonly SqliteConnection _connection;

    private readonly string _finalPath;

    private bool _sealed;

    public ArchiveFileWriter(
        SqliteConnection connection,
        string unfinishedPath,
        string finalPath
    )
    {
        _connection = connection;
        Path = unfinishedPath;
        _finalPath = finalPath;
    }

    public string Path { get; }

    public async Task AddDocumentsAsync(
        IReadOnlyList<ArchiveDocument> documents,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(documents);
        EnsureOpen();

        await using SqliteTransaction transaction = (SqliteTransaction)
            await _connection.BeginTransactionAsync(cancellationToken);
        await using SqliteCommand command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "INSERT INTO documents (container, vessel_id, id, type, body) "
            + "VALUES ($c, $v, $i, $t, $b)";
        SqliteParameter container = command.Parameters.Add(
            "$c",
            SqliteType.Text
        );
        SqliteParameter vessel = command.Parameters.Add("$v", SqliteType.Text);
        SqliteParameter id = command.Parameters.Add("$i", SqliteType.Text);
        SqliteParameter type = command.Parameters.Add("$t", SqliteType.Text);
        SqliteParameter body = command.Parameters.Add("$b", SqliteType.Text);
        foreach (ArchiveDocument document in documents)
        {
            container.Value = document.Container;
            vessel.Value = document.VesselId;
            id.Value = document.Id;
            type.Value = document.Type;
            body.Value = document.Body;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<ArchiveFileInfo> AddFileAsync(
        string container,
        string name,
        string? contentType,
        IReadOnlyDictionary<string, string> metadata,
        Stream content,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(container);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(content);
        EnsureOpen();

        using IncrementalHash hash = IncrementalHash.CreateHash(
            HashAlgorithmName.SHA256
        );
        byte[] buffer = new byte[ArchiveFileFormat.ChunkBytes];
        long size = 0;
        int seq = 0;
        SqliteTransaction? transaction = null;
        try
        {
            while (true)
            {
                int read = await content.ReadAtLeastAsync(
                    buffer,
                    buffer.Length,
                    throwOnEndOfStream: false,
                    cancellationToken
                );
                if (read == 0)
                {
                    break;
                }

                hash.AppendData(buffer, 0, read);
                size += read;
                transaction ??= (SqliteTransaction)
                    await _connection.BeginTransactionAsync(cancellationToken);
                await InsertChunkAsync(
                    transaction,
                    container,
                    name,
                    seq++,
                    buffer.AsMemory(0, read),
                    cancellationToken
                );
                if (seq % ArchiveFileFormat.ChunkCommitEvery == 0)
                {
                    await transaction.CommitAsync(cancellationToken);
                    await transaction.DisposeAsync();
                    transaction = null;
                }
            }

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }

        string sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
        SortedDictionary<string, string> sorted = new(
            metadata.ToDictionary(pair => pair.Key, pair => pair.Value),
            StringComparer.Ordinal
        );
        await using SqliteCommand row = _connection.CreateCommand();
        row.CommandText =
            "INSERT INTO files "
            + "(container, name, content_type, metadata, size, sha256) "
            + "VALUES ($c, $n, $t, $m, $s, $h)";
        row.Parameters.AddWithValue("$c", container);
        row.Parameters.AddWithValue("$n", name);
        row.Parameters.AddWithValue("$t", (object?)contentType ?? DBNull.Value);
        row.Parameters.AddWithValue(
            "$m",
            JsonSerializer.Serialize(sorted, ArchiveFileStore.Json)
        );
        row.Parameters.AddWithValue("$s", size);
        row.Parameters.AddWithValue("$h", sha256);
        await row.ExecuteNonQueryAsync(cancellationToken);
        return new ArchiveFileInfo(
            container,
            name,
            contentType,
            sorted,
            size,
            sha256
        );
    }

    public async Task AddSettingsAsync(
        IReadOnlyList<ArchiveSettingRow> settings,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(settings);
        EnsureOpen();

        await using SqliteTransaction transaction = (SqliteTransaction)
            await _connection.BeginTransactionAsync(cancellationToken);
        await using SqliteCommand command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "INSERT INTO settings (key, body) VALUES ($k, $b)";
        SqliteParameter key = command.Parameters.Add("$k", SqliteType.Text);
        SqliteParameter body = command.Parameters.Add("$b", SqliteType.Text);
        foreach (ArchiveSettingRow setting in settings)
        {
            key.Value = setting.Key;
            body.Value = setting.Body;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task AddAuditEntriesAsync(
        IReadOnlyList<AuditRecord> records,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(records);
        EnsureOpen();
        if (records.Any(record => record.Imported is not null))
        {
            // An imported entry is that site's history, not this one's.
            throw new ArgumentException(
                "An imported audit entry is never written to an archive.",
                nameof(records)
            );
        }

        await using SqliteTransaction transaction = (SqliteTransaction)
            await _connection.BeginTransactionAsync(cancellationToken);
        await using SqliteCommand command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "INSERT INTO audit_entries (vessel_id, entry_id, at, actor, "
            + "action, target_type, target_id, parent_id, changed_fields) "
            + "VALUES ($v, $e, $at, $a, $ac, $tt, $ti, $p, $cf)";
        SqliteParameter vessel = command.Parameters.Add("$v", SqliteType.Text);
        SqliteParameter entry = command.Parameters.Add("$e", SqliteType.Text);
        SqliteParameter at = command.Parameters.Add("$at", SqliteType.Integer);
        SqliteParameter actor = command.Parameters.Add("$a", SqliteType.Text);
        SqliteParameter action = command.Parameters.Add("$ac", SqliteType.Text);
        SqliteParameter targetType = command.Parameters.Add(
            "$tt",
            SqliteType.Text
        );
        SqliteParameter targetId = command.Parameters.Add(
            "$ti",
            SqliteType.Text
        );
        SqliteParameter parent = command.Parameters.Add("$p", SqliteType.Text);
        SqliteParameter fields = command.Parameters.Add("$cf", SqliteType.Text);
        foreach (AuditRecord record in records)
        {
            AuditEntry value = record.Entry;
            vessel.Value = value.VesselId;
            entry.Value = record.EntryId;
            at.Value = value.At.ToUnixTimeMilliseconds();
            actor.Value = value.Actor;
            action.Value = value.Action;
            targetType.Value = value.TargetType;
            targetId.Value = value.TargetId;
            parent.Value = (object?)value.ParentId ?? DBNull.Value;
            fields.Value = JsonSerializer.Serialize(
                value.ChangedFields,
                ArchiveFileStore.Json
            );
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<Result<string>> SealAsync(
        ArchiveFileManifest manifest,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(manifest);
        EnsureOpen();

        await using (SqliteCommand row = _connection.CreateCommand())
        {
            row.CommandText = "INSERT INTO manifest (id, json) VALUES (1, $j)";
            row.Parameters.AddWithValue(
                "$j",
                JsonSerializer.Serialize(manifest, ArchiveFileStore.Json)
            );
            await row.ExecuteNonQueryAsync(cancellationToken);
        }

        string integrity;
        await using (SqliteCommand check = _connection.CreateCommand())
        {
            check.CommandText = "PRAGMA integrity_check;";
            integrity = Convert.ToString(
                await check.ExecuteScalarAsync(cancellationToken)
            )!;
        }

        if (integrity != "ok")
        {
            return Error.Validation(
                $"The archive failed SQLite's integrity check: {integrity}"
            );
        }

        // Closing first releases the file so it can be flushed to disk.
        await _connection.CloseAsync();
        _sealed = true;
        await using (
            FileStream file = new(
                Path,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None
            )
        )
        {
            file.Flush(flushToDisk: true);
        }

        if (File.Exists(_finalPath))
        {
            return Error.Conflict(
                $"{_finalPath} appeared while the export ran: the finished "
                    + $"file stays at {Path}."
            );
        }

        File.Move(Path, _finalPath);
        return _finalPath;
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    private async Task InsertChunkAsync(
        SqliteTransaction transaction,
        string container,
        string name,
        int seq,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "INSERT INTO file_chunks (container, name, seq, data) "
            + "VALUES ($c, $n, $s, $d)";
        command.Parameters.AddWithValue("$c", container);
        command.Parameters.AddWithValue("$n", name);
        command.Parameters.AddWithValue("$s", seq);
        command.Parameters.AddWithValue("$d", data.ToArray());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private void EnsureOpen()
    {
        if (_sealed)
        {
            throw new InvalidOperationException(
                "The archive file is sealed; nothing more can be written."
            );
        }
    }
}
