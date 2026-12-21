/*
 * Module Name
 *
 *      ReadingsFeed.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 6
 *      docs/architecture/boat/boat-checkin.md section 1
 *
 * Abstract
 *
 *      The boat's way in: a list of Signal K deltas for a vessel becomes
 *      readings. A value whose path is a series' feed goes to the one writer
 *      (scaled to the series' unit); a path in no series only has its name
 *      noted in the seen-paths list. The check-in handler calls ApplyAsync
 *      with the request's deltas and GetRecordedPathsAsync for the response.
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
using NashaLib.Common;

namespace NashaLib.Readings;

public sealed record SignalKValue(string? Path, JsonElement Value);

public sealed record SignalKUpdate(
    DateTimeOffset? Timestamp,
    IReadOnlyList<SignalKValue>? Values
);

public sealed record SignalKDelta(IReadOnlyList<SignalKUpdate>? Updates);

// Written moved a reading into the store; Thinned were dropped by the rules
// (a repeat, or inside the interval); Rejected were refused (not a number, out
// of range, a series gone).
// One finished run of an event series: the path, when it started, how long.
public sealed record FeedRun(
    string Path,
    DateTimeOffset Start,
    double LengthSeconds
);

// A gauge's one-minute summary from the boat, in the boat's own unit (the
// feed's scale and offset are applied).
public sealed record FeedPoint(
    string Path,
    DateTimeOffset At,
    double Min,
    double Avg,
    double Max
);

public sealed record FeedOutcome(
    int Written,
    int Thinned,
    int Rejected,
    int RecordedPathsVersion
);

public sealed record RecordedPaths(int Version, IReadOnlyList<string> Paths);

public sealed class ReadingsFeed(
    IReadingsStore store,
    ReadingsRecorder recorder,
    IAuditLog auditLog,
    TimeProvider clock
)
{
    // A path already in the list is written again only after this long.
    public static readonly TimeSpan SeenRefresh = TimeSpan.FromHours(1);

    private const string Boat = "boat";

    public async Task<Result<FeedOutcome>> ApplyAsync(
        string vesselId,
        IReadOnlyList<SignalKDelta> deltas,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(deltas);

        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        DateTimeOffset now = clock.GetUtcNow();
        IReadOnlyList<ReadingSeries> all = await store.ListSeriesAsync(
            vesselId,
            cancellationToken
        );
        Dictionary<string, ReadingSeries> byPath = all.Where(series =>
                series.Feed is not null
            )
            .GroupBy(series => series.Feed!.Path, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.First(),
                StringComparer.Ordinal
            );
        int written = 0;
        int thinned = 0;
        int rejected = 0;
        Dictionary<string, DateTimeOffset> unknown = new(
            StringComparer.Ordinal
        );
        foreach (
            (string path, JsonElement raw, DateTimeOffset at) in Flatten(
                deltas,
                now
            )
        )
        {
            if (!byPath.TryGetValue(path, out ReadingSeries? series))
            {
                unknown[path] = at;
                continue;
            }

            if (series.Kind == SeriesKind.Event)
            {
                // A run has a start and a length, not a plain value.
                rejected++;
                continue;
            }

            if (
                raw.ValueKind != JsonValueKind.Number
                || !raw.TryGetDouble(out double number)
            )
            {
                rejected++;
                continue;
            }

            SeriesFeed feed = series.Feed!;
            Result<RecordOutcome> recorded = await recorder.AddAsync(
                vesselId,
                series.Id,
                new ReadingInput(
                    number * feed.Scale + feed.Offset,
                    at,
                    ReadingSource.Push,
                    path
                ),
                cancellationToken
            );
            if (recorded.IsFailure)
            {
                rejected++;
                continue;
            }

            WriteDecision decision = recorded.Value.Decision;
            if (decision.IsNoOp)
            {
                thinned++;
                continue;
            }

            written++;
            if (decision.LowerThanLatest)
            {
                await AuditLowerAsync(vesselId, series.Id, now);
            }
        }

        int version = await NoteSeenAsync(
            vesselId,
            unknown,
            now,
            cancellationToken
        );
        return new FeedOutcome(written, thinned, rejected, version);
    }

    // One-minute summaries for gauge series.
    public Task<Result<FeedOutcome>> ApplyPointsAsync(
        string vesselId,
        IReadOnlyList<FeedPoint> points,
        CancellationToken cancellationToken
    ) =>
        ApplyKindAsync(
            vesselId,
            SeriesKind.Gauge,
            [
                .. points.Select(point =>
                    (
                        point.Path,
                        (Func<SeriesFeed, ReadingInput>)(
                            feed =>
                            {
                                double one =
                                    point.Min * feed.Scale + feed.Offset;
                                double two =
                                    point.Max * feed.Scale + feed.Offset;
                                return new ReadingInput(
                                    point.Avg * feed.Scale + feed.Offset,
                                    point.At,
                                    ReadingSource.Push,
                                    point.Path
                                )
                                {
                                    Min = Math.Min(one, two),
                                    Max = Math.Max(one, two),
                                };
                            }
                        )
                    )
                ),
            ],
            cancellationToken
        );

    // Finished runs for event series: the start and the length in seconds.
    public Task<Result<FeedOutcome>> ApplyRunsAsync(
        string vesselId,
        IReadOnlyList<FeedRun> runs,
        CancellationToken cancellationToken
    ) =>
        ApplyKindAsync(
            vesselId,
            SeriesKind.Event,
            [
                .. runs.Select(run =>
                    (
                        run.Path,
                        (Func<SeriesFeed, ReadingInput>)(
                            _ => new ReadingInput(
                                run.LengthSeconds,
                                run.Start,
                                ReadingSource.Push,
                                run.Path
                            )
                        )
                    )
                ),
            ],
            cancellationToken
        );

    private async Task<Result<FeedOutcome>> ApplyKindAsync(
        string vesselId,
        SeriesKind kind,
        IReadOnlyList<(
            string Path,
            Func<SeriesFeed, ReadingInput> Build
        )> items,
        CancellationToken cancellationToken
    )
    {
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        Dictionary<string, ReadingSeries> byPath = (
            await store.ListSeriesAsync(vesselId, cancellationToken)
        )
            .Where(series => series.Feed is not null && series.Kind == kind)
            .GroupBy(series => series.Feed!.Path, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.First(),
                StringComparer.Ordinal
            );
        int written = 0;
        int thinned = 0;
        int rejected = 0;
        foreach ((string path, Func<SeriesFeed, ReadingInput> build) in items)
        {
            if (!byPath.TryGetValue(path, out ReadingSeries? series))
            {
                rejected++;
                continue;
            }

            Result<RecordOutcome> recorded = await recorder.AddAsync(
                vesselId,
                series.Id,
                build(series.Feed!),
                cancellationToken
            );
            if (recorded.IsFailure)
            {
                rejected++;
            }
            else if (recorded.Value.Decision.IsNoOp)
            {
                thinned++;
            }
            else
            {
                written++;
            }
        }

        return new FeedOutcome(
            written,
            thinned,
            rejected,
            (
                await store.GetMetaAsync(vesselId, cancellationToken)
            ).RecordedPathsVersion
        );
    }

    // The list the check-in answers with: every series' feed path, and the
    // version the boat compares with.
    public async Task<RecordedPaths> GetRecordedPathsAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<ReadingSeries> all = await store.ListSeriesAsync(
            vesselId,
            cancellationToken
        );
        ReadingsMeta meta = await store.GetMetaAsync(
            vesselId,
            cancellationToken
        );
        return new RecordedPaths(
            meta.RecordedPathsVersion,
            [
                .. all.Where(series => series.Feed is not null)
                    .Select(series => series.Feed!.Path)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal),
            ]
        );
    }

    // Moves the recorded-paths version on when the set of feed paths changed.
    public Task<Result<ReadingsMeta>> RaiseVersionAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        store.UpdateMetaAsync(
            vesselId,
            meta =>
                meta with
                {
                    RecordedPathsVersion = meta.RecordedPathsVersion + 1,
                },
            cancellationToken
        );

    private static IEnumerable<(
        string Path,
        JsonElement Value,
        DateTimeOffset At
    )> Flatten(IReadOnlyList<SignalKDelta> deltas, DateTimeOffset now)
    {
        foreach (SignalKDelta delta in deltas)
        {
            foreach (SignalKUpdate update in delta.Updates ?? [])
            {
                foreach (SignalKValue value in update.Values ?? [])
                {
                    if (
                        !string.IsNullOrWhiteSpace(value.Path)
                        && value.Path.Length <= ReadingLimits.MaxPathLength
                    )
                    {
                        yield return (
                            value.Path,
                            value.Value,
                            update.Timestamp ?? now
                        );
                    }
                }
            }
        }
    }

    // One write per batch, and none when every path was seen recently.
    private async Task<int> NoteSeenAsync(
        string vesselId,
        Dictionary<string, DateTimeOffset> unknown,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        ReadingsMeta meta = await store.GetMetaAsync(
            vesselId,
            cancellationToken
        );
        if (unknown.Count == 0)
        {
            return meta.RecordedPathsVersion;
        }

        Result<ReadingsMeta> saved = await store.UpdateMetaAsync(
            vesselId,
            current => WithSeen(current, unknown.Keys, now),
            cancellationToken
        );
        return saved.IsSuccess
            ? saved.Value.RecordedPathsVersion
            : meta.RecordedPathsVersion;
    }

    internal static ReadingsMeta WithSeen(
        ReadingsMeta meta,
        IEnumerable<string> paths,
        DateTimeOffset now
    )
    {
        Dictionary<string, DateTimeOffset> seen = meta.Seen.ToDictionary(
            entry => entry.Path,
            entry => entry.At,
            StringComparer.Ordinal
        );
        bool changed = false;
        foreach (string path in paths)
        {
            if (
                !seen.TryGetValue(path, out DateTimeOffset last)
                || now - last >= SeenRefresh
            )
            {
                seen[path] = now;
                changed = true;
            }
        }

        if (!changed)
        {
            return meta;
        }

        return meta with
        {
            Seen =
            [
                .. seen.OrderByDescending(entry => entry.Value)
                    .ThenBy(entry => entry.Key, StringComparer.Ordinal)
                    .Take(ReadingLimits.MaxSeenPaths)
                    .Select(entry => new SeenPath(entry.Key, entry.Value)),
            ],
        };
    }

    private async Task AuditLowerAsync(
        string vesselId,
        string seriesId,
        DateTimeOffset now
    )
    {
        // Not the request's token: the reading is stored, so the flag must be.
        using CancellationTokenSource timeout = new(
            TimeSpan.FromSeconds(30),
            clock
        );
        await auditLog.AppendAsync(
            new AuditEntry(
                now,
                Boat,
                vesselId,
                AuditActions.ReadingFromBoatLower,
                "series",
                seriesId,
                ["value"]
            ),
            timeout.Token
        );
    }
}
