/*
 * Module Name
 *
 *      RawPayloadName.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      The one place a raw payload's name is made and checked:
 *      `raw/{source}/{yyyy}/{MM}/{sha256-first-16}.{ext}.gz`. The hash is of
 *      the uncompressed content, so gzip settings never change a name.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace NashaLib.Tracking;

public static partial class RawPayloadName
{
    public const int HashLength = 16;

    [GeneratedRegex(
        @"^raw/[a-z0-9_-]{1,100}/\d{4}/\d{2}/[0-9a-f]{16}\.[a-z0-9]{1,8}\.gz$",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex NamePattern();

    public static bool IsValid(string? name) =>
        name is not null && NamePattern().IsMatch(name);

    // Date is the UTC date the caller chose (first GPS fix, else receipt); the
    // same file imported later still gets the same name.
    public static string For(RawPayloadUpload upload)
    {
        ArgumentNullException.ThrowIfNull(upload);

        string hash = Convert.ToHexStringLower(
            SHA256.HashData(upload.Payload.Content.Span)
        )[..HashLength];
        DateTimeOffset date = upload.Date.ToUniversalTime();
        string name = string.Create(
            CultureInfo.InvariantCulture,
            $"raw/{upload.Source}/{date.Year:0000}/{date.Month:00}/{hash}.{ExtensionOf(upload.Payload)}.gz"
        );
        return IsValid(name)
            ? name
            : throw new ArgumentException(
                "The source is not a valid raw payload source name.",
                nameof(upload)
            );
    }

    public static byte[] Compress(ReadOnlyMemory<byte> content)
    {
        using MemoryStream output = new();
        using (
            GZipStream gzip = new(
                output,
                CompressionLevel.Optimal,
                leaveOpen: true
            )
        )
        {
            gzip.Write(content.Span);
        }

        return output.ToArray();
    }

    // The extension of the original file name when it is a short plain one,
    // else from the content type, else `bin`.
    private static string ExtensionOf(RawPayload payload)
    {
        string fromFile = Path.GetExtension(payload.FileName ?? string.Empty)
            .TrimStart('.')
            .ToLowerInvariant();
        if (
            fromFile.Length is >= 1 and <= 8
            && fromFile.All(character =>
                char.IsAsciiLetterLower(character)
                || char.IsAsciiDigit(character)
            )
        )
        {
            return fromFile;
        }

        string type = (payload.ContentType ?? string.Empty)
            .Split(';')[0]
            .Trim()
            .ToLowerInvariant();
        return type switch
        {
            "application/json" => "json",
            "application/xml"
            or "text/xml"
            or "application/vnd.google-earth.kml+xml" => "xml",
            "text/plain" => "txt",
            "text/csv" => "csv",
            _ when type.EndsWith("+json", StringComparison.Ordinal) => "json",
            _ when type.EndsWith("+xml", StringComparison.Ordinal) => "xml",
            _ => "bin",
        };
    }
}
