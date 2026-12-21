/*
 * Module Name
 *
 *      InMemoryReadingsStore.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 3
 *
 * Abstract
 *
 *      Readings kept in memory, for tests and for Local without SQLite. The
 *      documents honour `ttl` against the injected clock, as Cosmos does.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Readings;

public sealed class InMemoryReadingsStore : DocumentReadingsStore
{
    public InMemoryReadingsStore(TimeProvider? clock = null)
        : base(new InMemoryReadingDocuments(clock ?? TimeProvider.System)) { }
}

internal sealed class InMemoryReadingDocuments(TimeProvider clock)
    : IReadingDocuments
{
    private sealed record Entry(
        JsonObject Body,
        string Version,
        DateTimeOffset? ExpiresAt
    );

    private readonly Lock _gate = new();

    private readonly Dictionary<(string Vessel, string Id), Entry> _entries =
    [];

    public Task<StoredReadingDocument?> ReadAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            return Task.FromResult(
                Live(vesselId, id) is { } entry
                    ? new StoredReadingDocument(
                        (JsonObject)entry.Body.DeepClone(),
                        entry.Version
                    )
                    : null
            );
        }
    }

    public Task<ReadingWriteStatus> CreateAsync(
        string vesselId,
        JsonObject document,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            string id = IdOf(document);
            if (Live(vesselId, id) is not null)
            {
                return Task.FromResult(ReadingWriteStatus.AlreadyExists);
            }

            _entries[(vesselId, id)] = NewEntry(document);
            return Task.FromResult(ReadingWriteStatus.Ok);
        }
    }

    public Task<ReadingWriteStatus> ReplaceAsync(
        string vesselId,
        JsonObject document,
        string version,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            string id = IdOf(document);
            if (Live(vesselId, id) is not { } entry)
            {
                return Task.FromResult(ReadingWriteStatus.NotFound);
            }

            if (entry.Version != version)
            {
                return Task.FromResult(ReadingWriteStatus.VersionChanged);
            }

            // A replace keeps the expiry the document was created with.
            _entries[(vesselId, id)] = NewEntry(document) with
            {
                ExpiresAt = entry.ExpiresAt,
            };
            return Task.FromResult(ReadingWriteStatus.Ok);
        }
    }

    public Task<ReadingWriteStatus> DeleteAsync(
        string vesselId,
        string id,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            bool had = Live(vesselId, id) is not null;
            _entries.Remove((vesselId, id));
            return Task.FromResult(
                had ? ReadingWriteStatus.Ok : ReadingWriteStatus.NotFound
            );
        }
    }

    public Task DeleteBatchAsync(
        string vesselId,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            foreach (string id in ids)
            {
                _entries.Remove((vesselId, id));
            }
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<StoredReadingDocument>> QueryAsync(
        ReadingDocQuery query,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            IEnumerable<JsonObject> bodies = _entries
                .Where(pair =>
                    pair.Key.Vessel == query.VesselId && !IsExpired(pair.Value)
                )
                .Select(pair => pair.Value.Body);
            bodies =
                query.Kind == ReadingQueryKind.Series
                    ? bodies.Where(body =>
                        Type(body) == ReadingDocumentMapping.SeriesType
                    )
                    : Readings(bodies, query);
            return Task.FromResult<IReadOnlyList<StoredReadingDocument>>([
                .. bodies
                    .Take(query.Limit)
                    .Select(body => new StoredReadingDocument(
                        (JsonObject)body.DeepClone(),
                        string.Empty
                    )),
            ]);
        }
    }

    private static IEnumerable<JsonObject> Readings(
        IEnumerable<JsonObject> bodies,
        ReadingDocQuery query
    )
    {
        IEnumerable<(JsonObject Body, long At, string Id)> readings = bodies
            .Where(body =>
                Type(body) == ReadingDocumentMapping.ReadingType
                && body[ReadingDocumentMapping.SeriesIdProperty]
                    ?.GetValue<string>() == query.SeriesId
            )
            .Select(body =>
                (
                    body,
                    body[ReadingDocumentMapping.AtProperty]!.GetValue<long>(),
                    IdOf(body)
                )
            );
        if (query.From is { } from)
        {
            readings = readings.Where(item =>
                item.At >= from.ToUnixTimeMilliseconds()
            );
        }

        if (query.To is { } to)
        {
            readings = readings.Where(item =>
                item.At <= to.ToUnixTimeMilliseconds()
            );
        }

        if (query.AfterAt is { } afterAt && query.AfterId is { } afterId)
        {
            long afterMs = afterAt.ToUnixTimeMilliseconds();
            readings = readings.Where(item =>
                item.At < afterMs
                || (
                    item.At == afterMs
                    && string.CompareOrdinal(item.Id, afterId) < 0
                )
            );
        }

        return readings
            .OrderByDescending(item => item.At)
            .ThenByDescending(item => item.Id, StringComparer.Ordinal)
            .Select(item => item.Body);
    }

    private Entry NewEntry(JsonObject document) =>
        new(
            (JsonObject)document.DeepClone(),
            Guid.NewGuid().ToString("D"),
            document[ReadingDocumentMapping.TtlProperty] is { } ttl
                ? clock.GetUtcNow().AddSeconds(ttl.GetValue<int>())
                : null
        );

    private Entry? Live(string vesselId, string id) =>
        _entries.TryGetValue((vesselId, id), out Entry? entry)
        && !IsExpired(entry)
            ? entry
            : null;

    private bool IsExpired(Entry entry) =>
        entry.ExpiresAt is { } at && at <= clock.GetUtcNow();

    private static string IdOf(JsonObject body) =>
        body[ReadingDocumentMapping.IdProperty]!.GetValue<string>();

    private static string? Type(JsonObject body) =>
        body[ReadingDocumentMapping.TypeProperty]?.GetValue<string>();
}
