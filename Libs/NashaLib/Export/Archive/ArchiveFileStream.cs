/*
 * Module Name
 *
 *      ArchiveFileStream.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4
 *
 * Abstract
 *
 *      A read-only, seekable stream over one file's chunks; one chunk is in
 *      memory at a time.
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

namespace NashaLib.Export;

internal sealed class ArchiveFileStream : Stream
{
    private readonly SqliteConnection _connection;

    private readonly string _container;

    private readonly string _name;

    private byte[]? _chunk;

    private long _chunkIdx = -1;

    private long _position;

    public ArchiveFileStream(
        SqliteConnection connection,
        string container,
        string name,
        long length
    )
    {
        _connection = connection;
        _container = container;
        _name = name;
        Length = length;
    }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length { get; }

    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        int total = 0;
        while (total < buffer.Length && _position < Length)
        {
            long chunkIdx = _position / ArchiveFileFormat.ChunkBytes;
            byte[] chunk = Load(chunkIdx);
            int inChunk = (int)(_position % ArchiveFileFormat.ChunkBytes);
            int take = Math.Min(buffer.Length - total, chunk.Length - inChunk);
            chunk.AsSpan(inChunk, take).CopyTo(buffer[total..]);
            total += take;
            _position += take;
        }

        return total;
    }

    public override Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken
    ) => Task.FromResult(Read(buffer.AsSpan(offset, count)));

    public override ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    ) => ValueTask.FromResult(Read(buffer.Span));

    public override long Seek(long offset, SeekOrigin origin)
    {
        long target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => Length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        ArgumentOutOfRangeException.ThrowIfNegative(target);
        _position = target;
        return target;
    }

    public override void Flush() { }

    public override void SetLength(long value) =>
        throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();

    private byte[] Load(long chunkIdx)
    {
        if (_chunk is not null && _chunkIdx == chunkIdx)
        {
            return _chunk;
        }

        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText =
            "SELECT data FROM file_chunks "
            + "WHERE container = $c AND name = $n AND seq = $s";
        command.Parameters.AddWithValue("$c", _container);
        command.Parameters.AddWithValue("$n", _name);
        command.Parameters.AddWithValue("$s", chunkIdx);
        byte[] data =
            command.ExecuteScalar() as byte[]
            ?? throw new InvalidDataException(
                $"Chunk {chunkIdx} of {_container}/{_name} is missing."
            );
        long expected = Math.Min(
            ArchiveFileFormat.ChunkBytes,
            Length - (chunkIdx * ArchiveFileFormat.ChunkBytes)
        );
        if (data.Length != expected)
        {
            throw new InvalidDataException(
                $"Chunk {chunkIdx} of {_container}/{_name} holds "
                    + $"{data.Length} bytes, not {expected}."
            );
        }

        _chunk = data;
        _chunkIdx = chunkIdx;
        return data;
    }
}
