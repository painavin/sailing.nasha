/*
 * Module Name
 *
 *      NoteMediaFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      The pure rules for photos and PDFs on a note: types, sizes, names, captions, capture ranges, the
 *      magic numbers, the server-chosen blob name, and a note with 1000 attachments staying under Cosmos's 2 MB item limit.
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
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class NoteMediaFacts
{
    private static NoteUploadInput Photo(string? name = "a.jpg", string? type = "image/jpeg", long size = 1000) =>
        new(NoteAttachmentKind.Photo, name, type, size);

    private static string[] FieldsOf(Result result) => [.. result.Error!.FieldErrors!.Keys.Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData("image/jpeg", true)]
    [InlineData("IMAGE/JPEG", true)]
    [InlineData("image/webp", true)]
    [InlineData("image/png", false)]
    [InlineData("image/heic", false)]
    [InlineData("image/gif", false)]
    [InlineData("application/pdf", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void APhotoIsJpegOrWebpOnly(string? type, bool valid) =>
        Assert.Equal(valid, Validate(Photo(type: type)).IsSuccess);

    [Theory]
    [InlineData("application/pdf", true)]
    [InlineData("Application/PDF", true)]
    [InlineData("image/jpeg", false)]
    [InlineData("application/pdfx", false)]
    public void ADocumentIsAPdfOnly(string type, bool valid) =>
        Assert.Equal(valid, Validate(new NoteUploadInput(NoteAttachmentKind.Document, "a.pdf", type, 100)).IsSuccess);

    [Theory]
    [InlineData(NoteAttachmentKind.Link)]
    [InlineData(NoteAttachmentKind.YouTube)]
    [InlineData((NoteAttachmentKind)9)]
    public void OnlyPhotosAndDocumentsCanBeUploaded(NoteAttachmentKind kind) =>
        Assert.Contains("kind", FieldsOf(Validate(new NoteUploadInput(kind, "a.jpg", "image/jpeg", 100))));

    [Theory]
    [InlineData(0L, false)]
    [InlineData(-1L, false)]
    [InlineData(1L, true)]
    [InlineData(LogbookLimits.DefaultMaxPhotoBytes, true)]
    [InlineData(LogbookLimits.DefaultMaxPhotoBytes + 1, false)]
    public void APhotoIsUnderTheDefaultLimitExactly(long size, bool valid) =>
        Assert.Equal(valid, Validate(Photo(size: size)).IsSuccess);

    [Theory]
    [InlineData(LogbookLimits.MinMaxPhotoBytes, true)]
    [InlineData(LogbookLimits.MinMaxPhotoBytes + 1, false)]
    public void ALoweredPhotoLimitIsExact(long size, bool valid) =>
        Assert.Equal(valid, Validate(Photo(size: size), new MediaLimits(LogbookLimits.MinMaxPhotoBytes, MediaLimits.Default.MaxDocumentBytes)).IsSuccess);

    [Theory]
    [InlineData(LogbookLimits.CeilingMaxPhotoBytes, true)]
    [InlineData(LogbookLimits.CeilingMaxPhotoBytes + 1, false)]
    public void ARaisedPhotoLimitIsExact(long size, bool valid) =>
        Assert.Equal(valid, Validate(Photo(size: size), MediaLimits.Ceiling).IsSuccess);

    [Theory]
    [InlineData(0L, false)]
    [InlineData(1L, true)]
    [InlineData(LogbookLimits.DefaultMaxPdfMiB * 1024L * 1024, true)]
    [InlineData(LogbookLimits.DefaultMaxPdfMiB * 1024L * 1024 + 1, false)]
    public void APdfIsUpToTheDefaultLimitExactly(long size, bool valid) =>
        Assert.Equal(valid, Validate(new NoteUploadInput(NoteAttachmentKind.Document, "a.pdf", "application/pdf", size)).IsSuccess);

    [Theory]
    [InlineData(LogbookLimits.MinMaxPdfMiB * 1024L * 1024, true)]
    [InlineData(LogbookLimits.MinMaxPdfMiB * 1024L * 1024 + 1, false)]
    public void ALoweredPdfLimitIsExact(long size, bool valid) =>
        Assert.Equal(valid, Validate(new NoteUploadInput(NoteAttachmentKind.Document, "a.pdf", "application/pdf", size), new MediaLimits(MediaLimits.Default.MaxPhotoBytes, LogbookLimits.MinMaxPdfMiB * 1024L * 1024)).IsSuccess);

    [Theory]
    [InlineData(LogbookLimits.CeilingMaxPdfMiB * 1024L * 1024, true)]
    [InlineData(LogbookLimits.CeilingMaxPdfMiB * 1024L * 1024 + 1, false)]
    public void ARaisedPdfLimitIsExact(long size, bool valid) =>
        Assert.Equal(valid, Validate(new NoteUploadInput(NoteAttachmentKind.Document, "a.pdf", "application/pdf", size), MediaLimits.Ceiling).IsSuccess);

    // The setting is for new uploads: a stored file is checked against the range ends, so lowering it never breaks an existing note.
    [Fact]
    public void AStoredFileIsCheckedAgainstTheRangeEndsNotTheSetting()
    {
        NoteAttachment bigPhoto = new(LogbookIds.NewId(), NoteAttachmentKind.Photo, "a.jpg", "image/jpeg", LogbookLimits.CeilingMaxPhotoBytes, false, NoteAttachmentStatus.Ready);
        NoteAttachment bigPdf = new(LogbookIds.NewId(), NoteAttachmentKind.Document, "a.pdf", "application/pdf", LogbookLimits.CeilingMaxPdfMiB * 1024L * 1024, false, NoteAttachmentStatus.Pending);

        Assert.Null(NoteMedia.FileProblem(bigPhoto));
        Assert.Null(NoteMedia.FileProblem(bigPdf));
        Assert.NotNull(NoteMedia.FileProblem(bigPhoto with { SizeBytes = LogbookLimits.CeilingMaxPhotoBytes + 1 }));
        Assert.NotNull(NoteMedia.FileProblem(bigPdf with { SizeBytes = LogbookLimits.CeilingMaxPdfMiB * 1024L * 1024 + 1 }));
        Assert.True(Validate(Photo(size: bigPhoto.SizeBytes)).IsFailure);
    }

    private static Result Validate(NoteUploadInput input, MediaLimits? limits = null) => NoteMedia.ValidateUpload(input, limits ?? MediaLimits.Default);

    [Fact]
    public void TheFileNameAndCaptionLimitsAreExact()
    {
        Assert.True(Validate(Photo(name: new string('n', LogbookLimits.MaxFileNameLength))).IsSuccess);
        Assert.Contains("fileName", FieldsOf(Validate(Photo(name: new string('n', LogbookLimits.MaxFileNameLength + 1)))));
        Assert.Contains("fileName", FieldsOf(Validate(Photo(name: " "))));
        Assert.Contains("fileName", FieldsOf(Validate(Photo(name: "a\nb.jpg"))));

        string maxCaption = new('c', LogbookLimits.MaxCaptionLength);
        Assert.True(Validate(new NoteUploadInput(NoteAttachmentKind.Photo, "a.jpg", "image/jpeg", 1) { Caption = maxCaption }).IsSuccess);
        Assert.Contains("caption", FieldsOf(Validate(
            new NoteUploadInput(NoteAttachmentKind.Photo, "a.jpg", "image/jpeg", 1) { Caption = maxCaption + "c" })));
        Assert.Contains("caption", FieldsOf(Validate(
            new NoteUploadInput(NoteAttachmentKind.Photo, "a.jpg", "image/jpeg", 1) { Caption = "two\nlines" })));
    }

    [Theory]
    [InlineData(-90.0, -180.0, true)]
    [InlineData(90.0, 180.0, true)]
    [InlineData(0.0, 0.0, true)]
    [InlineData(90.0001, 0.0, false)]
    [InlineData(-90.0001, 0.0, false)]
    [InlineData(0.0, 180.0001, false)]
    [InlineData(0.0, -180.0001, false)]
    [InlineData(double.NaN, 0.0, false)]
    [InlineData(0.0, double.PositiveInfinity, false)]
    public void CaptureCoordinatesAreRangeChecked(double latitude, double longitude, bool valid)
    {
        Result result = Validate(new NoteUploadInput(NoteAttachmentKind.Photo, "a.jpg", "image/jpeg", 1)
        {
            Capture = new AttachmentCapture(F.Now, latitude, longitude),
        });

        Assert.Equal(valid, result.IsSuccess);
    }

    [Fact]
    public void CaptureNeedsBothCoordinatesAndAUtcTime()
    {
        NoteUploadInput WithCapture(AttachmentCapture capture) =>
            new(NoteAttachmentKind.Photo, "a.jpg", "image/jpeg", 1) { Capture = capture };

        Assert.Contains("capture", FieldsOf(Validate(WithCapture(new AttachmentCapture(null, 10, null)))));
        Assert.Contains("capture", FieldsOf(Validate(WithCapture(new AttachmentCapture(null, null, 10)))));
        Assert.Contains("capture.capturedAt", FieldsOf(Validate(WithCapture(new AttachmentCapture(F.Now.ToOffset(TimeSpan.FromHours(-5)), null, null)))));
        Assert.True(Validate(WithCapture(new AttachmentCapture(F.Now, null, null))).IsSuccess);
        Assert.Null(NoteMedia.Normalise(new AttachmentCapture(null, null, null)));
    }

    [Fact]
    public void ValidationErrorsNeverRepeatTheCoordinates()
    {
        Result result = Validate(new NoteUploadInput(NoteAttachmentKind.Photo, "a.jpg", "image/jpeg", 1)
        {
            Capture = new AttachmentCapture(F.Now, 123.456789, 26.7777),
        });

        string text = string.Join(' ', result.Error!.FieldErrors!.Values.SelectMany(messages => messages)) + result.Error.Message;
        Assert.DoesNotContain("123.456789", text, StringComparison.Ordinal);
        Assert.DoesNotContain("26.7777", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00 }, true)]
    [InlineData("image/jpeg", new byte[] { 0xFF, 0xD8, 0x00 }, false)]
    [InlineData("image/jpeg", new byte[] { 0x89, 0x50, 0x4E, 0x47 }, false)]
    [InlineData("image/jpeg", new byte[0], false)]
    [InlineData("application/pdf", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31 }, true)]
    [InlineData("application/pdf", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x31 }, false)]
    [InlineData("application/pdf", new byte[] { 0xFF, 0xD8, 0xFF }, false)]
    [InlineData("image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47 }, false)]
    public void MagicNumbersMustMatchTheDeclaredType(string type, byte[] head, bool matches) =>
        Assert.Equal(matches, NoteMedia.SignatureMatches(type, head));

    [Fact]
    public void WebpNeedsRiffAndWebpWithTheSizeBetween()
    {
        Assert.True(NoteMedia.SignatureMatches("image/webp", [.. "RIFF"u8, 1, 2, 3, 4, .. "WEBP"u8, 0]));
        Assert.False(NoteMedia.SignatureMatches("image/webp", [.. "RIFF"u8, 1, 2, 3, 4, .. "WAVE"u8]));
        Assert.False(NoteMedia.SignatureMatches("image/webp", [.. "RIFX"u8, 1, 2, 3, 4, .. "WEBP"u8]));
        Assert.False(NoteMedia.SignatureMatches("image/webp", [.. "RIFF"u8, 1, 2, 3, 4, .. "WEB"u8]));
        Assert.False(NoteMedia.SignatureMatches("image/webp", [0xFF, 0xD8, 0xFF]));
    }

    [Fact]
    public void TheServerNamesTheBlobAndOnlyThatShapeIsAccepted()
    {
        string noteId = LogbookIds.NewId();
        string attachmentId = LogbookIds.NewId();

        string name = NoteMedia.BlobName(Vessels.Nasha, noteId, attachmentId);

        Assert.Equal($"nasha/{noteId}/{attachmentId}", name);
        Assert.True(NoteMedia.IsValidBlobName(name));
        Assert.StartsWith(NoteMedia.NotePrefix(Vessels.Nasha, noteId), name, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nasha/../../etc/passwd")]
    [InlineData("nasha/aaaaaaaa000040008000000000000001")]
    [InlineData("atlantis/aaaaaaaa000040008000000000000001/aaaaaaaa000040008000000000000002")]
    [InlineData("nasha/AAAAAAAA000040008000000000000001/aaaaaaaa000040008000000000000002")]
    [InlineData("nasha/aaaaaaaa000040008000000000000001/aaaaaaaa000040008000000000000002/extra")]
    [InlineData("nasha//aaaaaaaa000040008000000000000002")]
    public void AnythingElseIsNotABlobName(string name) => Assert.False(NoteMedia.IsValidBlobName(name));

    [Fact]
    public void OnlyOwnerAndEditorsMaySeeCapture()
    {
        foreach (LogbookCaller caller in Enum.GetValues<LogbookCaller>())
        {
            bool expected = caller is LogbookCaller.Editor or LogbookCaller.Owner;
            Assert.Equal(expected, NoteMedia.CanSeeCapture(F.As(caller).Roles));
        }
    }

    [Fact]
    public void TheDispositionCannotInjectAHeader()
    {
        string header = NoteMedia.ContentDisposition("a\"; x=y\r\nSet-Cookie: z.jpg");

        Assert.DoesNotContain('\r', header);
        Assert.DoesNotContain('\n', header);
        Assert.DoesNotContain('"', header);
        Assert.StartsWith("inline; filename*=UTF-8''", header, StringComparison.Ordinal);
    }

    private static ProjectNote NoteOf(IReadOnlyList<NoteAttachment> attachments, char fill) =>
        new(LogbookIds.NewId(), Vessels.Nasha, LogbookIds.NewId(), new string(fill, LogbookLimits.MaxNoteTextLength), F.Now, attachments, Role.Editor,
            new AuditStamp(F.OwnerId.ToString("D"), F.Now, F.OwnerId.ToString("D"), F.Now))
        {
            Cost = 12345678.99m,
        };

    private static int StoredBytes(ProjectNote note) =>
        Encoding.UTF8.GetByteCount(CosmosDocumentMapping.ToDocument(note).ToJsonString(StorageJson.Options));

    // 2 MB is Cosmos's item limit.
    private const int CosmosItemLimit = 2 * 1024 * 1024;

    [Fact]
    public void ANoteWithTheMostAttachmentsAtTheirLongestStaysSafelyUnderCosmossItemLimit()
    {
        List<NoteAttachment> attachments = Enumerable.Range(0, LogbookLimits.MaxAttachmentsPerNote).Select(fileIdx => MaxFile(fileIdx, 'x')).ToList();
        ProjectNote note = NoteOf(attachments, 't');

        Assert.True(LogbookRules.ValidateNote(note).IsSuccess);
        Assert.Equal(LogbookLimits.MaxAttachmentsPerNote, note.Attachments.Count);
        Assert.True(StoredBytes(note) < CosmosItemLimit * 0.75, $"{StoredBytes(note)} bytes is not safely under 2 MB");
    }

    [Fact]
    public void WideCharactersAreBudgetedByTheirBytesSoNoNoteCanReachTheLimit()
    {
        // Three UTF-8 bytes a character in every name, caption and the note text: the worst these fields can cost.
        List<NoteAttachment> all = Enumerable.Range(0, LogbookLimits.MaxAttachmentsPerNote).Select(fileIdx => MaxFile(fileIdx, '中')).ToList();

        Result tooMany = LogbookRules.ValidateNote(NoteOf(all, '中'));
        ProjectNote fits = NoteOf([.. all.Take(700)], '中');

        Assert.Contains("attachments", tooMany.Error!.FieldErrors!.Keys);
        Assert.True(LogbookRules.ValidateNote(fits).IsSuccess);
        Assert.True(StoredBytes(fits) < CosmosItemLimit);
        Assert.True(fits.Attachments.Sum(NoteMedia.EstimatedBytes) >= StoredBytes(fits) - 4 * LogbookLimits.MaxNoteTextLength - 1000, "the estimate must not undercount");
    }

    private static NoteAttachment MaxFile(int fileIdx, char fill) =>
        new(LogbookIds.NewId(), NoteAttachmentKind.Photo, new string(fill, LogbookLimits.MaxFileNameLength), "image/jpeg", LogbookLimits.DefaultMaxPhotoBytes, true, NoteAttachmentStatus.Ready)
        {
            Caption = new string(fill, LogbookLimits.MaxCaptionLength),
            Capture = new AttachmentCapture(F.Now.AddSeconds(fileIdx), -12.345678901234567, -123.45678901234567),
            RequestedAt = F.Now,
        };
}
