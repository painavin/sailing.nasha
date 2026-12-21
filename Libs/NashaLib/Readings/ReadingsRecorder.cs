/*
 * Module Name
 *
 *      ReadingsRecorder.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 6
 *
 * Abstract
 *
 *      Applies ReadingsWriter's decision to the store: the history document
 *      first (idempotent by id), then the series' latest, re-decided on the
 *      freshest series if another write landed in between. Every source
 *      (manual route, boat feed, a poller) calls this one function.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaLib.Readings;

// Series is the series after the write; Decision is what was decided on the
// series as first read.
public sealed record RecordOutcome(
    ReadingSeries Series,
    WriteDecision Decision
);

public sealed class ReadingsRecorder(
    IReadingsStore store,
    ReadingsWriter writer,
    IOptionsMonitor<ReadingsOptions> options
)
{
    public async Task<Result<RecordOutcome>> AddAsync(
        string vesselId,
        string seriesId,
        ReadingInput input,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(input);

        ReadingSeries? series = await store.GetSeriesAsync(
            vesselId,
            seriesId,
            cancellationToken
        );
        if (series is null)
        {
            return Error.NotFound("The series was not found.");
        }

        Result<WriteDecision> decided = writer.Decide(series, input);
        if (decided.IsFailure)
        {
            return decided.Error;
        }

        WriteDecision decision = decided.Value;
        if (decision.IsNoOp)
        {
            return new RecordOutcome(series, decision);
        }

        // A repeat finds the document there already and writes nothing; the
        // latest still moves only if the reading is newer, so it is safe.
        if (decision.WriteHistory)
        {
            int ttl = options.CurrentValue.RetainSeconds;
            if (decision.Reading.IsPoint)
            {
                await store.AddPointAsync(
                    decision.Reading,
                    ttl,
                    cancellationToken
                );
            }
            else
            {
                await store.AddReadingAsync(
                    decision.Reading,
                    ttl,
                    cancellationToken
                );
            }
        }

        Result<ReadingSeries> updated = await store.UpdateSeriesAsync(
            vesselId,
            seriesId,
            current =>
            {
                Result<WriteDecision> again = writer.Decide(current, input);
                return again.IsFailure
                    ? again.Error
                    : ReadingsWriter.Apply(current, again.Value);
            },
            cancellationToken
        );
        return updated.IsFailure
            ? updated.Error
            : new RecordOutcome(updated.Value, decision);
    }

    // The latest's value replaced, and its history document with it when it
    // is still there.
    public async Task<Result<ReadingSeries>> CorrectAsync(
        string vesselId,
        string seriesId,
        double value,
        bool isOwner,
        CancellationToken cancellationToken
    )
    {
        Result<ReadingSeries> corrected = await store.UpdateSeriesAsync(
            vesselId,
            seriesId,
            current => ReadingsWriter.Correct(current, value, isOwner),
            cancellationToken
        );
        if (corrected.IsFailure)
        {
            return corrected;
        }

        LatestReading latest = corrected.Value.Latest!;
        await store.ReplaceReadingValueAsync(
            vesselId,
            corrected.Value.Kind == SeriesKind.Gauge
                ? ReadingIds.ForPoint(seriesId, latest.At)
                : ReadingIds.For(seriesId, latest.At, latest.Source),
            latest.Value,
            cancellationToken
        );
        return corrected;
    }
}
