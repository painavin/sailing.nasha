/*
 * Module Name
 *
 *      CleanPendingFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      "logbook clean-pending": a dry run changes nothing, only uploads Pending
 *      for longer than the stale age go, their blobs go with them, Ready files
 *      and links stay, a rerun finds nothing, and the audit log gets one entry
 *      per note.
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
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Logbook;
using NashaLib.Settings;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class CleanPendingFacts
{
    private static CancellationToken None => CancellationToken.None;

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private CleanPendingCommand Command(F fixture) =>
        new(
            fixture.Store,
            new InMemoryInventoryStore(),
            fixture.Media,
            fixture.Audit,
            _console,
            fixture.Clock,
            new TestOptionsMonitor<MediaOptions>(fixture.MediaSettings),
            new SettingsReader(new InMemorySettingsStore(), TimeProvider.System)
        );

    // Seeds the note with one Pending upload requested at the given time, plus
    // the fixture's Ready files.
    private static async Task<(LogbookSeed Seed, string StaleId)> SeedAsync(
        F fixture,
        TimeSpan age
    )
    {
        LogbookSeed seed = await fixture.SeedAsync();
        Versioned<ProjectNote> stored = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
        ).Value;
        NoteAttachment stale = new(
            LogbookIds.NewId(),
            NoteAttachmentKind.Photo,
            "old.jpg",
            "image/jpeg",
            10,
            false,
            NoteAttachmentStatus.Pending
        )
        {
            RequestedAt = F.Now - age,
        };
        await fixture.Store.ReplaceNoteAsync(
            stored.Value with
            {
                Attachments = [.. stored.Value.Attachments, stale],
            },
            stored.ETag,
            None
        );
        fixture.Media.Put(
            NoteMedia.BlobName(Vessels.Nasha, seed.Note.Value.Id, stale.Id),
            F.FileBytes(MediaFiles.JpegType, 10)
        );
        return (seed, stale.Id);
    }

    private static async Task<ProjectNote> NoteAsync(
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

    [Fact]
    public async Task ADryRunReportsAndWritesNothing()
    {
        F fixture = new();
        (LogbookSeed? seed, string? staleId) = await SeedAsync(
            fixture,
            TimeSpan.FromHours(30)
        );
        ProjectNote before = await NoteAsync(fixture, seed);
        int blobs = fixture.Media.Count;

        Result result = await Command(fixture)
            .RunAsync(new CleanPendingOptions(), None);

        Assert.True(result.IsSuccess);
        Assert.Contains(
            "Dry run",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "1 on 1 note",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Equal(before, await NoteAsync(fixture, seed));
        Assert.Equal(blobs, fixture.Media.Count);
        Assert.True(
            fixture.Media.Contains(
                NoteMedia.BlobName(Vessels.Nasha, seed.Note.Value.Id, staleId)
            )
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task ApplyRemovesOnlyTheStalePendingFilesAndTheirBlobs()
    {
        F fixture = new();
        (LogbookSeed? seed, string? staleId) = await SeedAsync(
            fixture,
            TimeSpan.FromHours(30)
        );

        Result result = await Command(fixture)
            .RunAsync(new CleanPendingOptions { Apply = true }, None);

        Assert.True(result.IsSuccess);
        ProjectNote note = await NoteAsync(fixture, seed);
        Assert.DoesNotContain(note.Attachments, attachment =>
            attachment.Id == staleId
        );
        // The Ready receipt and photo stay, and so does the recent Pending one
        // (requested five minutes ago).
        Assert.Equal(
            [F.ReceiptId, F.PhotoId, F.PendingId],
            note.Attachments.Select(attachment => attachment.Id)
        );
        Assert.False(
            fixture.Media.Contains(
                NoteMedia.BlobName(Vessels.Nasha, seed.Note.Value.Id, staleId)
            )
        );
        Assert.True(
            fixture.Media.Contains(
                NoteMedia.BlobName(
                    Vessels.Nasha,
                    seed.Note.Value.Id,
                    F.PendingId
                )
            )
        );
        AuditEntry entry = Assert.Single(fixture.Audit.Entries);
        Assert.Equal(AuditActions.NoteAttachmentRemove, entry.Action);
        Assert.Equal(["attachments"], entry.ChangedFields);
    }

    [Fact]
    public async Task ATextlessNoteWhoseOnlyFileIsStaleIsDeletedNotLeftEmpty()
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
        NoteAttachment stale = new(
            LogbookIds.NewId(),
            NoteAttachmentKind.Photo,
            "old.jpg",
            "image/jpeg",
            10,
            false,
            NoteAttachmentStatus.Pending
        )
        {
            RequestedAt = F.Now - TimeSpan.FromHours(30),
        };
        await fixture.Store.ReplaceNoteAsync(
            stored.Value with
            {
                Text = "",
                Attachments = [stale],
            },
            stored.ETag,
            None
        );

        Result result = await Command(fixture)
            .RunAsync(new CleanPendingOptions { Apply = true }, None);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            ErrorKind.NotFound,
            (
                await fixture.Store.GetNoteAsync(
                    Vessels.Nasha,
                    seed.Project.Value.Id,
                    seed.Note.Value.Id,
                    None
                )
            )
                .Error
                ?.Kind
        );
    }

    [Theory]
    [InlineData(23, false)]
    [InlineData(24, false)]
    [InlineData(25, true)]
    public async Task OnlyAnUploadOlderThanTheStaleAgeCounts(
        int hours,
        bool removed
    )
    {
        F fixture = new();
        (LogbookSeed? seed, string? staleId) = await SeedAsync(
            fixture,
            TimeSpan.FromHours(hours)
        );

        await Command(fixture)
            .RunAsync(new CleanPendingOptions { Apply = true }, None);

        Assert.Equal(
            !removed,
            (await NoteAsync(fixture, seed)).Attachments.Any(attachment =>
                attachment.Id == staleId
            )
        );
    }

    [Fact]
    public async Task ARerunFindsNothing()
    {
        F fixture = new();
        await SeedAsync(fixture, TimeSpan.FromHours(48));
        await Command(fixture)
            .RunAsync(new CleanPendingOptions { Apply = true }, None);
        int entries = fixture.Audit.Entries.Count;

        Result again = await Command(fixture)
            .RunAsync(new CleanPendingOptions { Apply = true }, None);

        Assert.True(again.IsSuccess);
        Assert.Equal(entries, fixture.Audit.Entries.Count);
        Assert.Contains(
            "0 on 0 note",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task LinksAreNeverTouchedAndAnUnknownVesselIsRefused()
    {
        F fixture = new();
        (LogbookSeed? seed, string _) = await SeedAsync(
            fixture,
            TimeSpan.FromHours(48)
        );
        NoteAttachment link = NoteLinks
            .Build([new NoteLinkInput("https://example.com", null)], 0)
            .Value.Single();
        Versioned<ProjectNote> stored = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
        ).Value;
        await fixture.Store.ReplaceNoteAsync(
            stored.Value with
            {
                Attachments =
                [
                    .. stored.Value.Attachments,
                    link with
                    {
                        Status = NoteAttachmentStatus.Pending,
                    },
                ],
            },
            stored.ETag,
            None
        );

        await Command(fixture)
            .RunAsync(new CleanPendingOptions { Apply = true }, None);
        Result unknown = await Command(fixture)
            .RunAsync(new CleanPendingOptions { VesselId = "atlantis" }, None);

        Assert.Contains(
            (await NoteAsync(fixture, seed)).Attachments,
            attachment => attachment.Kind == NoteAttachmentKind.Link
        );
        Assert.Equal(ErrorKind.NotFound, unknown.Error?.Kind);
    }
}
