/*
 * Module Name
 *
 *      InventoryMediaCleanupFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *      docs/guides/logbook-maintenance.md
 *      docs/architecture/export/export-and-backups.md section 4.1
 *
 * Abstract
 *
 *      An item's files beyond the five routes: deleted with the item, found
 *      by clean-pending and clean-orphans, named by the blob helper, valid in
 *      the media stores, and carried by the export.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Export;
using NashaLib.Inventory;
using NashaLib.Logbook;
using NashaLib.Settings;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;
using M = NashaLib.Tests.InventoryMediaFixture;

namespace NashaLib.Tests;

public class InventoryMediaCleanupFacts
{
    private readonly FakeConsole _console = new(isInputInteractive: false);

    private static readonly DateTimeOffset _old = M.Now.AddHours(-48);

    // ---- Deleting an item ----

    [Fact]
    public async Task DeletingAnItemDeletesItsFilesAndNoOthers()
    {
        M fixture = new();
        await fixture.SeedAsync();
        await fixture.SeedAsync(M.OtherSpareId);

        Result deleted = await fixture.Inventory.DeleteAsync(
            F.Editor,
            Vessels.Nasha,
            M.SpareId,
            M.None
        );

        Assert.True(deleted.IsSuccess, deleted.ToString());
        Assert.False(fixture.Media.Contains(M.BlobOf(M.SpareId, M.ReadyId)));
        Assert.False(fixture.Media.Contains(M.BlobOf(M.SpareId, M.PendingId)));
        Assert.False(fixture.Media.Contains(M.BlobOf(M.SpareId, M.ReceiptId)));
        Assert.True(
            fixture.Media.Contains(M.BlobOf(M.OtherSpareId, M.ReadyId))
        );
    }

    [Fact]
    public async Task ARefusedDeleteKeepsTheFiles()
    {
        M fixture = new();
        await fixture.SeedAsync();

        Result deleted = await fixture.Inventory.DeleteAsync(
            F.Crew,
            Vessels.Nasha,
            M.SpareId,
            M.None
        );

        Assert.Equal(ErrorKind.NotFound, deleted.Error?.Kind);
        Assert.True(fixture.Media.Contains(M.BlobOf(M.SpareId, M.ReadyId)));
    }

    // ---- logbook clean-pending ----

    private CleanPendingCommand PendingCommand(M fixture) =>
        new(
            new InMemoryLogbookStore(),
            fixture.Store,
            fixture.Media,
            fixture.Audit,
            _console,
            fixture.Clock,
            new TestOptionsMonitor<MediaOptions>(fixture.MediaSettings),
            new SettingsReader(new InMemorySettingsStore(), TimeProvider.System)
        );

    private static async Task MakePendingStaleAsync(M fixture)
    {
        await fixture.Store.UpdateAsync(
            Vessels.Nasha,
            M.SpareId,
            current =>
                current with
                {
                    Attachments =
                    [
                        .. current.Attachments.Select(file =>
                            file.Id == M.PendingId
                                ? file with
                                {
                                    RequestedAt = _old,
                                }
                                : file
                        ),
                    ],
                },
            M.None
        );
    }

    [Fact]
    public async Task CleanPendingFindsAStaleItemUploadButChangesNothingOnADryRun()
    {
        M fixture = new();
        await fixture.SeedAsync();
        await MakePendingStaleAsync(fixture);

        Result result = await PendingCommand(fixture)
            .RunAsync(new CleanPendingOptions(), M.None);

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Contains(
            $"item {M.SpareId}: 1",
            _console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Equal(3, (await fixture.StoredAsync()).Attachments.Count);
        Assert.True(fixture.Media.Contains(M.BlobOf(M.SpareId, M.PendingId)));
    }

    [Fact]
    public async Task CleanPendingApplyRemovesOnlyTheStalePendingFile()
    {
        M fixture = new();
        await fixture.SeedAsync();
        await MakePendingStaleAsync(fixture);

        Result result = await PendingCommand(fixture)
            .RunAsync(new CleanPendingOptions { Apply = true }, M.None);

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Equal(
            [M.ReadyId, M.ReceiptId],
            (await fixture.StoredAsync())
                .Attachments.Select(file => file.Id)
                .Order()
                .ToArray()
        );
        Assert.False(fixture.Media.Contains(M.BlobOf(M.SpareId, M.PendingId)));
        Assert.True(fixture.Media.Contains(M.BlobOf(M.SpareId, M.ReadyId)));
        AuditEntry entry = fixture.Audit.Entries.Single();
        Assert.Equal(AuditActions.InventoryAttachmentRemove, entry.Action);
        Assert.Equal(M.SpareId, entry.TargetId);
    }

    [Fact]
    public async Task CleanPendingLeavesAFreshPendingUploadAlone()
    {
        M fixture = new();
        await fixture.SeedAsync();

        Result result = await PendingCommand(fixture)
            .RunAsync(new CleanPendingOptions { Apply = true }, M.None);

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Equal(3, (await fixture.StoredAsync()).Attachments.Count);
        Assert.True(fixture.Media.Contains(M.BlobOf(M.SpareId, M.PendingId)));
        Assert.Empty(fixture.Audit.Entries);
    }

    // ---- logbook clean-orphans ----

    private CleanOrphansCommand OrphansCommand(M fixture) =>
        new(
            new OrphanScanner(
                new InMemoryLogbookStore(),
                fixture.Store,
                fixture.Media,
                fixture.Clock,
                new TestOptionsMonitor<MediaOptions>(fixture.MediaSettings),
                new SettingsReader(
                    new InMemorySettingsStore(),
                    TimeProvider.System
                )
            ),
            fixture.Media,
            fixture.Audit,
            _console,
            fixture.Clock
        );

    [Fact]
    public async Task NoItemsButItemFilesIsAFailedReadAndDeletesNothing()
    {
        M fixture = new();
        string blob = M.BlobOf(M.OtherSpareId, M.ReadyId);
        fixture.Media.Put(blob, F.FileBytes(MediaFiles.JpegType, 100), _old);

        Result result = await OrphansCommand(fixture)
            .RunAsync(new CleanOrphansOptions { Apply = true }, M.None);

        Assert.True(result.IsFailure);
        Assert.Contains(
            "failed read",
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.True(fixture.Media.Contains(blob));
        Assert.Empty(fixture.Audit.Entries);
    }

    [Fact]
    public async Task CleanOrphansKeepsTheFilesAnItemListsAndFindsTheRest()
    {
        M fixture = new();
        await fixture.SeedAsync();
        // A file of an item that is gone, and one its item no longer lists.
        string goneItem = M.BlobOf(M.OtherSpareId, M.ReadyId);
        string unlisted = M.BlobOf(
            M.SpareId,
            "cccccccc000040008000000000000009"
        );
        fixture.Media.Put(goneItem, F.FileBytes(MediaFiles.JpegType, 10), _old);
        fixture.Media.Put(unlisted, F.FileBytes(MediaFiles.JpegType, 10), _old);

        Result dry = await OrphansCommand(fixture)
            .RunAsync(new CleanOrphansOptions(), M.None);

        string output = _console.OutWriter.ToString();
        Assert.True(dry.IsSuccess, dry.ToString());
        Assert.Contains(goneItem, output, StringComparison.Ordinal);
        Assert.Contains(unlisted, output, StringComparison.Ordinal);
        Assert.Contains("item gone: 1", output, StringComparison.Ordinal);
        Assert.Contains(
            "item has no such attachment: 1",
            output,
            StringComparison.Ordinal
        );
        Assert.True(fixture.Media.Contains(goneItem));

        Result applied = await OrphansCommand(fixture)
            .RunAsync(new CleanOrphansOptions { Apply = true }, M.None);

        Assert.True(applied.IsSuccess, applied.ToString());
        Assert.False(fixture.Media.Contains(goneItem));
        Assert.False(fixture.Media.Contains(unlisted));
        Assert.True(fixture.Media.Contains(M.BlobOf(M.SpareId, M.ReadyId)));
        Assert.True(fixture.Media.Contains(M.BlobOf(M.SpareId, M.PendingId)));
        Assert.True(fixture.Media.Contains(M.BlobOf(M.SpareId, M.ReceiptId)));
    }

    [Fact]
    public async Task CleanOrphansNeverTouchesAYoungItemFile()
    {
        M fixture = new();
        await fixture.SeedAsync();
        string young = M.BlobOf(M.OtherSpareId, M.ReadyId);
        fixture.Media.Put(young, F.FileBytes(MediaFiles.JpegType, 10));

        Result applied = await OrphansCommand(fixture)
            .RunAsync(new CleanOrphansOptions { Apply = true }, M.None);

        Assert.True(applied.IsSuccess, applied.ToString());
        Assert.True(fixture.Media.Contains(young));
    }

    // ---- Names ----

    [Fact]
    public void AnItemsBlobNameRoundTripsAndNeverReadsAsANote()
    {
        string name = InventoryMedia.BlobName(
            Vessels.Nasha,
            M.SpareId,
            M.ReadyId
        );

        Assert.Equal($"nasha/inventory/{M.SpareId}/{M.ReadyId}", name);
        Assert.True(
            InventoryMedia.TryParseBlobName(
                name,
                out string spare,
                out string file
            )
        );
        Assert.Equal((M.SpareId, M.ReadyId), (spare, file));
        Assert.False(NoteMedia.TryParseBlobName(name, out _, out _));
        Assert.False(
            InventoryMedia.TryParseBlobName(
                $"nasha/{M.SpareId}/{M.ReadyId}",
                out _,
                out _
            )
        );
        Assert.False(
            InventoryMedia.TryParseBlobName(
                $"atlantis/inventory/{M.SpareId}/{M.ReadyId}",
                out _,
                out _
            )
        );
        Assert.False(
            InventoryMedia.TryParseBlobName(
                $"nasha/inventory/../{M.ReadyId}",
                out _,
                out _
            )
        );
    }

    [Fact]
    public void TheMediaStoresAcceptAnItemsNamesAndPrefixAndNothingLooser()
    {
        Assert.True(MediaBlobNames.IsValid(M.BlobOf(M.SpareId, M.ReadyId)));
        Assert.True(
            MediaBlobNames.IsValidPrefix(
                InventoryMedia.SparePrefix(Vessels.Nasha, M.SpareId)
            )
        );
        Assert.False(MediaBlobNames.IsValid("nasha/inventory/x/y"));
        Assert.False(
            MediaBlobNames.IsValidPrefix(
                InventoryMedia.InventoryPrefix(Vessels.Nasha)
            )
        );
        Assert.False(
            MediaBlobNames.IsValid(
                $"nasha/inventory/{M.SpareId}/{M.ReadyId}/more"
            )
        );
    }

    // ---- Export ----

    [Fact]
    public async Task AnItemsFileTravelsWithTheExport()
    {
        using ExportHarness harness = new();
        string name = M.BlobOf(M.SpareId, M.ReadyId);
        harness.Blobs.Add("media", name, [1, 2, 3], "image/jpeg");

        string folder = await harness.ExportAllAsync();

        string path = Path.Combine(folder, "files/media", name);
        Assert.True(File.Exists(path));
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(path));
    }
}
