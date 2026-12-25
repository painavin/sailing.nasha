/*
 * Module Name
 *
 *      CosmosExportSourceFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 9
 *
 * Abstract
 *
 *      The Cosmos source over a fake container and a fake clock: the 250 RU/s cap, the wait on 429, the failure on any other status, and the query text.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class CosmosExportSourceFacts
{
    private static CancellationToken None => CancellationToken.None;

    private sealed class FakeContainer : IExportCosmosContainer
    {
        public Queue<ExportPage> Pages { get; } = new();

        public Queue<ExportCountAnswer> Counts { get; } = new();

        public List<string?> Continuations { get; } = [];

        public Task<ExportPage> ReadPageAsync(
            string vesselId,
            string? continuation,
            CancellationToken cancellationToken
        )
        {
            Continuations.Add(continuation);
            return Task.FromResult(Pages.Dequeue());
        }

        public Task<ExportCountAnswer> CountAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => Task.FromResult(Counts.Dequeue());
    }

    private static ExportPage Page(
        string? continuation,
        double charge,
        params string[] ids
    ) =>
        new(
            HttpStatusCode.OK,
            [
                .. ids.Select(id =>
                    (JsonObject)
                        JsonNode.Parse(
                            $"{{\"id\":\"{id}\",\"type\":\"task\",\"_etag\":\"e\"}}"
                        )!
                ),
            ],
            continuation,
            charge,
            null
        );

    private static ExportPage Throttled(TimeSpan? after) =>
        new(HttpStatusCode.TooManyRequests, [], "c1", 0, after);

    // Moves the clock until the task finishes, so a delay never hangs.
    private static async Task<T> Run<T>(Task<T> task, FakeTimeProvider clock)
    {
        for (int step = 0; step < 5000 && !task.IsCompleted; step++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(1);
        }

        return await task;
    }

    private static async Task<List<ExportDocument>> ReadAll(
        CosmosExportDocumentSource source
    )
    {
        List<ExportDocument> found = [];
        await foreach (
            ExportDocument document in source.ReadAsync("nasha", None)
        )
        {
            found.Add(document);
        }

        return found;
    }

    [Fact]
    public async Task ReadsEveryPageByItsContinuationAndStripsSystemProperties()
    {
        FakeTimeProvider clock = new();
        FakeContainer container = new();
        container.Pages.Enqueue(Page("c1", 5, "a", "b"));
        container.Pages.Enqueue(Page(null, 5, "c"));
        CosmosExportDocumentSource source = new(
            "logbook",
            container,
            new RequestUnitPacer(clock),
            clock
        );

        List<ExportDocument> found = await Run(ReadAll(source), clock);

        Assert.Equal(["a", "b", "c"], found.Select(document => document.Id));
        Assert.Equal([null, "c1"], container.Continuations);
        Assert.DoesNotContain("_etag", found[0].Json);
        Assert.Equal("task", found[0].Type);
    }

    [Fact]
    public async Task PacesRequestUnitsToTheCap()
    {
        FakeTimeProvider clock = new();
        RequestUnitPacer pacer = new(clock);

        // 500 RU at 250 RU/s is two seconds.
        Task wait = pacer.AfterRequestAsync(500, None);
        Assert.False(wait.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1999));
        Assert.False(wait.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        await wait;
    }

    [Fact]
    public async Task ARequestRightOnTheCapWaitsOneSecondAndNoneWaitsForNothing()
    {
        FakeTimeProvider clock = new();
        RequestUnitPacer pacer = new(clock);

        await pacer.AfterRequestAsync(0, None);
        Task wait = pacer.AfterRequestAsync(250, None);
        Assert.False(wait.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));
        await wait;
    }

    [Fact]
    public async Task SpendingIsSharedSoTwoCostlyRequestsAddUp()
    {
        FakeTimeProvider clock = new();
        RequestUnitPacer pacer = new(clock);

        Task first = pacer.AfterRequestAsync(250, None);
        Task second = pacer.AfterRequestAsync(250, None);
        clock.Advance(TimeSpan.FromSeconds(1));
        await first;
        Assert.False(second.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));
        await second;
    }

    [Fact]
    public async Task AThrottledAnswerWaitsForTheTimeGivenThenReadsTheSamePage()
    {
        FakeTimeProvider clock = new();
        FakeContainer container = new();
        container.Pages.Enqueue(Throttled(TimeSpan.FromSeconds(3)));
        container.Pages.Enqueue(Page(null, 0, "a"));
        CosmosExportDocumentSource source = new(
            "logbook",
            container,
            new RequestUnitPacer(clock),
            clock
        );

        Task<List<ExportDocument>> reading = ReadAll(source);
        await Task.Yield();
        Assert.False(reading.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(2999));
        await Task.Yield();
        Assert.False(reading.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));

        List<ExportDocument> found = await reading;
        Assert.Single(found);
        Assert.Equal([null, null], container.Continuations);
    }

    [Fact]
    public async Task AThrottleWithNoTimeGivenWaitsTheDefault()
    {
        FakeTimeProvider clock = new();
        FakeContainer container = new();
        container.Pages.Enqueue(Throttled(null));
        container.Pages.Enqueue(Page(null, 0));
        CosmosExportDocumentSource source = new(
            "logbook",
            container,
            new RequestUnitPacer(clock),
            clock
        );

        Task<List<ExportDocument>> reading = ReadAll(source);
        await Task.Yield();
        Assert.False(reading.IsCompleted);
        clock.Advance(CosmosExportDocumentSource.DefaultRetryAfter);

        Assert.Empty(await reading);
    }

    [Fact]
    public async Task KeepsWaitingUpToTheLimitThenFailsLoudly()
    {
        FakeTimeProvider clock = new();
        FakeContainer container = new();
        for (int throttleIdx = 0; throttleIdx <= 21; throttleIdx++)
        {
            container.Pages.Enqueue(Throttled(TimeSpan.FromSeconds(1)));
        }

        CosmosExportDocumentSource source = new(
            "logbook",
            container,
            new RequestUnitPacer(clock),
            clock
        );

        InvalidOperationException error =
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Run(ReadAll(source), clock)
            );

        Assert.Contains("429", error.Message);
        Assert.Equal(
            CosmosExportDocumentSource.MaxThrottleWaits + 1,
            container.Continuations.Count
        );
    }

    [Fact]
    public async Task AnyOtherFailureIsNotSkipped()
    {
        FakeTimeProvider clock = new();
        FakeContainer container = new();
        container.Pages.Enqueue(
            new ExportPage(HttpStatusCode.Forbidden, [], null, 0, null)
        );
        CosmosExportDocumentSource source = new(
            "logbook",
            container,
            new RequestUnitPacer(clock),
            clock
        );

        InvalidOperationException error =
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                ReadAll(source)
            );

        Assert.Contains("403", error.Message);
    }

    [Fact]
    public async Task CountsWaitOutAThrottleToo()
    {
        FakeTimeProvider clock = new();
        FakeContainer container = new();
        container.Counts.Enqueue(
            new ExportCountAnswer(
                HttpStatusCode.TooManyRequests,
                0,
                0,
                TimeSpan.FromSeconds(1)
            )
        );
        container.Counts.Enqueue(
            new ExportCountAnswer(HttpStatusCode.OK, 42, 3, null)
        );
        CosmosExportDocumentSource source = new(
            "logbook",
            container,
            new RequestUnitPacer(clock),
            clock
        );

        int count = await Run(source.CountAsync("nasha", None), clock);

        Assert.Equal(42, count);
    }

    [Fact]
    public void TheQueriesReadTheWholePartitionAndNothingElse()
    {
        Assert.Equal("SELECT * FROM c", CosmosExportContainer.DocumentsQuery);
        Assert.Equal(
            "SELECT VALUE COUNT(1) FROM c",
            CosmosExportContainer.CountQuery
        );
        // A one-value key: the whole key of logbook, content and readings and
        // a prefix of telemetry's (vessel, day).
        Assert.Equal(
            "[\"nasha\"]",
            CosmosExportContainer.VesselKey("nasha").ToString()
        );
    }
}
