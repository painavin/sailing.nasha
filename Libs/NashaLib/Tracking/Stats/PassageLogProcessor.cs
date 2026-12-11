/*
 * Module Name
 *
 *      PassageLogProcessor.cs
 *
 * Abstract
 *
 *      Reads every stored GPS fix of a vessel, runs the leg and stay splitter and stores the Legs and Stays (D0, D1). A dry run
 *      unless asked to apply; an apply writes one audit entry (X4) of field names. Safe to run twice: the same GPS fixes and
 *      the same splitter version change nothing. Segments of another splitter version are removed only with Rebuild.
 *      Output and audit carry counts, never a position. The CLI verb and, later, a timer call this.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using NashaLib.Common;
using NashaLib.Settings;


namespace NashaLib.Tracking;

public sealed class SegmentRunRequest(string vesselId)
{
    public string VesselId { get; } = vesselId ?? throw new ArgumentNullException(nameof(vesselId));

    public bool Apply { get; init; }

    // Remove segments of other splitter versions first.
    public bool Rebuild { get; init; }
}

// Created, Updated and Unchanged are what the store did (apply) or would do (dry run); Removed is stale segments deleted or to delete.
public sealed record SegmentsRun(
    LegStaySplit Split,
    string SplitterVersion,
    SegmentWriteCounts Written,
    int Removed,
    int OtherVersionKept,
    bool Applied)
{
    public string RecordId { get; init; } = string.Empty;

    public TimeSpan Longest { get; init; }

    public TimeSpan Shortest { get; init; }
}

public sealed class PassageLogProcessor(
    IGpsFixStore gpsFixStore,
    ISegmentStore segmentStore,
    ILegStaySplitter splitter,
    IAuditLog auditLog,
    SplitRulesSource rulesSource,
    TimeProvider timeProvider)
{
    public const string Actor = "segments";

    // Reads go in windows so one query never has to hold years of GPS fixes.
    [FixedLimit(FixedLimitArea.Processing, "The span of GPS fixes read in one query when the segments are built")]
    public static readonly TimeSpan ReadWindow = TimeSpan.FromDays(31);

    public async Task<Result<SegmentsRun>> RunAsync(SegmentRunRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string vesselId = request.VesselId;
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        Result<IReadOnlyList<GpsFix>> gpsFixes = await ReadAllGpsFixesAsync(vesselId, cancellationToken);
        if (gpsFixes.IsFailure)
        {
            return gpsFixes.Error;
        }

        SplitRules rules = rulesSource.Current;
        string version = rules.SplitterVersion;
        LegStaySplit split = splitter.Split(vesselId, gpsFixes.Value, rules);
        // A rebuild replaces every segment, so the old ones go first without being read: one in an old stored shape could not be read.
        int purgedCount = 0;
        if (request.Rebuild && request.Apply)
        {
            Result<int> purged = await segmentStore.DeleteAllAsync(vesselId, cancellationToken);
            if (purged.IsFailure)
            {
                return purged.Error;
            }

            purgedCount = purged.Value;
        }

        Result<IReadOnlyList<Segment>> stored = await segmentStore.ListAsync(vesselId, new SegmentRange(), cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        HashSet<string> newIds = split.Segments.Select(segment => segment.Id).ToHashSet(StringComparer.Ordinal);
        Dictionary<string, Segment> existingById = stored.Value.ToDictionary(segment => segment.Id, StringComparer.Ordinal);
        List<Segment> stale = stored.Value.Where(segment => !newIds.Contains(segment.Id)).ToList();

        // Same version but not produced now: the GPS fixes changed, so the derived segment goes. Another version goes only on a rebuild.
        List<Segment> otherVersionStale = stale.Where(segment => segment.SplitterVersion != version).ToList();
        List<Segment> toRemove = request.Rebuild ? stale : stale.Where(segment => segment.SplitterVersion == version).ToList();
        int kept = request.Rebuild ? 0 : otherVersionStale.Count;
        DateTimeOffset now = Trim(timeProvider.GetUtcNow());
        string recordId = $"{Segment.DocumentType}s:{vesselId}";
        if (kept > 0 && request.Apply)
        {
            return Error.Conflict($"{kept} segment(s) of another splitter version are stored; run again with --rebuild to replace them.");
        }

        SegmentWriteCounts plan = Plan(split.Segments, existingById);
        SegmentsRun run = new(split, version, plan, toRemove.Count + purgedCount, kept, request.Apply)
        {
            RecordId = recordId,
            Longest = split.Segments.Count == 0 ? TimeSpan.Zero : split.Segments.Max(segment => segment.End - segment.Start),
            Shortest = split.Segments.Count == 0 ? TimeSpan.Zero : split.Segments.Min(segment => segment.End - segment.Start),
        };
        if (!request.Apply)
        {
            return run;
        }

        // Write first, then remove: a crash between leaves extra segments for the next run to clear, never a hole.
        Result<SegmentWriteCounts> written = await segmentStore.UpsertAsync(vesselId, split.Segments, cancellationToken);
        if (written.IsFailure)
        {
            return written.Error;
        }

        Result<int> removed = await segmentStore.DeleteAsync(vesselId, [.. toRemove.Select(segment => segment.Id)], cancellationToken);
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        // X4: field names only. A failed append throws, so the caller never sees a quiet success.
        List<string> changed = new();
        if (written.Value.Created > 0)
        {
            changed.Add("created");
        }

        if (written.Value.Updated > 0)
        {
            changed.Add("updated");
        }

        if (removed.Value > 0)
        {
            changed.Add("removed");
        }

        await auditLog.AppendAsync(
            new AuditEntry(now, Actor, vesselId, AuditActions.TrackingSegmentsCompute, Segment.DocumentType, recordId, changed),
            cancellationToken);
        return run with { Written = written.Value, Removed = removed.Value };
    }

    // The day counts say where the GPS fixes are, so no start date has to be guessed.
    private async Task<Result<IReadOnlyList<GpsFix>>> ReadAllGpsFixesAsync(string vesselId, CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<GpsFixCount>> counts = await gpsFixStore.CountAsync(vesselId, null, cancellationToken);
        if (counts.IsFailure)
        {
            return counts.Error;
        }

        if (counts.Value.Count == 0)
        {
            return Result.Success<IReadOnlyList<GpsFix>>([]);
        }

        List<string> days = counts.Value.Select(count => count.Day).OrderBy(day => day, StringComparer.Ordinal).ToList();
        DateTimeOffset first = ParseDay(days[0]);
        DateTimeOffset readEnd = ParseDay(days[^1]).AddDays(1);
        List<GpsFix> all = new();
        for (DateTimeOffset windowStart = first; windowStart < readEnd; windowStart += ReadWindow)
        {
            DateTimeOffset windowEnd = windowStart + ReadWindow < readEnd ? windowStart + ReadWindow : readEnd;
            Result<IReadOnlyList<GpsFix>> read = await gpsFixStore.ReadAsync(new GpsFixRangeQuery(vesselId, windowStart, windowEnd), cancellationToken);
            if (read.IsFailure)
            {
                return read.Error;
            }

            all.AddRange(read.Value);
        }

        return all;
    }

    private static SegmentWriteCounts Plan(IReadOnlyList<Segment> segments, Dictionary<string, Segment> existing)
    {
        int created = 0, updated = 0, unchanged = 0;
        foreach (Segment? segment in segments.Select(SegmentChecks.ToStoredPrecision))
        {
            if (!existing.TryGetValue(segment.Id, out Segment? stored))
            {
                created++;
            }
            else if (stored == segment)
            {
                unchanged++;
            }
            else
            {
                updated++;
            }
        }

        return new SegmentWriteCounts(created, updated, unchanged);
    }

    private static DateTimeOffset ParseDay(string day) =>
        DateTimeOffset.Parse(day, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private static DateTimeOffset Trim(DateTimeOffset value) => StoredInstant.FromEpochMilliseconds(StoredInstant.ToEpochMilliseconds(value));
}
