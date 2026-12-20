/*
 * Module Name
 *
 *      LateGpsFixFacts.cs
 *
 * Abstract
 *
 *      Tests: late GPS fix.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The late GPS fix signal: a GPS fix written at or before the end of the newest
// segment is counted, audited, kept on the run record, shown on the Process
// card and said by the import; only a Reprocess reprocesses it. Positions are
// synthetic.
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class LateGpsFixFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly SourceDescriptor _source = new(
        Vessels.Nasha,
        "inreach-1",
        GpsFixSourceKind.Import
    );

    private static GpsFix MakeGpsFix(string id, DateTimeOffset time) =>
        new(
            Vessels.Nasha,
            "inreach-1",
            GpsFixSourceKind.Import,
            id,
            time,
            1.0,
            -30.0,
            true
        );

    // A harness with one processed track, and an ingest that knows the stored
    // segments.
    private static async Task<(
        ProcessHarness Harness,
        GpsFixIngest Ingest,
        DateTimeOffset NewestEnd
    )> StartAsync()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);
        DateTimeOffset newestEnd = (
            await harness.Segments.ListAsync(
                Vessels.Nasha,
                new SegmentRange(),
                None
            )
        ).Value.Max(segment => segment.End);
        GpsFixIngest ingest = new(
            harness.GpsFixes,
            new InMemoryRawPayloadStore(),
            harness.Audit,
            harness.Time,
            harness.Requests,
            harness.Segments
        );
        return (harness, ingest, newestEnd);
    }

    private static Task<Result<GpsFixIngestResult>> IngestAsync(
        GpsFixIngest ingest,
        params GpsFix[] gpsFixes
    ) =>
        ingest.IngestAsync(
            new GpsFixIngestRequest(_source, gpsFixes, "cli"),
            None
        );

    [Fact]
    public async Task OnlyGpsFixesAtOrBeforeTheEndOfTheNewestSegmentAreLateAndTheyAreCountedAuditedAndKept()
    {
        (
            ProcessHarness harness,
            GpsFixIngest ingest,
            DateTimeOffset newestEnd
        ) = await StartAsync();

        GpsFixIngestResult result = (
            await IngestAsync(
                ingest,
                MakeGpsFix("late1", newestEnd.AddHours(-30)),
                MakeGpsFix("late2", newestEnd),
                MakeGpsFix("new", newestEnd.AddMinutes(10))
            )
        ).Value;

        Assert.Equal((3, 2), (result.Written, result.LateGpsFixes));
        AuditEntry entry = ((InMemoryAuditLog)harness.Audit).Entries.Last(
            audit => audit.Action == AuditActions.TelemetryImport
        );
        Assert.Equal(["written:3", "late:2"], entry.ChangedFields);
        TrackingRun run = (await harness.RunStore.GetAsync(Vessels.Nasha, None))
            .Value!
            .Run;
        Assert.Equal((2, true), (run.LateGpsFixes, run.PositionsPending));
    }

    [Fact]
    public async Task NewerGpsFixesAreNotLateAndAnAuditEntryWithoutLateOnesHasNoLateField()
    {
        (
            ProcessHarness harness,
            GpsFixIngest ingest,
            DateTimeOffset newestEnd
        ) = await StartAsync();

        GpsFixIngestResult result = (
            await IngestAsync(
                ingest,
                MakeGpsFix("new", newestEnd.AddMinutes(10))
            )
        ).Value;

        Assert.Equal(0, result.LateGpsFixes);
        Assert.Equal(
            ["written:1"],
            ((InMemoryAuditLog)harness.Audit)
                .Entries.Last(audit =>
                    audit.Action == AuditActions.TelemetryImport
                )
                .ChangedFields
        );
        Assert.Equal(
            0,
            (await harness.RunStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .Run
                .LateGpsFixes
        );
    }

    [Fact]
    public async Task AStoredLateGpsFixIsNotCountedAgainWhenItIsSentAgain()
    {
        (_, GpsFixIngest ingest, DateTimeOffset newestEnd) = await StartAsync();
        await IngestAsync(ingest, MakeGpsFix("late1", newestEnd.AddHours(-30)));

        GpsFixIngestResult again = (
            await IngestAsync(
                ingest,
                MakeGpsFix("late1", newestEnd.AddHours(-30))
            )
        ).Value;

        Assert.Equal((0, 0), (again.Written, again.LateGpsFixes));
    }

    [Fact]
    public async Task TheProcessCardAnswersTheLateCountAndAReprocessClearsIt()
    {
        (
            ProcessHarness harness,
            GpsFixIngest ingest,
            DateTimeOffset newestEnd
        ) = await StartAsync();
        await IngestAsync(
            ingest,
            MakeGpsFix("late1", newestEnd.AddHours(-30)),
            MakeGpsFix("late2", newestEnd.AddHours(-29))
        );
        ProcessApi api = new(
            harness.Runner,
            harness.Requests,
            harness.RunStore,
            new TestOptionsMonitor<ProcessOptions>(harness.ProcessOptions),
            new RoleGuard(),
            harness.Time
        );

        ProcessLastResponse before = (
            await api.LastAsync(LogbookApiFixture.Owner, None)
        ).Value;
        await harness.Runner.RunAsync(
            Vessels.Nasha,
            new ProcessRunRequest("owner-1", ProcessRunSource.Button)
            {
                Reprocess = true,
                ConfirmHiddenLoss = true,
            },
            None
        );
        ProcessLastResponse after = (
            await api.LastAsync(LogbookApiFixture.Owner, None)
        ).Value;

        Assert.Equal((2, 0), (before.LateGpsFixes, after.LateGpsFixes));
    }
}
