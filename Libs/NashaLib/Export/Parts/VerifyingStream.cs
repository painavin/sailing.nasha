/*
 * Module Name
 *
 *      VerifyingStream.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.5
 *
 * Abstract
 *
 *      Reads an archived file and checks its size and SHA-256 as the
 *      bytes pass, failing on the last read so an upload never commits.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Export;

internal sealed class VerifyingStream(Stream inner, long size, string sha256)
    : Stream
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(
        HashAlgorithmName.SHA256
    );
    private long _seen;
    private bool _checked;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => size;

    public override long Position
    {
        get => _seen;
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        int read = await inner.ReadAsync(buffer, cancellationToken);
        Take(buffer.Span[..read], read);
        return read;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        int read = inner.Read(buffer, offset, count);
        Take(buffer.AsSpan(offset, read), read);
        return read;
    }

    private void Take(ReadOnlySpan<byte> bytes, int read)
    {
        if (read > 0)
        {
            _seen += read;
            _hash.AppendData(bytes);
            if (_seen > size)
            {
                throw new InvalidDataException(
                    "The archived file is longer than its recorded size."
                );
            }

            return;
        }

        if (_checked)
        {
            return;
        }

        _checked = true;
        string actual = Convert.ToHexStringLower(_hash.GetHashAndReset());
        if (
            _seen != size
            || !string.Equals(
                actual,
                sha256,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            throw new InvalidDataException(
                "The archived file does not match its recorded size and SHA-256; it was not uploaded."
            );
        }
    }

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) =>
        throw new NotSupportedException();

    public override void SetLength(long value) =>
        throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hash.Dispose();
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
