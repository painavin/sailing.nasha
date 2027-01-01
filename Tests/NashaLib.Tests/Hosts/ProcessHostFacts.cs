/*
 * Module Name
 *
 *      ProcessHostFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *
 * Abstract
 *
 *      The Process positions button (D8): Owner only on both hosts, role before
 *      body, a reprocess needs a confirm, a press queues and answers 202 even
 *      while a run is live, counts and plain words only in the answer, and the
 *      owner's id in the audit entry. Made-up zone and ocean data only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaFn.Apis.Http;
using NashaLib.Common;
using NashaLib.Tracking;
using NashaWeb.Helpers;
using Xunit;

namespace NashaLib.Tests;

public sealed class ProcessApiFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static ProcessApi ApiFor(ProcessHarness harness) =>
        new(
            harness.Runner,
            harness.Requests,
            harness.RunStore,
            new TestOptionsMonitor<ProcessOptions>(harness.ProcessOptions),
            new RoleGuard(),
            harness.Time
        );

    private static readonly ProcessPositionsRequest _plain = new();

    public static TheoryData<LogbookCaller> Refused() =>
        [
            LogbookCaller.Anonymous,
            LogbookCaller.Guest,
            LogbookCaller.Lookout,
            LogbookCaller.Crew,
            LogbookCaller.Editor,
        ];

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task OnlyTheOwnerMayProcessOrReadTheLastRunAndNothingIsQueuedForAnyoneElse(
        LogbookCaller caller
    )
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        ProcessApi api = ApiFor(harness);

        Result<ProcessQueuedResponse> queued = await api.RequestAsync(
            LogbookApiFixture.As(caller),
            _plain,
            None
        );
        Result<ProcessLastResponse> last = await api.LastAsync(
            LogbookApiFixture.As(caller),
            None
        );

        Assert.Equal(ErrorKind.Forbidden, queued.Error!.Kind);
        Assert.Equal(ErrorKind.Forbidden, last.Error!.Kind);
        Assert.Empty(harness.Queue.Sent);
        Assert.Empty(((InMemoryAuditLog)harness.Audit).Entries);
        Assert.Null(
            (await harness.RunStore.GetAsync(Vessels.Nasha, None)).Value
        );
    }

    [Fact]
    public async Task APressQueuesExactlyOneMessageAtOnceAndRunsNothingItself()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();

        Result<ProcessQueuedResponse> queued = await ApiFor(harness)
            .RequestAsync(LogbookApiFixture.Owner, _plain, None);

        Assert.True(queued.IsSuccess, queued.Error?.Message);
        Assert.Equal(
            ("queued", false),
            (queued.Value.Status, queued.Value.Reprocess)
        );
        Assert.Equal(
            (Vessels.Nasha, TimeSpan.Zero),
            Assert.Single(harness.Queue.Sent)
        );
        Assert.Empty(((InMemoryAuditLog)harness.Audit).Entries);
        Assert.Empty(
            (
                await harness.Segments.ListAsync(
                    Vessels.Nasha,
                    new SegmentRange(),
                    None
                )
            ).Value
        );
        TrackingRun record = (
            await harness.RunStore.GetAsync(Vessels.Nasha, None)
        )
            .Value!
            .Run;
        Assert.Equal(
            (true, true, false),
            (record.PressRequested, record.Owed, record.ReprocessRequested)
        );
        Assert.False(record.Requested);
        Assert.Equal(LogbookApiFixture.Owner.User!.Value, record.RequestedBy);
    }

    [Fact]
    public async Task TheQueueHandlerRunsTheMessageAsAnIncrementalRun()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await ApiFor(harness)
            .RequestAsync(LogbookApiFixture.Owner, _plain, None);

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        AuditEntry entry = Assert.Single(
            ((InMemoryAuditLog)harness.Audit).Entries,
            audit => audit.Action == AuditActions.TrackingProcessRun
        );
        Assert.Contains("source:queue", entry.ChangedFields);
        Assert.DoesNotContain(
            ((InMemoryAuditLog)harness.Audit).Entries,
            audit => audit.Action == AuditActions.TrackingProcessReprocess
        );
        Assert.Equal(
            ProcessRunStatus.Done,
            (await harness.RunStore.GetAsync(Vessels.Nasha, None))
                .Value!
                .Run
                .LastSummary!
                .Status
        );
    }

    [Fact]
    public async Task AReprocessWithoutAConfirmIsA400OnTheConfirmFieldAndQueuesNothing()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();

        Result<ProcessQueuedResponse> queued = await ApiFor(harness)
            .RequestAsync(
                LogbookApiFixture.Owner,
                new ProcessPositionsRequest(Reprocess: true),
                None
            );

        Assert.Equal(ErrorKind.Validation, queued.Error!.Kind);
        Assert.Contains("confirm", queued.Error.FieldErrors!.Keys);
        Assert.Empty(harness.Queue.Sent);
        Assert.Null(
            (await harness.RunStore.GetAsync(Vessels.Nasha, None)).Value
        );
        Assert.Empty(((InMemoryAuditLog)harness.Audit).Entries);
    }

    [Fact]
    public async Task AConfirmedReprocessIsQueuedAndTheHandlerRunsItAsThatOwnerThenClearsTheRequest()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        NashaPrincipal owner = LogbookApiFixture.Owner;

        Result<ProcessQueuedResponse> queued = await ApiFor(harness)
            .RequestAsync(
                owner,
                new ProcessPositionsRequest(Reprocess: true, Confirm: true),
                None
            );
        TrackingRun before = (
            await harness.RunStore.GetAsync(Vessels.Nasha, None)
        )
            .Value!
            .Run;
        Assert.Empty(((InMemoryAuditLog)harness.Audit).Entries);
        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        Assert.True(queued.Value.Reprocess);
        Assert.True(before.ReprocessRequested);
        AuditEntry entry = Assert.Single(
            ((InMemoryAuditLog)harness.Audit).Entries,
            audit => audit.Action == AuditActions.TrackingProcessReprocess
        );
        Assert.Equal(owner.User!.Value, entry.Actor);
        TrackingRun after = (
            await harness.RunStore.GetAsync(Vessels.Nasha, None)
        )
            .Value!
            .Run;
        Assert.Equal(
            (false, false, null),
            (
                after.ReprocessRequested,
                after.ReprocessConfirmHidden,
                after.RequestedBy
            )
        );
        Assert.Equal(ProcessRunStatus.Done, after.LastSummary!.Status);
    }

    [Fact]
    public async Task ARequestWithNoBodyIsAValidationError()
    {
        ProcessHarness harness = new();

        Result<ProcessQueuedResponse> queued = await ApiFor(harness)
            .RequestAsync(LogbookApiFixture.Owner, null, None);

        Assert.Equal(ErrorKind.Validation, queued.Error!.Kind);
        Assert.Empty(harness.Queue.Sent);
    }

    [Fact]
    public async Task APressWhileARunHoldsTheLockQueuesAndIsNotBusyAndTheHandlerPutsItBack()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        DateTimeOffset started = harness.Time.GetUtcNow();
        await harness.RunStore.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Running)
            {
                StartedAt = started,
                LeaseUntil = started.AddMinutes(5),
            },
            null,
            None
        );
        ProcessApi api = ApiFor(harness);

        Result<ProcessQueuedResponse> queued = await api.RequestAsync(
            LogbookApiFixture.Owner,
            _plain,
            None
        );
        Result<ProcessLastResponse> whileLive = await api.LastAsync(
            LogbookApiFixture.Owner,
            None
        );
        ProcessHandling handling = await harness.Handler.HandleAsync(
            Vessels.Nasha,
            1,
            None
        );
        harness.Time.Advance(TimeSpan.FromMinutes(6));
        Result<ProcessLastResponse> afterExpiry = await api.LastAsync(
            LogbookApiFixture.Owner,
            None
        );

        Assert.True(queued.IsSuccess, queued.Error?.Message);
        Assert.True(whileLive.Value.Running);
        Assert.True(whileLive.Value.Requested);
        Assert.Equal(ProcessHandling.Requeued, handling);
        Assert.Equal(2, harness.Queue.Sent.Count);
        Assert.False(afterExpiry.Value.Running);
    }

    [Fact]
    public async Task TwoPressesSendOneMessageAndALaterPlainPressNeverClearsAnEarlierReprocess()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        ProcessApi api = ApiFor(harness);

        await api.RequestAsync(
            LogbookApiFixture.Owner,
            new ProcessPositionsRequest(Reprocess: true, Confirm: true),
            None
        );
        await api.RequestAsync(LogbookApiFixture.Owner, _plain, None);

        Assert.Single(harness.Queue.Sent);
        Assert.True(
            (await api.LastAsync(LogbookApiFixture.Owner, None))
                .Value
                .ReprocessRequested
        );
    }

    [Fact]
    public async Task AFailedReprocessIsAbortedNotRetriedAndRecordedForTheOwner()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        ProcessApi api = ApiFor(harness);
        await api.RequestAsync(
            LogbookApiFixture.Owner,
            new ProcessPositionsRequest(Reprocess: true, Confirm: true),
            None
        );
        harness.GpsFixReads.ReadError = Error.Conflict(
            "The GPS fix store is busy."
        );

        ProcessHandling handling = await harness.Handler.HandleAsync(
            Vessels.Nasha,
            1,
            None
        );
        TrackingRun failed = (
            await harness.RunStore.GetAsync(Vessels.Nasha, None)
        )
            .Value!
            .Run;
        ProcessLastResponse last = (
            await api.LastAsync(LogbookApiFixture.Owner, None)
        ).Value;
        harness.GpsFixReads.ReadError = null;
        await harness.Handler.HandleAsync(Vessels.Nasha, 2, None);

        Assert.Equal(ProcessHandling.Handled, handling);
        Assert.False(failed.ReprocessRequested);
        Assert.Equal(
            LogbookApiFixture.Owner.User!.Value,
            failed.ReprocessFailure!.RequestedBy
        );
        Assert.Equal(
            "The reprocess failed at step 1 (Passage log).",
            failed.ReprocessFailure.Message
        );
        Assert.Contains(
            "It was not retried.",
            last.ReprocessFailure!.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "busy",
            last.ReprocessFailure.Message,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Contains(harness.HandlerLog.Collector.GetSnapshot(), record =>
            record.Message.StartsWith(
                "ProcessRequestPoisoned:",
                StringComparison.Ordinal
            )
        );
        Assert.Single(harness.Queue.Sent);
        Assert.Single(((InMemoryAuditLog)harness.Audit).Entries, audit =>
            audit.Action == AuditActions.TrackingProcessReprocess
        );
    }

    [Fact]
    public async Task AcknowledgingClearsTheFailureOnlyForTheOwnerAndOnlyTheOneShown()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        ProcessApi api = ApiFor(harness);
        await api.RequestAsync(
            LogbookApiFixture.Owner,
            new ProcessPositionsRequest(Reprocess: true, Confirm: true),
            None
        );
        harness.GpsFixReads.ReadError = Error.Conflict(
            "The GPS fix store is busy."
        );
        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);
        DateTimeOffset shown = (
            await api.LastAsync(LogbookApiFixture.Owner, None)
        )
            .Value
            .ReprocessFailure!
            .At;
        TrackingRun beforeRead = (
            await harness.RunStore.GetAsync(Vessels.Nasha, None)
        )
            .Value!
            .Run;

        Result forbidden = await api.AcknowledgeFailureAsync(
            LogbookApiFixture.As(LogbookCaller.Editor),
            new ProcessAcknowledgeRequest(shown),
            None
        );
        Result other = await api.AcknowledgeFailureAsync(
            LogbookApiFixture.Owner,
            new ProcessAcknowledgeRequest(shown.AddMinutes(1)),
            None
        );
        bool stillThere =
            (await api.LastAsync(LogbookApiFixture.Owner, None))
                .Value
                .ReprocessFailure
            is not null;
        Result cleared = await api.AcknowledgeFailureAsync(
            LogbookApiFixture.Owner,
            new ProcessAcknowledgeRequest(shown),
            None
        );
        Result again = await api.AcknowledgeFailureAsync(
            LogbookApiFixture.Owner,
            new ProcessAcknowledgeRequest(shown),
            None
        );
        Result noBody = await api.AcknowledgeFailureAsync(
            LogbookApiFixture.Owner,
            null,
            None
        );

        Assert.Equal(ErrorKind.Forbidden, forbidden.Error!.Kind);
        Assert.True(other.IsSuccess);
        Assert.True(stillThere);
        Assert.True(cleared.IsSuccess);
        Assert.True(again.IsSuccess);
        Assert.Equal(ErrorKind.Validation, noBody.Error!.Kind);
        Assert.Null(
            (await api.LastAsync(LogbookApiFixture.Owner, None))
                .Value
                .ReprocessFailure
        );
        Assert.NotNull(beforeRead.ReprocessFailure);
    }

    [Fact]
    public async Task ReadingTheLastRunNeverWritesTheRunRecord()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        ProcessApi api = ApiFor(harness);
        await api.RequestAsync(
            LogbookApiFixture.Owner,
            new ProcessPositionsRequest(Reprocess: true, Confirm: true),
            None
        );
        harness.GpsFixReads.ReadError = Error.Conflict(
            "The GPS fix store is busy."
        );
        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);
        string eTag = (await harness.RunStore.GetAsync(Vessels.Nasha, None))
            .Value!
            .ETag;

        await api.LastAsync(LogbookApiFixture.Owner, None);
        await api.LastAsync(LogbookApiFixture.Owner, None);

        Assert.Equal(
            eTag,
            (await harness.RunStore.GetAsync(Vessels.Nasha, None)).Value!.ETag
        );
    }

    [Fact]
    public async Task APressSendsItsOwnMessageAtOnceEvenWhenTheDelayedOneIsWaitingAndTwoPressesSendOne()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        ProcessApi api = ApiFor(harness);
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);

        await api.RequestAsync(LogbookApiFixture.Owner, _plain, None);
        await api.RequestAsync(
            LogbookApiFixture.Owner,
            new ProcessPositionsRequest(Reprocess: true, Confirm: true),
            None
        );

        Assert.Equal(
            [TimeSpan.FromMinutes(5), TimeSpan.Zero],
            harness.Queue.Sent.Select(sent => sent.Delay)
        );
    }

    [Fact]
    public async Task ThePressMessageAndTheDelayedOneNeverDoTheWorkTwice()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        ProcessApi api = ApiFor(harness);
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        await api.RequestAsync(LogbookApiFixture.Owner, _plain, None);

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);
        harness.GpsFixReads.ResetCounts();
        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);

        // The second run does both steps but has nothing new: no GPS fix read.
        Assert.Equal(
            (0, 0),
            (harness.GpsFixReads.Queries, harness.GpsFixReads.GpsFixesRead)
        );
        List<AuditEntry> runs = ((InMemoryAuditLog)harness.Audit)
            .Entries.Where(audit =>
                audit.Action == AuditActions.TrackingProcessRun
            )
            .ToList();
        Assert.Equal(2, runs.Count);
        Assert.Contains("passageLog", runs[0].ChangedFields);
    }

    [Fact]
    public async Task APressWhoseQueueIsDownFailsLoudlyAndLeavesNoReprocessRequestBehind()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        harness.Queue.Fail = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ApiFor(harness)
                .RequestAsync(
                    LogbookApiFixture.Owner,
                    new ProcessPositionsRequest(Reprocess: true, Confirm: true),
                    None
                )
        );

        TrackingRun record = (
            await harness.RunStore.GetAsync(Vessels.Nasha, None)
        )
            .Value!
            .Run;
        Assert.Equal(
            (false, false, null),
            (record.Requested, record.ReprocessRequested, record.RequestedBy)
        );
        Assert.Contains(((InMemoryAuditLog)harness.Audit).Entries, audit =>
            audit.Action == AuditActions.TrackingProcessRequestFailed
        );
    }

    [Fact]
    public async Task TheAnswerIsCountsAndPlainWordsNeverAPositionOrAZone()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        ProcessApi api = ApiFor(harness);

        Result<ProcessQueuedResponse> queued = await api.RequestAsync(
            LogbookApiFixture.Owner,
            _plain,
            None
        );
        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);
        Result<ProcessLastResponse> last = await api.LastAsync(
            LogbookApiFixture.Owner,
            None
        );

        string text =
            JsonSerializer.Serialize(queued.Value)
            + JsonSerializer.Serialize(last.Value);
        Assert.Equal(
            "Done: 1 leg and 2 stays; stats updated.",
            last.Value.Last!.Message
        );
        foreach (
            string forbidden in new[]
            {
                "Hidden Berth Alpha",
                "40.123456",
                "70.654321",
                "latitude",
                "longitude",
                "NashaApp",
                "--reprocess",
            }
        )
        {
            Assert.DoesNotContain(
                forbidden,
                text,
                StringComparison.OrdinalIgnoreCase
            );
        }
    }

    [Fact]
    public async Task AnEmptyLogSaysThereIsNothingToProcess()
    {
        ProcessHarness harness = new();
        ProcessApi api = ApiFor(harness);
        await api.RequestAsync(LogbookApiFixture.Owner, _plain, None);

        await harness.Handler.HandleAsync(Vessels.Nasha, 1, None);
        ProcessRunResponse last = (
            await api.LastAsync(LogbookApiFixture.Owner, None)
        )
            .Value
            .Last!;

        Assert.Equal(ProcessRunner.NoPositionsMessage, last.Message);
        Assert.Equal("skipped", last.Status);
    }

    [Fact]
    public void AStoredStoppedSummaryReadsAsAnEarlierRunWithoutDeveloperWords()
    {
        DateTimeOffset started = ProcessHarness.Now;
        ProcessRunSummary stopped = new(
            ProcessRunStatus.Stopped,
            started,
            started,
            "Stopped after step 1.",
            []
        );

        string words = ProcessApi.Words(stopped);

        Assert.StartsWith(
            "An earlier run stopped part way.",
            words,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("NashaApp", words, StringComparison.Ordinal);
        Assert.DoesNotContain("budget", words, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailedStepNamesTheStepAndKeepsTheStepsOwnWordsOut()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        ProcessApi api = ApiFor(harness);
        await api.RequestAsync(LogbookApiFixture.Owner, _plain, None);
        harness.GpsFixReads.ReadError = Error.Conflict(
            "The GPS fix store is busy."
        );

        await Assert.ThrowsAsync<ProcessStepFailedException>(() =>
            harness.Handler.HandleAsync(Vessels.Nasha, 1, None)
        );
        ProcessRunResponse last = (
            await api.LastAsync(LogbookApiFixture.Owner, None)
        )
            .Value
            .Last!;

        Assert.Equal("failed", last.Status);
        Assert.StartsWith(
            "Failed at step 1 (Passage log). Nothing was changed.",
            last.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "--reprocess",
            last.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheLastRunSaysQueuedAndTheDelayInWords()
    {
        ProcessHarness harness = new();
        await harness.Requests.RequestAsync(Vessels.Nasha, 0, None);
        ProcessApi api = ApiFor(harness);

        ProcessLastResponse before = (
            await api.LastAsync(LogbookApiFixture.Owner, None)
        ).Value;

        Assert.True(before.Requested);
        Assert.Null(before.Last);
        Assert.Equal(
            "The next run starts about 5 minutes after new positions arrive.",
            before.NextRun
        );
        Assert.Equal(
            "The next run starts about 1 minute after new positions arrive.",
            ProcessApi.NextRunWords(1)
        );
    }
}

public sealed class ProcessHostFacts
{
    private const string Process = "/api/tracking/process";

    private const string Last = "/api/tracking/process/last";

    private const string Acknowledge =
        "/api/tracking/process/failure/acknowledge";

    private static async Task<WebApplication> StartAsync()
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
            ],
            builder => builder.WebHost.UseTestServer()
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return built.Value;
    }

    private static HttpClient ClientFor(WebApplication app, string? devUser)
    {
        HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };
        if (devUser is not null)
        {
            client.DefaultRequestHeaders.Add(
                "Cookie",
                $"nasha_dev_user={devUser}"
            );
        }

        return client;
    }

    private static StringContent Json(string json) =>
        new(json, Encoding.UTF8, "application/json");

    private static string Big() =>
        $"{{\"reprocess\":false,\"padding\":\"{new string('x', ProcessRoutes.MaxRequestBytes + 10)}\"}}";

    // ---- NashaWeb

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("crew", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.Forbidden)]
    [InlineData("editor", HttpStatusCode.Forbidden)]
    [InlineData("owner", HttpStatusCode.Accepted)]
    public async Task NashaWebOnlyTheOwnerProcessesAndReadsTheLastRunBothNoStore(
        string? devUser,
        HttpStatusCode expected
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage post = await client.PostAsync(
            Process,
            Json("{\"reprocess\":false,\"confirm\":false}")
        );
        using HttpResponseMessage get = await client.GetAsync(Last);

        Assert.Equal(expected, post.StatusCode);
        Assert.Equal(
            expected == HttpStatusCode.Accepted ? HttpStatusCode.OK : expected,
            get.StatusCode
        );
        Assert.True(post.Headers.CacheControl?.NoStore);
        Assert.True(get.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task NashaWebAReprocessWithoutAConfirmIsA400AndTheRoleIsCheckedBeforeTheBody()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");
        using HttpClient editor = ClientFor(app, "editor");

        using HttpResponseMessage noConfirm = await owner.PostAsync(
            Process,
            Json("{\"reprocess\":true,\"confirm\":false}")
        );
        using HttpResponseMessage tooBig = await owner.PostAsync(
            Process,
            Json(Big())
        );
        using HttpResponseMessage editorBig = await editor.PostAsync(
            Process,
            Json(Big())
        );
        using HttpResponseMessage notJson = await owner.PostAsync(
            Process,
            new StringContent("reprocess", Encoding.UTF8, "text/plain")
        );

        Assert.Equal(HttpStatusCode.BadRequest, noConfirm.StatusCode);
        Assert.Contains(
            "confirm",
            await noConfirm.Content.ReadAsStringAsync(),
            StringComparison.Ordinal
        );
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, editorBig.StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notJson.StatusCode);
    }

    [Fact]
    public async Task NashaWebAPressWhileARunIsLiveIsStillA202AndTheLastRunSaysRunning()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");
        IProcessRunStore store =
            app.Services.GetRequiredService<IProcessRunStore>();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Result<bool> written = await store.TryWriteAsync(
            Vessels.Nasha,
            new TrackingRun(Vessels.Nasha, ProcessRunState.Running)
            {
                StartedAt = now,
                LeaseUntil = now.AddMinutes(5),
            },
            null,
            CancellationToken.None
        );
        Assert.True(written.Value);

        using HttpResponseMessage response = await owner.PostAsync(
            Process,
            Json("{\"reprocess\":false,\"confirm\":false}")
        );
        using HttpResponseMessage last = await owner.GetAsync(Last);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Contains(
            "\"status\":\"queued\"",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "\"running\":true",
            await last.Content.ReadAsStringAsync(),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("crew", HttpStatusCode.Forbidden)]
    [InlineData("editor", HttpStatusCode.Forbidden)]
    [InlineData("owner", HttpStatusCode.NoContent)]
    public async Task NashaWebOnlyTheOwnerAcknowledgesAFailureAndTheRoleIsCheckedBeforeTheBody(
        string? devUser,
        HttpStatusCode expected
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage ack = await client.PostAsync(
            Acknowledge,
            Json("{\"at\":\"2030-01-10T12:00:00+00:00\"}")
        );
        using HttpResponseMessage big = await client.PostAsync(
            Acknowledge,
            Json(Big())
        );

        Assert.Equal(expected, ack.StatusCode);
        Assert.Equal(
            expected == HttpStatusCode.NoContent
                ? HttpStatusCode.RequestEntityTooLarge
                : expected,
            big.StatusCode
        );
        Assert.True(ack.Headers.CacheControl?.NoStore);
    }

    [Theory]
    [MemberData(nameof(FnCallers))]
    public async Task NashaFnOnlyTheOwnerAcknowledgesAFailure(
        Role? role,
        int expected
    )
    {
        using ApiHarness harness = new();
        AcknowledgeProcessFailure trigger = new(
            harness.Get<PrincipalReader>(),
            harness.Get<ProcessApi>()
        );

        IActionResult result = await trigger.Run(
            Context(
                "POST",
                role,
                "{\"at\":\"2030-01-10T12:00:00+00:00\"}"
            ).Request,
            CancellationToken.None
        );

        Assert.Equal(expected == 202 ? 204 : expected, StatusOf(result));
    }

    // ---- Passage visibility, both hosts

    private const string Visibility =
        "/api/tracking/passages/segment:nasha:leg:1/visibility";

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("crew", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.Forbidden)]
    [InlineData("editor", HttpStatusCode.Forbidden)]
    [InlineData("owner", HttpStatusCode.NotFound)]
    public async Task NashaWebOnlyTheOwnerReachesThePassageVisibilityCallAndAnUnknownPassageIs404(
        string? devUser,
        HttpStatusCode expected
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage put = await client.PutAsync(
            Visibility,
            Json("{\"visible\":false}")
        );

        Assert.Equal(expected, put.StatusCode);
        Assert.True(put.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task NashaWebTheVisibilityRoleIsCheckedBeforeTheBodyAndABadBodyIs400413Or415()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");
        using HttpClient crew = ClientFor(app, "crew");
        string big =
            $"{{\"visible\":false,\"padding\":\"{new string('x', PassageVisibilityRoutes.MaxRequestBytes + 10)}\"}}";

        using HttpResponseMessage crewBig = await crew.PutAsync(
            Visibility,
            Json(big)
        );
        using HttpResponseMessage ownerBig = await owner.PutAsync(
            Visibility,
            Json(big)
        );
        using HttpResponseMessage empty = await owner.PutAsync(
            Visibility,
            Json("{}")
        );
        using HttpResponseMessage notJson = await owner.PutAsync(
            Visibility,
            new StringContent("hide", Encoding.UTF8, "text/plain")
        );

        Assert.Equal(HttpStatusCode.Forbidden, crewBig.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, ownerBig.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notJson.StatusCode);
    }

    [Theory]
    [MemberData(nameof(FnVisibilityCallers))]
    public async Task NashaFnOnlyTheOwnerReachesThePassageVisibilityCall(
        Role? role,
        int expected
    )
    {
        using ApiHarness harness = new();
        SetPassageVisibility trigger = new(
            harness.Get<PrincipalReader>(),
            harness.Get<PassageVisibilityApi>()
        );
        DefaultHttpContext context = Context(
            "PUT",
            role,
            "{\"visible\":false}"
        );

        IActionResult result = await trigger.Run(
            context.Request,
            "segment:nasha:leg:1",
            CancellationToken.None
        );

        Assert.Equal(expected, StatusOf(result));
        Assert.Equal(
            "no-store",
            context.Response.Headers.CacheControl.ToString()
        );
    }

    [Fact]
    public async Task NashaFnTheVisibilityRoleIsCheckedBeforeTheBodyAndABadBodyIs400Or413()
    {
        using ApiHarness harness = new();
        SetPassageVisibility trigger = new(
            harness.Get<PrincipalReader>(),
            harness.Get<PassageVisibilityApi>()
        );
        string big =
            $"{{\"visible\":false,\"padding\":\"{new string('x', PassageVisibilityRoutes.MaxRequestBytes + 10)}\"}}";

        IActionResult crewBig = await trigger.Run(
            Context("PUT", Role.Crew, big).Request,
            "segment:nasha:leg:1",
            CancellationToken.None
        );
        IActionResult editorBig = await trigger.Run(
            Context("PUT", Role.Editor, big).Request,
            "segment:nasha:leg:1",
            CancellationToken.None
        );
        IActionResult ownerBig = await trigger.Run(
            Context("PUT", Role.Owner, big).Request,
            "segment:nasha:leg:1",
            CancellationToken.None
        );
        IActionResult ownerEmpty = await trigger.Run(
            Context("PUT", Role.Owner, "{}").Request,
            "segment:nasha:leg:1",
            CancellationToken.None
        );

        Assert.Equal(403, StatusOf(crewBig));
        Assert.Equal(403, StatusOf(editorBig));
        Assert.Equal(413, StatusOf(ownerBig));
        Assert.Equal(400, StatusOf(ownerEmpty));
    }

    public static TheoryData<Role?, int> FnVisibilityCallers() =>
        new()
        {
            { null, 401 },
            { Role.Guest, 403 },
            { Role.Lookout, 403 },
            { Role.Crew, 403 },
            { Role.Editor, 403 },
            { Role.Owner, 404 },
        };

    // ---- Stay kind, both hosts

    private const string StayKindPath =
        "/api/tracking/stays/segment:nasha:stay:1/kind";

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("crew", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.Forbidden)]
    [InlineData("editor", HttpStatusCode.Forbidden)]
    [InlineData("owner", HttpStatusCode.NotFound)]
    public async Task NashaWebOnlyTheOwnerReachesTheStayKindCallAndAnUnknownStayIs404(
        string? devUser,
        HttpStatusCode expected
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage put = await client.PutAsync(
            StayKindPath,
            Json("{\"kind\":\"Anchor\"}")
        );

        Assert.Equal(expected, put.StatusCode);
        Assert.True(put.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task NashaWebTheStayKindRoleIsCheckedBeforeTheBodyAndABadBodyIs400413Or415()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");
        using HttpClient crew = ClientFor(app, "crew");
        string big =
            $"{{\"kind\":\"Anchor\",\"padding\":\"{new string('x', StayKindRoutes.MaxRequestBytes + 10)}\"}}";

        using HttpResponseMessage crewBig = await crew.PutAsync(
            StayKindPath,
            Json(big)
        );
        using HttpResponseMessage ownerBig = await owner.PutAsync(
            StayKindPath,
            Json(big)
        );
        using HttpResponseMessage empty = await owner.PutAsync(
            StayKindPath,
            Json("{}")
        );
        using HttpResponseMessage unknownKind = await owner.PutAsync(
            StayKindPath,
            Json("{\"kind\":\"Dock\"}")
        );
        using HttpResponseMessage notJson = await owner.PutAsync(
            StayKindPath,
            new StringContent("anchor", Encoding.UTF8, "text/plain")
        );

        Assert.Equal(HttpStatusCode.Forbidden, crewBig.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, ownerBig.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownKind.StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notJson.StatusCode);
    }

    [Theory]
    [MemberData(nameof(FnVisibilityCallers))]
    public async Task NashaFnOnlyTheOwnerReachesTheStayKindCall(
        Role? role,
        int expected
    )
    {
        using ApiHarness harness = new();
        SetStayKind trigger = new(
            harness.Get<PrincipalReader>(),
            harness.Get<StayKindApi>()
        );
        DefaultHttpContext context = Context(
            "PUT",
            role,
            "{\"kind\":\"Anchor\"}"
        );

        IActionResult result = await trigger.Run(
            context.Request,
            "segment:nasha:stay:1",
            CancellationToken.None
        );

        Assert.Equal(expected, StatusOf(result));
        Assert.Equal(
            "no-store",
            context.Response.Headers.CacheControl.ToString()
        );
    }

    [Fact]
    public async Task NashaFnTheStayKindRoleIsCheckedBeforeTheBodyAndABadBodyIs400Or413()
    {
        using ApiHarness harness = new();
        SetStayKind trigger = new(
            harness.Get<PrincipalReader>(),
            harness.Get<StayKindApi>()
        );
        string big =
            $"{{\"kind\":\"Anchor\",\"padding\":\"{new string('x', StayKindRoutes.MaxRequestBytes + 10)}\"}}";

        IActionResult crewBig = await trigger.Run(
            Context("PUT", Role.Crew, big).Request,
            "segment:nasha:stay:1",
            CancellationToken.None
        );
        IActionResult ownerBig = await trigger.Run(
            Context("PUT", Role.Owner, big).Request,
            "segment:nasha:stay:1",
            CancellationToken.None
        );
        IActionResult ownerEmpty = await trigger.Run(
            Context("PUT", Role.Owner, "{}").Request,
            "segment:nasha:stay:1",
            CancellationToken.None
        );

        Assert.Equal(403, StatusOf(crewBig));
        Assert.Equal(413, StatusOf(ownerBig));
        Assert.Equal(400, StatusOf(ownerEmpty));
    }

    // ---- End of Leg by the Owner, both hosts

    private const string OwnerEndPath =
        "/api/tracking/passages/segment:nasha:leg:1/owner-end";

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("crew", HttpStatusCode.NotFound)]
    [InlineData("lookout", HttpStatusCode.NotFound)]
    [InlineData("editor", HttpStatusCode.NotFound)]
    public async Task NashaWebARoleBelowOwnerIsToldNotFoundByTheEndOfLegRouteAndBeforeTheBodyIsRead(
        string? devUser,
        HttpStatusCode expected
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");
        using HttpClient client = ClientFor(app, devUser);
        string big =
            $"{{\"ended\":true,\"padding\":\"{new string('x', OwnerEndRoutes.MaxRequestBytes + 10)}\"}}";

        using HttpResponseMessage put = await client.PutAsync(
            OwnerEndPath,
            Json("{\"ended\":true}")
        );
        using HttpResponseMessage below = await client.PutAsync(
            OwnerEndPath,
            Json(big)
        );
        using HttpResponseMessage ownerBig = await owner.PutAsync(
            OwnerEndPath,
            Json(big)
        );
        using HttpResponseMessage empty = await owner.PutAsync(
            OwnerEndPath,
            Json("{}")
        );
        using HttpResponseMessage unknown = await owner.PutAsync(
            OwnerEndPath,
            Json("{\"ended\":true}")
        );

        Assert.Equal(expected, put.StatusCode);
        Assert.Equal(expected, below.StatusCode);
        Assert.True(put.Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, ownerBig.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Theory]
    [InlineData(null, 401)]
    [InlineData(Role.Guest, 404)]
    [InlineData(Role.Crew, 404)]
    [InlineData(Role.Editor, 404)]
    [InlineData(Role.Owner, 404)]
    public async Task NashaFnARoleBelowOwnerIsToldNotFoundByTheEndOfLegCallAndTheRoleIsCheckedBeforeTheBody(
        Role? role,
        int expected
    )
    {
        using ApiHarness harness = new();
        SetOwnerEnd trigger = new(
            harness.Get<PrincipalReader>(),
            harness.Get<OwnerEndApi>()
        );
        string big =
            $"{{\"ended\":true,\"padding\":\"{new string('x', OwnerEndRoutes.MaxRequestBytes + 10)}\"}}";

        DefaultHttpContext context = Context("PUT", role, "{\"ended\":true}");
        IActionResult result = await trigger.Run(
            context.Request,
            "segment:nasha:leg:1",
            CancellationToken.None
        );
        IActionResult below = await trigger.Run(
            Context("PUT", role, big).Request,
            "segment:nasha:leg:1",
            CancellationToken.None
        );
        IActionResult ownerBig = await trigger.Run(
            Context("PUT", Role.Owner, big).Request,
            "segment:nasha:leg:1",
            CancellationToken.None
        );
        IActionResult ownerEmpty = await trigger.Run(
            Context("PUT", Role.Owner, "{}").Request,
            "segment:nasha:leg:1",
            CancellationToken.None
        );

        Assert.Equal(expected, StatusOf(result));
        Assert.Equal(role == Role.Owner ? 413 : expected, StatusOf(below));
        Assert.Equal(413, StatusOf(ownerBig));
        Assert.Equal(400, StatusOf(ownerEmpty));
        Assert.Equal(
            "no-store",
            context.Response.Headers.CacheControl.ToString()
        );
    }

    // ---- NashaFn triggers

    private static DefaultHttpContext Context(
        string method,
        Role? role,
        string? body = null,
        string contentType = "application/json"
    )
    {
        DefaultHttpContext context = new();
        if (role is { } held)
        {
            string id = ApiHarness.Key(ApiHarness.OwnerId).Value;
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(
                    SignInProviders.Entra,
                    id,
                    id,
                    [held]
                );
        }

        context.Request.Method = method;
        if (body is not null)
        {
            context.Request.ContentType = contentType;
            context.Request.Body = new MemoryStream(
                Encoding.UTF8.GetBytes(body)
            );
        }

        return context;
    }

    private static int? StatusOf(IActionResult result) =>
        (result as ObjectResult)?.StatusCode
        ?? (result as StatusCodeResult)?.StatusCode;

    public static TheoryData<Role?, int> FnCallers() =>
        new()
        {
            { null, 401 },
            { Role.Guest, 403 },
            { Role.Lookout, 403 },
            { Role.Crew, 403 },
            { Role.Editor, 403 },
            { Role.Owner, 202 },
        };

    [Theory]
    [MemberData(nameof(FnCallers))]
    public async Task NashaFnOnlyTheOwnerProcessesAndReadsTheLastRunBothNoStore(
        Role? role,
        int expected
    )
    {
        using ApiHarness harness = new();
        DefaultHttpContext post = Context(
            "POST",
            role,
            "{\"reprocess\":false,\"confirm\":false}"
        );
        DefaultHttpContext get = Context("GET", role);
        ProcessPositions trigger = new(
            harness.Get<PrincipalReader>(),
            harness.Get<ProcessApi>()
        );
        GetLastProcessRun lastTrigger = new(
            harness.Get<PrincipalReader>(),
            harness.Get<ProcessApi>()
        );

        IActionResult posted = await trigger.Run(
            post.Request,
            CancellationToken.None
        );
        IActionResult read = await lastTrigger.Run(
            get.Request,
            CancellationToken.None
        );

        Assert.Equal(expected, StatusOf(posted));
        Assert.Equal(expected == 202 ? 200 : expected, StatusOf(read));
        Assert.Equal("no-store", post.Response.Headers.CacheControl.ToString());
        Assert.Equal("no-store", get.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task NashaFnTheRoleIsCheckedBeforeTheBodyAndAReprocessNeedsAConfirm()
    {
        using ApiHarness harness = new();
        ProcessPositions trigger = new(
            harness.Get<PrincipalReader>(),
            harness.Get<ProcessApi>()
        );

        IActionResult editorBig = await trigger.Run(
            Context("POST", Role.Editor, Big()).Request,
            CancellationToken.None
        );
        IActionResult ownerBig = await trigger.Run(
            Context("POST", Role.Owner, Big()).Request,
            CancellationToken.None
        );
        IActionResult noConfirm = await trigger.Run(
            Context(
                "POST",
                Role.Owner,
                "{\"reprocess\":true,\"confirm\":false}"
            ).Request,
            CancellationToken.None
        );
        IActionResult notJson = await trigger.Run(
            Context("POST", Role.Owner, "reprocess", "text/plain").Request,
            CancellationToken.None
        );

        Assert.Equal(403, StatusOf(editorBig));
        Assert.Equal(413, StatusOf(ownerBig));
        Assert.Equal(400, StatusOf(noConfirm));
        Assert.Equal(400, StatusOf(notJson));
    }

    [Fact]
    public async Task NashaFnAPressWhileARunIsLiveIsStillA202()
    {
        using ApiHarness harness = new();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await harness
            .Get<IProcessRunStore>()
            .TryWriteAsync(
                Vessels.Nasha,
                new TrackingRun(Vessels.Nasha, ProcessRunState.Running)
                {
                    StartedAt = now,
                    LeaseUntil = now.AddMinutes(5),
                },
                null,
                CancellationToken.None
            );
        ProcessPositions trigger = new(
            harness.Get<PrincipalReader>(),
            harness.Get<ProcessApi>()
        );

        IActionResult result = await trigger.Run(
            Context(
                "POST",
                Role.Owner,
                "{\"reprocess\":false,\"confirm\":false}"
            ).Request,
            CancellationToken.None
        );

        Assert.Equal(202, StatusOf(result));
    }

    [Fact]
    public void EverySiteRoleRouteRuleForTheProcessRoutesIsOwnerOnly()
    {
        string config = File.ReadAllText(
            SiteFiles.ResolveSiteRoot(
                "../../Webs/NashaSite/public/staticwebapp.config.json"
            )
        );
        using JsonDocument document = JsonDocument.Parse(config);
        JsonElement rule = document
            .RootElement.GetProperty("routes")
            .EnumerateArray()
            .Single(route =>
                route.GetProperty("route").GetString()
                == "/api/tracking/process*"
            );

        Assert.Equal(
            ["owner"],
            rule.GetProperty("allowedRoles")
                .EnumerateArray()
                .Select(role => role.GetString())
        );
    }
}
