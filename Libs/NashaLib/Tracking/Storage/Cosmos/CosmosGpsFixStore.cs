/*
 * Module Name
 *
 *      CosmosGpsFixStore.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 3
 *
 * Abstract
 *
 *      IGpsFixStore over the Cosmos `telemetry` container: writes grouped by
 *      partition (vessel and the GPS fix's UTC day), a 409 counted as a
 *      duplicate, a 429 waited out and retried. The container is never created
 *      here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Tracking;

internal sealed class CosmosGpsFixStore : IGpsFixStore, IGpsFixReplacer
{
    // Limits and their reasons: position-data.
    [FixedLimit(
        FixedLimitArea.Retries,
        "Retries of a throttled GPS fix write or delete",
        "retries"
    )]
    public const int MaxThrottleRetries = 6;

    [FixedLimit(
        FixedLimitArea.Retries,
        "Partitions of GPS fixes written at the same time",
        "partitions"
    )]
    public const int MaxParallelPartitions = 8;

    // The service allows 100 operations and 2 MB per transactional batch; 1.5
    // MB leaves headroom for the envelope.
    public const int MaxBatchOperations = 100;

    public const int MaxBatchBytes = 1_500_000;

    public static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(1);

    [FixedLimit(
        FixedLimitArea.Retries,
        "Longest wait honoured when the database says to retry later"
    )]
    public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);

    // Thrown past the retry limit; WriteAsync turns it into the message that
    // says how many were written, deletes let it surface.
    private sealed class ThrottledException()
        : InvalidOperationException(
            $"The telemetry container stayed throttled (429) after {MaxThrottleRetries} retries; run the command again to carry on."
        );

    private readonly IGpsFixContainer _container;

    private readonly TimeProvider _timeProvider;

    public CosmosGpsFixStore(
        IGpsFixContainer container,
        TimeProvider timeProvider
    )
    {
        _container = container
            ?? throw new ArgumentNullException(nameof(container));
        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<Result> CheckReadyAsync(
        CancellationToken cancellationToken
    ) =>
        await _container.ExistsAsync(cancellationToken)
            ? Result.Success()
            : Error.NotFound(
                "The Cosmos 'telemetry' container doesn't exist in this account. Nothing was created; it is deployed by Infra/modules/cosmos.bicep."
            );

    public async Task<Result<GpsFixWriteCounts>> WriteAsync(
        IReadOnlyList<GpsFix> gpsFixes,
        CancellationToken cancellationToken
    )
    {
        if (GpsFixStoreChecks.CheckBatch(gpsFixes) is { } error)
        {
            return error;
        }

        List<
            IGrouping<(string VesselId, string Day), GpsFixDocument>
        > partitions = gpsFixes
            .Select(GpsFixDocument.From)
            .GroupBy(document => (document.VesselId, document.Day))
            .ToList();
        int written = 0;
        int duplicates = 0;
        try
        {
            await Parallel.ForEachAsync(
                partitions,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = MaxParallelPartitions,
                    CancellationToken = cancellationToken,
                },
                async (partition, token) =>
                {
                    // Batches in one partition run one after another: they
                    // share its throughput and a late 409 stays easy to reason
                    // about.
                    bool assumeDuplicates = false;
                    foreach (
                        IReadOnlyList<GpsFixDocument> batch in PlanBatches(
                            partition.ToList(),
                            MaxBatchOperations,
                            MaxBatchBytes
                        )
                    )
                    {
                        (int batchWritten, int batchDuplicates) =
                            await WriteBatchAsync(
                                partition.Key.VesselId,
                                partition.Key.Day,
                                batch,
                                assumeDuplicates,
                                token
                            );
                        Interlocked.Add(ref written, batchWritten);
                        Interlocked.Add(ref duplicates, batchDuplicates);
                        assumeDuplicates = batchDuplicates == batch.Count;
                    }
                }
            );
        }
        catch (ThrottledException)
        {
            throw new InvalidOperationException(
                $"The telemetry container stayed throttled (429) after {MaxThrottleRetries} retries; {written} GPS fix(es) were written first. Run the command again to carry on: a rerun skips what is stored."
            );
        }

        return new GpsFixWriteCounts(written, duplicates);
    }

    // A batch is all or nothing and names only its first 409, so a failed one
    // is redone per document (a 409 is a duplicate); after a wholly duplicate
    // batch the next ones skip the doomed batch request (a rerun).
    private async Task<(int Written, int Duplicates)> WriteBatchAsync(
        string vesselId,
        string day,
        IReadOnlyList<GpsFixDocument> batch,
        bool assumeDuplicates,
        CancellationToken cancellationToken
    )
    {
        if (batch.Count > 1 && !assumeDuplicates)
        {
            GpsFixItemStatus status = await WithRetryAsync(
                () =>
                    _container.CreateBatchAsync(
                        vesselId,
                        day,
                        batch,
                        cancellationToken
                    ),
                cancellationToken
            );
            if (status == GpsFixItemStatus.Ok)
            {
                return (batch.Count, 0);
            }
        }

        int duplicates = 0;
        foreach (GpsFixDocument document in batch)
        {
            if (
                await WithRetryAsync(
                    () => _container.CreateAsync(document, cancellationToken),
                    cancellationToken
                ) == GpsFixItemStatus.Conflict
            )
            {
                duplicates++;
            }
        }

        return (batch.Count - duplicates, duplicates);
    }

    // Splits by operation count and by serialised size (UTF-8 bytes), keeping
    // the order; a lone oversize document still goes alone.
    internal static List<IReadOnlyList<GpsFixDocument>> PlanBatches(
        IReadOnlyList<GpsFixDocument> documents,
        int maxOperations,
        int maxBytes
    )
    {
        List<IReadOnlyList<GpsFixDocument>> batches = new();
        List<GpsFixDocument> current = new();
        int currentBytes = 0;
        foreach (GpsFixDocument document in documents)
        {
            int size = Encoding.UTF8.GetByteCount(document.ToJson());
            if (
                current.Count > 0
                && (
                    current.Count >= maxOperations
                    || currentBytes + size > maxBytes
                )
            )
            {
                batches.Add(current);
                current = [];
                currentBytes = 0;
            }

            current.Add(document);
            currentBytes += size;
        }

        if (current.Count > 0)
        {
            batches.Add(current);
        }

        return batches;
    }

    public async Task<Result<IReadOnlyList<GpsFix>>> ReadAsync(
        GpsFixRangeQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        IReadOnlyList<JsonObject> items = await _container.QueryAsync(
            query.VesselId,
            CosmosGpsFixContainer.BuildReadQuery(query),
            cancellationToken
        );
        List<GpsFix> found = items
            .Select(item =>
                (
                    item.Deserialize<GpsFixDocument>(GpsFixDocument.JsonOptions)
                    ?? throw new JsonException("A stored GPS fix was empty.")
                ).ToGpsFix()
            )
            .ToList();
        found.Sort(GpsFixStoreChecks.Compare);
        return found;
    }

    public async Task<Result<GpsFixTimeBounds?>> TimeBoundsAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<JsonObject> newest = await _container.QueryAsync(
            vesselId,
            CosmosGpsFixContainer.BuildNewestQuery(),
            cancellationToken
        );
        if (newest.Count == 0)
        {
            return (GpsFixTimeBounds?)null;
        }

        IReadOnlyList<JsonObject> oldest = await _container.QueryAsync(
            vesselId,
            CosmosGpsFixContainer.BuildOldestQuery(),
            cancellationToken
        );
        return new GpsFixTimeBounds(
            DateTimeOffset.FromUnixTimeMilliseconds(
                oldest[0]["time"]!.GetValue<long>()
            ),
            DateTimeOffset.FromUnixTimeMilliseconds(
                newest[0]["time"]!.GetValue<long>()
            )
        );
    }

    public async Task<Result<int>> CountUpToAsync(
        string vesselId,
        DateTimeOffset end,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<JsonObject> rows = await _container.QueryAsync(
            vesselId,
            CosmosGpsFixContainer.BuildCountUpToQuery(end),
            cancellationToken
        );
        return rows.Sum(row => row["n"]!.GetValue<int>());
    }

    public async Task<Result<IReadOnlyList<GpsFixCount>>> CountAsync(
        string vesselId,
        string? source,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<JsonObject> items = await _container.QueryAsync(
            vesselId,
            CosmosGpsFixContainer.BuildCountQuery(source),
            cancellationToken
        );
        return items
            .Select(item =>
                (
                    Source: item["source"]!.GetValue<string>(),
                    Day: item["day"]!.GetValue<string>()
                )
            )
            .GroupBy(key => key)
            .OrderBy(group => group.Key.Source, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Day, StringComparer.Ordinal)
            .Select(group => new GpsFixCount(
                vesselId,
                group.Key.Source,
                group.Key.Day,
                group.Count()
            ))
            .ToList();
    }

    public async Task<Result<int>> DeleteVesselAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        if (GpsFixStoreChecks.CheckVessel(vesselId) is { } error)
        {
            return error;
        }

        IReadOnlyList<JsonObject> items = await _container.QueryAsync(
            vesselId,
            CosmosGpsFixContainer.BuildIdsQuery(),
            cancellationToken
        );
        int deleted = 0;
        foreach (JsonObject item in items)
        {
            string id = item["id"]!.GetValue<string>();
            string day = item["day"]!.GetValue<string>();
            GpsFixItemStatus status = await WithRetryAsync(
                () =>
                    _container.DeleteAsync(
                        vesselId,
                        day,
                        id,
                        cancellationToken
                    ),
                cancellationToken
            );
            if (status == GpsFixItemStatus.Ok)
            {
                deleted++;
            }
        }

        return deleted;
    }

    // One upsert per GPS fix: the stored one is never missing in between.
    public async Task<Result> ReplaceAsync(
        IReadOnlyList<GpsFix> gpsFixes,
        CancellationToken cancellationToken
    )
    {
        if (GpsFixStoreChecks.CheckBatch(gpsFixes) is { } error)
        {
            return error;
        }

        foreach (GpsFix gpsFix in gpsFixes)
        {
            GpsFixDocument document = GpsFixDocument.From(gpsFix);
            GpsFixItemStatus status = await WithRetryAsync(
                () => _container.UpsertAsync(document, cancellationToken),
                cancellationToken
            );
            if (status != GpsFixItemStatus.Ok)
            {
                throw new InvalidOperationException(
                    $"Replacing GPS fix {document.Id} was refused ({status})."
                );
            }
        }

        return Result.Success();
    }

    // A 429 is waited out for the service's own RetryAfter (capped); past the
    // retries it throws, and a rerun carries on.
    private async Task<GpsFixItemStatus> WithRetryAsync(
        Func<Task<GpsFixItemResult>> operation,
        CancellationToken cancellationToken
    )
    {
        for (int attemptIdx = 0; ; attemptIdx++)
        {
            GpsFixItemResult result = await operation();
            if (result.Status != GpsFixItemStatus.Throttled)
            {
                return result.Status;
            }

            if (attemptIdx >= MaxThrottleRetries)
            {
                throw new ThrottledException();
            }

            TimeSpan wait =
                result.RetryAfter is { } retryAfter
                && retryAfter > TimeSpan.Zero
                    ? retryAfter
                    : DefaultRetryAfter;
            await Task.Delay(
                wait > MaxRetryAfter ? MaxRetryAfter : wait,
                _timeProvider,
                cancellationToken
            );
        }
    }
}
