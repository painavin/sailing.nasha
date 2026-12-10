/*
 * Module Name
 *
 *      LogbookNoteTextOptionalFacts.cs
 *
 * Abstract
 *
 *      A note's text may be blank when it has an attachment (decision #68): create with links or files to follow,
 *      edits that blank the text, the last attachment going, and an empty note never being left behind.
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

using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

using Xunit;

using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class LogbookNoteTextOptionalFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static NoteRef Ref(LogbookSeed seed, string noteId) => new(Vessels.Nasha, seed.Project.Value.Id, noteId);

    private static AttachmentRef FileRef(LogbookSeed seed, string noteId, string attachmentId) =>
        new(Vessels.Nasha, seed.Project.Value.Id, noteId, attachmentId);

    private static async Task<ProjectNoteResponse> CreateAsync(F fixture, LogbookSeed seed, ProjectNoteRequest request) =>
        (await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, request), None)).Value;

    private static async Task<bool> ExistsAsync(F fixture, LogbookSeed seed, string noteId) =>
        (await fixture.Store.ListNotesAsync(Vessels.Nasha, seed.Project.Value.Id, None)).Value.Any(note => note.Value.Id == noteId);

    [Theory]
    [InlineData("")]
    [InlineData("   \t ")]
    public async Task ANoteWithOnlyALinkIsCreated(string text)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var created = await fixture.Api.CreateNoteAsync(
            F.Editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest(text) with { Links = [new("https://example.com/a", "Manual")] }), None);

        Assert.True(created.IsSuccess, created.ToString());
        Assert.Single(created.Value.Attachments);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ANoteWithNoTextAndNothingAttachedIsRefused(string text)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var created = await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest(text)), None);

        Assert.Equal(ErrorKind.Validation, created.Error?.Kind);
        Assert.Contains("text or an attachment", created.Error?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATextlessNoteWhoseFilesFollowKeepsItsPendingFile()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var created = await CreateAsync(fixture, seed, F.NoteRequest("") with { FilesFollow = true });

        var requested = await fixture.Api.RequestUploadAsync(F.Editor, new UploadAttachmentCommand(Ref(seed, created.Id), F.UploadRequest()), None);

        Assert.True(requested.IsSuccess, requested.ToString());
        var stored = (await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, created.Id, None)).Value.Value;
        Assert.Equal(string.Empty, stored.Text);
        Assert.Equal(NoteAttachmentStatus.Pending, Assert.Single(stored.Attachments).Status);
    }

    [Fact]
    public async Task ADiscardedUploadOnATextlessNoteDeletesTheNoteSoNoEmptyNoteIsLeft()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var created = await CreateAsync(fixture, seed, F.NoteRequest("") with { FilesFollow = true });
        var requested = (await fixture.Api.RequestUploadAsync(F.Editor, new UploadAttachmentCommand(Ref(seed, created.Id), F.UploadRequest()), None)).Value;

        var discarded = await fixture.Api.DeleteAttachmentAsync(F.Editor, FileRef(seed, created.Id, requested.Attachment.Id), None);

        Assert.True(discarded.IsSuccess, discarded.ToString());
        Assert.False(await ExistsAsync(fixture, seed, created.Id));
        Assert.Contains(fixture.Audit.Entries, entry => entry.Action == AuditActions.NoteDelete);
    }

    [Fact]
    public async Task AFailedCompletionOnATextlessNoteAlsoDeletesTheNote()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var created = await CreateAsync(fixture, seed, F.NoteRequest("") with { FilesFollow = true });
        var requested = (await fixture.Api.RequestUploadAsync(F.Editor, new UploadAttachmentCommand(Ref(seed, created.Id), F.UploadRequest(900)), None)).Value;
        fixture.Media.Put(NoteMedia.BlobName(Vessels.Nasha, created.Id, requested.Attachment.Id), F.FileBytes(NoteMedia.PdfType, 900));

        var completed = await fixture.Api.CompleteUploadAsync(F.Editor, FileRef(seed, created.Id, requested.Attachment.Id), None);

        Assert.Equal(ErrorKind.Validation, completed.Error?.Kind);
        Assert.False(await ExistsAsync(fixture, seed, created.Id));
    }

    [Fact]
    public async Task ADiscardedUploadOnANoteWithTextKeepsTheNote()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var requested = (await fixture.Api.RequestUploadAsync(F.Editor, new UploadAttachmentCommand(seed.NoteRef, F.UploadRequest()), None)).Value;

        var discarded = await fixture.Api.DeleteAttachmentAsync(F.Editor, FileRef(seed, seed.Note.Value.Id, requested.Attachment.Id), None);

        Assert.True(discarded.IsSuccess);
        Assert.True(await ExistsAsync(fixture, seed, seed.Note.Value.Id));
    }

    [Fact]
    public async Task EditingCanBlankTheTextWhileAnAttachmentRemains()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var created = await CreateAsync(fixture, seed, F.NoteRequest("Words") with { Links = [new("https://example.com/a", null)] });

        var edited = await fixture.Api.UpdateNoteAsync(
            F.Editor, new UpdateNoteCommand(Ref(seed, created.Id), new ProjectNoteUpdateRequest("  "), created.Etag), None);

        Assert.True(edited.IsSuccess, edited.ToString());
        Assert.Single(edited.Value.Attachments);
    }

    [Fact]
    public async Task EditingCannotRemoveTheLastLinkOfATextlessNote()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var created = await CreateAsync(fixture, seed, F.NoteRequest("") with { Links = [new("https://example.com/a", null)] });

        var edited = await fixture.Api.UpdateNoteAsync(
            F.Editor, new UpdateNoteCommand(Ref(seed, created.Id), new ProjectNoteUpdateRequest("") { Links = [] }, created.Etag), None);

        Assert.Equal(ErrorKind.Validation, edited.Error?.Kind);
        Assert.Single((await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, created.Id, None)).Value.Value.Attachments);
    }

    [Fact]
    public async Task EditingCannotBlankTheTextOfANoteWithNoAttachments()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var created = await CreateAsync(fixture, seed, F.NoteRequest("Words"));

        var edited = await fixture.Api.UpdateNoteAsync(
            F.Editor, new UpdateNoteCommand(Ref(seed, created.Id), new ProjectNoteUpdateRequest(""), created.Etag), None);

        Assert.Equal(ErrorKind.Validation, edited.Error?.Kind);
    }

    [Fact]
    public async Task ARemovedReadyFileCannotLeaveATextlessNoteEmpty()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var stored = (await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Note.Value.Id, None)).Value;
        var fileId = LogbookIds.NewId();
        var file = new NoteAttachment(fileId, NoteAttachmentKind.Photo, "a.jpg", "image/jpeg", 10, false, NoteAttachmentStatus.Ready);
        await fixture.Store.ReplaceNoteAsync(stored.Value with { Text = "", Attachments = [file] }, stored.ETag, None);

        var removed = await fixture.Api.DeleteAttachmentAsync(F.Editor, FileRef(seed, seed.Note.Value.Id, fileId), None);

        Assert.Equal(ErrorKind.Validation, removed.Error?.Kind);
        Assert.Single((await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Note.Value.Id, None)).Value.Value.Attachments);
    }

    [Fact]
    public async Task TheListShowsATextlessNoteWithABlankTextAndItsAttachment()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        await CreateAsync(fixture, seed, F.NoteRequest("") with { Links = [new("https://example.com/a", "Manual")] });

        var list = (await fixture.Api.ListNotesAsync(F.Crew, seed.ProjectRef, None)).Value;

        var textless = list.Notes.Single(note => note.Text.Length == 0);
        Assert.Equal("Manual", textless.Attachments.Single().Title);
    }
}
