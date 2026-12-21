/*
 * Module Name
 *
 *      LogbookMediaFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      Photos and PDFs on a note through LogbookApi: request an upload slot,
 *      upload to the (fake) store, complete, read and delete; the checks on the
 *      file that was uploaded; the 1000-attachment limit; and Capture visible
 *      to Owner and Editors only, on every response that carries a note.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class LogbookMediaFacts
{
    private static readonly AttachmentCapture _capture = new(
        F.Now.AddHours(-2),
        26.98765,
        -80.12345
    );

    private static CancellationToken None => CancellationToken.None;

    private static AttachmentRef Ref(LogbookSeed seed, string attachmentId) =>
        new(
            seed.Note.Value.VesselId,
            seed.Note.Value.ProjectId,
            seed.Note.Value.Id,
            attachmentId
        );

    private static Func<string, string?> QueryOf(string url)
    {
        NameValueCollection query = HttpUtility.ParseQueryString(
            new Uri("http://localhost" + url).Query
        );
        return name => query[name];
    }

    private static string BlobOf(string url) =>
        new Uri("http://localhost" + url).AbsolutePath[
            "/api/local-media/".Length..
        ];

    // What the browser does with the link: one PUT of the bytes.
    private static async Task UploadAsync(
        F fixture,
        UploadGrantResponse grant,
        byte[] bytes
    )
    {
        Result put = await fixture.Media.PutAsync(
            BlobOf(grant.Url),
            QueryOf(grant.Url),
            new MemoryStream(bytes),
            None
        );
        Assert.True(put.IsSuccess, put.ToString());
    }

    private static async Task<UploadAttachmentResponse> RequestAsync(
        F fixture,
        LogbookSeed seed,
        UploadAttachmentRequest? request = null
    )
    {
        Result<UploadAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    seed.NoteRef,
                    request ?? F.UploadRequest()
                ),
                None
            );
        Assert.True(result.IsSuccess, result.ToString());
        return result.Value;
    }

    private static async Task<ProjectNote> StoredAsync(
        F fixture,
        LogbookSeed seed
    ) =>
        (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
        )
            .Value
            .Value;

    // ---- The whole flow ----

    [Fact]
    public async Task ARequestUploadCompleteReadDeleteFlowWorks()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        UploadAttachmentResponse requested = await RequestAsync(
            fixture,
            seed,
            F.UploadRequest(900) with
            {
                Caption = "  New winch  ",
                Capture = _capture,
            }
        );

        Assert.Equal(NoteAttachmentStatus.Pending, requested.Attachment.Status);
        Assert.Equal("New winch", requested.Attachment.Caption);
        Assert.Equal(_capture, requested.Attachment.Capture);
        Assert.Equal("PUT", requested.Upload.Method);
        Assert.Equal("BlockBlob", requested.Upload.Headers["x-ms-blob-type"]);
        Assert.Equal(
            F.Now.AddMinutes(fixture.MediaSettings.UploadUrlMinutes),
            requested.Upload.ExpiresAt
        );
        Assert.False(requested.Upload.BlockUpload);
        Assert.Equal(
            fixture.MediaSettings.BlockSizeBytes,
            requested.Upload.BlockSizeBytes
        );

        await UploadAsync(
            fixture,
            requested.Upload,
            F.FileBytes(MediaFiles.JpegType, 900)
        );
        Result<ProjectNoteResponse> completed =
            await fixture.Api.CompleteUploadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );

        NoteAttachmentResponse ready = completed.Value.Attachments.Single(
            attachment => attachment.Id == requested.Attachment.Id
        );
        Assert.Equal(NoteAttachmentStatus.Ready, ready.Status);

        Result<AttachmentReadResponse> read =
            await fixture.Api.GetAttachmentReadAsync(
                F.Crew,
                Ref(seed, requested.Attachment.Id),
                None
            );
        Assert.Equal(
            F.Now.AddMinutes(fixture.MediaSettings.ReadUrlMinutes),
            read.Value.ExpiresAt
        );
        Result<LocalMediaFile> file = await fixture.Media.GetAsync(
            BlobOf(read.Value.Url),
            QueryOf(read.Value.Url),
            None
        );
        Assert.Equal(900, file.Value.Bytes.Length);
        Assert.Equal("image/jpeg", file.Value.ContentType);
        Assert.Equal("winch.jpg", file.Value.FileName);

        Result<ProjectNoteResponse> deleted =
            await fixture.Api.DeleteAttachmentAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );

        Assert.DoesNotContain(deleted.Value.Attachments, attachment =>
            attachment.Id == requested.Attachment.Id
        );
        Assert.Null(
            await fixture.Media.GetInfoAsync(
                NoteMedia.BlobName(
                    Vessels.Nasha,
                    seed.Note.Value.Id,
                    requested.Attachment.Id
                ),
                None
            )
        );
        Assert.Equal(
            [
                AuditActions.NoteAttachmentAdd,
                AuditActions.NoteAttachmentReady,
                AuditActions.NoteAttachmentRemove,
            ],
            fixture.Audit.Entries.Select(entry => entry.Action)
        );
    }

    [Fact]
    public async Task ThePhotoFlowAlsoTakesWebpAndAPdfTakesItsOwnLimit()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        UploadAttachmentResponse webp = await RequestAsync(
            fixture,
            seed,
            new UploadAttachmentRequest(
                NoteAttachmentKind.Photo,
                "w.webp",
                "image/webp",
                500,
                false
            )
        );
        await UploadAsync(
            fixture,
            webp.Upload,
            F.FileBytes(MediaFiles.WebpType, 500)
        );
        UploadAttachmentResponse pdf = await RequestAsync(
            fixture,
            seed,
            new UploadAttachmentRequest(
                NoteAttachmentKind.Document,
                "m.pdf",
                "application/pdf",
                20_000_000,
                true
            )
        );
        await UploadAsync(
            fixture,
            pdf.Upload,
            F.FileBytes(MediaFiles.PdfType, 20_000_000)
        );

        Assert.True(
            (
                await fixture.Api.CompleteUploadAsync(
                    F.Editor,
                    Ref(seed, webp.Attachment.Id),
                    None
                )
            ).IsSuccess
        );
        Assert.True(
            (
                await fixture.Api.CompleteUploadAsync(
                    F.Editor,
                    Ref(seed, pdf.Attachment.Id),
                    None
                )
            ).IsSuccess
        );
    }

    [Fact]
    public async Task TheServerChoosesTheBlobNameAndTheLinkIsForThatOneBlob()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        UploadAttachmentResponse requested = await RequestAsync(
            fixture,
            seed,
            new UploadAttachmentRequest(
                NoteAttachmentKind.Photo,
                "../../other.jpg",
                "image/jpeg",
                100,
                false
            )
        );

        string blob = BlobOf(requested.Upload.Url);
        Assert.Equal(
            NoteMedia.BlobName(
                Vessels.Nasha,
                seed.Note.Value.Id,
                requested.Attachment.Id
            ),
            blob
        );
        Assert.Equal("w", QueryOf(requested.Upload.Url)("sp"));

        string elsewhere = NoteMedia.BlobName(
            Vessels.Nasha,
            seed.Note.Value.Id,
            F.PhotoId
        );
        Result refused = await fixture.Media.PutAsync(
            elsewhere,
            QueryOf(requested.Upload.Url),
            new MemoryStream([1]),
            None
        );
        Assert.Equal(ErrorKind.Forbidden, refused.Error?.Kind);
    }

    [Fact]
    public async Task AnUploadLinkIsWriteOnlyAndAReadLinkIsReadOnly()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(fixture, seed);
        Result<AttachmentReadResponse> read =
            await fixture.Api.GetAttachmentReadAsync(
                F.Editor,
                Ref(seed, F.PhotoId),
                None
            );

        Result<LocalMediaFile> readWithUploadLink =
            await fixture.Media.GetAsync(
                BlobOf(requested.Upload.Url),
                QueryOf(requested.Upload.Url),
                None
            );
        Result writeWithReadLink = await fixture.Media.PutAsync(
            BlobOf(read.Value.Url),
            QueryOf(read.Value.Url),
            new MemoryStream([1]),
            None
        );

        Assert.Equal(ErrorKind.Forbidden, readWithUploadLink.Error?.Kind);
        Assert.Equal(ErrorKind.Forbidden, writeWithReadLink.Error?.Kind);
        Assert.False(
            read.Value.Url.StartsWith(
                "http",
                StringComparison.OrdinalIgnoreCase
            ),
            "never a public address"
        );
    }

    // ---- What is checked before a slot is issued ----

    [Theory]
    [InlineData("image/png", 100, "contentType")]
    [InlineData("image/heic", 100, "contentType")]
    [InlineData("image/jpeg", 0, "sizeBytes")]
    [InlineData(
        "image/jpeg",
        MediaLimits.DefaultMaxPhotoBytes + 1,
        "sizeBytes"
    )]
    public async Task ABadPhotoGetsNoSlotAndChangesNothing(
        string type,
        long size,
        string field
    )
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<UploadAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    seed.NoteRef,
                    new UploadAttachmentRequest(
                        NoteAttachmentKind.Photo,
                        "a.jpg",
                        type,
                        size,
                        false
                    )
                ),
                None
            );

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains(field, result.Error!.FieldErrors!.Keys);
        Assert.Equal(3, (await StoredAsync(fixture, seed)).Attachments.Count);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Theory]
    [InlineData(1_500_000, 1_000_000, false)]
    [InlineData(1_500_000, 1_500_000, true)]
    [InlineData(1_500_001, 1_500_000, false)]
    [InlineData(200_000, 200_000, true)]
    [InlineData(200_001, 200_000, false)]
    public async Task TheLargestPhotoSettingDecidesWhichNewPhotosGetASlot(
        long size,
        int limit,
        bool granted
    )
    {
        F fixture = new();
        fixture.MediaSettings.MaxPhotoBytes = limit;
        LogbookSeed seed = await fixture.SeedAsync();

        Result<UploadAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    seed.NoteRef,
                    F.UploadRequest(size)
                ),
                None
            );

        Assert.Equal(granted, result.IsSuccess);
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(4, false)]
    public async Task TheLargestPdfSettingDecidesWhichNewPdfsGetASlot(
        int limitMiB,
        bool granted
    )
    {
        F fixture = new();
        fixture.MediaSettings.MaxPdfMiB = limitMiB;
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentRequest pdf = new(
            NoteAttachmentKind.Document,
            "manual.pdf",
            MediaFiles.PdfType,
            5L * 1024 * 1024,
            false
        );

        Result<UploadAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(seed.NoteRef, pdf),
                None
            );

        Assert.Equal(granted, result.IsSuccess);
    }

    [Fact]
    public async Task LoweringTheLimitNeverMakesAStoredNoteInvalidOnItsNextEdit()
    {
        F fixture = new();
        fixture.MediaSettings.MaxPhotoBytes = 5_000_000;
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse big = (
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    seed.NoteRef,
                    F.UploadRequest(4_000_000)
                ),
                None
            )
        ).Value;
        fixture.MediaSettings.MaxPhotoBytes = 200_000;
        Versioned<ProjectNote> stored = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
        ).Value;

        Assert.True(LogbookRules.ValidateNote(stored.Value).IsSuccess);
        Assert.Contains(stored.Value.Attachments, attachment =>
            attachment.Id == big.Attachment.Id
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await fixture.Api.RequestUploadAsync(
                    F.Editor,
                    new UploadAttachmentCommand(
                        seed.NoteRef,
                        F.UploadRequest(4_000_000)
                    ),
                    None
                )
            )
                .Error
                ?.Kind
        );
    }

    [Fact]
    public async Task AnInvalidCaptureIsRefusedWithoutEchoingIt()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<UploadAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    seed.NoteRef,
                    F.UploadRequest() with
                    {
                        Capture = new AttachmentCapture(F.Now, 91.5, 10),
                    }
                ),
                None
            );

        Assert.Contains("capture.latitude", result.Error!.FieldErrors!.Keys);
        Assert.DoesNotContain(
            "91.5",
            JsonSerializer.Serialize(result.Error),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(LogbookCaller.Crew, 403)]
    [InlineData(LogbookCaller.Lookout, 403)]
    [InlineData(LogbookCaller.Guest, 403)]
    [InlineData(LogbookCaller.Anonymous, 401)]
    public async Task OnlyEditorsAndTheOwnerCanRequestAnUploadWithOrWithoutCapture(
        LogbookCaller caller,
        int status
    )
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        NashaPrincipal principal = F.As(caller);

        Result<UploadAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                principal,
                new UploadAttachmentCommand(
                    seed.NoteRef,
                    F.UploadRequest() with
                    {
                        Capture = _capture,
                    }
                ),
                None
            );

        Assert.Equal(
            status,
            NashaApi.Helpers.ApiProblems.StatusCodeFor(
                result.Error!,
                principal.IsAuthenticated
            )
        );
        Assert.Equal(3, (await StoredAsync(fixture, seed)).Attachments.Count);
    }

    [Fact]
    public async Task ASlotNeedsAnExistingNoteAndAKnownVessel()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<UploadAttachmentResponse> noNote =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    seed.NoteRef with
                    {
                        NoteId = LogbookIds.NewId(),
                    },
                    F.UploadRequest()
                ),
                None
            );
        Result<UploadAttachmentResponse> badId =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    seed.NoteRef with
                    {
                        NoteId = "../x",
                    },
                    F.UploadRequest()
                ),
                None
            );
        Result<UploadAttachmentResponse> noBody =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(seed.NoteRef, null!),
                None
            );

        Assert.Equal(ErrorKind.NotFound, noNote.Error?.Kind);
        Assert.Equal(ErrorKind.NotFound, badId.Error?.Kind);
        Assert.Equal(ErrorKind.Validation, noBody.Error?.Kind);
    }

    // ---- Pending is never Ready ----

    [Fact]
    public async Task APendingFileCannotBeReadAndIsNotCounted()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(fixture, seed);

        Result<AttachmentReadResponse> read =
            await fixture.Api.GetAttachmentReadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );
        Result<ProjectListResponse> list = await fixture.Api.ListProjectsAsync(
            F.Owner,
            new ListProjectsQuery(Vessels.Nasha),
            None
        );

        Assert.Equal(ErrorKind.NotFound, read.Error?.Kind);
        ProjectListItemResponse item = list.Value.AllItems().Single();
        Assert.Equal((1, 1), (item.PhotoCount, item.DocumentCount));
    }

    [Fact]
    public async Task CompletingBeforeTheUploadIsA400ThatKeepsTheSlot()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(fixture, seed);

        Result<ProjectNoteResponse> early =
            await fixture.Api.CompleteUploadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );
        await UploadAsync(
            fixture,
            requested.Upload,
            F.FileBytes(MediaFiles.JpegType, 1000)
        );
        Result<ProjectNoteResponse> later =
            await fixture.Api.CompleteUploadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );

        Assert.Equal(ErrorKind.Validation, early.Error?.Kind);
        Assert.True(later.IsSuccess);
    }

    [Fact]
    public async Task CompletingTwiceIsHarmless()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(fixture, seed);
        await UploadAsync(
            fixture,
            requested.Upload,
            F.FileBytes(MediaFiles.JpegType, 1000)
        );

        Result<ProjectNoteResponse> first =
            await fixture.Api.CompleteUploadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );
        Result<ProjectNoteResponse> second =
            await fixture.Api.CompleteUploadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );

        Assert.True(first.IsSuccess && second.IsSuccess);
        Assert.Equal(2, fixture.Audit.Entries.Count);
    }

    // ---- The check of what was uploaded ----

    [Fact]
    public async Task AFileOfTheWrongSizeIsDeletedAndTheAttachmentRemoved()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(
            fixture,
            seed,
            F.UploadRequest(1000)
        );
        await UploadAsync(
            fixture,
            requested.Upload,
            F.FileBytes(MediaFiles.JpegType, 1001)
        );

        Result<ProjectNoteResponse> result =
            await fixture.Api.CompleteUploadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );

        AssertRefusedAndGone(fixture, seed, requested, result);
    }

    [Fact]
    public async Task APhotoThatIsReallyAnotherFormatIsDeletedAndTheAttachmentRemoved()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(
            fixture,
            seed,
            F.UploadRequest(64)
        );
        await UploadAsync(
            fixture,
            requested.Upload,
            [0x89, 0x50, 0x4E, 0x47, .. new byte[60]]
        );

        Result<ProjectNoteResponse> result =
            await fixture.Api.CompleteUploadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );

        AssertRefusedAndGone(fixture, seed, requested, result);
    }

    [Fact]
    public async Task APdfThatIsReallyAPhotoIsDeletedAndTheAttachmentRemoved()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(
            fixture,
            seed,
            new UploadAttachmentRequest(
                NoteAttachmentKind.Document,
                "x.pdf",
                "application/pdf",
                64,
                false
            )
        );
        await UploadAsync(
            fixture,
            requested.Upload,
            F.FileBytes(MediaFiles.JpegType, 64)
        );

        Result<ProjectNoteResponse> result =
            await fixture.Api.CompleteUploadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );

        AssertRefusedAndGone(fixture, seed, requested, result);
    }

    private static void AssertRefusedAndGone(
        F fixture,
        LogbookSeed seed,
        UploadAttachmentResponse requested,
        Result result
    )
    {
        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("attachments", result.Error!.FieldErrors!.Keys);
        Assert.False(
            fixture.Media.Contains(
                NoteMedia.BlobName(
                    Vessels.Nasha,
                    seed.Note.Value.Id,
                    requested.Attachment.Id
                )
            )
        );
        ProjectNote stored = fixture
            .Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
            .Result.Value.Value;
        Assert.DoesNotContain(stored.Attachments, attachment =>
            attachment.Id == requested.Attachment.Id
        );
        Assert.Equal(
            AuditActions.NoteAttachmentRemove,
            fixture.Audit.Entries[^1].Action
        );
    }

    // ---- Renew ----

    [Fact]
    public async Task AFreshLinkCanBeAskedForWhileTheFileIsPendingAndNotAfter()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(fixture, seed);
        fixture.Clock.Now = requested.Upload.ExpiresAt.AddMinutes(1);
        Result expired = await fixture.Media.PutAsync(
            BlobOf(requested.Upload.Url),
            QueryOf(requested.Upload.Url),
            new MemoryStream([1]),
            None
        );

        Result<UploadAttachmentResponse> renewed =
            await fixture.Api.RenewUploadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );
        await UploadAsync(
            fixture,
            renewed.Value.Upload,
            F.FileBytes(MediaFiles.JpegType, 1000)
        );
        await fixture.Api.CompleteUploadAsync(
            F.Editor,
            Ref(seed, requested.Attachment.Id),
            None
        );
        Result<UploadAttachmentResponse> afterwards =
            await fixture.Api.RenewUploadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );

        Assert.Equal(ErrorKind.Forbidden, expired.Error?.Kind);
        Assert.Equal(
            fixture.Clock.Now.AddMinutes(
                fixture.MediaSettings.UploadUrlMinutes
            ),
            renewed.Value.Upload.ExpiresAt
        );
        Assert.Equal(ErrorKind.Conflict, afterwards.Error?.Kind);
    }

    // ---- Limits ----

    [Fact]
    public async Task ThePerNoteLimitOf1000IncludesFilesLinksAndPendingUploads()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        Versioned<ProjectNote> stored = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
        ).Value;
        List<NoteAttachment> filler = Enumerable
            .Range(0, LogbookLimits.MaxAttachmentsPerNote - 4)
            .Select(fileIdx => new NoteAttachment(
                LogbookIds.NewId(),
                NoteAttachmentKind.Photo,
                $"p{fileIdx}.jpg",
                "image/jpeg",
                10,
                false,
                NoteAttachmentStatus.Ready
            ))
            .ToList();
        await fixture.Store.ReplaceNoteAsync(
            stored.Value with
            {
                Attachments = [.. stored.Value.Attachments, .. filler],
            },
            stored.ETag,
            None
        );

        Result<UploadAttachmentResponse> atTheLimit =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(seed.NoteRef, F.UploadRequest()),
                None
            );
        Result<UploadAttachmentResponse> overTheLimit =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(seed.NoteRef, F.UploadRequest()),
                None
            );

        Assert.True(atTheLimit.IsSuccess, atTheLimit.ToString());
        Assert.Equal(
            LogbookLimits.MaxAttachmentsPerNote,
            (await StoredAsync(fixture, seed)).Attachments.Count
        );
        Assert.Equal(ErrorKind.Validation, overTheLimit.Error?.Kind);
        Assert.Contains("attachments", overTheLimit.Error!.FieldErrors!.Keys);
        Assert.Equal(
            LogbookLimits.MaxAttachmentsPerNote,
            (await StoredAsync(fixture, seed)).Attachments.Count
        );
    }

    // ---- Money ----

    [Fact]
    public async Task AReceiptIsInTheMoneyAreaAndNobodyBelowEditorCanFindIt()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<AttachmentReadResponse> asCrew =
            await fixture.Api.GetAttachmentReadAsync(
                F.Crew,
                Ref(seed, F.ReceiptId),
                None
            );
        Result<AttachmentReadResponse> asEditor =
            await fixture.Api.GetAttachmentReadAsync(
                F.Editor,
                Ref(seed, F.ReceiptId),
                None
            );
        Result<ProjectNoteListResponse> notes =
            await fixture.Api.ListNotesAsync(F.Crew, seed.ProjectRef, None);

        Assert.Equal(ErrorKind.NotFound, asCrew.Error?.Kind);
        Assert.True(asEditor.IsSuccess);
        Assert.DoesNotContain(
            notes.Value.Notes.SelectMany(note => note.Attachments),
            attachment => attachment.Id == F.ReceiptId
        );
    }

    // ---- Capture is for Owner and Editors only ----

    private static string Json(object value) =>
        JsonSerializer.Serialize(
            value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

    [Theory]
    [InlineData(LogbookCaller.Owner, true)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Crew, false)]
    public async Task CaptureIsOnlyInTheNoteResponsesOfOwnerAndEditors(
        LogbookCaller caller,
        bool seesCapture
    )
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        NashaPrincipal principal = F.As(caller);

        ProjectNoteListResponse list = (
            await fixture.Api.ListNotesAsync(principal, seed.ProjectRef, None)
        ).Value;
        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(principal, seed.ProjectRef, None)
        ).Value;
        ProjectNoteResponse? updated =
            principal.Roles.Contains(Role.Editor)
            || principal.Roles.Contains(Role.Owner)
                ? (
                    await fixture.Api.UpdateNoteAsync(
                        principal,
                        new UpdateNoteCommand(
                            seed.NoteRef,
                            new ProjectNoteUpdateRequest("Edited")
                            {
                                Cost = null,
                            },
                            seed.Note.ETag
                        ),
                        None
                    )
                ).Value
                : null;

        List<NoteAttachmentResponse> responses = new()
        {
            list
                .Notes.Single()
                .Attachments.Single(attachment => attachment.Id == F.PhotoId),
            detail
                .LatestNotes.Single()
                .Attachments.Single(attachment => attachment.Id == F.PhotoId),
        };
        if (updated is not null)
        {
            responses.Add(
                updated.Attachments.Single(attachment =>
                    attachment.Id == F.PhotoId
                )
            );
        }

        foreach (NoteAttachmentResponse response in responses)
        {
            Assert.Equal("Chainplate before", response.Caption);
            Assert.Equal(
                seesCapture ? F.SeededCapture : null,
                response.Capture
            );
        }

        foreach (
            string? body in new[]
            {
                Json(list),
                Json(detail),
                updated is null ? string.Empty : Json(updated),
            }
        )
        {
            Assert.Equal(
                seesCapture,
                body.Contains("26.12345", StringComparison.Ordinal)
                    || (body.Length == 0 && seesCapture)
            );
            if (!seesCapture)
            {
                Assert.DoesNotContain(
                    "latitude",
                    body,
                    StringComparison.OrdinalIgnoreCase
                );
            }
        }
    }

    [Theory]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Anonymous)]
    public async Task LookoutAndThePublicAndAnonymousCallersGetNoNoteAtAll(
        LogbookCaller caller
    )
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<ProjectNoteListResponse> list = await fixture.Api.ListNotesAsync(
            F.As(caller),
            seed.ProjectRef,
            None
        );
        Result<ProjectDetailResponse> detail =
            await fixture.Api.GetProjectAsync(
                F.As(caller),
                seed.ProjectRef,
                None
            );
        Result<AttachmentReadResponse> read =
            await fixture.Api.GetAttachmentReadAsync(
                F.As(caller),
                Ref(seed, F.PhotoId),
                None
            );

        Assert.True(list.IsFailure && detail.IsFailure && read.IsFailure);
    }

    [Fact]
    public async Task CaptureTravelsWithTheRequestUploadResponseToAnEditorAndIsStored()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        UploadAttachmentResponse requested = await RequestAsync(
            fixture,
            seed,
            F.UploadRequest() with
            {
                Capture = _capture,
            }
        );

        Assert.Equal(_capture, requested.Attachment.Capture);
        Assert.Equal(
            _capture,
            (await StoredAsync(fixture, seed))
                .Attachments.Single(attachment =>
                    attachment.Id == requested.Attachment.Id
                )
                .Capture
        );
    }

    [Fact]
    public async Task NeitherTheLogsNorTheAuditLogHoldACoordinateOrACaptureTime()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(
            fixture,
            seed,
            F.UploadRequest() with
            {
                Caption = "Winch",
                Capture = _capture,
            }
        );
        await UploadAsync(
            fixture,
            requested.Upload,
            F.FileBytes(MediaFiles.JpegType, 1000)
        );
        await fixture.Api.CompleteUploadAsync(
            F.Editor,
            Ref(seed, requested.Attachment.Id),
            None
        );
        await fixture.Api.GetAttachmentReadAsync(
            F.Crew,
            Ref(seed, requested.Attachment.Id),
            None
        );
        await fixture.Api.DeleteAttachmentAsync(
            F.Editor,
            Ref(seed, requested.Attachment.Id),
            None
        );

        string logged = string.Join(
            '\n',
            fixture
                .Logger.Collector.GetSnapshot()
                .Select(record => record.Message + record.Exception)
        );
        string audited = string.Join(
            '\n',
            fixture.Audit.Entries.Select(entry =>
                JsonSerializer.Serialize(entry)
            )
        );

        foreach (string? text in new[] { logged, audited })
        {
            Assert.DoesNotContain("26.98765", text, StringComparison.Ordinal);
            Assert.DoesNotContain("-80.12345", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Winch", text, StringComparison.Ordinal);
        }

        Assert.Contains("capture", fixture.Audit.Entries[0].ChangedFields);
    }

    // ---- Files go with their note and project ----

    [Fact]
    public async Task DeletingANoteDeletesItsFiles()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        Assert.Equal(3, fixture.Media.Count);

        Result deleted = await fixture.Api.DeleteNoteAsync(
            F.Editor,
            new DeleteNoteCommand(seed.NoteRef, seed.Note.ETag),
            None
        );

        Assert.True(deleted.IsSuccess);
        Assert.Equal(0, fixture.Media.Count);
    }

    [Fact]
    public async Task DeletingAProjectDeletesTheFilesOfItsNotes()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result deleted = await fixture.Api.DeleteProjectAsync(
            F.Editor,
            new DeleteProjectCommand(seed.ProjectRef, seed.Project.ETag),
            None
        );

        Assert.True(deleted.IsSuccess);
        Assert.Equal(0, fixture.Media.Count);
    }

    [Fact]
    public async Task AFailureDeletingFilesAfterTheNoteIsGoneIsLoggedNotHidden()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        LogbookApi api = new(
            fixture.Store,
            new ThrowingMediaStore(),
            new TestOptionsMonitor<MediaOptions>(fixture.MediaSettings),
            fixture.Audit,
            fixture.Directory,
            new NashaApi.Helpers.RoleGuard(),
            new TestOptionsMonitor<LogbookOptions>(fixture.Settings),
            fixture.Clock,
            fixture.Limiter,
            fixture.Readings,
            fixture.Logger
        );

        Result deleted = await api.DeleteNoteAsync(
            F.Editor,
            new DeleteNoteCommand(seed.NoteRef, seed.Note.ETag),
            None
        );

        Assert.True(deleted.IsSuccess);
        FakeLogRecord record = Assert.Single(
            fixture.Logger.Collector.GetSnapshot(),
            entry => entry.Level == LogLevel.Error
        );
        Assert.Contains(
            seed.Note.Value.Id,
            record.Message,
            StringComparison.Ordinal
        );
        Assert.Single(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AnAttachmentCannotBeAddedToAnotherVesselsNote()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<UploadAttachmentResponse> result =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    seed.NoteRef with
                    {
                        VesselId = Vessels.Sim,
                    },
                    F.UploadRequest()
                ),
                None
            );

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
        Assert.Equal(3, (await StoredAsync(fixture, seed)).Attachments.Count);
    }

    // Stands in for a store whose container is unreachable.
    private sealed class ThrowingMediaStore : IMediaStore
    {
        public bool SupportsBlockUpload => false;

        public Task<MediaGrant> GrantUploadAsync(
            string blobName,
            CancellationToken cancellationToken
        ) => throw new IOException("down");

        public Task<MediaGrant> GrantReadAsync(
            MediaReadRequest request,
            CancellationToken cancellationToken
        ) => throw new IOException("down");

        public Task<MediaBlobInfo?> GetInfoAsync(
            string blobName,
            CancellationToken cancellationToken
        ) => throw new IOException("down");

        public Task<byte[]> ReadHeadAsync(
            string blobName,
            int count,
            CancellationToken cancellationToken
        ) => throw new IOException("down");

        public Task<bool> DeleteAsync(
            string blobName,
            CancellationToken cancellationToken
        ) => throw new IOException("down");

        public Task DeletePrefixAsync(
            string prefix,
            CancellationToken cancellationToken
        ) => throw new IOException("down");

        public IAsyncEnumerable<MediaBlobEntry> ListAsync(
            string prefix,
            CancellationToken cancellationToken
        ) => throw new IOException("down");
    }
}
