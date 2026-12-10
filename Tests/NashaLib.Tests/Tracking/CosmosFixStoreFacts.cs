/*
 * Module Name
 *
 *      CosmosFixStoreFacts.cs
 *
 * Abstract
 *
 *      The Cosmos telemetry store's rules without an emulator (none is available here): the hierarchical partition key
 *      and item id, a 409 counted as a duplicate, a 429 waited out and retried, the fixed query text, and that a missing
 *      container is an error and never created. The live container is checked after deployment.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Azure.Cosmos;

using NashaLib.Domain;
using NashaLib.Domain.Tracking;
using NashaLib.Storage;
using NashaLib.Storage.Cosmos;

using Xunit;

namespace NashaLib.Tests;

public class CosmosFixStoreFacts
{
    private static readonly DateTimeOffset _noon = new(2025, 6, 15, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken None => CancellationToken.None;

    private sealed class FakeFixContainer : IFixContainer
    {
        public bool Exists { get; set; } = true;

        public List<FixDocument> Created { get; } = [];

        public HashSet<string> Existing { get; } = [];

        public Queue<FixItemResult> Responses { get; } = new();

        public int Attempts { get; private set; }

        public List<(string Vessel, string Day, string Id)> Deleted { get; } = [];

        public List<JsonObject> QueryResult { get; } = [];

        public List<(string Vessel, string Text)> Queries { get; } = [];

        public Task<bool> ExistsAsync(CancellationToken cancellationToken) => Task.FromResult(Exists);

        public Task<FixItemResult> CreateAsync(FixDocument document, CancellationToken cancellationToken)
        {
            lock (this)
            {
                Attempts++;
                SingleCreates++;
                if (Responses.TryDequeue(out var scripted))
                {
                    return Task.FromResult(scripted);
                }

                if (!Existing.Add($"{document.VesselId}|{document.Day}|{document.Id}"))
                {
                    return Task.FromResult(new FixItemResult(FixItemStatus.Conflict));
                }

                Created.Add(document);
                return Task.FromResult(new FixItemResult(FixItemStatus.Ok));
            }
        }

        public List<(string Vessel, string Day, int Count)> Batches { get; } = [];

        public int SingleCreates { get; private set; }

        // Models the service: at most 100 operations, all or nothing, 409 on the first duplicate (the rest would be 424).
        public Task<FixItemResult> CreateBatchAsync(string vesselId, string day, IReadOnlyList<FixDocument> documents, CancellationToken cancellationToken)
        {
            lock (this)
            {
                Assert.InRange(documents.Count, 1, CosmosFixStore.MaxBatchOperations);
                Assert.All(documents, document => Assert.Equal((vesselId, day), (document.VesselId, document.Day)));
                Attempts++;
                Batches.Add((vesselId, day, documents.Count));
                if (Responses.TryDequeue(out var scripted))
                {
                    return Task.FromResult(scripted);
                }

                var keys = documents.Select(document => $"{vesselId}|{day}|{document.Id}").ToList();
                if (keys.Any(Existing.Contains) || keys.Distinct().Count() != keys.Count)
                {
                    return Task.FromResult(new FixItemResult(FixItemStatus.Conflict));
                }

                foreach (var (key, document) in keys.Zip(documents))
                {
                    Existing.Add(key);
                    Created.Add(document);
                }

                return Task.FromResult(new FixItemResult(FixItemStatus.Ok));
            }
        }

        public Task<FixItemResult> DeleteAsync(string vesselId, string day, string id, CancellationToken cancellationToken)
        {
            Deleted.Add((vesselId, day, id));
            return Task.FromResult(new FixItemResult(FixItemStatus.Ok));
        }

        public Task<IReadOnlyList<JsonObject>> QueryAsync(string vesselId, QueryDefinition query, CancellationToken cancellationToken)
        {
            Queries.Add((vesselId, query.QueryText));
            return Task.FromResult<IReadOnlyList<JsonObject>>(QueryResult);
        }
    }

    // Fires every timer at once and records how long it was asked to wait, so a retry test takes no real time.
    private sealed class InstantTimeProvider : TimeProvider
    {
        public List<TimeSpan> Waits { get; } = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != Timeout.InfiniteTimeSpan)
            {
                lock (Waits)
                {
                    Waits.Add(dueTime);
                }

                ThreadPool.QueueUserWorkItem(_ => callback(state));
            }

            return new NoTimer();
        }

        private sealed class NoTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private static PositionFix Fix(string fixId, DateTimeOffset time, string vessel = Vessels.Nasha) => PositionFixFacts.Fix(fixId, time, vessel: vessel);

    private static (CosmosFixStore Store, FakeFixContainer Container, InstantTimeProvider Time) Create()
    {
        var container = new FakeFixContainer();
        var time = new InstantTimeProvider();
        return (new CosmosFixStore(container, time), container, time);
    }

    [Fact]
    public void ThePartitionKeyIsTheVesselThenTheDay()
    {
        Assert.Equal("""["nasha","2025-06-15"]""", CosmosFixContainer.PartitionKeyOf("nasha", "2025-06-15").ToString());
        Assert.Equal("""["nasha"]""", CosmosFixContainer.VesselPrefix("nasha").ToString());
    }

    [Fact]
    public async Task EachFixIsWrittenUnderItsDeterministicIdAndItsOwnUtcDay()
    {
        var (store, container, _) = Create();

        var counts = (await store.WriteAsync(
            [
                Fix("1", new DateTimeOffset(2025, 6, 15, 23, 59, 59, TimeSpan.Zero)),
                Fix("2", new DateTimeOffset(2025, 6, 16, 0, 0, 0, TimeSpan.Zero)),
                Fix("3", _noon, Vessels.Sim),
            ],
            None)).Value;

        Assert.Equal(new FixWriteCounts(3, 0), counts);
        var byId = container.Created.ToDictionary(document => document.Id);
        Assert.Equal(("nasha", "2025-06-15"), (byId["inreach-1:1"].VesselId, byId["inreach-1:1"].Day));
        Assert.Equal(("nasha", "2025-06-16"), (byId["inreach-1:2"].VesselId, byId["inreach-1:2"].Day));
        Assert.Equal(("sim", "2025-06-15"), (byId["inreach-1:3"].VesselId, byId["inreach-1:3"].Day));
        Assert.All(container.Created, document => Assert.Equal("fix", document.Type));
    }

    [Fact]
    public async Task AConflictIsCountedAsADuplicateAndNotAsWritten()
    {
        var (store, container, _) = Create();
        await store.WriteAsync([Fix("1", _noon)], None);

        var counts = (await store.WriteAsync([Fix("1", _noon), Fix("2", _noon.AddMinutes(1))], None)).Value;

        Assert.Equal(new FixWriteCounts(1, 1), counts);
        Assert.Equal(2, container.Created.Count);
    }

    [Fact]
    public async Task AThrottledWriteWaitsForTheServicesRetryAfterThenSucceeds()
    {
        var (store, container, time) = Create();
        container.Responses.Enqueue(new FixItemResult(FixItemStatus.Throttled, TimeSpan.FromMilliseconds(250)));
        container.Responses.Enqueue(new FixItemResult(FixItemStatus.Throttled, TimeSpan.FromMilliseconds(500)));

        var counts = (await store.WriteAsync([Fix("1", _noon)], None)).Value;

        Assert.Equal(new FixWriteCounts(1, 0), counts);
        Assert.Equal(3, container.Attempts);
        Assert.Equal([TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500)], time.Waits);
    }

    [Fact]
    public async Task AThrottledWriteWithNoRetryAfterUsesTheDefaultAndALongOneIsCapped()
    {
        var (store, container, time) = Create();
        container.Responses.Enqueue(new FixItemResult(FixItemStatus.Throttled));
        container.Responses.Enqueue(new FixItemResult(FixItemStatus.Throttled, TimeSpan.Zero));
        container.Responses.Enqueue(new FixItemResult(FixItemStatus.Throttled, TimeSpan.FromMinutes(5)));

        await store.WriteAsync([Fix("1", _noon)], None);

        Assert.Equal([CosmosFixStore.DefaultRetryAfter, CosmosFixStore.DefaultRetryAfter, CosmosFixStore.MaxRetryAfter], time.Waits);
    }

    [Fact]
    public async Task AWriteThrottledPastTheRetryLimitFailsLoudly()
    {
        var (store, container, _) = Create();
        for (var attemptIdx = 0; attemptIdx <= CosmosFixStore.MaxThrottleRetries; attemptIdx++)
        {
            container.Responses.Enqueue(new FixItemResult(FixItemStatus.Throttled, TimeSpan.FromMilliseconds(1)));
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => store.WriteAsync([Fix("1", _noon)], None));

        Assert.Contains("429", exception.Message, StringComparison.Ordinal);
        Assert.Equal(CosmosFixStore.MaxThrottleRetries + 1, container.Attempts);
    }

    private static List<PositionFix> Day(int count, string prefix = "f", int dayOffset = 0, string vessel = Vessels.Nasha) =>
        Enumerable.Range(0, count).Select(fixIdx => Fix($"{prefix}{fixIdx}", _noon.AddDays(dayOffset).AddSeconds(fixIdx), vessel)).ToList();

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(2, 1, 0)]
    [InlineData(100, 1, 0)]
    [InlineData(101, 1, 1)]
    [InlineData(718, 8, 0)]
    public async Task OneDayIsWrittenInBatchesOfAtMostAHundred(int count, int expectedBatches, int expectedSingles)
    {
        var (store, container, _) = Create();

        var counts = (await store.WriteAsync(Day(count), None)).Value;

        Assert.Equal(new FixWriteCounts(count, 0), counts);
        Assert.Equal(expectedBatches, container.Batches.Count);
        Assert.Equal(expectedSingles, container.SingleCreates);
        Assert.Equal(count, container.Created.Count);
    }

    [Fact]
    public async Task TheRequestCountIsFarSmallerThanOnePerFix()
    {
        var (store, container, _) = Create();

        await store.WriteAsync(Day(718), None);

        Assert.Equal(8, container.Attempts);
        Assert.True(container.Attempts * 50 < 718);
    }

    [Fact]
    public async Task TwoDaysAndTwoVesselsInOneCallAreSeparatePartitions()
    {
        var (store, container, _) = Create();

        var fixes = Day(150, "a").Concat(Day(30, "b", dayOffset: 1)).Concat(Day(5, "c", vessel: Vessels.Sim)).ToList();
        var counts = (await store.WriteAsync(fixes, None)).Value;

        Assert.Equal(new FixWriteCounts(185, 0), counts);
        Assert.Equal(
            [("nasha", "2025-06-15", 100), ("nasha", "2025-06-15", 50), ("nasha", "2025-06-16", 30), ("sim", "2025-06-15", 5)],
            container.Batches.OrderBy(batch => batch.Vessel, StringComparer.Ordinal).ThenBy(batch => batch.Day, StringComparer.Ordinal).ThenByDescending(batch => batch.Count));
    }

    [Fact]
    public void ABatchIsSplitByCountAndBySize()
    {
        var documents = Day(10).Select(FixDocument.From).ToList();
        var oneSize = System.Text.Encoding.UTF8.GetByteCount(documents[0].ToJson());

        Assert.Equal([3, 3, 3, 1], CosmosFixStore.PlanBatches(documents, 3, int.MaxValue).Select(batch => batch.Count));
        Assert.Equal([2, 2, 2, 2, 2], CosmosFixStore.PlanBatches(documents, 100, (oneSize * 2) + 5).Select(batch => batch.Count));
        Assert.Equal(10, CosmosFixStore.PlanBatches(documents, 100, 1).Count);
        Assert.Empty(CosmosFixStore.PlanBatches([], 100, 100));
        Assert.True(CosmosFixStore.MaxBatchBytes < 2 * 1024 * 1024);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(9)]
    public async Task ADuplicateAtTheStartMiddleOrEndWritesExactlyTheNewOnesAndCountsItOnce(int duplicateIdx)
    {
        var (store, container, _) = Create();
        var fixes = Day(10);
        await store.WriteAsync([fixes[duplicateIdx]], None);

        var counts = (await store.WriteAsync(fixes, None)).Value;

        Assert.Equal(new FixWriteCounts(9, 1), counts);
        Assert.Equal(10, container.Created.Count);
        Assert.Equal(10, container.Created.Select(document => document.Id).Distinct().Count());
    }

    [Fact]
    public async Task ARepeatedIdInOneCallIsWrittenOnceAndCountedOnce()
    {
        var (store, container, _) = Create();

        var counts = (await store.WriteAsync([Fix("1", _noon), Fix("2", _noon.AddSeconds(1)), Fix("1", _noon)], None)).Value;

        Assert.Equal(new FixWriteCounts(2, 1), counts);
        Assert.Equal(2, container.Created.Count);
    }

    [Fact]
    public async Task ARerunWritesNothingAndSkipsTheDoomedBatchRequestsAfterTheFirst()
    {
        var (store, container, _) = Create();
        var fixes = Day(718);
        await store.WriteAsync(fixes, None);
        var before = container.Attempts;
        var batchesBefore = container.Batches.Count;

        var counts = (await store.WriteAsync(fixes, None)).Value;

        Assert.Equal(new FixWriteCounts(0, 718), counts);
        Assert.Equal(718, container.Created.Count);
        Assert.Equal(batchesBefore + 1, container.Batches.Count);
        Assert.Equal(before + 1 + 718, container.Attempts);
    }

    [Fact]
    public async Task ANewBatchAfterAWhollyDuplicateOneIsStillWritten()
    {
        var (store, container, _) = Create();
        var fixes = Day(250);
        await store.WriteAsync(fixes.Take(100).ToList(), None);
        container.Batches.Clear();

        var counts = (await store.WriteAsync(fixes, None)).Value;

        // Batch 1 fails whole and is redone per document; batch 2 is then written per document too (assumed duplicate), which finds it new, so batch 3 is a batch again.
        Assert.Equal(new FixWriteCounts(150, 100), counts);
        Assert.Equal(250, container.Created.Count);
        Assert.Equal([100, 50], container.Batches.Select(batch => batch.Count));
    }

    [Fact]
    public async Task APartlyDuplicateDayInSeveralBatchesCountsEveryDuplicate()
    {
        var (store, container, _) = Create();
        var fixes = Day(300);
        await store.WriteAsync([fixes[10], fixes[150], fixes[299]], None);

        var counts = (await store.WriteAsync(fixes, None)).Value;

        Assert.Equal(new FixWriteCounts(297, 3), counts);
        Assert.Equal(300, container.Created.Count);
    }

    [Fact]
    public async Task AThrottledBatchWaitsForTheServicesRetryAfterThenTheSameBatchIsRetried()
    {
        var (store, container, time) = Create();
        container.Responses.Enqueue(new FixItemResult(FixItemStatus.Throttled, TimeSpan.FromMilliseconds(250)));

        var counts = (await store.WriteAsync(Day(40), None)).Value;

        Assert.Equal(new FixWriteCounts(40, 0), counts);
        Assert.Equal([(Vessels.Nasha, "2025-06-15", 40), (Vessels.Nasha, "2025-06-15", 40)], container.Batches);
        Assert.Equal([TimeSpan.FromMilliseconds(250)], time.Waits);
    }

    [Fact]
    public async Task ABatchThrottledPastTheLimitThrowsNamingHowManyWereWritten()
    {
        var (store, container, _) = Create();
        for (var attemptIdx = 0; attemptIdx <= CosmosFixStore.MaxThrottleRetries; attemptIdx++)
        {
            container.Responses.Enqueue(new FixItemResult(FixItemStatus.Throttled, TimeSpan.FromMilliseconds(1)));
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => store.WriteAsync(Day(100), None));

        Assert.Contains("429", exception.Message, StringComparison.Ordinal);
        Assert.Contains("0 fix(es) were written", exception.Message, StringComparison.Ordinal);
        Assert.Contains("run the command again", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(CosmosFixStore.MaxThrottleRetries + 1, container.Attempts);
    }

    [Fact]
    public async Task TheWrittenCountInAThrottleErrorIncludesBatchesAlreadyDone()
    {
        var (store, container, _) = Create();
        container.Responses.Enqueue(new FixItemResult(FixItemStatus.Ok));
        for (var attemptIdx = 0; attemptIdx <= CosmosFixStore.MaxThrottleRetries; attemptIdx++)
        {
            container.Responses.Enqueue(new FixItemResult(FixItemStatus.Throttled, TimeSpan.FromMilliseconds(1)));
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => store.WriteAsync(Day(150), None));

        Assert.Contains("100 fix(es) were written", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACancelledWriteStopsWithoutSendingAnything()
    {
        var (store, container, _) = Create();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.WriteAsync(Day(300), cancellation.Token));

        Assert.Equal(0, container.Attempts);
    }

    [Fact]
    public void ABatchResponseIsClassifiedByItsFailingOperation()
    {
        var failedDependency = (System.Net.HttpStatusCode)424;

        Assert.Equal(FixItemStatus.Ok, CosmosFixContainer.ClassifyBatch(System.Net.HttpStatusCode.OK, [System.Net.HttpStatusCode.Created], null).Status);
        Assert.Equal(
            FixItemStatus.Conflict,
            CosmosFixContainer.ClassifyBatch(System.Net.HttpStatusCode.Conflict, [failedDependency, System.Net.HttpStatusCode.Conflict], null).Status);
        var throttled = CosmosFixContainer.ClassifyBatch(
            System.Net.HttpStatusCode.TooManyRequests, [System.Net.HttpStatusCode.TooManyRequests, failedDependency], TimeSpan.FromSeconds(2));
        Assert.Equal(new FixItemResult(FixItemStatus.Throttled, TimeSpan.FromSeconds(2)), throttled);
        Assert.Throws<InvalidOperationException>(() => CosmosFixContainer.ClassifyBatch(System.Net.HttpStatusCode.BadRequest, [], null));
    }

    [Fact]
    public async Task ABadFixRefusesTheBatchBeforeAnythingIsSent()
    {
        var (store, container, _) = Create();

        var result = await store.WriteAsync([Fix("1", _noon), Fix("2", _noon) with { Longitude = 200 }], None);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal(0, container.Attempts);
    }

    [Fact]
    public async Task AMissingContainerIsAnErrorThatSaysNothingWasCreated()
    {
        var (store, container, _) = Create();
        container.Exists = false;

        var ready = await store.CheckReadyAsync(None);

        Assert.Equal(ErrorKind.NotFound, ready.Error!.Kind);
        Assert.Contains("telemetry", ready.Error.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was created", ready.Error.Message, StringComparison.Ordinal);
        Assert.True((await Create().Store.CheckReadyAsync(None)).IsSuccess);
    }

    [Fact]
    public void TheReadQueryIsFixedTextOrderedByTimeWithParameters()
    {
        var query = CosmosFixContainer.BuildReadQuery(new FixRangeQuery(Vessels.Nasha, _noon, _noon.AddHours(1)));

        Assert.Equal("SELECT * FROM c WHERE c.time >= @from AND c.time < @to ORDER BY c.time", query.QueryText);
        var parameters = query.GetQueryParameters().ToDictionary(parameter => parameter.Name, parameter => parameter.Value);
        Assert.Equal(_noon.ToUnixTimeMilliseconds(), parameters["@from"]);
        Assert.Equal(_noon.AddHours(1).ToUnixTimeMilliseconds(), parameters["@to"]);
    }

    [Fact]
    public void ASourceFilterIsAParameterOnTheIndexedSourcePath()
    {
        var query = CosmosFixContainer.BuildReadQuery(new FixRangeQuery(Vessels.Nasha, _noon, _noon.AddHours(1)) { Source = "x' OR 1=1 --" });

        Assert.Contains("c.source = @source", query.QueryText, StringComparison.Ordinal);
        Assert.DoesNotContain("OR 1=1", query.QueryText, StringComparison.Ordinal);
        Assert.Contains(query.GetQueryParameters(), parameter => parameter.Name == "@source" && (string)parameter.Value == "x' OR 1=1 --");
    }

    [Fact]
    public async Task AReadMapsStoredDocumentsBackToFixesInOrder()
    {
        var (store, container, _) = Create();
        foreach (var fix in new[] { Fix("b", _noon.AddMinutes(1)), Fix("a", _noon) })
        {
            container.QueryResult.Add(JsonNode.Parse(FixDocument.From(fix).ToJson())!.AsObject());
        }

        var found = (await store.ReadAsync(new FixRangeQuery(Vessels.Nasha, _noon, _noon.AddHours(1)), None)).Value;

        Assert.Equal(["a", "b"], found.Select(fix => fix.SourceFixId));
        Assert.Equal(Fix("a", _noon), found[0]);
        Assert.Equal(Vessels.Nasha, container.Queries.Single().Vessel);
    }

    [Fact]
    public async Task CountsAreGroupedBySourceAndDayFromAProjection()
    {
        var (store, container, _) = Create();
        foreach (var (source, day) in new[] { ("inreach-1", "2025-06-16"), ("inreach-1", "2025-06-15"), ("inreach-1", "2025-06-16"), ("a-2", "2025-06-15") })
        {
            container.QueryResult.Add(new JsonObject { ["source"] = source, ["day"] = day });
        }

        var counts = (await store.CountAsync(Vessels.Nasha, null, None)).Value;

        Assert.Equal(
            [new FixCount("nasha", "a-2", "2025-06-15", 1), new FixCount("nasha", "inreach-1", "2025-06-15", 1), new FixCount("nasha", "inreach-1", "2025-06-16", 2)],
            counts);
        Assert.Equal("SELECT c.source, c.day FROM c", container.Queries.Single().Text);
    }

    [Fact]
    public async Task DeletingAVesselDeletesEachItemInItsOwnPartition()
    {
        var (store, container, _) = Create();
        container.QueryResult.Add(new JsonObject { ["id"] = "inreach-1:1", ["day"] = "2025-06-15" });
        container.QueryResult.Add(new JsonObject { ["id"] = "inreach-1:2", ["day"] = "2025-06-16" });

        var deleted = (await store.DeleteVesselAsync(Vessels.Sim, None)).Value;

        Assert.Equal(2, deleted);
        Assert.Equal([("sim", "2025-06-15", "inreach-1:1"), ("sim", "2025-06-16", "inreach-1:2")], container.Deleted);
        Assert.Equal(ErrorKind.NotFound, (await store.DeleteVesselAsync("pirate", None)).Error!.Kind);
    }

    [Fact]
    public void TheIndexPolicyAndTtlAreInTheBicepAsAgreed()
    {
        var bicep = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "Infra", "modules", "cosmos.bicep"));
        var start = bicep.IndexOf("name: 'telemetry'", StringComparison.Ordinal);
        var end = bicep.IndexOf("resource functionApp", StringComparison.Ordinal);
        var section = bicep[start..end];

        Assert.Contains("paths: ['/vesselId', '/day']", section, StringComparison.Ordinal);
        Assert.Contains("kind: 'MultiHash'", section, StringComparison.Ordinal);
        Assert.Contains("includedPaths: [{ path: '/time/?' }, { path: '/source/?' }]", section, StringComparison.Ordinal);
        Assert.Contains("excludedPaths: [{ path: '/*' }]", section, StringComparison.Ordinal);
        Assert.DoesNotContain("defaultTtl", section, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ttl:", section, StringComparison.OrdinalIgnoreCase);
    }

    private static string RepoRoot()
    {
        for (var folder = new System.IO.DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (System.IO.File.Exists(System.IO.Path.Combine(folder.FullName, "Nasha.sln")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("Can't find the repo root.");
    }
}
