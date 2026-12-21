/*
 * Module Name
 *
 *      DocumentReadingsStore.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 3
 *      docs/architecture/readings/readings.md section 4
 *
 * Abstract
 *
 *      IReadingsStore over IReadingDocuments, so Cosmos, SQLite and memory
 *      run the same rules: conditional replace with a bounded retry, an
 *      idempotent create of a reading, and the delete cascade.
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
using NashaLib.Common;

namespace NashaLib.Readings;

public class DocumentReadingsStore : IReadingsStore
{
    public const int MaxAttempts = 3;

    private readonly IReadingDocuments _documents;

    internal DocumentReadingsStore(IReadingDocuments documents)
    {
        _documents = documents
            ?? throw new ArgumentNullException(nameof(documents));
    }

    public async Task<IReadOnlyList<ReadingSeries>> ListSeriesAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<StoredReadingDocument> found =
            await _documents.QueryAsync(
                new ReadingDocQuery(vesselId, ReadingQueryKind.Series),
                cancellationToken
            );
        return
        [
            .. found
                .Select(stored => ReadingDocumentMapping.ToSeries(stored.Body))
                .OrderBy(series => series.CreatedAt)
                .ThenBy(series => series.Id, StringComparer.Ordinal),
        ];
    }

    public async Task<ReadingSeries?> GetSeriesAsync(
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    ) =>
        await _documents.ReadAsync(
            vesselId,
            ReadingIds.ForSeries(seriesId),
            cancellationToken
        )
            is { } stored
            ? ReadingDocumentMapping.ToSeries(stored.Body)
            : null;

    public async Task<Result<ReadingSeries>> CreateSeriesAsync(
        ReadingSeries series,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(series);

        ReadingWriteStatus status = await _documents.CreateAsync(
            series.VesselId,
            ReadingDocumentMapping.ToDocument(series),
            cancellationToken
        );
        return status == ReadingWriteStatus.AlreadyExists
            ? Error.Conflict("That series exists already.")
            : series;
    }

    public async Task<Result<ReadingSeries>> UpdateSeriesAsync(
        string vesselId,
        string seriesId,
        Func<ReadingSeries, Result<ReadingSeries>> change,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(change);

        string id = ReadingIds.ForSeries(seriesId);
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            StoredReadingDocument? stored = await _documents.ReadAsync(
                vesselId,
                id,
                cancellationToken
            );
            if (stored is null)
            {
                return Error.NotFound("The series was not found.");
            }

            ReadingSeries current = ReadingDocumentMapping.ToSeries(
                stored.Body
            );
            Result<ReadingSeries> changed = change(current);
            if (changed.IsFailure || changed.Value == current)
            {
                return changed;
            }

            ReadingWriteStatus status = await _documents.ReplaceAsync(
                vesselId,
                ReadingDocumentMapping.ToDocument(changed.Value),
                stored.Version,
                cancellationToken
            );
            switch (status)
            {
                case ReadingWriteStatus.Ok:
                    return changed;
                case ReadingWriteStatus.NotFound:
                    return Error.NotFound("The series was not found.");
            }
        }

        return Error.Busy(
            "The series was changed at the same time. Try again."
        );
    }

    public async Task<bool> AddReadingAsync(
        Reading reading,
        int ttlSeconds,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(reading);

        return await _documents.CreateAsync(
                reading.VesselId,
                ReadingDocumentMapping.ToDocument(reading, ttlSeconds),
                cancellationToken
            ) == ReadingWriteStatus.Ok;
    }

    public async Task<bool> AddPointAsync(
        Reading point,
        int ttlSeconds,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(point);

        string hourId = ReadingIds.ForHour(point.SeriesId, point.At);
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            StoredReadingDocument? stored = await _documents.ReadAsync(
                point.VesselId,
                hourId,
                cancellationToken
            );
            ReadingWriteStatus status;
            if (stored is null)
            {
                status = await _documents.CreateAsync(
                    point.VesselId,
                    ReadingDocumentMapping.ToHourDocument(point, ttlSeconds),
                    cancellationToken
                );
            }
            else
            {
                JsonObject hour = (JsonObject)stored.Body.DeepClone();
                if (!ReadingDocumentMapping.PutPoint(hour, point))
                {
                    return false;
                }

                status = await _documents.ReplaceAsync(
                    point.VesselId,
                    hour,
                    stored.Version,
                    cancellationToken
                );
            }

            if (status == ReadingWriteStatus.Ok)
            {
                return true;
            }
        }

        throw new InvalidOperationException(
            "A gauge hour kept changing while a point was written."
        );
    }

    public async Task<bool> ReplaceReadingValueAsync(
        string vesselId,
        string readingId,
        double value,
        CancellationToken cancellationToken
    )
    {
        bool isPoint = ReadingIds.TryParsePoint(
            readingId,
            out string pointSeries,
            out DateTimeOffset pointAt
        );
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            StoredReadingDocument? stored = await _documents.ReadAsync(
                vesselId,
                isPoint ? ReadingIds.ForHour(pointSeries, pointAt) : readingId,
                cancellationToken
            );
            if (stored is null)
            {
                return false;
            }

            JsonObject body = (JsonObject)stored.Body.DeepClone();
            if (isPoint)
            {
                if (!ReadingDocumentMapping.CorrectPoint(body, pointAt, value))
                {
                    return false;
                }
            }
            else
            {
                body["value"] = value;
            }

            ReadingWriteStatus status = await _documents.ReplaceAsync(
                vesselId,
                body,
                stored.Version,
                cancellationToken
            );
            if (status == ReadingWriteStatus.Ok)
            {
                return true;
            }

            if (status == ReadingWriteStatus.NotFound)
            {
                return false;
            }
        }

        throw new InvalidOperationException(
            "A reading kept changing while it was corrected."
        );
    }

    public async Task<ReadingPage> ListReadingsAsync(
        ReadingsQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        int limit = Math.Clamp(query.Limit, 1, ReadingLimits.MaxHistoryItems);
        if (query.Points)
        {
            return await ListPointsAsync(query, limit, cancellationToken);
        }

        DateTimeOffset? afterAt = null;
        string? afterId = null;
        if (
            query.After is not null
            && ReadingCursor.TryDecode(
                query.After,
                out DateTimeOffset at,
                out string id
            )
        )
        {
            afterAt = at;
            afterId = id;
        }

        IReadOnlyList<StoredReadingDocument> found =
            await _documents.QueryAsync(
                new ReadingDocQuery(query.VesselId, ReadingQueryKind.Readings)
                {
                    SeriesId = query.SeriesId,
                    From = query.From,
                    To = query.To,
                    AfterAt = afterAt,
                    AfterId = afterId,
                    Limit = limit + 1,
                },
                cancellationToken
            );
        List<Reading> items =
        [
            .. found
                .Take(limit)
                .Select(stored =>
                    ReadingDocumentMapping.ToReading(stored.Body)
                ),
        ];
        return new ReadingPage(
            items,
            found.Count > limit
                ? ReadingCursor.Encode(items[^1].At, items[^1].Id)
                : null
        );
    }

    // Hour documents newest first, opened into points: the hours that may hold
    // a point before the cursor (or inside the range), at most one document
    // for each point wanted.
    private async Task<ReadingPage> ListPointsAsync(
        ReadingsQuery query,
        int limit,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset? before = null;
        if (
            query.After is not null
            && ReadingCursor.TryDecode(
                query.After,
                out DateTimeOffset cursorAt,
                out _
            )
        )
        {
            before = cursorAt;
        }

        DateTimeOffset? to = before ?? query.To;
        if (before is not null && query.To is { } cap && cap < before)
        {
            to = cap;
        }

        IReadOnlyList<StoredReadingDocument> hours =
            await _documents.QueryAsync(
                new ReadingDocQuery(query.VesselId, ReadingQueryKind.Readings)
                {
                    SeriesId = query.SeriesId,
                    From = query.From?.AddHours(-1),
                    To = to,
                    Limit = limit + 1,
                },
                cancellationToken
            );
        List<Reading> points =
        [
            .. hours
                .SelectMany(hour => ReadingDocumentMapping.PointsOf(hour.Body))
                .Where(point =>
                    (query.From is null || point.At >= query.From)
                    && (query.To is null || point.At <= query.To)
                    && (before is null || point.At < before)
                )
                .OrderByDescending(point => point.At)
                .Take(limit + 1),
        ];
        List<Reading> items = [.. points.Take(limit)];
        return new ReadingPage(
            items,
            points.Count > limit
                ? ReadingCursor.Encode(items[^1].At, items[^1].Id)
                : null
        );
    }

    public async Task<Result> DeleteSeriesAsync(
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    )
    {
        if (
            await _documents.ReadAsync(
                vesselId,
                ReadingIds.ForSeries(seriesId),
                cancellationToken
            )
            is null
        )
        {
            return Error.NotFound("The series was not found.");
        }

        while (true)
        {
            IReadOnlyList<StoredReadingDocument> ids =
                await _documents.QueryAsync(
                    new ReadingDocQuery(vesselId, ReadingQueryKind.ReadingIds)
                    {
                        SeriesId = seriesId,
                        Limit = IReadingDocuments.MaxBatch,
                    },
                    cancellationToken
                );
            if (ids.Count == 0)
            {
                break;
            }

            await _documents.DeleteBatchAsync(
                vesselId,
                [
                    .. ids.Select(stored =>
                        stored.Body[
                            ReadingDocumentMapping.IdProperty
                        ]!.GetValue<string>()
                    ),
                ],
                cancellationToken
            );
        }

        // The series last: until then it can be asked again.
        await _documents.DeleteAsync(
            vesselId,
            ReadingIds.ForSeries(seriesId),
            cancellationToken
        );
        return Result.Success();
    }

    public async Task<ReadingsMeta> GetMetaAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        await _documents.ReadAsync(
            vesselId,
            ReadingDocumentMapping.MetaId,
            cancellationToken
        )
            is { } stored
            ? ReadingDocumentMapping.ToMeta(stored.Body)
            : ReadingsMeta.Empty(vesselId);

    public async Task<Result<ReadingsMeta>> UpdateMetaAsync(
        string vesselId,
        Func<ReadingsMeta, ReadingsMeta> change,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(change);

        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            StoredReadingDocument? stored = await _documents.ReadAsync(
                vesselId,
                ReadingDocumentMapping.MetaId,
                cancellationToken
            );
            ReadingsMeta current = stored is null
                ? ReadingsMeta.Empty(vesselId)
                : ReadingDocumentMapping.ToMeta(stored.Body);
            ReadingsMeta changed = change(current);
            if (changed == current)
            {
                return current;
            }

            JsonObject document = ReadingDocumentMapping.ToDocument(changed);
            ReadingWriteStatus status = stored is null
                ? await _documents.CreateAsync(
                    vesselId,
                    document,
                    cancellationToken
                )
                : await _documents.ReplaceAsync(
                    vesselId,
                    document,
                    stored.Version,
                    cancellationToken
                );
            if (status == ReadingWriteStatus.Ok)
            {
                return changed;
            }
        }

        return Error.Busy("The readings list was changed at the same time.");
    }
}
