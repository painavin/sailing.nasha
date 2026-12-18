/*
 * Module Name
 *
 *      SplitterReplay.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      Local development only: runs the real LegStaySplitter on a window of the
 *      local database's GPS fixes, once with a trace (the full run) and on the
 *      first K accepted GPS fixes (a prefix: what a live run would have shown
 *      when the data ended there, known limits included). Results are cached
 *      for a few minutes. Reads only; saves nothing. gps-fix-processing section
 *      5.3.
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
using Microsoft.Extensions.Caching.Memory;
using NashaLib.Common;
using NashaLib.Tracking;

namespace NashaWeb.Local;

internal sealed record WindowData(
    string Key,
    string VesselId,
    DateTimeOffset From,
    DateTimeOffset To,
    string? SegmentId,
    IReadOnlyList<GpsFix> Raw,
    IReadOnlyList<StoredSegment> Stored
);

internal sealed record StoredSegment(
    string Id,
    SegmentKind Kind,
    DateTimeOffset Start,
    DateTimeOffset End,
    int GpsFixes,
    bool Open
);

internal sealed record GpsFixSummary(
    int Count,
    DateTimeOffset? First,
    DateTimeOffset? Last
);

// Reads through the app's own stores (IGpsFixStore, ISegmentStore); it calls no
// write method.
internal sealed class SplitterWindows(
    IGpsFixStore gpsFixStore,
    ISegmentStore segmentStore,
    IMemoryCache cache
)
{
    // A window larger than this is refused before it is read, so one request
    // cannot hold the machine.
    public const int MaxWindowGpsFixes = 12_000;

    public static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(10);

    // The count, and the first and last GPS fix times (exact: the first and
    // last days are read).
    public async Task<Result<GpsFixSummary>> SummaryAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlyList<GpsFixCount>> counts =
            await gpsFixStore.CountAsync(vesselId, null, cancellationToken);
        if (counts.IsFailure)
        {
            return counts.Error;
        }

        if (counts.Value.Count == 0)
        {
            return new GpsFixSummary(0, null, null);
        }

        string firstDay = counts.Value.Min(item => item.Day)!;
        string lastDay = counts.Value.Max(item => item.Day)!;
        Result<IReadOnlyList<GpsFix>> first = await ReadDayAsync(
            vesselId,
            firstDay,
            cancellationToken
        );
        Result<IReadOnlyList<GpsFix>> last = await ReadDayAsync(
            vesselId,
            lastDay,
            cancellationToken
        );
        if (first.IsFailure || last.IsFailure)
        {
            return first.IsFailure ? first.Error : last.Error!;
        }

        return new GpsFixSummary(
            counts.Value.Sum(item => item.Count),
            first.Value.Count > 0 ? first.Value[0].Time : null,
            last.Value.Count > 0 ? last.Value[^1].Time : null
        );
    }

    public async Task<Result<IReadOnlyList<StoredSegment>>> ListStoredAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlyList<Segment>> listed = await segmentStore.ListAsync(
            vesselId,
            new SegmentRange(),
            cancellationToken
        );
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        return Result.Success<IReadOnlyList<StoredSegment>>([
            .. listed.Value.Select(segment => new StoredSegment(
                segment.Id,
                segment.Kind,
                segment.Start,
                segment.End,
                segment.GpsFixes,
                segment.Open
            )),
        ]);
    }

    public async Task<Result<WindowData>> GetAsync(
        WindowSpec spec,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(spec);

        if (
            cache.TryGetValue(spec.WindowKey, out WindowData? cached)
            && cached is not null
        )
        {
            return cached;
        }

        Result<IReadOnlyList<StoredSegment>> stored = await ListStoredAsync(
            spec.VesselId,
            cancellationToken
        );
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        Result<(DateTimeOffset From, DateTimeOffset To)> span = SpanOf(
            spec,
            stored.Value
        );
        if (span.IsFailure)
        {
            return span.Error;
        }

        (DateTimeOffset from, DateTimeOffset to) = span.Value;

        // The cap is checked on the per-day counts of the days the window
        // touches: an upper bound, so a window just under the cap by time may
        // be refused.
        Result<IReadOnlyList<GpsFixCount>> counts =
            await gpsFixStore.CountAsync(
                spec.VesselId,
                null,
                cancellationToken
            );
        if (counts.IsFailure)
        {
            return counts.Error;
        }

        string firstDay = GpsFix.DayOf(from);
        string lastDay = GpsFix.DayOf(to.AddMilliseconds(-1));
        int upperBound = counts
            .Value.Where(item =>
                string.CompareOrdinal(item.Day, firstDay) >= 0
                && string.CompareOrdinal(item.Day, lastDay) <= 0
            )
            .Sum(item => item.Count);
        if (upperBound > MaxWindowGpsFixes)
        {
            return Error.Validation(
                "window",
                $"That window touches days holding {upperBound} GPS fixes; the most is {MaxWindowGpsFixes}. Narrow it."
            );
        }

        Result<IReadOnlyList<GpsFix>> raw = await gpsFixStore.ReadAsync(
            new GpsFixRangeQuery(spec.VesselId, from, to),
            cancellationToken
        );
        if (raw.IsFailure)
        {
            return raw.Error;
        }

        WindowData data = new(
            spec.WindowKey,
            spec.VesselId,
            from,
            to,
            spec.SegmentId,
            raw.Value,
            stored.Value
        );
        cache.Set(spec.WindowKey, data, CacheFor);
        return data;
    }

    private Task<Result<IReadOnlyList<GpsFix>>> ReadDayAsync(
        string vesselId,
        string day,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset start = DateTimeOffset.Parse(
            day + "T00:00:00Z",
            System.Globalization.CultureInfo.InvariantCulture
        );
        return gpsFixStore.ReadAsync(
            new GpsFixRangeQuery(vesselId, start, start.AddDays(1)),
            cancellationToken
        );
    }

    private static Result<(DateTimeOffset From, DateTimeOffset To)> SpanOf(
        WindowSpec spec,
        IReadOnlyList<StoredSegment> stored
    )
    {
        if (spec.SegmentId is null)
        {
            return (spec.From!.Value, spec.To!.Value);
        }

        int segmentIdx = stored
            .ToList()
            .FindIndex(segment =>
                string.Equals(
                    segment.Id,
                    spec.SegmentId,
                    StringComparison.Ordinal
                )
            );
        if (segmentIdx < 0)
        {
            return Error.NotFound("There is no such stored segment.");
        }

        StoredSegment first = stored[Math.Max(0, segmentIdx - spec.Context)];
        StoredSegment last = stored[
            Math.Min(stored.Count - 1, segmentIdx + spec.Context)
        ];

        // The end is exclusive in the store's range, so one millisecond past
        // the last segment's end keeps its last GPS fix.
        return (first.Start, last.End.AddMilliseconds(1));
    }
}

// One window under one set of thresholds: the accepted GPS fixes and, when
// asked for, the traced full run.
internal sealed class ReplayRun(
    WindowData data,
    SplitRules rules,
    IReadOnlyList<GpsFix> accepted
)
{
    private readonly object _gate = new();

    private (LegStaySplit Split, IReadOnlyList<SplitTraceEvent> Events)? _final;

    public WindowData Data { get; } = data;

    public SplitRules Rules { get; } = rules;

    public IReadOnlyList<GpsFix> Accepted { get; } = accepted;

    public Dictionary<DateTimeOffset, int> IndexByTime { get; } =
        Index(accepted);

    public (LegStaySplit Split, IReadOnlyList<SplitTraceEvent> Events) Final(
        ILegStaySplitter splitter
    )
    {
        lock (_gate)
        {
            if (_final is null)
            {
                SplitTraceLog log = new();
                LegStaySplit split = splitter.Split(
                    new SplitRequest(Data.VesselId, Data.Raw, Rules)
                    {
                        Trace = log,
                    }
                );
                _final = (split, log.Events);
            }

            return _final.Value;
        }
    }

    private static Dictionary<DateTimeOffset, int> Index(
        IReadOnlyList<GpsFix> accepted
    )
    {
        Dictionary<DateTimeOffset, int> byTime = new(accepted.Count);
        for (int gpsFixIdx = 0; gpsFixIdx < accepted.Count; gpsFixIdx++)
        {
            byTime[accepted[gpsFixIdx].Time] = gpsFixIdx;
        }

        return byTime;
    }
}

internal sealed class SplitterReplay(
    SplitterWindows windows,
    SplitRulesSource rulesSource,
    ILegStaySplitter splitter,
    IMemoryCache cache
)
{
    // The most prefix results one call may compute; each runs the splitter on
    // up to a whole window.
    public const int MaxPrefixesPerCall = 400;

    public SplitRules BaseRules => rulesSource.Current;

    public static ThresholdsDto ThresholdsOf(
        SegmentOptions options,
        ThresholdOverrides overrides
    ) =>
        new(
            options.MovingSpeedKn,
            options.MovingMinutes,
            options.StayDiameterM,
            options.StayMinMinutes,
            options.GapHours,
            options.MinLegGpsFixes,
            overrides.Names()
        );

    public async Task<Result<ReplayRun>> RunAsync(
        WindowSpec spec,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(spec);

        string key = $"run|{spec.RunKey}";
        if (cache.TryGetValue(key, out ReplayRun? cached) && cached is not null)
        {
            return cached;
        }

        Result<WindowData> data = await windows.GetAsync(
            spec,
            cancellationToken
        );
        if (data.IsFailure)
        {
            return data.Error;
        }

        SplitRules settings = rulesSource.Current;
        Result<SegmentOptions> options = spec.Overrides.ApplyTo(
            settings.Segments
        );
        if (options.IsFailure)
        {
            return options.Error;
        }

        SplitRules rules = settings with { Segments = options.Value };
        ReplayRun run = new(
            data.Value,
            rules,
            PositionLogCleaner.Clean(data.Value.Raw, rules.Segments).Accepted
        );
        cache.Set(key, run, SplitterWindows.CacheFor);
        return run;
    }

    public async Task<Result<WindowAnswerDto>> WindowAsync(
        WindowSpec spec,
        CancellationToken cancellationToken
    )
    {
        Result<ReplayRun> found = await RunAsync(spec, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        ReplayRun run = found.Value;
        (LegStaySplit split, IReadOnlyList<SplitTraceEvent> events) = run.Final(
            splitter
        );
        List<GpsFixDto> gpsFixes = run
            .Accepted.Select(
                (gpsFix, gpsFixIdx) =>
                    new GpsFixDto(
                        gpsFixIdx,
                        gpsFix.Time,
                        gpsFix.Latitude,
                        gpsFix.Longitude,
                        gpsFix.SogMps,
                        gpsFix.Id
                    )
            )
            .ToList();
        List<SegmentDto> segments = split
            .Segments.Select(segment => ToDto(segment, run))
            .ToList();
        IReadOnlyList<StoredSegment> stored = StoredWithin(run);
        StoredDiffDto diff = DiffAgainstStored(run, stored, split.Segments);
        return new WindowAnswerDto(
            new WindowDto(
                run.Data.From,
                run.Data.To,
                run.Data.SegmentId,
                run.Data.Raw.Count
            ),
            ThresholdsOf(run.Rules.Segments, spec.Overrides),
            CountsOf(split),
            gpsFixes,
            events,
            segments,
            stored
                .Select(segment => new StoredSegmentDto(
                    segment.Id,
                    segment.Kind,
                    segment.Start,
                    segment.End,
                    segment.GpsFixes,
                    segment.Open
                ))
                .ToList(),
            diff
        );
    }

    // The splitter run on the first k accepted GPS fixes, compared with the
    // final run's segments.
    public async Task<Result<PrefixAnswerDto>> PrefixAsync(
        WindowSpec spec,
        int k,
        CancellationToken cancellationToken
    )
    {
        Result<ReplayRun> found = await RunAsync(spec, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        ReplayRun run = found.Value;
        if (k < 1 || k > run.Accepted.Count)
        {
            return Error.Validation(
                "k",
                $"k is from 1 to {run.Accepted.Count} (the window's accepted GPS fixes)."
            );
        }

        cancellationToken.ThrowIfCancellationRequested();
        return PrefixOf(run, k);
    }

    // One summary per k from `from` to `to` in steps; computed one after
    // another, and kept in the cache for the next call.
    public async Task<Result<PrefixesAnswerDto>> PrefixesAsync(
        WindowSpec spec,
        int from,
        int to,
        int step,
        CancellationToken cancellationToken
    )
    {
        Result<ReplayRun> found = await RunAsync(spec, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        ReplayRun run = found.Value;
        int last = Math.Min(to, run.Accepted.Count);
        if (from < 1 || step < 1 || last < from)
        {
            return Error.Validation(
                "k",
                $"from is at least 1, step at least 1, and to at least from (the window has {run.Accepted.Count} accepted GPS fixes)."
            );
        }

        int wanted = ((last - from) / step) + 1;
        if (wanted > MaxPrefixesPerCall)
        {
            return Error.Validation(
                "step",
                $"That asks for {wanted} prefixes; the most in one call is {MaxPrefixesPerCall}. Raise step."
            );
        }

        List<PrefixSummaryDto> summaries = [];
        for (int k = from; k <= last; k += step)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PrefixAnswerDto prefix = PrefixOf(run, k);
            summaries.Add(
                new PrefixSummaryDto(
                    k,
                    prefix.Segments.Count,
                    prefix.OpenSegment?.Kind,
                    prefix.DiffersFromFinal.Count
                )
            );
        }

        return new PrefixesAnswerDto(run.Accepted.Count, summaries);
    }

    private PrefixAnswerDto PrefixOf(ReplayRun run, int k)
    {
        string key =
            $"prefix|{run.Data.Key}|{JsonSerializer.Serialize(run.Rules)}|{k}";
        if (
            cache.TryGetValue(key, out PrefixAnswerDto? cached)
            && cached is not null
        )
        {
            return cached;
        }

        LegStaySplit split = splitter.Split(
            new SplitRequest(
                run.Data.VesselId,
                run.Accepted.Take(k).ToList(),
                run.Rules
            )
        );
        LegStaySplit final = run.Final(splitter).Split;
        List<SegmentDto> segments = split
            .Segments.Select(segment => ToDto(segment, run))
            .ToList();
        SegmentComparison differs = SegmentDiff.Compare(
            split.Segments.Select(SpanOf).ToList(),
            final.Segments.Select(SpanOf).ToList(),
            growingIsSame: true
        );
        PrefixAnswerDto answer = new(
            k,
            split.Accepted,
            CountsOf(split),
            segments,
            segments.FirstOrDefault(segment => segment.Open),
            differs.Changes,
            differs.Unchanged
        );
        cache.Set(key, answer, SplitterWindows.CacheFor);
        return answer;
    }

    private static StoredDiffDto DiffAgainstStored(
        ReplayRun run,
        IReadOnlyList<StoredSegment> stored,
        IReadOnlyList<Segment> rerun
    )
    {
        SegmentComparison comparison = SegmentDiff.Compare(
            stored.Select(SpanOf).ToList(),
            rerun.Select(SpanOf).ToList()
        );
        if (run.Accepted.Count == 0)
        {
            return new StoredDiffDto([], comparison.Unchanged);
        }

        DateTimeOffset first = run.Accepted[0].Time;
        DateTimeOffset last = run.Accepted[^1].Time;
        bool Touches(SpanRef? span) =>
            span is not null && (span.Start <= first || span.End >= last);
        return new StoredDiffDto(
            comparison
                .Changes.Select(change => new WindowChangeDto(
                    change,
                    Touches(change.Before) || Touches(change.After)
                ))
                .ToList(),
            comparison.Unchanged
        );
    }

    // Stored segments that overlap the accepted GPS fixes' span.
    private static IReadOnlyList<StoredSegment> StoredWithin(ReplayRun run)
    {
        if (run.Accepted.Count == 0)
        {
            return [];
        }

        DateTimeOffset first = run.Accepted[0].Time;
        DateTimeOffset last = run.Accepted[^1].Time;
        return run
            .Data.Stored.Where(segment =>
                segment.End >= first && segment.Start <= last
            )
            .ToList();
    }

    private static SpanRef SpanOf(Segment segment) =>
        new(segment.Id, segment.Kind, segment.Start, segment.End, segment.Open);

    private static SpanRef SpanOf(StoredSegment segment) =>
        new(segment.Id, segment.Kind, segment.Start, segment.End, segment.Open);

    private static CountsDto CountsOf(LegStaySplit split) =>
        new(
            split.GpsFixesRead,
            split.Invalid,
            split.Duplicates,
            split.Outliers,
            split.Accepted,
            split.Gaps,
            split.DroppedLegs,
            split.DroppedLegGpsFixes
        );

    private static SegmentDto ToDto(Segment segment, ReplayRun run)
    {
        int firstIdx = run.IndexByTime.GetValueOrDefault(segment.Start, -1);
        int lastIdx = run.IndexByTime.GetValueOrDefault(segment.End, -1);
        return new SegmentDto(
            segment.Id,
            segment.Kind,
            segment.Start,
            segment.End,
            firstIdx,
            lastIdx,
            segment.GpsFixes,
            segment.DistanceM,
            segment.MovingSeconds,
            segment.StoppedSeconds,
            segment.Open,
            segment.Centre,
            segment.RadiusM
        );
    }
}
