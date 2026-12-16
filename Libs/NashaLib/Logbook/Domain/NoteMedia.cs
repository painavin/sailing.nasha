/*
 * Module Name
 *
 *      NoteMedia.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/tracking/gps-fix-privacy.md section 1
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/logbook/logbook.md section 9
 *
 * Abstract
 *
 *      Pure rules for the photos and PDFs on a project note: what may be uploaded, the blob's name, the
 *      magic numbers checked after the upload, capture data's ranges and who may see it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using NashaLib.Common;

namespace NashaLib.Logbook;

// One file as the caller described it before uploading; the server sets the id and the status.
public sealed class NoteUploadInput(NoteAttachmentKind kind, string? fileName, string? contentType, long sizeBytes)
{
    public NoteAttachmentKind Kind { get; } = kind;

    public string? FileName { get; } = fileName;

    public string? ContentType { get; } = contentType;

    public long SizeBytes { get; } = sizeBytes;

    public string? Caption { get; init; }

    public AttachmentCapture? Capture { get; init; }
}

// The largest photo and PDF a new upload may be (the Nasha:Media settings).
public sealed record MediaLimits(long MaxPhotoBytes, long MaxDocumentBytes)
{
    public static MediaLimits Default { get; } = new(LogbookLimits.DefaultMaxPhotoBytes, LogbookLimits.DefaultMaxPdfMiB * 1024L * 1024);

    // The range ends: what a stored file is checked against, so a lowered setting leaves existing notes valid.
    public static MediaLimits Ceiling { get; } = new(LogbookLimits.CeilingMaxPhotoBytes, LogbookLimits.CeilingMaxPdfMiB * 1024L * 1024);
}

public static class NoteMedia
{
    public const string JpegType = "image/jpeg";

    public const string WebpType = "image/webp";

    public const string PdfType = "application/pdf";

    // Enough bytes for every signature below (WebP's is the longest: 12).
    public const int HeadBytes = 16;

    private static readonly byte[] _jpeg = [0xFF, 0xD8, 0xFF];

    private static readonly byte[] _pdf = "%PDF-"u8.ToArray();

    // The server picks it, so a caller can never aim an upload at another note's or vessel's file.
    public static string BlobName(string vesselId, string noteId, string attachmentId) => $"{NotePrefix(vesselId, noteId)}{attachmentId}";

    public static string NotePrefix(string vesselId, string noteId) => $"{vesselId}/{noteId}/";

    // The shape BlobName makes; Local stores check it so a path can never leave their folder.
    public static bool IsValidBlobName(string? name)
    {
        string[]? parts = name?.Split('/');
        return parts is [string vessel, string note, string attachment]
            && Vessels.IsKnown(vessel)
            && IsId(note)
            && IsId(attachment);
    }

    // The ids of a name BlobName made, or false for any other shape.
    public static bool TryParseBlobName(string? name, out string noteId, out string attachmentId)
    {
        noteId = attachmentId = string.Empty;
        if (!IsValidBlobName(name))
        {
            return false;
        }

        string[] parts = name!.Split('/');
        (noteId, attachmentId) = (parts[1], parts[2]);
        return true;
    }

    // RFC 6266: inline, with the name percent-encoded so no header can be injected through it.
    public static string ContentDisposition(string fileName) => $"inline; filename*=UTF-8''{Uri.EscapeDataString(fileName)}";

    private static bool IsId(string text) => text.Length == 32 && text.All(char.IsAsciiHexDigitLower);

    // gps-fix-privacy section 1/S7: where a photo was taken is for Owner and Editors only, never Crew and never public.
    public static bool CanSeeCapture(IReadOnlySet<Role> effectiveRoles)
    {
        ArgumentNullException.ThrowIfNull(effectiveRoles);

        return RoleRules.Satisfies(effectiveRoles, Role.Editor);
    }

    // A file that fails here is refused before a slot is issued. Field names are the request's wire names.
    public static Result ValidateUpload(NoteUploadInput input, MediaLimits limits)
    {
        ArgumentNullException.ThrowIfNull(input);

        Dictionary<string, string[]> errors = new(StringComparer.Ordinal);
        if (input.Kind is not (NoteAttachmentKind.Photo or NoteAttachmentKind.Document))
        {
            errors["kind"] = ["A file is a Photo or a Document."];
        }

        AddProblem(errors, "fileName", FileNameProblem(input.FileName));
        AddProblem(errors, "contentType", ContentTypeProblem(input.Kind, input.ContentType));
        AddProblem(errors, "sizeBytes", SizeProblem(input.Kind, input.SizeBytes, limits));
        AddProblem(errors, "caption", CaptionProblem(input.Caption));
        foreach ((string? field, string? message) in CaptureProblems(input.Capture))
        {
            AddProblem(errors, field, message);
        }

        return errors.Count == 0 ? Result.Success() : Error.Validation(errors);
    }

    // Null when the file is fine as stored; used for Pending and Ready files alike. Checks the range ends, so lowering the setting never invalidates a stored file.
    public static string? FileProblem(NoteAttachment file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return FileNameProblem(file.FileName)
            ?? ContentTypeProblem(file.Kind, file.ContentType)
            ?? SizeProblem(file.Kind, file.SizeBytes, MediaLimits.Ceiling)
            ?? CaptionProblem(file.Caption)
            ?? CaptureProblems(file.Capture).Select(problem => problem.Message).FirstOrDefault();
    }

    public static string? FileNameProblem(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "Each file needs a file name.";
        }

        return fileName.Length > LogbookLimits.MaxFileNameLength || HasControl(fileName)
            ? $"A file name can be at most {LogbookLimits.MaxFileNameLength} characters, with no control characters."
            : null;
    }

    // A photo is JPEG or WebP (the browser re-encodes everything else, photos-and-attachments section 1); MIME types are case-insensitive (RFC 2045).
    public static string? ContentTypeProblem(NoteAttachmentKind kind, string? contentType) => kind switch
    {
        NoteAttachmentKind.Photo when IsType(contentType, JpegType) || IsType(contentType, WebpType) => null,
        NoteAttachmentKind.Photo => "A photo must be image/jpeg or image/webp.",
        NoteAttachmentKind.Document when IsType(contentType, PdfType) => null,
        NoteAttachmentKind.Document => "A document must be a PDF (application/pdf).",
        _ => "A file is a photo or a PDF.",
    };

    public static string? SizeProblem(NoteAttachmentKind kind, long sizeBytes, MediaLimits limits) => kind switch
    {
        NoteAttachmentKind.Photo => sizeBytes >= 1 && sizeBytes <= limits.MaxPhotoBytes
            ? null
            : $"A photo must be between 1 byte and {limits.MaxPhotoBytes:N0} bytes; the browser shrinks it first.",
        NoteAttachmentKind.Document => sizeBytes >= 1 && sizeBytes <= limits.MaxDocumentBytes
            ? null
            : $"A PDF must be between 1 byte and {limits.MaxDocumentBytes / (1024 * 1024)} MiB.",
        _ => "A file is a photo or a PDF.",
    };

    public static string? CaptionProblem(string? caption) =>
        caption is not null && (caption.Length > LogbookLimits.MaxCaptionLength || HasControl(caption))
            ? $"A caption can be at most {LogbookLimits.MaxCaptionLength} characters, on one line."
            : null;

    // Both coordinates or neither, within range and finite; a time must be UTC. The messages never repeat the values.
    public static IReadOnlyList<(string Field, string Message)> CaptureProblems(AttachmentCapture? capture)
    {
        List<(string, string)> problems = new();
        if (capture is null)
        {
            return problems;
        }

        if (capture.CapturedAt is { } at && at.Offset != TimeSpan.Zero)
        {
            problems.Add(("capture.capturedAt", "Dates must be in UTC."));
        }

        if (capture.Latitude is null != capture.Longitude is null)
        {
            problems.Add(("capture", "Send the latitude and the longitude together, or neither."));
        }

        if (capture.Latitude is { } latitude && !(latitude is >= -90 and <= 90))
        {
            problems.Add(("capture.latitude", "The latitude must be from -90 to 90."));
        }

        if (capture.Longitude is { } longitude && !(longitude is >= -180 and <= 180))
        {
            problems.Add(("capture.longitude", "The longitude must be from -180 to 180."));
        }

        return problems;
    }

    // An empty capture is no capture.
    public static AttachmentCapture? Normalise(AttachmentCapture? capture) =>
        capture is { CapturedAt: null, Latitude: null, Longitude: null } ? null : capture;

    // Magic numbers, so a renamed file can't pass as a photo or a PDF: JPEG FFD8FF, WebP RIFF....WEBP, PDF %PDF-.
    public static bool SignatureMatches(string? contentType, ReadOnlySpan<byte> head)
    {
        if (IsType(contentType, JpegType))
        {
            return head.StartsWith(_jpeg);
        }

        if (IsType(contentType, WebpType))
        {
            return head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head.Slice(8, 4).SequenceEqual("WEBP"u8);
        }

        return IsType(contentType, PdfType) && head.StartsWith(_pdf);
    }

    // What a stored attachment costs in a note document, so a note stays under Cosmos's 2 MB item limit.
    public static long EstimatedBytes(NoteAttachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);

        return LogbookLimits.AttachmentOverheadBytes
            + Utf8(attachment.FileName) + Utf8(attachment.ContentType) + Utf8(attachment.Caption) + Utf8(attachment.Title) + Utf8(attachment.Url);
    }

    private static int Utf8(string? text) => text is null ? 0 : Encoding.UTF8.GetByteCount(text);

    private static bool IsType(string? contentType, string expected) => string.Equals(contentType, expected, StringComparison.OrdinalIgnoreCase);

    private static bool HasControl(string text) => text.Any(char.IsControl);

    private static void AddProblem(Dictionary<string, string[]> errors, string field, string? message)
    {
        if (message is not null)
        {
            errors[field] = errors.TryGetValue(field, out string[]? earlier) ? [.. earlier, message] : [message];
        }
    }
}
