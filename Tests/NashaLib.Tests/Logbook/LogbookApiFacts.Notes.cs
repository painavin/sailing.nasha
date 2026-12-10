/*
 * Module Name
 *
 *      LogbookApiFacts.Notes.cs
 *
 * Abstract
 *
 *      LogbookApi note facts: notes as a dated log (decision #40; part of LogbookApiFacts).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using NashaApi.Apis;

using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

using Xunit;

using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    // ---- Notes (decision #40) ----

    [Fact]
    public async Task TheServerRecordsWhenAndWhoWroteANote()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var byOwner = (await fixture.Api.CreateNoteAsync(F.Owner, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()), None)).Value;
        var byEditor = (await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()), None)).Value;
        var byUnlisted = (await fixture.Api.CreateNoteAsync(
            ApiHarness.SignedIn(F.UnlistedEditorId, Role.Editor), new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()), None)).Value;
        var byUnlistedOwner = (await fixture.Api.CreateNoteAsync(
            ApiHarness.SignedIn(F.UnlistedEditorId, Role.Owner, Role.Editor), new CreateNoteCommand(seed.ProjectRef, F.NoteRequest()), None)).Value;

        Assert.Equal(F.Now, byOwner.RecordedAt);
        Assert.Equal(TimeSpan.Zero, byOwner.RecordedAt.Offset);
        Assert.Equal("Navin", byOwner.AuthorName);
        Assert.Equal("Shannon", byEditor.AuthorName);
        Assert.Equal("Editor", byUnlisted.AuthorName);
        Assert.Equal("Owner", byUnlistedOwner.AuthorName);
        var stored = (await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, byOwner.Id, None)).Value.Value;
        Assert.Equal(Role.Owner, stored.AuthorRole);
        Assert.Equal(F.OwnerId.ToString("D"), stored.Stamp.CreatedBy);
        Assert.DoesNotContain(F.OwnerId.ToString("D"), JsonSerializer.Serialize(byOwner, _web), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileAttachmentsAreRefusedUntilTheUploadJob(bool isMoney)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var request = new ProjectNoteRequest("Photo of the chainplate", [new(NoteAttachmentKind.Photo, "c.jpg", "image/jpeg", 100, isMoney)]);

        var result = await fixture.Api.CreateNoteAsync(F.Owner, new CreateNoteCommand(seed.ProjectRef, request), None);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Single((await fixture.Store.ListNotesAsync(Vessels.Nasha, seed.Project.Value.Id, None)).Value);
    }

    [Fact]
    public async Task AnEmptyAttachmentListIsNoAttachments()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var result = await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, new ProjectNoteRequest("Text", [])), None);

        Assert.Empty(result.Value.Attachments);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ABlankNoteWithNoAttachmentIsA400(string text)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();

        var created = await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest(text)), None);

        Assert.Equal(ErrorKind.Validation, created.Error?.Kind);
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task UpdatingANoteChangesOnlyItsText()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        fixture.Clock.Now = F.Now.AddDays(1);

        var updated = (await fixture.Api.UpdateNoteAsync(
            F.Editor, new UpdateNoteCommand(seed.NoteRef, new ProjectNoteUpdateRequest("Rigger booked for 6 January."), seed.Note.ETag), None)).Value;

        var stored = (await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Note.Value.Id, None)).Value.Value;
        Assert.Equal(seed.Note.Value with { Text = "Rigger booked for 6 January.", Stamp = stored.Stamp }, stored);
        Assert.Equal(seed.Note.Value.Stamp with { UpdatedBy = F.EditorId.ToString("D"), UpdatedAt = F.Now.AddDays(1) }, stored.Stamp);
        Assert.Equal(seed.Note.Value.RecordedAt, updated.RecordedAt);
        Assert.Equal(F.Now.AddDays(1), updated.UpdatedAt);
        Assert.Equal("Navin", updated.AuthorName);
    }

    [Fact]
    public async Task NotesAreNewestFirstAndTheDetailHasTheLatestFiveAndTheTotal()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var created = new List<string>();
        for (var noteIdx = 0; noteIdx < 7; noteIdx++)
        {
            fixture.Clock.Now = F.Now.AddMinutes(noteIdx);
            created.Add((await fixture.Api.CreateNoteAsync(F.Editor, new CreateNoteCommand(seed.ProjectRef, F.NoteRequest($"Entry {noteIdx}")), None)).Value.Id);
        }

        var notes = (await fixture.Api.ListNotesAsync(F.Crew, seed.ProjectRef, None)).Value;
        var detail = (await fixture.Api.GetProjectAsync(F.Crew, seed.ProjectRef, None)).Value;

        var newestFirst = created.AsEnumerable().Reverse().Append(seed.Note.Value.Id).ToList();
        Assert.Equal(newestFirst, notes.Notes.Select(note => note.Id));
        Assert.Equal(newestFirst.Take(LogbookLimits.NotesOnProjectDetail), detail.LatestNotes.Select(note => note.Id));
        Assert.Equal(8, detail.NotesTotal);
    }
}
