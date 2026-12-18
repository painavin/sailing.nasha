/*
 * Module Name
 *
 *      PassageLogProcessor.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/tracking/gps-fix-privacy.md section 1
 *
 * Abstract
 *
 *      Runs the leg and stay splitter and stores the Legs and Stays (D0,
 *      gps-fix-processing section 5.3). Two ways: Process positions handles
 *      what is unprocessed (any GPS fix newer than the newest segment), in
 *      chunks, restarting at the latest resolved segment (MovingSpan behind the
 *      stored data); Rebuild reads every GPS fix. The same result as a Rebuild,
 *      whichever way. A dry run unless asked to apply; an apply writes one
 *      audit entry of field names. Safe to run twice: the same GPS fixes change
 *      nothing. A rule change is applied by a Rebuild. The Owner's public flag
 *      of a Leg or Stay and the Owner's Stay kind (open item #75) survive a run
 *      and a rebuild by id (StayChoices); a hidden Leg whose id is gone becomes
 *      visible by default, so an apply that would do that needs
 *      ConfirmHiddenLoss. Output and audit carry counts, never a position. The
 *      CLI verb and, later, a timer call this.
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
    public string VesselId { get; } =
        vesselId ?? throw new ArgumentNullException(nameof(vesselId));

    public bool Apply { get; init; }

    // Remove every stored segment first and re-derive all of them (the only run
    // that re-judges a stored zone).
    public bool Rebuild { get; init; }

    // Filled in by the processor as it goes, so a caller that has to cancel it
    // can tell whether any chunk was written.
    public RunProgress? Progress { get; init; }

    // Stop between chunks once this time has passed (the run budget less the
    // stop margin); null never stops. A rebuild never stops.
    public DateTimeOffset? StopAt { get; init; }

    // How far past the newest segment one chunk reads; null takes the
    // processor's. A dry run reads the whole range in one.
    public TimeSpan? ChunkSpan { get; init; }

    // A rebuild that leaves hidden passages without a Leg of the same id is
    // refused unless this is set (an overlapping new Leg is hidden anyway).
    public bool ConfirmHiddenLoss { get; init; }

    // A hand run: who ran it and from where ("cli"). The one audit entry then
    // names that person and carries `source:cli` (and `rebuild`); null keeps
    // the processor's own actor and no marker.
    public string? Actor { get; init; }

    public string? Source { get; init; }
}

// Created, Updated and Unchanged are what the store did (apply) or would do
// (dry run); Removed is stale segments deleted or to delete.
public sealed record SegmentsRun(
    LegStaySplit Split,
    SegmentWriteCounts Written,
    int Removed,
    bool Applied
)
{
    public string RecordId { get; init; } = string.Empty;

    public TimeSpan Longest { get; init; }

    public TimeSpan Shortest { get; init; }

    // Hidden Legs the run keeps hidden (same id after it), and hidden Legs
    // whose id is gone, which are visible by default again.
    public int HiddenKept { get; init; }

    public int HiddenLost { get; init; }

    // Legs the run hides because their time range overlaps a Leg that was
    // hidden before it (a split, a shifted start or a merge).
    public int HiddenByOverlap { get; init; }

    // Open item #75: the same three for the Stay's own flag and for a kind the
    // Owner set (an unreadable stored kind counts as lost).
    public int HiddenStaysKept { get; init; }

    public int HiddenStaysLost { get; init; }

    public int HiddenStaysByOverlap { get; init; }

    public int StayKindsKept { get; init; }

    public int StayKindsLost { get; init; }

    public int StayKindsByOverlap { get; init; }

    // The same for a place name an Owner set on a Stay (a stored one is carried
    // like a kind).
    public int StayPlacesKept { get; init; }

    public int StayPlacesLost { get; init; }

    public int StayPlacesByOverlap { get; init; }

    // The run stopped at its deadline with GPS fixes still unprocessed, or
    // found nothing newer than the newest segment.
    public bool Stopped { get; init; }

    public bool NothingToProcess { get; init; }

    // There is not a single stored GPS fix to process.
    public bool NoGpsFixes { get; init; }

    // A checkpoint did not match the GPS fixes: nothing was written, and the
    // caller starts again from the segment start.
    public bool ResumeRejected { get; init; }

    public int Chunks { get; init; }

    // The newest valid GPS fix the run handled (the boat time zone is derived
    // from it); internal so a position is never serialised with a run.
    internal GpsFix? LastGpsFix { get; init; }

    public OwnerChoiceLoss Loss =>
        new(HiddenLost, HiddenStaysLost, StayKindsLost, StayPlacesLost);
}

// What a rebuild would drop of the Owner's choices: hidden Legs, hidden Stays
// and Stay kinds whose id is gone. Counts only.
public sealed record OwnerChoiceLoss(
    int Passages,
    int Stays,
    int Kinds,
    int Places = 0
)
{
    public int Total => Passages + Stays + Kinds + Places;
}

public sealed class RunProgress
{
    public int ChunksDone { get; set; }
}

// Where an incremental run restarts: the start of the latest resolved stored
// segment, and the end of the one before it (a GPS fix a rebuild accepts too,
// so the cleaner and the speed of the first GPS fix match it).
internal sealed record RestartPoint(
    DateTimeOffset RestartAt,
    DateTimeOffset ContextFrom
);

// The GPS fixes of one stretch, the restart (null: from the start of the data),
// the stored segments just before it, and whether it reaches the end of the
// data.
internal sealed record Chunk(
    RestartPoint? Restart,
    IReadOnlyList<GpsFix> GpsFixes,
    IReadOnlyList<Segment> Context,
    bool Final,
    DateTimeOffset End
)
{
    // The stored open Leg carried on from its checkpoint: the GPS fixes then
    // start with the checkpoint's own.
    public Segment? Resume { get; init; }
}

public sealed class PassageLogProcessor(
    IGpsFixStore gpsFixStore,
    ISegmentStore segmentStore,
    ILegStaySplitter splitter,
    IPositionCountries countries,
    IAuditLog auditLog,
    SplitRulesSource rulesSource,
    ISettingsReader settings,
    TimeProvider timeProvider
)
{
    public const string Actor = "segments";

    // How far past the newest segment one chunk reads (a test makes it small).
    public TimeSpan ChunkSpan { get; init; } = ReadWindow;

    // Reads go in windows so one query never has to hold years of GPS fixes.
    [FixedLimit(
        FixedLimitArea.Processing,
        "The span of GPS fixes read in one query when the segments are built"
    )]
    public static readonly TimeSpan ReadWindow = TimeSpan.FromDays(31);

    // Two ways to run: process what is unprocessed (incremental, derived from
    // the data), or Rebuild (purge and recompute everything).
    public async Task<Result<SegmentsRun>> RunAsync(
        SegmentRunRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        string vesselId = request.VesselId;
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // The rules come from the stored settings: load them first, or a host
        // or CLI run that has not read them splits on defaults.
        await settings.GetAsync(cancellationToken);
        SplitRules rules = rulesSource.Current;
        if (request.Rebuild)
        {
            Result<IReadOnlyList<GpsFix>> all = await ReadAllGpsFixesAsync(
                vesselId,
                cancellationToken
            );
            return all.IsFailure
                ? all.Error
                : await RunRangeAsync(
                    request,
                    rules,
                    new Chunk(
                        null,
                        all.Value,
                        [],
                        true,
                        DateTimeOffset.MaxValue
                    ),
                    cancellationToken
                );
        }

        return await ProcessAsync(request, rules, cancellationToken);
    }

    // Unprocessed is whatever is newer than the end of the newest stored
    // segment. It goes in chunks, each written before the next starts, so a
    // stop at the deadline leaves a consistent state and the next run carries
    // on from the data.
    private async Task<Result<SegmentsRun>> ProcessAsync(
        SegmentRunRequest request,
        SplitRules rules,
        CancellationToken cancellationToken
    )
    {
        string vesselId = request.VesselId;
        Result<IReadOnlyList<GpsFixCount>> counts =
            await gpsFixStore.CountAsync(vesselId, null, cancellationToken);
        if (counts.IsFailure)
        {
            return counts.Error;
        }

        List<DateTimeOffset> days =
        [
            .. counts
                .Value.Select(count => ParseDay(count.Day))
                .Distinct()
                .Order(),
        ];
        Dictionary<DateTimeOffset, int> perDay = counts
            .Value.GroupBy(count => ParseDay(count.Day))
            .ToDictionary(
                group => group.Key,
                group => group.Sum(count => count.Count)
            );
        SegmentsRun? total = null;
        Chunk? lastChunk = null;
        bool useCheckpoint = true;
        bool stopped = false;
        int chunks = 0;
        DateTimeOffset coveredUntil = DateTimeOffset.MinValue;
        while (days.Count > 0)
        {
            Result<Chunk?> planned = await PlanChunkAsync(
                request,
                rules,
                days,
                perDay,
                coveredUntil,
                useCheckpoint,
                cancellationToken
            );
            if (planned.IsFailure)
            {
                return planned.Error;
            }

            if (planned.Value is not { } chunk)
            {
                // The last chunk stopped short of the end of the data but
                // nothing is newer than its last segment: it was the final one,
                // so its open segment is closed out as open.
                if (lastChunk is { Final: false } && request.Apply)
                {
                    Result<SegmentsRun> closed = await RunRangeAsync(
                        request,
                        rules,
                        lastChunk with
                        {
                            Final = true,
                        },
                        cancellationToken
                    );
                    if (closed.IsFailure)
                    {
                        return closed.Error;
                    }

                    total = total is null
                        ? closed.Value
                        : Merge(total, closed.Value);
                }

                break;
            }

            lastChunk = chunk;

            long chunkStartedAt = timeProvider.GetTimestamp();
            Result<SegmentsRun> ran = await RunRangeAsync(
                request,
                rules,
                chunk,
                cancellationToken
            );
            if (ran.IsFailure)
            {
                return ran.Error;
            }

            if (ran.Value.ResumeRejected)
            {
                // The checkpoint cannot be trusted: split the open Leg again
                // from its start. Nothing was written.
                useCheckpoint = false;
                continue;
            }

            total = total is null ? ran.Value : Merge(total, ran.Value);
            chunks++;
            if (request.Progress is not null)
            {
                request.Progress.ChunksDone = chunks;
            }

            if (!request.Apply || chunk.Final)
            {
                break;
            }

            // Stop when the deadline is here, or when a chunk as long as the
            // last one would pass it: no chunk is started that cannot finish.
            coveredUntil = chunk.End;
            TimeSpan lastChunkTook = timeProvider.GetElapsedTime(
                chunkStartedAt
            );
            if (
                request.StopAt is { } stopAt
                && timeProvider.GetUtcNow() + lastChunkTook >= stopAt
            )
            {
                stopped = true;
                break;
            }
        }

        // A run that stopped after a chunk that was not the last leaves the
        // newest segment not open; when nothing newer is found later, that
        // segment is the open one.
        if (total is null && request.Apply && days.Count > 0)
        {
            Result<Segment?> newestStored =
                await SegmentLookup.LatestStartingAsync(
                    segmentStore,
                    vesselId,
                    days[^1].AddDays(1),
                    inclusive: true,
                    cancellationToken
                );
            if (newestStored.IsFailure)
            {
                return newestStored.Error;
            }

            if (newestStored.Value is { Open: false } notOpen)
            {
                Result<SegmentWriteCounts> reopened =
                    await segmentStore.UpsertAsync(
                        vesselId,
                        [notOpen with { Open = true }],
                        cancellationToken
                    );
                if (reopened.IsFailure)
                {
                    return reopened.Error;
                }
            }
        }

        return total is null
            ? new SegmentsRun(
                new LegStaySplit([], 0, 0, 0, 0, 0, 0, 0, 0),
                new SegmentWriteCounts(0, 0, 0),
                0,
                request.Apply
            )
            {
                NothingToProcess = true,
                NoGpsFixes = days.Count == 0,
                RecordId = $"{Segment.DocumentType}s:{vesselId}",
            }
            : total with
            {
                Stopped = stopped,
                Chunks = chunks,
            };
    }

    // The next chunk: the restart (the start of the latest resolved segment,
    // with the end of the one before it as context) and the GPS fixes from
    // there to the chunk end. Null when nothing is newer than the newest
    // segment. The read ends where a Rebuild's does: the day after the last
    // GPS fix.
    private async Task<Result<Chunk?>> PlanChunkAsync(
        SegmentRunRequest request,
        SplitRules rules,
        List<DateTimeOffset> days,
        Dictionary<DateTimeOffset, int> perDay,
        DateTimeOffset coveredUntil,
        bool useCheckpoint,
        CancellationToken cancellationToken
    )
    {
        string vesselId = request.VesselId;
        DateTimeOffset dataEnd = days[^1].AddDays(1);
        Result<Segment?> newestFound = await SegmentLookup.LatestStartingAsync(
            segmentStore,
            vesselId,
            dataEnd,
            inclusive: true,
            cancellationToken
        );
        if (newestFound.IsFailure)
        {
            return newestFound.Error;
        }

        Segment? newest = newestFound.Value;
        Result<(
            RestartPoint? Restart,
            List<Segment> Context,
            Segment? Resume
        )> found = await FindRestartAsync(
            vesselId,
            newest,
            rules,
            useCheckpoint,
            cancellationToken
        );
        if (found.IsFailure)
        {
            return found.Error;
        }

        (RestartPoint? restart, List<Segment> context, Segment? resume) =
            found.Value;
        DateTimeOffset from = restart?.ContextFrom ?? days[0];
        DateTimeOffset floor = newest?.End ?? DateTimeOffset.MinValue;
        DateTimeOffset baseline = new[] { floor, coveredUntil, from }.Max();
        while (true)
        {
            DateTimeOffset end = request.Apply
                ? baseline + (request.ChunkSpan ?? ChunkSpan)
                : dataEnd;
            end = end >= dataEnd ? dataEnd : end;
            Result<List<GpsFix>> read = await GpsFixReads.ReadRangeAsync(
                gpsFixStore,
                vesselId,
                from,
                end,
                cancellationToken
            );
            if (read.IsFailure)
            {
                return read.Error;
            }

            // Final when the chunk holds every stored GPS fix up to the end of
            // the data: no later day has any, and the day it ends in is whole.
            DateTimeOffset endDay = new(end.UtcDateTime.Date, TimeSpan.Zero);
            bool final =
                end >= dataEnd
                || (
                    days.All(day => day <= endDay)
                    && perDay.GetValueOrDefault(endDay)
                        == read.Value.Count(gpsFix => gpsFix.Time >= endDay)
                );

            if (read.Value.Any(gpsFix => gpsFix.Time > floor))
            {
                return new Chunk(restart, read.Value, context, final, end)
                {
                    Resume = resume,
                };
            }

            if (final)
            {
                return (Chunk?)null;
            }

            // Nothing newer in this stretch: jump to the next day that has
            // GPS fixes.
            DateTimeOffset? nextDay = days.Where(day => day.AddDays(1) > end)
                .Select(day => (DateTimeOffset?)day)
                .FirstOrDefault();
            if (nextDay is not { } next)
            {
                return (Chunk?)null;
            }

            baseline = next > end ? next : end;
        }
    }

    // An incremental run restarts at the start of the newest stored segment,
    // with the one before it as context. The newest segment may still be
    // provisional (the hysteresis can move a stop or start back), so a live run
    // may be a few minutes off near one until a Rebuild. An open Leg with a
    // checkpoint carries on from it instead.
    private async Task<
        Result<(RestartPoint? Restart, List<Segment> Context, Segment? Resume)>
    > FindRestartAsync(
        string vesselId,
        Segment? newest,
        SplitRules rules,
        bool useCheckpoint,
        CancellationToken cancellationToken
    )
    {
        if (newest is not { } anchor)
        {
            return ((RestartPoint?)null, new List<Segment>(), (Segment?)null);
        }

        Result<Segment?> beforeFound = await SegmentLookup.LatestStartingAsync(
            segmentStore,
            vesselId,
            anchor.Start,
            inclusive: false,
            cancellationToken
        );
        if (beforeFound.IsFailure)
        {
            return beforeFound.Error;
        }

        List<Segment> context = beforeFound.Value is { } previous
            ? [previous]
            : [];
        if (
            useCheckpoint
            && anchor is { Kind: SegmentKind.Leg, Checkpoint: { } checkpoint }
            && checkpoint.Time >= anchor.Start
            && checkpoint.Time <= anchor.End
        )
        {
            return (
                new RestartPoint(anchor.Start, checkpoint.Time),
                context,
                anchor
            );
        }

        return beforeFound.Value is { } before
            ? (
                new RestartPoint(
                    anchor.Start,
                    before.End < anchor.Start ? before.End : anchor.Start
                ),
                context,
                (Segment?)null
            )
            : ((RestartPoint?)null, context, (Segment?)null);
    }

    // The splitter stays pure, so a Stay's country and place name are set here,
    // async, from its centre. The country is coarse location, never public; the
    // place is public only with the Stay. A Leg gets neither: its ends can lie
    // inside a privacy zone the public view trims.
    private async Task<LegStaySplit> WithLookupsAsync(
        LegStaySplit split,
        CancellationToken cancellationToken
    )
    {
        List<Segment> filled = new(split.Segments.Count);
        foreach (Segment segment in split.Segments)
        {
            if (segment.Kind == SegmentKind.Stay)
            {
                GeoPoint centre = segment.Centre ?? segment.StartPosition;
                string? stayPlace = SegmentPlaces.OrNull(
                    await countries.PlaceNameAtAsync(
                        centre.Latitude,
                        centre.Longitude,
                        cancellationToken
                    )
                );
                filled.Add(
                    segment with
                    {
                        Country = SegmentCountries.OrNull(
                            await countries.CountryAtAsync(
                                centre.Latitude,
                                centre.Longitude,
                                cancellationToken
                            )
                        ),
                        Place = stayPlace,
                        PlaceSource = stayPlace is null
                            ? null
                            : ValueSource.Detected,
                    }
                );
            }
            else
            {
                filled.Add(segment);
            }
        }

        return split with
        {
            Segments = filled,
        };
    }

    private async Task<Result<SegmentsRun>> RunRangeAsync(
        SegmentRunRequest request,
        SplitRules rules,
        Chunk chunk,
        CancellationToken cancellationToken
    )
    {
        string vesselId = request.VesselId;
        RestartPoint? restart = chunk.Restart;
        LegStaySplit split = splitter.Split(
            new SplitRequest(vesselId, chunk.GpsFixes, rules)
            {
                RestartAt = restart?.RestartAt,
                Resume = chunk.Resume,
            }
        );
        if (split.ResumeRejected)
        {
            return new SegmentsRun(
                split,
                new SegmentWriteCounts(0, 0, 0),
                0,
                request.Apply
            )
            {
                ResumeRejected = true,
            };
        }

        split = await WithLookupsAsync(split, cancellationToken);
        if (!chunk.Final && split.Segments.Count > 0)
        {
            // More GPS fixes follow this chunk, so its last segment is not open
            // yet; the next chunk restarts at or before it.
            List<Segment> cut = [.. split.Segments];
            cut[^1] = cut[^1] with { Open = false };
            split = split with { Segments = cut };
        }

        HashSet<string> newIds = split
            .Segments.Select(segment => segment.Id)
            .ToHashSet(StringComparer.Ordinal);
        DateTimeOffset now = Trim(timeProvider.GetUtcNow());
        string recordId = $"{Segment.DocumentType}s:{vesselId}";

        IReadOnlyList<Segment> toWrite = split.Segments;
        List<string> removeIds = [];
        int storedCount;
        int hiddenKept;
        int hiddenLost;
        Dictionary<string, Segment> existingById = [];
        List<(DateTimeOffset Start, DateTimeOffset End)> hiddenSpans = [];
        StayChoices stayChoices = StayChoices.None;
        if (request.Rebuild)
        {
            // The ids and flags are read first and tolerantly (an old-shape
            // document still lists), because the purge below removes every
            // segment.
            Result<IReadOnlyList<StoredLegVisibility>> flags =
                await segmentStore.ListVisibilityAsync(
                    vesselId,
                    cancellationToken
                );
            if (flags.IsFailure)
            {
                return flags.Error;
            }

            // Open item #75: the Stay's own flag and kind are carried by
            // StayChoices; the Leg arithmetic below is only about Legs.
            stayChoices = StayChoices.FromRebuild(flags.Value, newIds);
            List<StoredLegVisibility> legFlags = flags
                .Value.Where(item =>
                    Segment.KindOfId(item.Id) != SegmentKind.Stay
                )
                .ToList();
            HashSet<string> hiddenIds = legFlags
                .Where(item => !item.PublicVisible)
                .Select(item => item.Id)
                .ToHashSet(StringComparer.Ordinal);
            hiddenKept = hiddenIds.Count(newIds.Contains);
            hiddenLost = hiddenIds.Count - hiddenKept;
            OwnerChoiceLoss loss = new(
                hiddenLost,
                stayChoices.HiddenLost,
                stayChoices.KindsLost,
                stayChoices.PlacesLost
            );
            if (request.Apply && loss.Total > 0 && !request.ConfirmHiddenLoss)
            {
                return Error.Validation("confirm", LossMessage(loss));
            }

            toWrite =
            [
                .. split.Segments.Select(segment =>
                    hiddenIds.Contains(segment.Id)
                        ? segment with
                        {
                            PublicVisible = false,
                        }
                        : segment
                ),
            ];
            hiddenSpans =
            [
                .. legFlags
                    .Where(item =>
                        !item.PublicVisible
                        && item.Start is not null
                        && item.End is not null
                    )
                    .Select(item => (item.Start!.Value, item.End!.Value)),
            ];
            storedCount = flags.Value.Count;
        }
        else
        {
            // An incremental run reads and rewrites only the segments from its
            // restart; the ones before it are not read.
            Result<IReadOnlyList<Segment>> listed =
                await segmentStore.ListAsync(
                    vesselId,
                    restart is null
                        ? new SegmentRange()
                        : new SegmentRange(From: restart.RestartAt),
                    cancellationToken
                );
            if (listed.IsFailure)
            {
                return listed.Error;
            }

            IReadOnlyList<Segment> stored = restart is null
                ? listed.Value
                :
                [
                    .. listed.Value.Where(segment =>
                        segment.Start >= restart.RestartAt
                    ),
                ];
            existingById = stored.ToDictionary(
                segment => segment.Id,
                StringComparer.Ordinal
            );

            // Not produced now: the GPS fixes changed, so the derived segment
            // goes (a rule change is applied by a Rebuild).
            List<Segment> toRemove = stored
                .Where(segment => !newIds.Contains(segment.Id))
                .ToList();
            removeIds = [.. toRemove.Select(segment => segment.Id)];
            storedCount = toRemove.Count;
            hiddenSpans =
            [
                .. stored
                    .Where(segment =>
                        segment.Kind == SegmentKind.Leg
                        && !segment.PublicVisible
                    )
                    .Select(segment => (segment.Start, segment.End)),
            ];
            hiddenKept = stored.Count(segment =>
                segment.Kind == SegmentKind.Leg
                && !segment.PublicVisible
                && newIds.Contains(segment.Id)
            );
            hiddenLost = toRemove.Count(segment =>
                segment.Kind == SegmentKind.Leg && !segment.PublicVisible
            );
            stayChoices = StayChoices.FromStored(stored, newIds);
            stayChoices.AddContext(chunk.Context);
            hiddenSpans.AddRange(
                chunk
                    .Context.Where(segment =>
                        segment.Kind == SegmentKind.Leg
                        && !segment.PublicVisible
                    )
                    .Select(segment => (segment.Start, segment.End))
            );
        }

        // From the purge on, a Rebuild is not cancellable: the Owner's flags
        // and kinds are only in memory until the upsert, so a cancel in between
        // would lose them.
        CancellationToken writeToken =
            request.Rebuild && request.Apply
                ? CancellationToken.None
                : cancellationToken;
        // A rebuild replaces every segment, so the old ones go first without
        // being read: one in an old stored shape could not be read.
        int purgedCount = 0;
        if (request.Rebuild && request.Apply)
        {
            Result<int> purged = await segmentStore.DeleteAllAsync(
                vesselId,
                writeToken
            );
            if (purged.IsFailure)
            {
                return purged.Error;
            }

            purgedCount = purged.Value;
            storedCount = purgedCount;
        }

        // A Leg that overlaps a Leg hidden before this run is hidden too
        // (hidden wins), so a split, a shifted start or a merge never publishes
        // it.
        List<string> forceHidden = [];
        int byOverlap = 0;
        toWrite =
        [
            .. toWrite.Select(segment =>
            {
                if (
                    segment.Kind != SegmentKind.Leg
                    || !hiddenSpans.Any(span =>
                        segment.Start < span.End && span.Start < segment.End
                    )
                )
                {
                    return segment;
                }

                if (
                    existingById.TryGetValue(segment.Id, out Segment? current)
                        ? current.PublicVisible
                        : segment.PublicVisible
                )
                {
                    byOverlap++;
                    if (existingById.ContainsKey(segment.Id))
                    {
                        forceHidden.Add(segment.Id);
                    }
                }

                return segment with
                {
                    PublicVisible = false,
                };
            }),
        ];
        // Open item #75: the Stays take the Owner's flag and kind by id, then
        // by overlap, on their own spans; a hidden Leg never hides a Stay.
        StayChoiceOutcome stayOutcome = stayChoices.Apply(
            toWrite,
            existingById
        );
        toWrite = stayOutcome.Segments;
        SegmentWriteCounts plan = Plan(toWrite, existingById);
        SegmentsRun run = new(split, plan, storedCount, request.Apply)
        {
            RecordId = recordId,
            Longest =
                split.Segments.Count == 0
                    ? TimeSpan.Zero
                    : split.Segments.Max(segment =>
                        segment.End - segment.Start
                    ),
            Shortest =
                split.Segments.Count == 0
                    ? TimeSpan.Zero
                    : split.Segments.Min(segment =>
                        segment.End - segment.Start
                    ),
            HiddenKept = hiddenKept,
            HiddenLost = hiddenLost,
            HiddenByOverlap = byOverlap,
            HiddenStaysKept = stayChoices.HiddenKept,
            HiddenStaysLost = stayChoices.HiddenLost,
            HiddenStaysByOverlap = stayOutcome.HiddenByOverlap,
            StayKindsKept = stayChoices.KindsKept,
            StayKindsLost = stayChoices.KindsLost,
            StayKindsByOverlap = stayOutcome.KindsByOverlap,
            StayPlacesKept = stayChoices.PlacesKept,
            StayPlacesLost = stayChoices.PlacesLost,
            StayPlacesByOverlap = stayOutcome.PlacesByOverlap,
            NoGpsFixes = chunk.GpsFixes.Count == 0,
            LastGpsFix = chunk.GpsFixes.LastOrDefault(gpsFix => gpsFix.Valid),
        };
        if (!request.Apply)
        {
            return run;
        }

        // Write first, then remove: a crash between leaves extra segments for
        // the next run to clear, never a hole.
        Result<SegmentWriteCounts> written = await segmentStore.UpsertAsync(
            vesselId,
            toWrite,
            writeToken
        );
        if (written.IsFailure)
        {
            return written.Error;
        }

        foreach (string id in forceHidden)
        {
            // The upsert keeps a stored flag, so a stored Leg that must become
            // hidden is set on its own.
            Result<bool> hidden = await segmentStore.SetPublicVisibleAsync(
                vesselId,
                id,
                false,
                writeToken
            );
            if (hidden.IsFailure)
            {
                return hidden.Error;
            }
        }

        foreach (string id in stayOutcome.ForceHidden)
        {
            Result<bool> hiddenStay = await segmentStore.SetPublicVisibleAsync(
                vesselId,
                id,
                false,
                writeToken
            );
            if (hiddenStay.IsFailure)
            {
                return hiddenStay.Error;
            }
        }

        Result<int> removed = await segmentStore.DeleteAsync(
            vesselId,
            removeIds,
            writeToken
        );
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        // Field names only. A failed append throws, so the caller never sees a
        // quiet success.
        List<string> changed = new();
        if (request.Source is { } source)
        {
            changed.Add($"source:{source}");
            if (request.Rebuild)
            {
                changed.Add("rebuild");
            }
        }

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

        if (stayOutcome.PlacesByOverlap > 0)
        {
            changed.Add("stayPlace");
        }

        if (removed.Value + purgedCount > 0)
        {
            changed.Add("removed");
        }

        await auditLog.AppendAsync(
            new AuditEntry(
                now,
                request.Actor ?? Actor,
                vesselId,
                AuditActions.TrackingSegmentsCompute,
                Segment.DocumentType,
                recordId,
                changed
            ),
            writeToken
        );
        return run with
        {
            Written = written.Value,
            Removed = removed.Value + purgedCount,
        };
    }

    public static string HiddenLossMessage(int lost) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{lost} hidden {(lost == 1 ? "passage has" : "passages have")} no matching leg after this rebuild (no leg starts at the same time). A leg over the same time is hidden in its place; check the passages afterwards and hide again any that you want hidden. Confirm to rebuild anyway."
        );

    // The Leg-only text is kept as it was; Stays and kinds add their own
    // sentence.
    public static string LossMessage(OwnerChoiceLoss loss)
    {
        ArgumentNullException.ThrowIfNull(loss);

        List<string> parts = [];
        if (loss.Passages > 0)
        {
            parts.Add(HiddenLossMessage(loss.Passages));
        }

        if (loss.Stays > 0 || loss.Kinds > 0 || loss.Places > 0)
        {
            List<string> what = [];
            if (loss.Stays > 0)
            {
                what.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{loss.Stays} hidden {(loss.Stays == 1 ? "stay" : "stays")}"
                    )
                );
            }

            if (loss.Kinds > 0)
            {
                what.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{loss.Kinds} stay {(loss.Kinds == 1 ? "kind" : "kinds")} you set"
                    )
                );
            }

            if (loss.Places > 0)
            {
                what.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{loss.Places} stay {(loss.Places == 1 ? "place name" : "place names")} you set"
                    )
                );
            }

            parts.Add(
                $"{string.Join(" and ", what)} would be lost: no stay after this rebuild starts at the same time. A stay over the same time takes its place; check the stays afterwards and set again any that you want. Confirm to rebuild anyway."
            );
        }

        return string.Join(' ', parts);
    }

    internal static SegmentsRun Merge(SegmentsRun first, SegmentsRun second)
    {
        HashSet<string> later = second
            .Split.Segments.Select(segment => segment.Id)
            .ToHashSet(StringComparer.Ordinal);
        List<Segment> segments =
        [
            .. first.Split.Segments.Where(segment =>
                !later.Contains(segment.Id)
            ),
            .. second.Split.Segments,
        ];
        LegStaySplit a = first.Split;
        LegStaySplit b = second.Split;
        LegStaySplit split = new(
            segments,
            a.GpsFixesRead + b.GpsFixesRead,
            a.Invalid + b.Invalid,
            a.Duplicates + b.Duplicates,
            a.Outliers + b.Outliers,
            a.Accepted + b.Accepted,
            a.Gaps + b.Gaps,
            a.DroppedLegs + b.DroppedLegs,
            a.DroppedLegGpsFixes + b.DroppedLegGpsFixes
        );
        return first with
        {
            Split = split,
            Chunks = first.Chunks + second.Chunks,
            Stopped = second.Stopped,
            LastGpsFix = second.LastGpsFix ?? first.LastGpsFix,
            NothingToProcess =
                first.NothingToProcess && second.NothingToProcess,
            NoGpsFixes = first.NoGpsFixes && second.NoGpsFixes,
            Written = new SegmentWriteCounts(
                first.Written.Created + second.Written.Created,
                first.Written.Updated + second.Written.Updated,
                first.Written.Unchanged + second.Written.Unchanged
            ),
            Removed = first.Removed + second.Removed,
            Longest =
                segments.Count == 0
                    ? TimeSpan.Zero
                    : segments.Max(segment => segment.End - segment.Start),
            Shortest =
                segments.Count == 0
                    ? TimeSpan.Zero
                    : segments.Min(segment => segment.End - segment.Start),
            HiddenKept = first.HiddenKept + second.HiddenKept,
            HiddenLost = first.HiddenLost + second.HiddenLost,
            HiddenByOverlap = first.HiddenByOverlap + second.HiddenByOverlap,
            HiddenStaysKept = first.HiddenStaysKept + second.HiddenStaysKept,
            HiddenStaysLost = first.HiddenStaysLost + second.HiddenStaysLost,
            HiddenStaysByOverlap =
                first.HiddenStaysByOverlap + second.HiddenStaysByOverlap,
            StayKindsKept = first.StayKindsKept + second.StayKindsKept,
            StayKindsLost = first.StayKindsLost + second.StayKindsLost,
            StayKindsByOverlap =
                first.StayKindsByOverlap + second.StayKindsByOverlap,
            StayPlacesKept = first.StayPlacesKept + second.StayPlacesKept,
            StayPlacesLost = first.StayPlacesLost + second.StayPlacesLost,
            StayPlacesByOverlap =
                first.StayPlacesByOverlap + second.StayPlacesByOverlap,
        };
    }

    // The day counts say where the GPS fixes are, so no start date has to be
    // guessed.
    private async Task<Result<IReadOnlyList<GpsFix>>> ReadAllGpsFixesAsync(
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
            return Result.Success<IReadOnlyList<GpsFix>>([]);
        }

        List<string> days = counts
            .Value.Select(count => count.Day)
            .OrderBy(day => day, StringComparer.Ordinal)
            .ToList();
        DateTimeOffset first = ParseDay(days[0]);
        DateTimeOffset readEnd = ParseDay(days[^1]).AddDays(1);
        List<GpsFix> all = new();
        for (
            DateTimeOffset windowStart = first;
            windowStart < readEnd;
            windowStart += ReadWindow
        )
        {
            DateTimeOffset windowEnd =
                windowStart + ReadWindow < readEnd
                    ? windowStart + ReadWindow
                    : readEnd;
            Result<IReadOnlyList<GpsFix>> read = await gpsFixStore.ReadAsync(
                new GpsFixRangeQuery(vesselId, windowStart, windowEnd),
                cancellationToken
            );
            if (read.IsFailure)
            {
                return read.Error;
            }

            all.AddRange(read.Value);
        }

        return all;
    }

    private static SegmentWriteCounts Plan(
        IReadOnlyList<Segment> segments,
        Dictionary<string, Segment> existing
    )
    {
        int created = 0,
            updated = 0,
            unchanged = 0;
        foreach (
            Segment? segment in segments.Select(SegmentChecks.ToStoredPrecision)
        )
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
        DateTimeOffset.Parse(
            day,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal
        );

    private static DateTimeOffset Trim(DateTimeOffset value) =>
        StoredInstant.FromEpochMilliseconds(
            StoredInstant.ToEpochMilliseconds(value)
        );
}
