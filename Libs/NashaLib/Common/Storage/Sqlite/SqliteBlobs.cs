/*
 * Module Name
 *
 *      SqliteBlobs.cs
 *
 * Reference
 *
 *      docs/architecture/common/storage.md
 *
 * Abstract
 *
 *      Local files in the SQLite file: a blob is named by a container and a
 *      name and its bytes sit in 512 KiB chunks, so no file is ever held whole
 *      in memory. A write stages its chunks under a fresh upload id, one short
 *      commit each (other requests are never held for the whole upload), and
 *      only one transaction makes the blob row point at them, so a half-written
 *      or failed write is never seen and the old bytes survive it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace NashaLib.Common;

internal sealed record SqliteBlobInfo(
    string Container,
    string Name,
    long Size,
    string? ContentType,
    IReadOnlyDictionary<string, string> Metadata,
    DateTimeOffset UpdatedAt
);

internal sealed class SqliteBlobWrite
{
    public string? ContentType { get; init; }

    public IReadOnlyDictionary<string, string>? Metadata { get; init; }

    // Never replace a blob that is there (content-addressed raw payloads).
    public bool CreateOnly { get; init; }

    // Refuse a stream longer than this, without keeping what was read.
    public long? MaxBytes { get; init; }
}

internal enum SqliteBlobWriteResult
{
    Written,
    AlreadyExists,
    TooLarge,
}

internal sealed class SqliteBlobs(SqliteDatabase database, TimeProvider clock)
{
    internal const int ChunkBytes = 512 * 1024;

    private static readonly TimeSpan _staleUpload = TimeSpan.FromHours(1);

    public async Task<SqliteBlobWriteResult> WriteAsync(
        string container,
        string name,
        Stream content,
        SqliteBlobWrite options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(options);

        await using SqliteConnection connection = await database.OpenAsync(
            cancellationToken
        );
        if (
            options.CreateOnly
            && await ExistsAsync(connection, container, name, cancellationToken)
        )
        {
            return SqliteBlobWriteResult.AlreadyExists;
        }

        string uploadId = Guid.NewGuid().ToString("N");
        try
        {
            long size = await StageAsync(
                connection,
                uploadId,
                content,
                options.MaxBytes,
                cancellationToken
            );
            if (size < 0)
            {
                await DropChunksAsync(connection, uploadId);
                return SqliteBlobWriteResult.TooLarge;
            }

            bool swapped = await SwapAsync(
                connection,
                container,
                name,
                uploadId,
                size,
                options,
                cancellationToken
            );
            if (!swapped)
            {
                await DropChunksAsync(connection, uploadId);
                return SqliteBlobWriteResult.AlreadyExists;
            }

            return SqliteBlobWriteResult.Written;
        }
        catch
        {
            await DropChunksAsync(connection, uploadId);
            throw;
        }
    }

    public async Task<SqliteBlobInfo?> FindAsync(
        string container,
        string name,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            SelectInfo + " WHERE container = $c AND name = $n";
        command.Parameters.AddWithValue("$c", container);
        command.Parameters.AddWithValue("$n", name);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        return await reader.ReadAsync(cancellationToken)
            ? ReadInfo(reader)
            : null;
    }

    public async IAsyncEnumerable<SqliteBlobInfo> ListAsync(
        string container,
        string prefix,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            SelectInfo
            + " WHERE container = $c AND "
            + PrefixRange(command, prefix)
            + " ORDER BY name";
        command.Parameters.AddWithValue("$c", container);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(
            cancellationToken
        );
        while (await reader.ReadAsync(cancellationToken))
        {
            yield return ReadInfo(reader);
        }
    }

    // A snapshot stream: the blob is read as it was when this returned, even
    // if it is overwritten or deleted meanwhile. The caller disposes it.
    public async Task<Stream?> OpenReadAsync(
        string container,
        string name,
        CancellationToken cancellationToken
    )
    {
        SqliteConnection connection = await database.OpenAsync(
            cancellationToken
        );
        try
        {
            await ExecuteAsync(connection, "BEGIN", cancellationToken);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText =
                "SELECT upload_id, size FROM blobs WHERE container = $c AND name = $n";
            command.Parameters.AddWithValue("$c", container);
            command.Parameters.AddWithValue("$n", name);
            await using SqliteDataReader reader =
                await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                await connection.DisposeAsync();
                return null;
            }

            return new ChunkStream(
                connection,
                reader.GetString(0),
                reader.GetInt64(1)
            );
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async Task<byte[]?> ReadHeadAsync(
        string container,
        string name,
        int count,
        CancellationToken cancellationToken
    )
    {
        await using Stream? stream = await OpenReadAsync(
            container,
            name,
            cancellationToken
        );
        if (stream is null)
        {
            return null;
        }

        byte[] head = new byte[(int)Math.Min(count, stream.Length)];
        await stream.ReadExactlyAsync(head, cancellationToken);
        return head;
    }

    public async Task<bool> DeleteAsync(
        string container,
        string name,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "DELETE FROM blobs WHERE container = $c AND name = $n";
        command.Parameters.AddWithValue("$c", container);
        command.Parameters.AddWithValue("$n", name);
        bool deleted =
            await command.ExecuteNonQueryAsync(cancellationToken) > 0;
        await SweepUnreferencedAsync(connection, cancellationToken);
        return deleted;
    }

    public async Task DeletePrefixAsync(
        string container,
        string prefix,
        CancellationToken cancellationToken
    )
    {
        await using SqliteConnection connection = await database.OpenAsync(
            cancellationToken
        );
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "DELETE FROM blobs WHERE container = $c AND "
            + PrefixRange(command, prefix);
        command.Parameters.AddWithValue("$c", container);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await SweepUnreferencedAsync(connection, cancellationToken);
    }

    private const string SelectInfo =
        "SELECT container, name, size, content_type, metadata, updated_at FROM blobs";

    // A range over the primary key, so a prefix never scans the container.
    private static string PrefixRange(SqliteCommand command, string prefix)
    {
        command.Parameters.AddWithValue("$lo", prefix);
        if (prefix.Length == 0)
        {
            return "name >= $lo";
        }

        command.Parameters.AddWithValue(
            "$hi",
            prefix[..^1] + (char)(prefix[^1] + 1)
        );
        return "name >= $lo AND name < $hi";
    }

    private static SqliteBlobInfo ReadInfo(SqliteDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt64(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            JsonSerializer.Deserialize<Dictionary<string, string>>(
                reader.GetString(4)
            ) ?? [],
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(5))
        );

    private static async Task<bool> ExistsAsync(
        SqliteConnection connection,
        string container,
        string name,
        CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT 1 FROM blobs WHERE container = $c AND name = $n";
        command.Parameters.AddWithValue("$c", container);
        command.Parameters.AddWithValue("$n", name);
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    // Each chunk is its own commit, so the write lock is never held for the
    // whole upload. Returns the size, or -1 over the limit.
    private async Task<long> StageAsync(
        SqliteConnection connection,
        string uploadId,
        Stream content,
        long? maxBytes,
        CancellationToken cancellationToken
    )
    {
        await using SqliteCommand insert = connection.CreateCommand();
        insert.CommandText =
            "INSERT INTO blob_chunks (upload_id, seq, data, staged_at) VALUES ($u, $s, $d, $t)";
        SqliteParameter data = insert.Parameters.Add("$d", SqliteType.Blob);
        SqliteParameter seq = insert.Parameters.Add("$s", SqliteType.Integer);
        insert.Parameters.AddWithValue("$u", uploadId);
        insert.Parameters.AddWithValue(
            "$t",
            clock.GetUtcNow().ToUnixTimeMilliseconds()
        );

        byte[] buffer = new byte[ChunkBytes];
        long size = 0;
        int chunkIdx = 0;
        while (true)
        {
            int filled = 0;
            int read;
            while (
                filled < buffer.Length
                && (
                    read = await content.ReadAsync(
                        buffer.AsMemory(filled),
                        cancellationToken
                    )
                ) > 0
            )
            {
                filled += read;
            }

            if (filled == 0)
            {
                return size;
            }

            size += filled;
            if (maxBytes is { } limit && size > limit)
            {
                return -1;
            }

            data.Value = filled == buffer.Length ? buffer : buffer[..filled];
            seq.Value = chunkIdx++;
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    // One short write transaction; false when CreateOnly lost to another
    // writer. The old chunks go afterwards.
    private async Task<bool> SwapAsync(
        SqliteConnection connection,
        string container,
        string name,
        string uploadId,
        long size,
        SqliteBlobWrite options,
        CancellationToken cancellationToken
    )
    {
        await ExecuteAsync(connection, "BEGIN IMMEDIATE", cancellationToken);
        string? oldUploadId;
        try
        {
            await using (SqliteCommand find = connection.CreateCommand())
            {
                find.CommandText =
                    "SELECT upload_id FROM blobs WHERE container = $c AND name = $n";
                find.Parameters.AddWithValue("$c", container);
                find.Parameters.AddWithValue("$n", name);
                oldUploadId =
                    await find.ExecuteScalarAsync(cancellationToken) as string;
            }

            if (oldUploadId is not null && options.CreateOnly)
            {
                await ExecuteAsync(connection, "ROLLBACK", cancellationToken);
                return false;
            }

            await using SqliteCommand upsert = connection.CreateCommand();
            upsert.CommandText = """
                INSERT INTO blobs (container, name, content_type, metadata, size, upload_id, updated_at)
                VALUES ($c, $n, $t, $m, $z, $u, $a)
                ON CONFLICT (container, name) DO UPDATE SET
                    content_type = excluded.content_type,
                    metadata = excluded.metadata,
                    size = excluded.size,
                    upload_id = excluded.upload_id,
                    updated_at = excluded.updated_at
                """;
            upsert.Parameters.AddWithValue("$c", container);
            upsert.Parameters.AddWithValue("$n", name);
            upsert.Parameters.AddWithValue(
                "$t",
                (object?)options.ContentType ?? DBNull.Value
            );
            upsert.Parameters.AddWithValue(
                "$m",
                JsonSerializer.Serialize(
                    options.Metadata ?? new Dictionary<string, string>()
                )
            );
            upsert.Parameters.AddWithValue("$z", size);
            upsert.Parameters.AddWithValue("$u", uploadId);
            upsert.Parameters.AddWithValue(
                "$a",
                clock.GetUtcNow().ToUnixTimeMilliseconds()
            );
            await upsert.ExecuteNonQueryAsync(cancellationToken);
            await ExecuteAsync(connection, "COMMIT", cancellationToken);
        }
        catch
        {
            await RollbackQuietlyAsync(connection);
            throw;
        }

        if (oldUploadId is not null)
        {
            await DropChunksAsync(connection, oldUploadId);
        }

        return true;
    }

    // Best effort and never cancelled: what is left behind is swept later.
    private static async Task DropChunksAsync(
        SqliteConnection connection,
        string uploadId
    )
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "DELETE FROM blob_chunks WHERE upload_id = $u";
        command.Parameters.AddWithValue("$u", uploadId);
        await command.ExecuteNonQueryAsync(CancellationToken.None);
    }

    // Chunks no blob points at and that no upload can still be writing (a
    // crash left them).
    private async Task SweepUnreferencedAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM blob_chunks
            WHERE staged_at < $cutoff
              AND upload_id NOT IN (SELECT upload_id FROM blobs)
            """;
        command.Parameters.AddWithValue(
            "$cutoff",
            (clock.GetUtcNow() - _staleUpload).ToUnixTimeMilliseconds()
        );
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task RollbackQuietlyAsync(SqliteConnection connection)
    {
        try
        {
            await ExecuteAsync(connection, "ROLLBACK", CancellationToken.None);
        }
        catch (SqliteException)
        {
            // No transaction is open: the failure was in BEGIN or COMMIT.
        }
    }

    // Seekable (chunks are all ChunkBytes long but the last), with one chunk
    // in memory at a time. Holds a read snapshot on its own connection until
    // disposed.
    private sealed class ChunkStream(
        SqliteConnection connection,
        string uploadId,
        long length
    ) : Stream
    {
        private byte[] _chunk = [];
        private long _chunkIdx = -1;
        private long _position;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => _position;
            set =>
                _position =
                    value < 0
                        ? throw new ArgumentOutOfRangeException(nameof(value))
                        : value;
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            if (_position >= length || buffer.IsEmpty)
            {
                return 0;
            }

            long wanted = _position / ChunkBytes;
            if (wanted != _chunkIdx)
            {
                _chunk = await LoadAsync(wanted, cancellationToken);
                _chunkIdx = wanted;
            }

            int offset = (int)(_position % ChunkBytes);
            int count = Math.Min(buffer.Length, _chunk.Length - offset);
            _chunk.AsMemory(offset, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException("Read it asynchronously.");

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => length + offset,
            };
            return _position;
        }

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override ValueTask DisposeAsync()
        {
            _chunk = [];
            return connection.DisposeAsync();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _chunk = [];
                connection.Dispose();
            }

            base.Dispose(disposing);
        }

        private async Task<byte[]> LoadAsync(
            long chunkIdx,
            CancellationToken cancellationToken
        )
        {
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText =
                "SELECT data FROM blob_chunks WHERE upload_id = $u AND seq = $s";
            command.Parameters.AddWithValue("$u", uploadId);
            command.Parameters.AddWithValue("$s", chunkIdx);
            return
                await command.ExecuteScalarAsync(cancellationToken)
                    is byte[] chunk
                ? chunk
                : throw new InvalidDataException(
                    $"Chunk {chunkIdx} of the stored file is missing."
                );
        }
    }
}
