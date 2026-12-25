/*
 * Module Name
 *
 *      ImportTargetFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md sections 5 and 12
 *
 * Abstract
 *
 *      The document targets over the real SQLite seams and the logbook fake:
 *      an archive imports into each container and reads back as it was.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Content;
using NashaLib.Export;
using NashaLib.Logbook;
using NashaLib.Readings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class ImportTargetFacts
{
    private const string Project =
        """{"id":"project:p1","type":"project","vesselId":"nasha","projectId":"p1","title":"Winch"}""";

    private const string Post =
        """{"id":"post:01ARZ3NDEKTSV4RRFFQ69G5FAV","type":"post","vesselId":"nasha","title":"Landfall","sortAt":1796083200000}""";

    private const string Series =
        """{"id":"series:m-1","type":"series","vesselId":"nasha","name":"Port engine","kind":"counter"}""";

    private const string Reading =
        """{"id":"reading:m-1:1796083200000","type":"reading","vesselId":"nasha","seriesId":"m-1","at":1796083200000,"value":12.5,"ttl":7776000}""";

    private const string GpsFixJson =
        """{"id":"inreach-1:1001","vesselId":"nasha","day":"2026-12-01","type":"gpsFix","source":"inreach-1","sourceKind":"import","sourceGpsFixId":"1001","time":1796083200000,"lat":-41.5,"lon":83.25,"altM":12.5,"sogMps":2,"cogDegTrue":270,"valid":true,"rawRef":null}""";

    private static Dictionary<string, string[]> Documents() =>
        new()
        {
            ["logbook"] = [Project],
            ["content"] = [Post],
            ["readings"] = [Series, Reading],
            ["telemetry"] = [GpsFixJson],
        };

    [Fact]
    public async Task An_archive_imports_into_the_sqlite_stores_and_reads_back_whole()
    {
        using TempSqliteFile file = new();
        SqliteDatabase database = file.NewDatabase();
        FakeTimeProvider clock = new(ImportTestArchive.Start);
        IImportDocumentTarget[] targets =
        [
            new LogbookImportTarget(
                new SqliteLogbookDocuments(database, clock)
            ),
            new PostImportTarget(new SqlitePostDocuments(database)),
            new ReadingImportTarget(
                new SqliteReadingDocuments(database, clock)
            ),
            new GpsFixImportTarget(new SqliteGpsFixStore(database)),
        ];
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig rig = new(targets);

        Result first = await rig.RunAsync(archive, apply: true);
        Result second = await rig.RunAsync(archive, apply: true);

        Assert.True(first.IsSuccess, first.Error?.Message + rig.Output);
        Assert.Contains(
            "documents: 5 written, 0 left as they were.",
            rig.Output
        );
        Assert.True(second.IsSuccess);
        Assert.Contains(
            "documents: 0 written, 5 left as they were.",
            rig.Output
        );
        Assert.Equal(2, CountOf(rig.Output, "Verify: 0 differences."));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_different_GpsFix_is_refused_without_overwrite_and_replaced_with_it(
        bool useMemory
    )
    {
        using TempSqliteFile file = new();
        IGpsFixStore store = useMemory
            ? new InMemoryGpsFixStore()
            : new SqliteGpsFixStore(file.NewDatabase());
        GpsFixImportTarget target = new(store);
        await target.WriteAsync(
            "nasha",
            [
                new ExportDocument(
                    "inreach-1:1001",
                    "gpsFix",
                    GpsFixJson.Replace("-41.5", "-40.5")
                ),
            ],
            CancellationToken.None
        );
        IImportDocumentTarget[] targets =
        [
            new MemoryImportTarget("logbook"),
            new MemoryImportTarget("content"),
            new MemoryImportTarget("readings"),
            target,
        ];
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig rig = new(targets);

        Result refused = await rig.RunAsync(archive, apply: true);
        Result replaced = await rig.RunAsync(
            archive,
            apply: true,
            overwrite: true
        );

        Assert.True(refused.IsFailure);
        Assert.True(replaced.IsSuccess, replaced.Error?.Message);
        Assert.Contains(
            "1 GPS fix(es) differ and will be replaced by the archive's (--overwrite).",
            rig.Output
        );
        ExportDocument stored = (
            await target.FindAsync(
                "nasha",
                new ExportDocument("inreach-1:1001", "gpsFix", GpsFixJson),
                CancellationToken.None
            )
        )!;
        Assert.Equal(
            ImportClass.Same,
            ImportClassifier.Classify(GpsFixJson, stored.Json)
        );
        Assert.Contains("Verify: 0 differences.", rig.Output);
    }

    [Fact]
    public async Task The_logbook_target_creates_then_replaces_by_id()
    {
        FakeLogbookDocuments documents = new();
        LogbookImportTarget target = new(documents);

        await target.WriteAsync(
            "nasha",
            [new ExportDocument("project:p1", "project", Project)],
            CancellationToken.None
        );
        await target.WriteAsync(
            "nasha",
            [
                new ExportDocument(
                    "project:p1",
                    "project",
                    Project.Replace("Winch", "Winches")
                ),
            ],
            CancellationToken.None
        );

        ExportDocument? found = await target.FindAsync(
            "nasha",
            "project:p1",
            CancellationToken.None
        );
        Assert.Contains("Winches", found!.Json);
        Assert.Equal(1, documents.Count);
        Assert.Null(
            await target.FindAsync(
                "nasha",
                "project:zz",
                CancellationToken.None
            )
        );
    }

    [Fact]
    public async Task A_found_document_has_no_system_properties()
    {
        FakeLogbookDocuments documents = new();
        LogbookImportTarget target = new(documents);
        await target.WriteAsync(
            "nasha",
            [new ExportDocument("project:p1", "project", Project)],
            CancellationToken.None
        );

        ExportDocument? found = await target.FindAsync(
            "nasha",
            "project:p1",
            CancellationToken.None
        );

        Assert.DoesNotContain("_etag", found!.Json);
        Assert.Equal(
            ImportClass.Same,
            ImportClassifier.Classify(Project, found.Json)
        );
    }

    private static int CountOf(string text, string part)
    {
        int count = 0;
        for (
            int at = text.IndexOf(part, StringComparison.Ordinal);
            at >= 0;
            at = text.IndexOf(part, at + 1, StringComparison.Ordinal)
        )
        {
            count++;
        }

        return count;
    }
}
