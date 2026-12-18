/*
 * Module Name
 *
 *      MediaFilesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-media.md section 6
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *
 * Abstract
 *
 *      The checks shared by note files and post photos: magic numbers, the
 *      photo type and size, file names, the download header. Moved from
 *      NoteMediaFacts with the code.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class MediaFilesFacts
{
    [Theory]
    [InlineData(
        "image/jpeg",
        new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00 },
        true
    )]
    [InlineData("image/jpeg", new byte[] { 0xFF, 0xD8, 0x00 }, false)]
    [InlineData("image/jpeg", new byte[] { 0x89, 0x50, 0x4E, 0x47 }, false)]
    [InlineData("image/jpeg", new byte[0], false)]
    [InlineData("IMAGE/JPEG", new byte[] { 0xFF, 0xD8, 0xFF }, true)]
    [InlineData(
        "application/pdf",
        new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31 },
        true
    )]
    [InlineData(
        "application/pdf",
        new byte[] { 0x25, 0x50, 0x44, 0x46, 0x31 },
        false
    )]
    [InlineData("application/pdf", new byte[] { 0xFF, 0xD8, 0xFF }, false)]
    [InlineData("image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47 }, false)]
    public void MagicNumbersMustMatchTheDeclaredType(
        string type,
        byte[] head,
        bool matches
    ) => Assert.Equal(matches, MediaFiles.SignatureMatches(type, head));

    [Fact]
    public void WebpNeedsRiffAndWebpWithTheSizeBetween()
    {
        Assert.True(
            MediaFiles.SignatureMatches(
                "image/webp",
                [.. "RIFF"u8, 1, 2, 3, 4, .. "WEBP"u8, 0]
            )
        );
        Assert.False(
            MediaFiles.SignatureMatches(
                "image/webp",
                [.. "RIFF"u8, 1, 2, 3, 4, .. "WAVE"u8]
            )
        );
        Assert.False(
            MediaFiles.SignatureMatches(
                "image/webp",
                [.. "RIFX"u8, 1, 2, 3, 4, .. "WEBP"u8]
            )
        );
        Assert.False(
            MediaFiles.SignatureMatches(
                "image/webp",
                [.. "RIFF"u8, 1, 2, 3, 4, .. "WEB"u8]
            )
        );
        Assert.False(
            MediaFiles.SignatureMatches("image/webp", [0xFF, 0xD8, 0xFF])
        );
    }

    [Theory]
    [InlineData("image/jpeg", true)]
    [InlineData("image/webp", true)]
    [InlineData("IMAGE/WEBP", true)]
    [InlineData("image/png", false)]
    [InlineData("application/pdf", false)]
    [InlineData(null, false)]
    public void APhotoIsJpegOrWebpOnly(string? type, bool valid) =>
        Assert.Equal(valid, MediaFiles.PhotoTypeProblem(type) is null);

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1_000_000, true)]
    [InlineData(1_000_001, false)]
    [InlineData(-1, false)]
    public void APhotoSizeIsExactAtTheLimit(long size, bool valid) =>
        Assert.Equal(
            valid,
            MediaFiles.PhotoSizeProblem(
                size,
                new MediaLimits(1_000_000, 50L * 1024 * 1024)
            )
                is null
        );

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("winch.jpg", true)]
    [InlineData("bad\nname.jpg", false)]
    public void AFileNameNeedsTextWithNoControlCharacters(
        string? name,
        bool valid
    ) => Assert.Equal(valid, MediaFiles.FileNameProblem(name) is null);

    [Fact]
    public void AFileNameLimitIsExact()
    {
        Assert.Null(
            MediaFiles.FileNameProblem(
                new string('n', MediaFiles.MaxFileNameLength)
            )
        );
        Assert.NotNull(
            MediaFiles.FileNameProblem(
                new string('n', MediaFiles.MaxFileNameLength + 1)
            )
        );
    }

    [Fact]
    public void TheDispositionCannotInjectAHeader()
    {
        string header = MediaFiles.ContentDisposition(
            "a\"; x=y\r\nSet-Cookie: z.jpg"
        );

        Assert.DoesNotContain('\r', header);
        Assert.DoesNotContain('\n', header);
        Assert.DoesNotContain('"', header);
        Assert.StartsWith(
            "inline; filename*=UTF-8''",
            header,
            StringComparison.Ordinal
        );
    }
}
