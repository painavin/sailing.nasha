/*
 * Module Name
 *
 *      CosmosFixStore.cs
 *
 * Abstract
 *
 *      IFixStore over the Cosmos `telemetry` container (decision #82): writes grouped by partition (vessel and the fix's
 *      UTC day), a 409 counted as a duplicate, a 429 waited out and retried. The container is never created here.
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
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Domain.Tracking;

namespace NashaLib.Storage.Cosmos;

internal sealed class CosmosFixStore : IFixStore
{
    // Limits and their reasons: docs/architecture/position-data.md.
    public const int MaxThrottleRetries = 6;

    public const int MaxParallelPartitions = 8;

    public static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);

    private readonly IFixContainer _container;

    private readonly TimeProvider _timeProvider;

    public CosmosFixStore(IFixContainer container, TimeProvider timeProvider)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<Result> CheckReadyAsync(CancellationToken cancellationToken) =>
        await _container.ExistsAsync(cancellationToken)
            ? Result.Success()
            : Error.NotFound("The Cosmos 'telemetry' container doesn't exist in this account. Nothing was created; it is deployed by Infra/modules/cosmos.bicep.");

    public async Task<Result<FixWriteCounts>> WriteAsync(IReadOnlyList<PositionFix> fixes, CancellationToken cancellationToken)
    {
        if (FixStoreChecks.CheckBatch(fixes) is { } error)
        {
            return error;
        }

        var partitions = fixes
            .Select(FixDocument.From)
            .GroupBy(document => (document.VesselId, document.Day))
            .ToList();
        var written = 0;
        var duplicates = 0;
        await Parallel.ForEachAsync(
            partitions,
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelPartitions, CancellationToken = cancellationToken },
            async (partition, token) =>
            {
                foreach (var document in partition)
                {
                    var status = await WithRetryAsync(() => _container.CreateAsync(document, token), token);
                    if (status == FixItemStatus.Conflict)
                    {
                        Interlocked.Increment(ref duplicates);
                    }
                    else
                    {
                        Interlocked.Increment(ref written);
                    }
                }
            });

        return new FixWriteCounts(written, duplicates);
    }

    public async Task<Result<IReadOnlyList<PositionFix>>> ReadAsync(FixRangeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var items = await _container.QueryAsync(query.VesselId, CosmosFixContainer.BuildReadQuery(query), cancellationToken);
        var found = items
            .Select(item => (item.Deserialize<FixDocument>(FixDocument.JsonOptions) ?? throw new JsonException("A stored fix was empty.")).ToFix())
            .ToList();
        found.Sort(FixStoreChecks.Compare);
        return found;
    }

    public async Task<Result<IReadOnlyList<FixCount>>> CountAsync(string vesselId, string? source, CancellationToken cancellationToken)
    {
        var items = await _container.QueryAsync(vesselId, CosmosFixContainer.BuildCountQuery(source), cancellationToken);
        return items
            .Select(item => (Source: item["source"]!.GetValue<string>(), Day: item["day"]!.GetValue<string>()))
            .GroupBy(key => key)
            .OrderBy(group => group.Key.Source, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Day, StringComparer.Ordinal)
            .Select(group => new FixCount(vesselId, group.Key.Source, group.Key.Day, group.Count()))
            .ToList();
    }

    public async Task<Result<int>> DeleteVesselAsync(string vesselId, CancellationToken cancellationToken)
    {
        if (FixStoreChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        var items = await _container.QueryAsync(vesselId, CosmosFixContainer.BuildIdsQuery(), cancellationToken);
        var deleted = 0;
        foreach (var item in items)
        {
            var id = item["id"]!.GetValue<string>();
            var day = item["day"]!.GetValue<string>();
            var status = await WithRetryAsync(() => _container.DeleteAsync(vesselId, day, id, cancellationToken), cancellationToken);
            if (status == FixItemStatus.Ok)
            {
                deleted++;
            }
        }

        return deleted;
    }

    // A 429 is waited out for the service's own RetryAfter (capped); past the retries it throws, and a rerun carries on.
    private async Task<FixItemStatus> WithRetryAsync(Func<Task<FixItemResult>> operation, CancellationToken cancellationToken)
    {
        for (var attemptIdx = 0; ; attemptIdx++)
        {
            var result = await operation();
            if (result.Status != FixItemStatus.Throttled)
            {
                return result.Status;
            }

            if (attemptIdx >= MaxThrottleRetries)
            {
                throw new InvalidOperationException(
                    $"The telemetry container stayed throttled (429) after {MaxThrottleRetries} retries; run the command again to carry on.");
            }

            var wait = result.RetryAfter is { } retryAfter && retryAfter > TimeSpan.Zero ? retryAfter : DefaultRetryAfter;
            await Task.Delay(wait > MaxRetryAfter ? MaxRetryAfter : wait, _timeProvider, cancellationToken);
        }
    }
}
