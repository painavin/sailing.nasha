/*
 * Module Name
 *
 *      ArchiveFileRoundTripFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 4.1
 *      docs/architecture/export/sqlite-archive.md section 12
 *
 * Abstract
 *
 *      A multi-megabyte file goes into the archive and comes back byte for
 *      byte, read and written a chunk at a time and never held whole.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class ArchiveFileRoundTripFacts
{
    // Past one commit group (64 chunks) and not a whole number of chunks.
    private const long Size =
        (
            (long)ArchiveFileFormat.ChunkBytes
            * (ArchiveFileFormat.ChunkCommitEvery + 3)
        ) + 12345;

    private static CancellationToken None => CancellationToken.None;

    private static byte At(long position) =>
        (byte)((position * 31) + (position >> 9));

    private static string ExpectedSha()
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(
            HashAlgorithmName.SHA256
        );
        byte[] block = new byte[64 * 1024];
        for (long start = 0; start < Size; start += block.Length)
        {
            int count = (int)Math.Min(block.Length, Size - start);
            for (int byteIdx = 0; byteIdx < count; byteIdx++)
            {
                block[byteIdx] = At(start + byteIdx);
            }

            hash.AppendData(block, 0, count);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    // Generated on the fly; remembers the biggest read asked of it.
    private sealed class PatternStream : Stream
    {
        private long _position;

        public int LargestRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            LargestRead = Math.Max(LargestRead, count);
            int take = (int)Math.Min(count, Size - _position);
            for (int byteIdx = 0; byteIdx < take; byteIdx++)
            {
                buffer[offset + byteIdx] = At(_position + byteIdx);
            }

            _position += take;
            return take;
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task AMultiMegabyteFileRoundTripsAChunkAtATime()
    {
        using ArchiveTempFolder folder = new();
        string path = folder.File("big.sqlite");
        PatternStream source = new();
        ArchiveFileInfo written;
        Result<IArchiveWriter> created =
            await new ArchiveFileStore().CreateAsync(path, None);
        await using (IArchiveWriter writer = created.Value)
        {
            written = await writer.AddFileAsync(
                "media",
                "nasha/big",
                "application/octet-stream",
                new Dictionary<string, string>(),
                source,
                None
            );
            await writer.SealAsync(
                ArchiveTestData.Manifest(0, 0, 1, Size, 0, 0),
                None
            );
        }

        Assert.Equal(Size, written.Size);
        Assert.Equal(ExpectedSha(), written.Sha256);
        Assert.True(source.LargestRead <= ArchiveFileFormat.ChunkBytes);

        Result<IArchiveReader> opened = await new ArchiveFileStore().OpenAsync(
            path,
            None
        );
        await using IArchiveReader reader = opened.Value;
        ArchiveVerification verification =
            await new ArchiveVerifier().VerifyAsync(reader, None);
        Assert.True(
            verification.IsValid,
            string.Join("; ", verification.Problems)
        );
        ArchiveCounts counts = verification.Counts;
        Assert.Equal(Size, counts.FileBytes);

        await using Stream content = await reader.OpenFileAsync(
            "media",
            "nasha/big",
            None
        );
        Assert.True(content.CanSeek);
        Assert.Equal(Size, content.Length);
        using IncrementalHash hash = IncrementalHash.CreateHash(
            HashAlgorithmName.SHA256
        );
        byte[] block = new byte[100_000];
        int read;
        while ((read = await content.ReadAsync(block, None)) > 0)
        {
            hash.AppendData(block, 0, read);
        }

        Assert.Equal(
            written.Sha256,
            Convert.ToHexStringLower(hash.GetHashAndReset())
        );

        // A seek across a chunk boundary lands on the right byte.
        long seekTo = ArchiveFileFormat.ChunkBytes - 2;
        content.Seek(seekTo, SeekOrigin.Begin);
        byte[] four = new byte[4];
        await content.ReadExactlyAsync(four, None);
        for (int byteIdx = 0; byteIdx < four.Length; byteIdx++)
        {
            Assert.Equal(At(seekTo + byteIdx), four[byteIdx]);
        }

        content.Seek(-3, SeekOrigin.End);
        Assert.Equal(3, await content.ReadAsync(block, None));
        Assert.Equal(0, await content.ReadAsync(block, None));
    }

    [Fact]
    public async Task AnEmptyFileHasNoChunksAndReadsAsEmpty()
    {
        using ArchiveTempFolder folder = new();
        string path = folder.File("empty.sqlite");
        Result<IArchiveWriter> created =
            await new ArchiveFileStore().CreateAsync(path, None);
        await using (IArchiveWriter writer = created.Value)
        {
            ArchiveFileInfo info = await writer.AddFileAsync(
                "raw",
                "e",
                null,
                new Dictionary<string, string>(),
                new MemoryStream(),
                None
            );
            Assert.Equal(0, info.Size);
            await writer.SealAsync(
                ArchiveTestData.Manifest(0, 0, 1, 0, 0, 0),
                None
            );
        }

        Result<IArchiveReader> opened = await new ArchiveFileStore().OpenAsync(
            path,
            None
        );
        await using IArchiveReader reader = opened.Value;
        ArchiveVerification verification =
            await new ArchiveVerifier().VerifyAsync(reader, None);
        Assert.True(
            verification.IsValid,
            string.Join("; ", verification.Problems)
        );
        await using Stream content = await reader.OpenFileAsync(
            "raw",
            "e",
            None
        );
        Assert.Equal(0, content.ReadByte() is -1 ? 0 : 1);
    }

    [Fact]
    public async Task AMissingFileIsNotFound()
    {
        using ArchiveTempFolder folder = new();
        string path = await ArchiveTestData.SmallAsync(folder.File("a.sqlite"));
        Result<IArchiveReader> opened = await new ArchiveFileStore().OpenAsync(
            path,
            None
        );
        await using IArchiveReader reader = opened.Value;

        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            reader.OpenFileAsync("media", "nope", None)
        );
    }
}
