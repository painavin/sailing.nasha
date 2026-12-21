/*
 * Module Name
 *
 *      MediaFiles.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-media.md section 6
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *
 * Abstract
 *
 *      Pure checks shared by note files and post photos: the allowed types, the
 *      size of a photo, the magic numbers read after the upload, and the
 *      download header. Moved out of NoteMedia unchanged.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using NashaLib.Settings;

namespace NashaLib.Common;

public static class MediaFiles
{
    public const string JpegType = "image/jpeg";

    public const string WebpType = "image/webp";

    public const string PdfType = "application/pdf";

    // Enough bytes for every signature below (WebP's is the longest: 12).
    public const int HeadBytes = 16;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Longest attachment file name",
        "characters"
    )]
    public const int MaxFileNameLength = 255;

    private static readonly byte[] _jpeg = [0xFF, 0xD8, 0xFF];

    private static readonly byte[] _pdf = "%PDF-"u8.ToArray();

    public static string? FileNameProblem(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "Each file needs a file name.";
        }

        return
            fileName.Length > MaxFileNameLength || fileName.Any(char.IsControl)
            ? $"A file name can be at most {MaxFileNameLength} characters, with no control characters."
            : null;
    }

    // RFC 6266: inline, with the name percent-encoded so no header can be
    // injected through it.
    public static string ContentDisposition(string fileName) =>
        $"inline; filename*=UTF-8''{Uri.EscapeDataString(fileName)}";

    // A photo is JPEG or WebP (the browser re-encodes everything else); MIME
    // types are case-insensitive (RFC 2045).
    public static string? PhotoTypeProblem(string? contentType) =>
        IsType(contentType, JpegType) || IsType(contentType, WebpType)
            ? null
            : "A photo must be image/jpeg or image/webp.";

    public static string? PhotoSizeProblem(long sizeBytes, MediaLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);

        return sizeBytes >= 1 && sizeBytes <= limits.MaxPhotoBytes
            ? null
            : $"A photo must be between 1 byte and {limits.MaxPhotoBytes:N0} bytes; the browser shrinks it first.";
    }

    // Magic numbers, so a renamed file can't pass as a photo or a PDF: JPEG
    // FFD8FF, WebP RIFF....WEBP, PDF %PDF-.
    public static bool SignatureMatches(
        string? contentType,
        ReadOnlySpan<byte> head
    )
    {
        if (IsType(contentType, JpegType))
        {
            return head.StartsWith(_jpeg);
        }

        if (IsType(contentType, WebpType))
        {
            return head.Length >= 12
                && head[..4].SequenceEqual("RIFF"u8)
                && head.Slice(8, 4).SequenceEqual("WEBP"u8);
        }

        return IsType(contentType, PdfType) && head.StartsWith(_pdf);
    }

    // A post holds photos and PDFs.
    public static string? PostMediaTypeProblem(string? contentType) =>
        IsType(contentType, JpegType)
        || IsType(contentType, WebpType)
        || IsType(contentType, PdfType)
            ? null
            : "A file must be image/jpeg, image/webp or application/pdf.";

    public static string? PostMediaSizeProblem(
        string? contentType,
        long sizeBytes,
        MediaLimits limits
    )
    {
        ArgumentNullException.ThrowIfNull(limits);

        return IsType(contentType, PdfType)
            ? sizeBytes >= 1 && sizeBytes <= limits.MaxDocumentBytes
                ? null
                : $"A PDF must be between 1 byte and {limits.MaxDocumentBytes:N0} bytes."
            : PhotoSizeProblem(sizeBytes, limits);
    }

    public static bool IsType(string? contentType, string expected) =>
        string.Equals(
            contentType,
            expected,
            StringComparison.OrdinalIgnoreCase
        );
}
