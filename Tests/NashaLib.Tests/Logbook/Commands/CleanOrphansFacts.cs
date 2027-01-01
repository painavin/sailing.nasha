/*
 * Module Name
 *
 *      CleanOrphansFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/content/post-media.md section 1
 *
 * Abstract
 *
 *      Facts for "logbook clean-orphans" and the orphan count in "logbook
 *      verify": what counts as an orphan, what is always kept, the safety
 *      stops, the dry run, the cap, the audit entry and the exit status.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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

public class CleanOrphansFacts
{
    private static readonly DateTimeOffset _old =
        F.Now - TimeSpan.FromHours(48);

    private static CancellationToken None => CancellationToken.None;

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private OrphanScanner Scanner(F fixture, ILogbookStore? store = null) =>
        new(
            store ?? fixture.Store,
            new InMemoryInventoryStore(),
            fixture.Media,
            fixture.Clock,
            new TestOptionsMonitor<MediaOptions>(fixture.MediaSettings),
            new SettingsReader(new InMemorySettingsStore(), TimeProvider.System)
        );

    private CleanOrphansCommand Command(
        F fixture,
        ILogbookStore? store = null,
        IMediaStore? media = null
    ) =>
        new(
            Scanner(fixture, store),
            media ?? fixture.Media,
            fixture.Audit,
            _console,
            fixture.Clock
        );

    // The fixture's seeded blobs are made "now"; this makes them older than any
    // minimum age.
    private static async Task<LogbookSeed> SeedOldAsync(F fixture)
    {
        LogbookSeed seed = await fixture.SeedAsync();
        foreach (
            string? fileId in new[] { F.ReceiptId, F.PhotoId, F.PendingId }
        )
        {
            string name = NoteMedia.BlobName(
                Vessels.Nasha,
                seed.Note.Value.Id,
                fileId
            );
            fixture.Media.Put(name, F.FileBytes(MediaFiles.JpegType, 10), _old);
        }

        return seed;
    }

    private static string PutOrphan(
        F fixture,
        string noteId,
        DateTimeOffset createdAt,
        int size = 10
    )
    {
        string name = NoteMedia.BlobName(
            Vessels.Nasha,
            noteId,
            LogbookIds.NewId()
        );
        fixture.Media.Put(
            name,
            F.FileBytes(MediaFiles.JpegType, size),
            createdAt
        );
        return name;
    }

    [Fact]
    public async Task ABlobWhoseNoteIsGoneIsAnOrphan()
    {
        F fixture = new();
        await SeedOldAsync(fixture);
        string name = PutOrphan(fixture, LogbookIds.NewId(), _old, size: 4);

        OrphanReport report = (
            await Scanner(fixture)
                .ScanAsync(Vessels.Nasha, TimeSpan.FromHours(24), None)
        ).Value;

        OrphanBlob orphan = Assert.Single(report.Orphans);
        Assert.Equal(
            (name, OrphanReason.MissingNote),
            (orphan.BlobName, orphan.Reason)
        );
        Assert.Equal(4, report.OrphanBytes);
    }

    [Fact]
    public async Task ABlobWhoseNoteHasNoSuchAttachmentIsAnOrphan()
    {
        F fixture = new();
        LogbookSeed seed = await SeedOldAsync(fixture);
        string name = PutOrphan(fixture, seed.Note.Value.Id, _old);

        OrphanReport report = (
            await Scanner(fixture)
                .ScanAsync(Vessels.Nasha, TimeSpan.FromHours(24), None)
        ).Value;

        OrphanBlob orphan = Assert.Single(report.Orphans);
        Assert.Equal(
            (name, OrphanReason.MissingAttachment),
            (orphan.BlobName, orphan.Reason)
        );
    }

    [Fact]
    public async Task LiveAttachmentsAndAFreshPendingUploadAreKept()
    {
        F fixture = new();
        await SeedOldAsync(fixture);

        OrphanReport report = (
            await Scanner(fixture)
                .ScanAsync(Vessels.Nasha, TimeSpan.FromHours(24), None)
        ).Value;

        Assert.Empty(report.Orphans);
        Assert.Equal(
            (3, 2, 1),
            (report.Scanned, report.KeptLive, report.KeptPending)
        );
    }

    [Fact]
    public async Task AStalePendingAttachmentIsLeftToCleanPendingNotCalledAnOrphan()
    {
        F fixture = new();
        LogbookSeed seed = await SeedOldAsync(fixture);
        Versioned<ProjectNote> stored = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
        ).Value;
        List<NoteAttachment> attachments = stored
            .Value.Attachments.Select(file =>
                file.Id == F.PendingId
                    ? file with
                    {
                        RequestedAt = F.Now - TimeSpan.FromHours(30),
                    }
                    : file
            )
            .ToList();
        await fixture.Store.ReplaceNoteAsync(
            stored.Value with
            {
                Attachments = attachments,
            },
            stored.ETag,
            None
        );

        OrphanReport report = (
            await Scanner(fixture)
                .ScanAsync(Vessels.Nasha, TimeSpan.FromHours(24), None)
        ).Value;

        Assert.Empty(report.Orphans);
    }

    [Fact]
    public async Task APostPhotoUnderThePostsPrefixIsNeverScannedOrDeleted()
    {
        F fixture = new();
        await SeedOldAsync(fixture);
        string name = NashaLib.Content.PostBlobNames.For(
            Vessels.Nasha,
            "01JF3K8Z4Q",
            "photo0000000000000001"
        );
        fixture.Media.Put(name, F.FileBytes(MediaFiles.JpegType, 10), _old);

        OrphanReport report = (
            await Scanner(fixture)
                .ScanAsync(Vessels.Nasha, TimeSpan.FromHours(24), None)
        ).Value;

        Assert.Empty(report.Orphans);
        Assert.Equal(3, report.Scanned);
    }

    [Theory]
    [InlineData(23, true)]
    [InlineData(24, false)]
    [InlineData(25, false)]
    public async Task AnOrphanYoungerThanTheMinimumAgeIsKept(
        int ageHours,
        bool kept
    )
    {
        F fixture = new();
        await SeedOldAsync(fixture);
        PutOrphan(
            fixture,
            LogbookIds.NewId(),
            F.Now - TimeSpan.FromHours(ageHours)
        );

        OrphanReport report = (
            await Scanner(fixture)
                .ScanAsync(Vessels.Nasha, TimeSpan.FromHours(24), None)
        ).Value;

        Assert.Equal(
            kept ? (0, 1) : (1, 0),
            (report.Orphans.Count, report.KeptYoung)
        );
    }

    [Fact]
    public async Task NoNotesButBlobsIsAFailedReadAndDeletesNothing()
    {
        F fixture = new();
        string name = PutOrphan(fixture, LogbookIds.NewId(), _old);

        Result result = await Command(fixture)
            .RunAsync(new CleanOrphansOptions { Apply = true }, None);

        Assert.True(result.IsFailure);
        Assert.Contains(
            "failed read",
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.True(fixture.Media.Contains(name));
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AnUnreadableNoteListStopsTheRunAndDeletesNothing()
    {
        F fixture = new();
        await SeedOldAsync(fixture);
        string name = PutOrphan(fixture, LogbookIds.NewId(), _old);
        ILogbookStore broken = Proxy<ILogbookStore>.Create(
            fixture.Store,
            nameof(ILogbookStore.ListNotesAsync)
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Command(fixture, store: broken)
                .RunAsync(new CleanOrphansOptions { Apply = true }, None)
        );

        Assert.True(fixture.Media.Contains(name));
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task ADryRunReportsAndDeletesNothing()
    {
        F fixture = new();
        await SeedOldAsync(fixture);
        string name = PutOrphan(fixture, LogbookIds.NewId(), _old);

        Result result = await Command(fixture)
            .RunAsync(new CleanOrphansOptions(), None);

        Assert.True(result.IsSuccess);
        string text = _console.OutWriter.ToString();
        Assert.Contains("Dry run", text, StringComparison.Ordinal);
        Assert.Contains("note gone: 1", text, StringComparison.Ordinal);
        Assert.True(fixture.Media.Contains(name));
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task ApplyDeletesOnlyOrphansAndWritesOneAuditEntryWithCountsOnly()
    {
        F fixture = new();
        LogbookSeed seed = await SeedOldAsync(fixture);
        string gone = PutOrphan(fixture, LogbookIds.NewId(), _old);
        string leftover = PutOrphan(fixture, seed.Note.Value.Id, _old);

        Result result = await Command(fixture)
            .RunAsync(new CleanOrphansOptions { Apply = true }, None);

        Assert.True(result.IsSuccess);
        Assert.False(fixture.Media.Contains(gone));
        Assert.False(fixture.Media.Contains(leftover));
        Assert.Equal(3, fixture.Media.Count);
        AuditEntry entry = Assert.Single(fixture.Audit.Entries);
        Assert.Equal(AuditActions.MediaOrphansRemove, entry.Action);
        Assert.Equal(["deleted:2"], entry.ChangedFields);
        Assert.DoesNotContain(
            seed.Note.Value.Id,
            entry.TargetId,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "2 orphan file(s) deleted, 0 failed",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ARunDeletesAtMostTheCapAndSaysToRunAgain()
    {
        F fixture = new();
        await SeedOldAsync(fixture);
        string noteId = LogbookIds.NewId();
        for (
            int orphanIdx = 0;
            orphanIdx < CleanOrphansCommand.MaxDeletionsPerRun + 3;
            orphanIdx++
        )
        {
            PutOrphan(fixture, noteId, _old);
        }

        Result result = await Command(fixture)
            .RunAsync(new CleanOrphansOptions { Apply = true }, None);

        Assert.True(result.IsSuccess);
        Assert.Equal(3 + 3, fixture.Media.Count);
        Assert.Contains(
            "Run it again",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Equal(
            [$"deleted:{CleanOrphansCommand.MaxDeletionsPerRun}"],
            Assert.Single(fixture.Audit.Entries).ChangedFields
        );
    }

    [Fact]
    public async Task AFailedDeleteIsReportedAndTheRunFails()
    {
        F fixture = new();
        await SeedOldAsync(fixture);
        string name = PutOrphan(fixture, LogbookIds.NewId(), _old);
        IMediaStore broken = Proxy<IMediaStore>.Create(
            fixture.Media,
            nameof(IMediaStore.DeleteAsync)
        );

        Result result = await Command(fixture, media: broken)
            .RunAsync(new CleanOrphansOptions { Apply = true }, None);

        Assert.True(result.IsFailure);
        Assert.Contains(
            "FAILED " + name,
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task AnotherVesselsBlobsAreNeverScanned()
    {
        F fixture = new();
        await SeedOldAsync(fixture);
        fixture.Media.Put(
            NoteMedia.BlobName(
                Vessels.Sim,
                LogbookIds.NewId(),
                LogbookIds.NewId()
            ),
            [1],
            _old
        );

        OrphanReport report = (
            await Scanner(fixture)
                .ScanAsync(Vessels.Nasha, TimeSpan.FromHours(24), None)
        ).Value;

        Assert.Empty(report.Orphans);
        Assert.Equal(3, report.Scanned);
    }

    [Fact]
    public async Task VerifyReportsTheOrphanCountAndDeletesNothing()
    {
        F fixture = new();
        await SeedOldAsync(fixture);
        string name = PutOrphan(fixture, LogbookIds.NewId(), _old);

        await new VerifyCommand(
            _console,
            new FakeLogbookDocuments(),
            Scanner(fixture)
        ).RunAsync(new VerifyOptions(), None);

        Assert.Contains(
            "Orphan media files: 1 (1 note gone, 0 no such attachment, 0 item gone, 0 no such item attachment)",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.True(fixture.Media.Contains(name));
    }

    // Delegates every call to the target, except the named method, which throws
    // as a broken dependency would.
    private class Proxy<T> : DispatchProxy
        where T : class
    {
        private T _target = null!;
        private string _broken = string.Empty;

        public static T Create(T target, string broken)
        {
            T proxy = Create<T, Proxy<T>>();
            Proxy<T> self = (Proxy<T>)(object)proxy;
            (self._target, self._broken) = (target, broken);
            return proxy;
        }

        protected override object? Invoke(
            MethodInfo? targetMethod,
            object?[]? args
        )
        {
            if (targetMethod!.Name == _broken)
            {
                throw new InvalidOperationException("The dependency is down.");
            }

            try
            {
                return targetMethod.Invoke(_target, args);
            }
            catch (TargetInvocationException exception)
                when (exception.InnerException is not null)
            {
                throw exception.InnerException;
            }
        }
    }
}
