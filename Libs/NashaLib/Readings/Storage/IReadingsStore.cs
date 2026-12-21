/*
 * Module Name
 *
 *      IReadingsStore.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 3
 *      docs/architecture/readings/readings.md section 12
 *
 * Abstract
 *
 *      Storage for series, readings and the meta document, per vessel, and
 *      the two small interfaces other areas use: IReadingsReader (the latest
 *      of a series) and IReadingsUsage (is a series followed by anything).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Readings;

// Newest first. After is the opaque NextCursor of the page before.
public sealed record ReadingsQuery(string VesselId, string SeriesId)
{
    public DateTimeOffset? From { get; init; }

    public DateTimeOffset? To { get; init; }

    public string? After { get; init; }

    public int Limit { get; init; } = ReadingLimits.MaxHistoryItems;

    // A gauge: the answer is its one-minute points, read out of the hour
    // documents.
    public bool Points { get; init; }
}

public sealed record ReadingPage(
    IReadOnlyList<Reading> Items,
    string? NextCursor
);

public interface IReadingsStore
{
    Task<IReadOnlyList<ReadingSeries>> ListSeriesAsync(
        string vesselId,
        CancellationToken cancellationToken
    );

    Task<ReadingSeries?> GetSeriesAsync(
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    );

    // Conflict if the id exists.
    Task<Result<ReadingSeries>> CreateSeriesAsync(
        ReadingSeries series,
        CancellationToken cancellationToken
    );

    // Reads the series, applies `change` and writes it conditionally; if
    // another write landed in between, reads and applies again (at most
    // three times, then Busy). A failure from `change` is returned and
    // nothing is written; the same series back writes nothing. NotFound if
    // gone.
    Task<Result<ReadingSeries>> UpdateSeriesAsync(
        string vesselId,
        string seriesId,
        Func<ReadingSeries, Result<ReadingSeries>> change,
        CancellationToken cancellationToken
    );

    // True if the history document was written, false if one with the same
    // id was there already. It expires `ttlSeconds` after this write.
    Task<bool> AddReadingAsync(
        Reading reading,
        int ttlSeconds,
        CancellationToken cancellationToken
    );

    // A gauge's one-minute point goes into its hour document (made at the
    // first point, expiring `ttlSeconds` after it). False if the same point
    // was there already, so a repeat writes nothing.
    Task<bool> AddPointAsync(
        Reading point,
        int ttlSeconds,
        CancellationToken cancellationToken
    );

    // Replaces the value of a stored reading; false if it is not there (it
    // was thinned away or expired).
    Task<bool> ReplaceReadingValueAsync(
        string vesselId,
        string readingId,
        double value,
        CancellationToken cancellationToken
    );

    Task<ReadingPage> ListReadingsAsync(
        ReadingsQuery query,
        CancellationToken cancellationToken
    );

    // Every reading of the series, then the series itself. NotFound if the
    // series is gone. A call cut short leaves readings that nothing can
    // reach and that expire by their own time-to-live.
    Task<Result> DeleteSeriesAsync(
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    );

    Task<ReadingsMeta> GetMetaAsync(
        string vesselId,
        CancellationToken cancellationToken
    );

    // Same retry rule as UpdateSeriesAsync.
    Task<Result<ReadingsMeta>> UpdateMetaAsync(
        string vesselId,
        Func<ReadingsMeta, ReadingsMeta> change,
        CancellationToken cancellationToken
    );
}

// A series as the logbook sees it: enough to offer, check and read a meter.
public sealed record SeriesSummary(
    string Id,
    string Name,
    string Unit,
    SeriesKind Kind,
    SeriesAudience Audience,
    LatestReading? Latest
);

// What the logbook and the stats page may ask of Readings.
public interface IReadingsReader
{
    Task<IReadOnlyList<SeriesSummary>> ListSeriesAsync(
        string vesselId,
        CancellationToken cancellationToken
    );

    Task<LatestReading?> GetLatestAsync(
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    );
}

// What Readings asks of the logbook before a series is deleted: how many
// maintenance jobs follow it. Nothing is stored for this.
public interface IReadingsUsage
{
    Task<int> CountUsersAsync(
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    );
}

// The answer when nothing follows a series; the logbook replaces it.
public sealed class NotUsedReadingsUsage : IReadingsUsage
{
    public Task<int> CountUsersAsync(
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    ) => Task.FromResult(0);
}

public sealed class ReadingsReader(IReadingsStore store) : IReadingsReader
{
    public async Task<IReadOnlyList<SeriesSummary>> ListSeriesAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        [
            .. (
                await store.ListSeriesAsync(vesselId, cancellationToken)
            ).Select(series => new SeriesSummary(
                series.Id,
                series.Name,
                series.Unit,
                series.Kind,
                series.Audience,
                series.Latest
            )),
        ];

    public async Task<LatestReading?> GetLatestAsync(
        string vesselId,
        string seriesId,
        CancellationToken cancellationToken
    ) =>
        (
            await store.GetSeriesAsync(vesselId, seriesId, cancellationToken)
        )?.Latest;
}
