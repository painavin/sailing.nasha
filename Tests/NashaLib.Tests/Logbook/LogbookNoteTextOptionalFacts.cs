/*
 * Module Name
 *
 *      LogbookNoteTextOptionalFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 4
 *
 * Abstract
 *
 *      A note's text may be blank when it has an attachment: create with links
 *      or files to follow, edits that blank the text, the last attachment
 *      going, and an empty note never being left behind.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class LogbookNoteTextOptionalFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static NoteRef Ref(LogbookSeed seed, string noteId) =>
        new(Vessels.Nasha, seed.Project.Value.Id, noteId);

    private static AttachmentRef FileRef(
        LogbookSeed seed,
        string noteId,
        string attachmentId
    ) => new(Vessels.Nasha, seed.Project.Value.Id, noteId, attachmentId);

    private static async Task<ProjectNoteResponse> CreateAsync(
        F fixture,
        LogbookSeed seed,
        ProjectNoteRequest request
    ) =>
        (
            await fixture.Api.CreateNoteAsync(
                F.Editor,
                new CreateNoteCommand(seed.ProjectRef, request),
                None
            )
        ).Value;

    // The note is made first (files follow), then the link is added to it.
    private static async Task<ProjectNoteResponse> CreateWithLinkAsync(
        F fixture,
        LogbookSeed seed,
        string text,
        string? title = null
    )
    {
        ProjectNoteResponse created = await CreateAsync(
            fixture,
            seed,
            F.NoteRequest(text) with
            {
                FilesFollow = true,
            }
        );
        Result<UploadAttachmentResponse> added =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    Ref(seed, created.Id),
                    new UploadAttachmentRequest(NoteAttachmentKind.Link)
                    {
                        Url = "https://example.com/a",
                        Title = title,
                    }
                ),
                None
            );
        Assert.True(added.IsSuccess, added.ToString());
        return (
            await fixture.Api.ListNotesAsync(F.Editor, seed.ProjectRef, None)
        ).Value.Notes.Single(note => note.Id == created.Id);
    }

    private static async Task<bool> ExistsAsync(
        F fixture,
        LogbookSeed seed,
        string noteId
    ) =>
        (
            await fixture.Store.ListNotesAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                None
            )
        ).Value.Any(note => note.Value.Id == noteId);

    [Theory]
    [InlineData("")]
    [InlineData("   \t ")]
    public async Task ANoteWithOnlyALinkAddedAfterwardsIsKept(string text)
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        ProjectNoteResponse created = await CreateWithLinkAsync(
            fixture,
            seed,
            text,
            "Manual"
        );

        Assert.Single(created.Attachments);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ANoteWithNoTextAndNothingAttachedIsRefused(string text)
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<ProjectNoteResponse> created = await fixture.Api.CreateNoteAsync(
            F.Editor,
            new CreateNoteCommand(seed.ProjectRef, F.NoteRequest(text)),
            None
        );

        Assert.Equal(ErrorKind.Validation, created.Error?.Kind);
        Assert.Contains(
            "text or an attachment",
            created.Error?.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ATextlessNoteWhoseFilesFollowKeepsItsPendingFile()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteResponse created = await CreateAsync(
            fixture,
            seed,
            F.NoteRequest("") with
            {
                FilesFollow = true,
            }
        );

        Result<UploadAttachmentResponse> requested =
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    Ref(seed, created.Id),
                    F.UploadRequest()
                ),
                None
            );

        Assert.True(requested.IsSuccess, requested.ToString());
        ProjectNote stored = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                created.Id,
                None
            )
        )
            .Value
            .Value;
        Assert.Equal(string.Empty, stored.Text);
        Assert.Equal(
            NoteAttachmentStatus.Pending,
            Assert.Single(stored.Attachments).Status
        );
    }

    [Fact]
    public async Task ADiscardedUploadOnATextlessNoteDeletesTheNoteSoNoEmptyNoteIsLeft()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteResponse created = await CreateAsync(
            fixture,
            seed,
            F.NoteRequest("") with
            {
                FilesFollow = true,
            }
        );
        UploadAttachmentResponse requested = (
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    Ref(seed, created.Id),
                    F.UploadRequest()
                ),
                None
            )
        ).Value;

        Result<ProjectNoteResponse> discarded =
            await fixture.Api.DeleteAttachmentAsync(
                F.Editor,
                FileRef(seed, created.Id, requested.Attachment.Id),
                None
            );

        Assert.True(discarded.IsSuccess, discarded.ToString());
        Assert.False(await ExistsAsync(fixture, seed, created.Id));
        Assert.Contains(fixture.Audit.Entries, entry =>
            entry.Action == AuditActions.NoteDelete
        );
    }

    [Fact]
    public async Task AFailedCompletionOnATextlessNoteAlsoDeletesTheNote()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteResponse created = await CreateAsync(
            fixture,
            seed,
            F.NoteRequest("") with
            {
                FilesFollow = true,
            }
        );
        UploadAttachmentResponse requested = (
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(
                    Ref(seed, created.Id),
                    F.UploadRequest(900)
                ),
                None
            )
        ).Value;
        fixture.Media.Put(
            NoteMedia.BlobName(
                Vessels.Nasha,
                created.Id,
                requested.Attachment.Id
            ),
            F.FileBytes(MediaFiles.PdfType, 900)
        );

        Result<ProjectNoteResponse> completed =
            await fixture.Api.CompleteUploadAsync(
                F.Editor,
                FileRef(seed, created.Id, requested.Attachment.Id),
                None
            );

        Assert.Equal(ErrorKind.Validation, completed.Error?.Kind);
        Assert.False(await ExistsAsync(fixture, seed, created.Id));
    }

    [Fact]
    public async Task ADiscardedUploadOnANoteWithTextKeepsTheNote()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = (
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(seed.NoteRef, F.UploadRequest()),
                None
            )
        ).Value;

        Result<ProjectNoteResponse> discarded =
            await fixture.Api.DeleteAttachmentAsync(
                F.Editor,
                FileRef(seed, seed.Note.Value.Id, requested.Attachment.Id),
                None
            );

        Assert.True(discarded.IsSuccess);
        Assert.True(await ExistsAsync(fixture, seed, seed.Note.Value.Id));
    }

    [Fact]
    public async Task EditingCanBlankTheTextWhileAnAttachmentRemains()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteResponse created = await CreateWithLinkAsync(
            fixture,
            seed,
            "Words"
        );

        Result<ProjectNoteResponse> edited = await fixture.Api.UpdateNoteAsync(
            F.Editor,
            new UpdateNoteCommand(
                Ref(seed, created.Id),
                new ProjectNoteUpdateRequest("  "),
                created.Etag
            ),
            None
        );

        Assert.True(edited.IsSuccess, edited.ToString());
        Assert.Single(edited.Value.Attachments);
    }

    [Fact]
    public async Task DeletingTheLastLinkOfATextlessNoteIsRefused()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteResponse created = await CreateWithLinkAsync(
            fixture,
            seed,
            ""
        );

        Result<ProjectNoteResponse> edited =
            await fixture.Api.DeleteAttachmentAsync(
                F.Editor,
                new AttachmentRef(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    created.Id,
                    created.Attachments.Single().Id
                ),
                None
            );

        Assert.Equal(ErrorKind.Validation, edited.Error?.Kind);
        Assert.Single(
            (
                await fixture.Store.GetNoteAsync(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    created.Id,
                    None
                )
            )
                .Value
                .Value
                .Attachments
        );
    }

    [Fact]
    public async Task EditingCannotBlankTheTextOfANoteWithNoAttachments()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectNoteResponse created = await CreateAsync(
            fixture,
            seed,
            F.NoteRequest("Words")
        );

        Result<ProjectNoteResponse> edited = await fixture.Api.UpdateNoteAsync(
            F.Editor,
            new UpdateNoteCommand(
                Ref(seed, created.Id),
                new ProjectNoteUpdateRequest(""),
                created.Etag
            ),
            None
        );

        Assert.Equal(ErrorKind.Validation, edited.Error?.Kind);
    }

    [Fact]
    public async Task ARemovedReadyFileCannotLeaveATextlessNoteEmpty()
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
        string fileId = LogbookIds.NewId();
        NoteAttachment file = new(
            fileId,
            NoteAttachmentKind.Photo,
            "a.jpg",
            "image/jpeg",
            10,
            false,
            NoteAttachmentStatus.Ready
        );
        await fixture.Store.ReplaceNoteAsync(
            stored.Value with
            {
                Text = "",
                Attachments = [file],
            },
            stored.ETag,
            None
        );

        Result<ProjectNoteResponse> removed =
            await fixture.Api.DeleteAttachmentAsync(
                F.Editor,
                FileRef(seed, seed.Note.Value.Id, fileId),
                None
            );

        Assert.Equal(ErrorKind.Validation, removed.Error?.Kind);
        Assert.Single(
            (
                await fixture.Store.GetNoteAsync(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    seed.Note.Value.Id,
                    None
                )
            )
                .Value
                .Value
                .Attachments
        );
    }

    [Fact]
    public async Task TheListShowsATextlessNoteWithABlankTextAndItsAttachment()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        await CreateWithLinkAsync(fixture, seed, "", "Manual");

        ProjectNoteListResponse list = (
            await fixture.Api.ListNotesAsync(F.Crew, seed.ProjectRef, None)
        ).Value;

        ProjectNoteResponse textless = list.Notes.Single(note =>
            note.Text.Length == 0
        );
        Assert.Equal("Manual", textless.Attachments.Single().Title);
    }
}
