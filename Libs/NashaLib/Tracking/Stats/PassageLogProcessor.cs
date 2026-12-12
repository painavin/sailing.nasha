/*
 * Module Name
 *
 *      PassageLogProcessor.cs
 *
 * Abstract
 *
 *      Reads every stored GPS fix of a vessel, runs the leg and stay splitter and stores the Legs and Stays (D0, D1). A dry run
 *      unless asked to apply; an apply writes one audit entry (X4) of field names. Safe to run twice: the same GPS fixes and
 *      the same splitter version change nothing. Segments of another splitter version are removed only with Rebuild. The Owner's
 *      public flag of a Leg or Stay (S5) and the Owner's Stay kind (open item #75) survive a run and a rebuild by id (StayChoices); a hidden Leg whose id is gone becomes visible by default,
 *      so an apply that would do that needs ConfirmHiddenLoss.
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

    // S5: a rebuild that leaves hidden passages without a Leg of the same id is refused unless this is set (an overlapping new Leg is hidden anyway).
    public bool ConfirmHiddenLoss { get; init; }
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

    // S5: hidden Legs the run keeps hidden (same id after it), and hidden Legs whose id is gone, which are visible by default again.
    public int HiddenKept { get; init; }

    public int HiddenLost { get; init; }

    // S5: Legs the run hides because their time range overlaps a Leg that was hidden before it (a split, a shifted start or a merge).
    public int HiddenByOverlap { get; init; }

    // Open item #75: the same three for the Stay's own flag and for a kind the Owner set (an unreadable stored kind counts as lost).
    public int HiddenStaysKept { get; init; }

    public int HiddenStaysLost { get; init; }

    public int HiddenStaysByOverlap { get; init; }

    public int StayKindsKept { get; init; }

    public int StayKindsLost { get; init; }

    public int StayKindsByOverlap { get; init; }

    public OwnerChoiceLoss Loss => new(HiddenLost, HiddenStaysLost, StayKindsLost);
}

// What a rebuild would drop of the Owner's choices: hidden Legs, hidden Stays and Stay kinds whose id is gone. Counts only.
public sealed record OwnerChoiceLoss(int Passages, int Stays, int Kinds)
{
    public int Total => Passages + Stays + Kinds;
}

public sealed class PassageLogProcessor(
    IGpsFixStore gpsFixStore,
    ISegmentStore segmentStore,
    ILegStaySplitter splitter,
    IAuditLog auditLog,
    SplitRulesSource rulesSource,
    ISettingsReader settings,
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

        // The rules come from the stored settings: load them first, or a host or CLI run that has not read them splits on defaults.
        await settings.GetAsync(cancellationToken);
        SplitRules rules = rulesSource.Current;
        string version = rules.SplitterVersion;
        LegStaySplit split = splitter.Split(vesselId, gpsFixes.Value, rules);
        HashSet<string> newIds = split.Segments.Select(segment => segment.Id).ToHashSet(StringComparer.Ordinal);
        DateTimeOffset now = Trim(timeProvider.GetUtcNow());
        string recordId = $"{Segment.DocumentType}s:{vesselId}";

        IReadOnlyList<Segment> toWrite = split.Segments;
        List<string> removeIds = [];
        int storedCount;
        int kept = 0;
        int hiddenKept;
        int hiddenLost;
        Dictionary<string, Segment> existingById = [];
        List<(DateTimeOffset Start, DateTimeOffset End)> hiddenSpans = [];
        StayChoices stayChoices = StayChoices.None;
        if (request.Rebuild)
        {
            // S5: the ids and flags are read first and tolerantly (an old-shape document still lists), because the purge below removes every segment.
            Result<IReadOnlyList<StoredLegVisibility>> flags = await segmentStore.ListVisibilityAsync(vesselId, cancellationToken);
            if (flags.IsFailure)
            {
                return flags.Error;
            }

            // Open item #75: the Stay's own flag and kind are carried by StayChoices; the Leg arithmetic below is only about Legs.
            stayChoices = StayChoices.FromRebuild(flags.Value, newIds);
            List<StoredLegVisibility> legFlags = flags.Value.Where(item => Segment.KindOfId(item.Id) != SegmentKind.Stay).ToList();
            HashSet<string> hiddenIds = legFlags.Where(item => !item.PublicVisible).Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            hiddenKept = hiddenIds.Count(newIds.Contains);
            hiddenLost = hiddenIds.Count - hiddenKept;
            OwnerChoiceLoss loss = new(hiddenLost, stayChoices.HiddenLost, stayChoices.KindsLost);
            if (request.Apply && loss.Total > 0 && !request.ConfirmHiddenLoss)
            {
                return Error.Validation("confirm", LossMessage(loss));
            }

            toWrite = [.. split.Segments.Select(segment => hiddenIds.Contains(segment.Id) ? segment with { PublicVisible = false } : segment)];
            hiddenSpans = [.. legFlags.Where(item => !item.PublicVisible && item.Start is not null && item.End is not null).Select(item => (item.Start!.Value, item.End!.Value))];
            storedCount = flags.Value.Count;
        }
        else
        {
            Result<IReadOnlyList<Segment>> stored = await segmentStore.ListAsync(vesselId, new SegmentRange(), cancellationToken);
            if (stored.IsFailure)
            {
                return stored.Error;
            }

            existingById = stored.Value.ToDictionary(segment => segment.Id, StringComparer.Ordinal);
            List<Segment> stale = stored.Value.Where(segment => !newIds.Contains(segment.Id)).ToList();

            // Same version but not produced now: the GPS fixes changed, so the derived segment goes. Another version goes only on a rebuild.
            kept = stale.Count(segment => segment.SplitterVersion != version);
            List<Segment> toRemove = stale.Where(segment => segment.SplitterVersion == version).ToList();
            removeIds = [.. toRemove.Select(segment => segment.Id)];
            storedCount = toRemove.Count;
            hiddenSpans = [.. stored.Value.Where(segment => segment.Kind == SegmentKind.Leg && !segment.PublicVisible).Select(segment => (segment.Start, segment.End))];
            hiddenKept = stored.Value.Count(segment => segment.Kind == SegmentKind.Leg && !segment.PublicVisible && newIds.Contains(segment.Id));
            hiddenLost = toRemove.Count(segment => segment.Kind == SegmentKind.Leg && !segment.PublicVisible);
            stayChoices = StayChoices.FromStored(stored.Value, newIds, version);
            if (kept > 0 && request.Apply)
            {
                return Error.Conflict($"{kept} segment(s) of another splitter version are stored; run again with --rebuild to replace them.");
            }
        }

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
            storedCount = purgedCount;
        }

        // S5: a Leg that overlaps a Leg hidden before this run is hidden too (hidden wins), so a split, a shifted start or a merge never publishes it.
        List<string> forceHidden = [];
        int byOverlap = 0;
        toWrite = [.. toWrite.Select(segment =>
        {
            if (segment.Kind != SegmentKind.Leg || !hiddenSpans.Any(span => segment.Start < span.End && span.Start < segment.End))
            {
                return segment;
            }

            if (existingById.TryGetValue(segment.Id, out Segment? current) ? current.PublicVisible : segment.PublicVisible)
            {
                byOverlap++;
                if (existingById.ContainsKey(segment.Id))
                {
                    forceHidden.Add(segment.Id);
                }
            }

            return segment with { PublicVisible = false };
        })];
        // Open item #75: the Stays take the Owner's flag and kind by id, then by overlap, on their own spans; a hidden Leg never hides a Stay.
        StayChoiceOutcome stayOutcome = stayChoices.Apply(toWrite, existingById);
        toWrite = stayOutcome.Segments;
        SegmentWriteCounts plan = Plan(toWrite, existingById);
        SegmentsRun run = new(split, version, plan, storedCount, kept, request.Apply)
        {
            RecordId = recordId,
            Longest = split.Segments.Count == 0 ? TimeSpan.Zero : split.Segments.Max(segment => segment.End - segment.Start),
            Shortest = split.Segments.Count == 0 ? TimeSpan.Zero : split.Segments.Min(segment => segment.End - segment.Start),
            HiddenKept = hiddenKept,
            HiddenLost = hiddenLost,
            HiddenByOverlap = byOverlap,
            HiddenStaysKept = stayChoices.HiddenKept,
            HiddenStaysLost = stayChoices.HiddenLost,
            HiddenStaysByOverlap = stayOutcome.HiddenByOverlap,
            StayKindsKept = stayChoices.KindsKept,
            StayKindsLost = stayChoices.KindsLost,
            StayKindsByOverlap = stayOutcome.KindsByOverlap,
        };
        if (!request.Apply)
        {
            return run;
        }

        // Write first, then remove: a crash between leaves extra segments for the next run to clear, never a hole.
        Result<SegmentWriteCounts> written = await segmentStore.UpsertAsync(vesselId, toWrite, cancellationToken);
        if (written.IsFailure)
        {
            return written.Error;
        }

        foreach (string id in forceHidden)
        {
            // The upsert keeps a stored flag, so a stored Leg that must become hidden is set on its own.
            Result<bool> hidden = await segmentStore.SetPublicVisibleAsync(vesselId, id, false, cancellationToken);
            if (hidden.IsFailure)
            {
                return hidden.Error;
            }
        }

        foreach (string id in stayOutcome.ForceHidden)
        {
            Result<bool> hiddenStay = await segmentStore.SetPublicVisibleAsync(vesselId, id, false, cancellationToken);
            if (hiddenStay.IsFailure)
            {
                return hiddenStay.Error;
            }
        }

        Result<int> removed = await segmentStore.DeleteAsync(vesselId, removeIds, cancellationToken);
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

        if (byOverlap > 0 || stayOutcome.HiddenByOverlap > 0)
        {
            changed.Add("hidden");
        }

        if (stayOutcome.KindsByOverlap > 0)
        {
            changed.Add("stayKind");
        }

        if (removed.Value + purgedCount > 0)
        {
            changed.Add("removed");
        }

        await auditLog.AppendAsync(
            new AuditEntry(now, Actor, vesselId, AuditActions.TrackingSegmentsCompute, Segment.DocumentType, recordId, changed),
            cancellationToken);
        return run with { Written = written.Value, Removed = removed.Value + purgedCount };
    }

    public static string HiddenLossMessage(int lost) => string.Create(
        CultureInfo.InvariantCulture,
        $"{lost} hidden {(lost == 1 ? "passage has" : "passages have")} no matching leg after this rebuild (no leg starts at the same time). A leg over the same time is hidden in its place; check the passages afterwards and hide again any that you want hidden. Confirm to rebuild anyway.");

    // The Leg-only text is kept as it was; Stays and kinds add their own sentence.
    public static string LossMessage(OwnerChoiceLoss loss)
    {
        ArgumentNullException.ThrowIfNull(loss);

        List<string> parts = [];
        if (loss.Passages > 0)
        {
            parts.Add(HiddenLossMessage(loss.Passages));
        }

        if (loss.Stays > 0 || loss.Kinds > 0)
        {
            List<string> what = [];
            if (loss.Stays > 0)
            {
                what.Add(string.Create(CultureInfo.InvariantCulture, $"{loss.Stays} hidden {(loss.Stays == 1 ? "stay" : "stays")}"));
            }

            if (loss.Kinds > 0)
            {
                what.Add(string.Create(CultureInfo.InvariantCulture, $"{loss.Kinds} stay {(loss.Kinds == 1 ? "kind" : "kinds")} you set"));
            }

            parts.Add($"{string.Join(" and ", what)} would be lost: no stay after this rebuild starts at the same time. A stay over the same time takes its place; check the stays afterwards and set again any that you want. Confirm to rebuild anyway.");
        }

        return string.Join(' ', parts);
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
            else if (stored == SegmentChecks.KeepOwnerChoices(segment, stored))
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
