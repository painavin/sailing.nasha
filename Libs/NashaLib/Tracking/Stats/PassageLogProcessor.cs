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
 *      stored data); Reprocess is the same chunked run started at the oldest
 *      GPS fix, writing with RefreshDerived, then deleting the stale ids once
 *      at the end. The same result either way. A dry run unless asked to apply;
 *      an apply writes an audit entry of field names. Safe to run twice. A
 *      rule change is applied by a Reprocess. The Owner's public flag of a Leg or
 *      Stay, Stay kind and place are never overwritten by a
 *      run (the store keeps them); a hidden Leg whose id is gone is hidden
 *      again by overlap, and an apply that loses an Owner choice needs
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
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Mapping.GeoNames;
using NashaLib.Settings;

namespace NashaLib.Tracking;

public sealed class SegmentRunRequest(string vesselId)
{
    public string VesselId { get; } =
        vesselId ?? throw new ArgumentNullException(nameof(vesselId));

    public bool Apply { get; init; }

    // The chunked run from the oldest GPS fix: refresh every derived field of
    // the stored segments, keep the Owner's, delete the stale ids at the end
    // (the only run that re-judges a stored zone).
    public bool Reprocess { get; init; }

    // How far past the newest segment one chunk reads; null takes the
    // processor's. A dry run reads the whole range in one.
    public TimeSpan? ChunkSpan { get; init; }

    // A reprocess that leaves hidden passages without a Leg of the same id is
    // refused unless this is set (an overlapping new Leg is hidden anyway).
    public bool ConfirmHiddenLoss { get; init; }

    // A hand run: who ran it and from where ("cli"). The one audit entry then
    // names that person and carries `source:cli` (and `reprocess`); null keeps
    // the processor's own actor and no marker.
    public string? Actor { get; init; }

    public string? Source { get; init; }

    // The lock the run holds; every store call renews it.
    public IRunLease? Lease { get; init; }

    internal SegmentRunRequest AsDryRun() =>
        new(VesselId)
        {
            Apply = false,
            Reprocess = Reprocess,
            ChunkSpan = ChunkSpan,
            ConfirmHiddenLoss = ConfirmHiddenLoss,
            Actor = Actor,
            Source = Source,
            Lease = Lease,
        };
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

    // The same three for the Stay's own flag and for a kind the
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

    public bool NothingToProcess { get; init; }

    // There is not a single stored GPS fix to process.
    public bool NoGpsFixes { get; init; }

    // A checkpoint did not match the GPS fixes: nothing was written, and the
    // caller starts again from the segment start.
    public bool ResumeRejected { get; init; }

    public int Chunks { get; init; }

    // The newest GPS fix time when the run started: the end of everything it
    // read (a time, never a position); null when there is no GPS fix.
    public DateTimeOffset? PinnedEnd { get; init; }

    // A Reprocess only: GPS fixes up to the pinned end that were written while
    // it ran and were not read; they are owed to a later Reprocess.
    public int LateDuringRun { get; init; }

    // The count behind LateDuringRun failed after the writes: it is then 1
    // (a Reprocess is owed), not a count.
    public bool LateCheckFailed { get; init; }

    // The newest valid GPS fix the run handled (the boat time zone is derived
    // from it); internal so a position is never serialised with a run.
    internal GpsFix? LastGpsFix { get; init; }

    public OwnerChoiceLoss Loss =>
        new(HiddenLost, HiddenStaysLost, StayKindsLost, StayPlacesLost);
}

// What a reprocess would drop of the Owner's choices: hidden Legs, hidden Stays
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

// Where an incremental run restarts: the start of the latest resolved stored
// segment, and the end of the one before it (a GPS fix a reprocess accepts too,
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

    // For the telemetry line: which chunk of the run, and how long reading
    // its GPS fixes took.
    public int Index { get; init; }

    public long ReadMs { get; init; }
}

public sealed class PassageLogProcessor(
    IGpsFixStore gpsFixStore,
    ISegmentStore segmentStore,
    ILegStaySplitter splitter,
    IPositionCountries countries,
    IAuditLog auditLog,
    SplitRulesSource rulesSource,
    ISettingsReader settings,
    TimeProvider timeProvider,
    ILogger<PassageLogProcessor>? logger = null
)
{
    public const string Actor = "segments";

    // The lease of the run this instance works for. A run gets its own
    // instance from WithLease, whose stores renew it after every call; an
    // instance with no lease renews nothing.
    internal IRunLease Lease { get; init; } = NoRunLease.Instance;

    internal bool Leased { get; init; }

    private PassageLogProcessor WithLease(IRunLease lease) =>
        new(
            new LeasedGpsFixStore(gpsFixStore, lease),
            new LeasedSegmentStore(segmentStore, lease),
            splitter,
            countries,
            new LeasedAuditLog(auditLog, lease),
            rulesSource,
            new LeasedSettingsReader(settings, lease),
            timeProvider,
            logger
        )
        {
            ChunkSpan = ChunkSpan,
            Lease = lease,
            Leased = true,
        };

    // How far past the newest segment one chunk reads (a test makes it small).
    public TimeSpan ChunkSpan { get; init; } = ReadWindow;

    // Reads go in windows so one query never has to hold years of GPS fixes.
    [FixedLimit(
        FixedLimitArea.Processing,
        "The span of GPS fixes in one chunk when the segments are built (bounds memory)"
    )]
    public static readonly TimeSpan ReadWindow = TimeSpan.FromDays(31);

    // Two ways to run: process what is unprocessed (incremental, derived from
    // the data), or Reprocess (recompute everything, write it, then remove the
    // stale ones).
    public async Task<Result<SegmentsRun>> RunAsync(
        SegmentRunRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Lease is { } lease && !Leased)
        {
            return await WithLease(lease).RunAsync(request, cancellationToken);
        }

        string vesselId = request.VesselId;
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // The rules come from the stored settings: load them first, or a host
        // or CLI run that has not read them splits on defaults.
        await settings.GetAsync(cancellationToken);
        SplitRules rules = rulesSource.Current;

        // The end of the run: the newest GPS fix, read once. Nothing newer is
        // read, however it arrives; the next run handles it.
        Result<GpsFixTimeBounds?> bounds = await gpsFixStore.TimeBoundsAsync(
            vesselId,
            cancellationToken
        );
        if (bounds.IsFailure)
        {
            return bounds.Error;
        }

        if (request.Reprocess)
        {
            return await ReprocessAsync(
                request,
                rules,
                bounds.Value,
                cancellationToken
            );
        }

        Result<SegmentsRun> processed = await ProcessAsync(
            request,
            rules,
            bounds.Value,
            null,
            cancellationToken
        );
        return processed.IsFailure
            ? processed
            : processed.Value with
            {
                PinnedEnd = bounds.Value?.Newest,
            };
    }

    // The reads are [from, to): one millisecond past the newest GPS fix takes
    // it in and nothing after it.
    private static DateTimeOffset ReadEndOf(GpsFixTimeBounds bounds) =>
        bounds.Newest.AddMilliseconds(1);

    // Unprocessed is whatever is newer than the end of the newest stored
    // segment. It goes in chunks, each written before the next starts, so a
    // stop at the deadline leaves a consistent state and the next run carries
    // on from the data.
    private async Task<Result<SegmentsRun>> ProcessAsync(
        SegmentRunRequest request,
        SplitRules rules,
        GpsFixTimeBounds? bounds,
        ReprocessRun? reprocess,
        CancellationToken cancellationToken
    )
    {
        string vesselId = request.VesselId;
        SegmentsRun? total = null;
        Chunk? lastChunk = null;
        bool useCheckpoint = true;
        int chunks = 0;
        DateTimeOffset coveredUntil = DateTimeOffset.MinValue;
        while (bounds is not null)
        {
            Result<Chunk?> planned = await PlanChunkAsync(
                request,
                rules,
                bounds,
                coveredUntil,
                useCheckpoint,
                reprocess,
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
                        reprocess,
                        cancellationToken
                    );
                    if (closed.IsFailure)
                    {
                        return closed.Error;
                    }

                    reprocess?.Took(closed.Value, lastChunk);

                    total = total is null
                        ? closed.Value
                        : Merge(total, closed.Value);
                }

                break;
            }

            chunk = chunk with { Index = chunks };
            lastChunk = chunk;

            Result<SegmentsRun> ran = await RunRangeAsync(
                request,
                rules,
                chunk,
                reprocess,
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

            reprocess?.Took(ran.Value, chunk, coveredUntil);

            total = total is null ? ran.Value : Merge(total, ran.Value);
            chunks++;
            if (!request.Apply || chunk.Final)
            {
                break;
            }

            coveredUntil = chunk.End;
        }

        // A run that died after a chunk that was not the last leaves the
        // newest segment not open; when nothing newer is found later, that
        // segment is the open one.
        if (
            total is null
            && request.Apply
            && bounds is not null
            && reprocess is null
        )
        {
            Result<Segment?> newestStored =
                await SegmentLookup.LatestStartingAsync(
                    segmentStore,
                    vesselId,
                    ReadEndOf(bounds),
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
                NoGpsFixes = bounds is null,
                RecordId = $"{Segment.DocumentType}s:{vesselId}",
            }
            : total with
            {
                Chunks = chunks,
            };
    }

    // The next chunk: the restart (the start of the latest resolved segment,
    // with the end of the one before it as context) and the GPS fixes from
    // there to the chunk end. Null when nothing is newer than the newest
    // segment. The read ends where a Reprocess's does: the day after the last
    // GPS fix.
    private async Task<Result<Chunk?>> PlanChunkAsync(
        SegmentRunRequest request,
        SplitRules rules,
        GpsFixTimeBounds bounds,
        DateTimeOffset coveredUntil,
        bool useCheckpoint,
        ReprocessRun? reprocess,
        CancellationToken cancellationToken
    )
    {
        string vesselId = request.VesselId;
        DateTimeOffset dataEnd = ReadEndOf(bounds);

        // A Reprocess goes on from what it wrote itself: the stored set still
        // holds old segments past the chunk, so the store is not asked.
        Segment? newest = reprocess?.Newest;
        if (reprocess is null)
        {
            Result<Segment?> newestFound =
                await SegmentLookup.LatestStartingAsync(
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

            newest = newestFound.Value;
        }

        Result<(
            RestartPoint? Restart,
            List<Segment> Context,
            Segment? Resume
        )> found = await FindRestartAsync(
            vesselId,
            newest,
            reprocess is null ? null : reprocess.Before,
            reprocess is not null,
            useCheckpoint,
            cancellationToken
        );
        if (found.IsFailure)
        {
            return found.Error;
        }

        (RestartPoint? restart, List<Segment> context, Segment? resume) =
            found.Value;
        DateTimeOffset from = restart?.ContextFrom ?? bounds.Oldest;
        DateTimeOffset floor = newest?.End ?? DateTimeOffset.MinValue;
        if (
            newest is
            { Kind: SegmentKind.Leg, Open: true, OwnerEndAt: not null }
        )
        {
            // The Owner's mark is not applied yet: the Leg is work with no new
            // GPS fix, so the run starts below its start.
            floor = newest.Start.AddMilliseconds(-1);
        }

        // Nothing newer than the newest segment (and no Owner mark): no read
        // at all, so an owed run that has no new GPS fix stays cheap.
        if (bounds.Newest <= floor)
        {
            return (Chunk?)null;
        }

        DateTimeOffset baseline = new[] { floor, coveredUntil, from }.Max();
        while (true)
        {
            DateTimeOffset end = request.Apply
                ? baseline + (request.ChunkSpan ?? ChunkSpan)
                : dataEnd;
            end = end >= dataEnd ? dataEnd : end;
            long readStart = Stopwatch.GetTimestamp();
            Result<List<GpsFix>> read = await GpsFixReads.ReadRangeAsync(
                gpsFixStore,
                vesselId,
                from,
                end,
                cancellationToken
            );
            long readMs = (long)
                Stopwatch.GetElapsedTime(readStart).TotalMilliseconds;
            if (read.IsFailure)
            {
                return read.Error;
            }

            // Final when the chunk reaches the pinned end: the newest GPS fix
            // time read at the start of the run.
            bool final = end >= dataEnd;
            if (read.Value.Any(gpsFix => gpsFix.Time > floor))
            {
                return new Chunk(restart, read.Value, context, final, end)
                {
                    Resume = resume,
                    ReadMs = readMs,
                };
            }

            if (final)
            {
                return (Chunk?)null;
            }

            // Nothing newer in this stretch: the next one starts where it ends.
            baseline = end;
        }
    }

    // An incremental run restarts at the start of the newest stored segment,
    // with the one before it as context. The newest segment may still be
    // provisional (the hysteresis can move a stop or start back), so a live run
    // may be a few minutes off near one until a Reprocess. An open Leg with a
    // checkpoint carries on from it instead.
    private async Task<
        Result<(RestartPoint? Restart, List<Segment> Context, Segment? Resume)>
    > FindRestartAsync(
        string vesselId,
        Segment? newest,
        Segment? carriedBefore,
        bool fromCarry,
        bool useCheckpoint,
        CancellationToken cancellationToken
    )
    {
        if (newest is not { } anchor)
        {
            return ((RestartPoint?)null, new List<Segment>(), (Segment?)null);
        }

        Segment? beforeSegment = carriedBefore;
        if (!fromCarry)
        {
            Result<Segment?> beforeFound =
                await SegmentLookup.LatestStartingAsync(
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

            beforeSegment = beforeFound.Value;
        }

        List<Segment> context = beforeSegment is { } previous ? [previous] : [];
        if (
            useCheckpoint
            && anchor
                is {
                    Kind: SegmentKind.Leg,
                    OwnerEndAt: null,
                    Checkpoint: { } checkpoint,
                }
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

        return beforeSegment is { } before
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
                PlaceMatch? match = await countries.PlaceAtAsync(
                    centre.Latitude,
                    centre.Longitude,
                    cancellationToken
                );
                string? stayPlace = SegmentPlaces.OrNull(match?.Name);
                filled.Add(
                    StayKindDetector.WithPlace(
                        segment,
                        stayPlace is null ? null : match?.Kind
                    ) with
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

            // The lookups are not store calls, so the lease is renewed
            // between Stays: no step between two renewals runs long.
            await Lease.RenewAsync(cancellationToken);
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
        ReprocessRun? reprocess,
        CancellationToken cancellationToken
    )
    {
        string vesselId = request.VesselId;
        RestartPoint? restart = chunk.Restart;
        long splitStart = Stopwatch.GetTimestamp();
        // An incremental run reads the stored segments from its restart before
        // the split: their Owner marks are the splitter's cuts.
        IReadOnlyList<Segment> listedFromRestart = [];
        if (reprocess is null)
        {
            Result<IReadOnlyList<Segment>> early = await segmentStore.ListAsync(
                vesselId,
                restart is null
                    ? new SegmentRange()
                    : new SegmentRange(From: restart.RestartAt),
                cancellationToken
            );
            if (early.IsFailure)
            {
                return early.Error;
            }

            listedFromRestart = early.Value;
        }

        LegStaySplit split = splitter.Split(
            new SplitRequest(vesselId, chunk.GpsFixes, rules)
            {
                RestartAt = restart?.RestartAt,
                Resume = chunk.Resume,
                OwnerCuts =
                [
                    .. reprocess is null
                        ? listedFromRestart
                            .Concat(chunk.Context)
                            .Where(segment => segment.OwnerEndAt is not null)
                            .Select(segment => segment.OwnerEndAt!.Value)
                        : reprocess.OwnerCuts,
                ],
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

        long splitMs = (long)
            Stopwatch.GetElapsedTime(splitStart).TotalMilliseconds;
        await Lease.RenewAsync(cancellationToken);
        long lookupStart = Stopwatch.GetTimestamp();
        split = await WithLookupsAsync(split, cancellationToken);
        long lookupMs = (long)
            Stopwatch.GetElapsedTime(lookupStart).TotalMilliseconds;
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
        int storedCount = 0;
        int hiddenKept = 0;
        int hiddenLost = 0;
        Dictionary<string, Segment> existingById = [];
        Dictionary<string, StoredChoice> existing = [];
        List<(DateTimeOffset Start, DateTimeOffset End)> hiddenSpans = [];
        StayChoices stayChoices;
        if (reprocess is not null)
        {
            // The whole stored set as it was listed when the run started, not
            // only this chunk's range: a hidden Leg's span is known to every
            // chunk, and nothing stored is removed before the end.
            existing = reprocess.Stored;
            hiddenSpans = reprocess.HiddenLegSpans;
            stayChoices = reprocess.Choices;
        }
        else
        {
            // An incremental run reads and rewrites only the segments from its
            // restart; the ones before it are not read.
            IReadOnlyList<Segment> stored = restart is null
                ? listedFromRestart
                :
                [
                    .. listedFromRestart.Where(segment =>
                        segment.Start >= restart.RestartAt
                    ),
                ];
            existingById = stored.ToDictionary(
                segment => segment.Id,
                StringComparer.Ordinal
            );
            existing = existingById.ToDictionary(
                entry => entry.Key,
                entry => StoredChoice.Of(entry.Value),
                StringComparer.Ordinal
            );

            // Not produced now: the GPS fixes changed, so the derived segment
            // goes (a rule change is applied by a Reprocess).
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

        // A Reprocess's writes are not cancellable: a chunk is written whole.
        CancellationToken writeToken =
            reprocess is not null && request.Apply
                ? CancellationToken.None
                : cancellationToken;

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
                    existing.TryGetValue(segment.Id, out StoredChoice current)
                        ? current.PublicVisible
                        : segment.PublicVisible
                )
                {
                    byOverlap++;
                    if (existing.ContainsKey(segment.Id))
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

        // The Stays take the Owner's flag and kind by overlap,
        // on their own spans; a hidden Leg never hides a Stay.
        StayChoiceOutcome stayOutcome = stayChoices.Apply(toWrite, existing);
        toWrite = stayOutcome.Segments;
        SegmentWriteCounts plan = Plan(toWrite, existing, existingById);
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

        long writeStart = Stopwatch.GetTimestamp();

        // Write first, then remove: a crash between leaves extra segments for
        // the next run to clear, never a hole. A Reprocess refreshes the derived
        // fields and keeps the Owner's fields of what is stored.
        Result<SegmentWriteCounts> written = await segmentStore.UpsertAsync(
            vesselId,
            toWrite,
            new SegmentUpsertOptions
            {
                RefreshDerived = reprocess is not null,

                // A Reprocess hides in the same write; a plain run sets it
                // after.
                HideIds = reprocess is null
                    ? new HashSet<string>()
                    : forceHidden
                        .Concat(stayOutcome.ForceHidden)
                        .ToHashSet(StringComparer.Ordinal),
            },
            writeToken
        );
        if (written.IsFailure)
        {
            return written.Error;
        }

        foreach (
            string id in reprocess is null
                ? forceHidden.Concat(stayOutcome.ForceHidden)
                : []
        )
        {
            // The upsert keeps a stored flag, so a stored segment that must
            // become hidden is set on its own.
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

        if (reprocess is not null)
        {
            // The stale ones go once, at the end of the run, and the one audit
            // entry is written there.
            LogChunk();
            return run with { Written = written.Value };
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

        await AppendAuditAsync(
            request,
            now,
            recordId,
            written.Value,
            byOverlap > 0 || stayOutcome.HiddenByOverlap > 0,
            stayOutcome.KindsByOverlap > 0,
            stayOutcome.PlacesByOverlap > 0,
            removed.Value,
            writeToken
        );
        LogChunk();
        return run with { Written = written.Value, Removed = removed.Value };

        void LogChunk() =>
            logger?.LogInformation(
                "Run {RunId} chunk {ChunkIndex} for {Vessel}: read {ReadMs} ms, split {SplitMs} ms, lookups {LookupMs} ms, write {WriteMs} ms, longest renewal gap {LongestGapMs} ms, renewals {Renewals}",
                Lease.RunId,
                chunk.Index,
                vesselId,
                chunk.ReadMs,
                splitMs,
                lookupMs,
                (long)Stopwatch.GetElapsedTime(writeStart).TotalMilliseconds,
                Lease.LongestGapMs,
                Lease.Renewals
            );
    }

    // Field names only. A failed append throws, so the caller never sees a
    // quiet success.
    private async Task AppendAuditAsync(
        SegmentRunRequest request,
        DateTimeOffset now,
        string recordId,
        SegmentWriteCounts written,
        bool hidden,
        bool stayKind,
        bool stayPlace,
        int removed,
        CancellationToken cancellationToken
    )
    {
        List<string> changed = new();
        if (request.Source is { } source)
        {
            changed.Add($"source:{source}");
            if (request.Reprocess)
            {
                changed.Add("reprocess");
            }
        }

        if (written.Created > 0)
        {
            changed.Add("created");
        }

        if (written.Updated > 0)
        {
            changed.Add("updated");
        }

        if (hidden)
        {
            changed.Add("hidden");
        }

        if (stayKind)
        {
            changed.Add("stayKind");
        }

        if (stayPlace)
        {
            changed.Add("stayPlace");
        }

        if (removed > 0)
        {
            changed.Add("removed");
        }

        await auditLog.AppendAsync(
            new AuditEntry(
                now,
                request.Actor ?? Actor,
                request.VesselId,
                AuditActions.TrackingSegmentsCompute,
                Segment.DocumentType,
                recordId,
                changed
            ),
            cancellationToken
        );
    }

    // A Reprocess is the chunked Process started at the oldest GPS fix, writing
    // with RefreshDerived. A dry pass first (the whole range in one) counts
    // what the Owner would lose; then the chunks are written; the stale ids of
    // the start-of-run listing inside the covered range are deleted once, at
    // the end. Nothing outside that range is ever deleted.
    private async Task<Result<SegmentsRun>> ReprocessAsync(
        SegmentRunRequest request,
        SplitRules rules,
        GpsFixTimeBounds? bounds,
        CancellationToken cancellationToken
    )
    {
        string vesselId = request.VesselId;
        long listStart = Stopwatch.GetTimestamp();
        Result<IReadOnlyList<StoredLegVisibility>> listed =
            await segmentStore.ListVisibilityAsync(vesselId, cancellationToken);
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        IReadOnlyList<StoredLegVisibility> listing = listed.Value;
        logger?.LogInformation(
            "Run {RunId} start listing for {Vessel}: {Listed} segments listed in {ListMs} ms, longest renewal gap {LongestGapMs} ms",
            Lease.RunId,
            vesselId,
            listing.Count,
            (long)Stopwatch.GetElapsedTime(listStart).TotalMilliseconds,
            Lease.LongestGapMs
        );

        HashSet<string>? dryIds = null;
        // The dry pass tells what the Owner would lose. It is skipped when
        // nothing is at stake or the loss is confirmed; the counts then come
        // from the write pass.
        if (
            !request.Apply
            || (!request.ConfirmHiddenLoss && listing.Any(HasOwnerChoice))
        )
        {
            Result<SegmentsRun> dry = await ProcessAsync(
                request.AsDryRun(),
                rules,
                bounds,
                new ReprocessRun(listing),
                cancellationToken
            );
            if (dry.IsFailure)
            {
                return dry.Error;
            }

            HashSet<string> plannedIds = dry
                .Value.Split.Segments.Select(segment => segment.Id)
                .ToHashSet(StringComparer.Ordinal);
            List<StoredLegVisibility> plannedCovered = InRange(
                listing,
                bounds,
                plannedIds
            );
            SegmentsRun planned = WithOwnerCounts(
                dry.Value with
                {
                    Applied = request.Apply,
                    PinnedEnd = bounds?.Newest,
                    Removed = plannedCovered.Count(item =>
                        !plannedIds.Contains(item.Id)
                    ),
                },
                plannedCovered,
                plannedIds
            );
            if (!request.Apply)
            {
                return planned;
            }

            if (planned.Loss.Total > 0)
            {
                return Error.Validation("confirm", LossMessage(planned.Loss));
            }

            dryIds = plannedIds;
        }

        ReprocessRun state = new(listing);
        Result<SegmentsRun> applied = await ProcessAsync(
            request,
            rules,
            bounds,
            state,
            cancellationToken
        );
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        // Once, at the end, by id, and only inside the range the run covered
        // (a segment outside it is never deleted); a failed delete fails the
        // run.
        HashSet<string> writtenIds = [.. state.WrittenIds];
        WarnWhenAKeptChoiceIsNotWritten(listing, dryIds, writtenIds);
        List<StoredLegVisibility> covered = InRange(
            listing,
            bounds,
            writtenIds
        );
        List<string> staleIds =
        [
            .. covered
                .Select(item => item.Id)
                .Where(id => !state.Wrote(id))
                .Concat(state.SupersededIds)
                .Distinct(StringComparer.Ordinal),
        ];
        long deleteStart = Stopwatch.GetTimestamp();
        Result<int> removed = await segmentStore.DeleteAsync(
            vesselId,
            staleIds,
            CancellationToken.None
        );
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        logger?.LogInformation(
            "Run {RunId} end delete for {Vessel}: {Deleted} segments deleted in {DeleteMs} ms, longest renewal gap {LongestGapMs} ms",
            Lease.RunId,
            vesselId,
            removed.Value,
            (long)Stopwatch.GetElapsedTime(deleteStart).TotalMilliseconds,
            Lease.LongestGapMs
        );

        SegmentsRun total = WithOwnerCounts(
            applied.Value with
            {
                Removed = removed.Value,
                PinnedEnd = bounds?.Newest,
            },
            covered,
            writtenIds
        );
        await AppendAuditAsync(
            request,
            Trim(timeProvider.GetUtcNow()),
            total.RecordId,
            total.Written,
            total.HiddenByOverlap > 0 || total.HiddenStaysByOverlap > 0,
            total.StayKindsByOverlap > 0,
            total.StayPlacesByOverlap > 0,
            removed.Value,
            CancellationToken.None
        );

        // A GPS fix with a time up to the pinned end that arrived while this
        // ran may not have been read, and the next run may start after it.
        // The writes are done, so a failed count is reported, never fails the
        // Reprocess: it is taken as one owed GPS fix, so a Reprocess is asked for.
        if (bounds is null)
        {
            return total;
        }

        Result<int> count = await gpsFixStore.CountUpToAsync(
            vesselId,
            bounds.Newest,
            CancellationToken.None
        );
        return count.IsFailure
            ? total with
            {
                LateDuringRun = 1,
                LateCheckFailed = true,
            }
            : total with
            {
                LateDuringRun = Math.Max(0, count.Value - state.GpsFixesRead),
            };
    }

    // The loss count assumed the dry pass's ids; one it treated as kept that
    // the write pass did not write is about to be deleted, so say so loudly.
    private void WarnWhenAKeptChoiceIsNotWritten(
        IReadOnlyList<StoredLegVisibility> listing,
        HashSet<string>? dryIds,
        HashSet<string> writtenIds
    )
    {
        if (dryIds is null)
        {
            return;
        }

        string[] missing =
        [
            .. listing
                .Where(item =>
                    HasOwnerChoice(item)
                    && dryIds.Contains(item.Id)
                    && !writtenIds.Contains(item.Id)
                )
                .Select(item => item.Id),
        ];
        if (missing.Length > 0)
        {
            logger?.LogError(
                "Run {RunId}: {Count} Owner choices the loss count treated as kept were not written and will be deleted: {Ids}",
                Lease.RunId,
                missing.Length,
                string.Join(", ", missing)
            );
        }
    }

    // The listed segments this run covers: the span lies inside the oldest
    // GPS fix to the pinned end; one that straddles or lies outside is kept. A
    // document with no readable start and end is covered whenever a range
    // exists; with one bound readable, that bound must lie inside the range.
    private static List<StoredLegVisibility> InRange(
        IReadOnlyList<StoredLegVisibility> listing,
        GpsFixTimeBounds? bounds,
        HashSet<string> newIds
    ) =>
        [
            .. listing.Where(item =>
                newIds.Contains(item.Id)
                || (bounds is not null && IsInside(item, bounds))
            ),
        ];

    private static bool IsInside(
        StoredLegVisibility item,
        GpsFixTimeBounds bounds
    )
    {
        DateTimeOffset readEnd = ReadEndOf(bounds);
        return (item.Start, item.End) switch
        {
            (null, null) => true,
            ({ } start, null) => start >= bounds.Oldest && start < readEnd,
            (null, { } end) => end >= bounds.Oldest && end < readEnd,
            ({ } start, { } end) => start >= bounds.Oldest && end < readEnd,
        };
    }

    // Something the Owner set (or an old-shape document that may hold it).
    private static bool HasOwnerChoice(StoredLegVisibility item) =>
        !item.PublicVisible
        || item.StayKindUnreadable
        || item.PlaceUnreadable
        || item.StayKindSource == ValueSource.Owner
        || item.PlaceSource == ValueSource.Owner;

    // The counts of the Owner's choices that a run producing these ids leaves
    // without a segment of the same id.
    private static SegmentsRun WithOwnerCounts(
        SegmentsRun run,
        IReadOnlyList<StoredLegVisibility> listing,
        HashSet<string> newIds
    )
    {
        StayChoices tally = StayChoices.FromListing(listing, newIds);
        List<StoredLegVisibility> hiddenLegs =
        [
            .. listing.Where(item =>
                !item.PublicVisible
                && Segment.KindOfId(item.Id) != SegmentKind.Stay
            ),
        ];
        int hiddenKept = hiddenLegs.Count(item => newIds.Contains(item.Id));
        return run with
        {
            HiddenKept = hiddenKept,
            HiddenLost = hiddenLegs.Count - hiddenKept,
            HiddenStaysKept = tally.HiddenKept,
            HiddenStaysLost = tally.HiddenLost,
            StayKindsKept = tally.KindsKept,
            StayKindsLost = tally.KindsLost,
            StayPlacesKept = tally.PlacesKept,
            StayPlacesLost = tally.PlacesLost,
        };
    }

    public static string HiddenLossMessage(int lost) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{lost} hidden {(lost == 1 ? "passage has" : "passages have")} no matching leg after this reprocess (no leg starts at the same time). A leg over the same time is hidden in its place; a hidden passage whose time cannot be read is removed, and its replacement is NOT hidden unless it overlaps a hidden leg whose time can be read. Check the passages afterwards and hide again any that you want hidden. Confirm to reprocess anyway."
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
                $"{string.Join(" and ", what)} would be lost: no stay after this reprocess starts at the same time. A stay over the same time takes its place; check the stays afterwards and set again any that you want. Confirm to reprocess anyway."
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
            PinnedEnd = second.PinnedEnd ?? first.PinnedEnd,
            LateDuringRun = first.LateDuringRun + second.LateDuringRun,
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

    // What the store would do: a Reprocess knows only the listing (no stored
    // document is read), so an id in it counts as updated.
    private static SegmentWriteCounts Plan(
        IReadOnlyList<Segment> segments,
        Dictionary<string, StoredChoice> existing,
        Dictionary<string, Segment> existingById
    )
    {
        int created = 0,
            updated = 0,
            unchanged = 0;
        foreach (
            Segment? segment in segments.Select(SegmentChecks.ToStoredPrecision)
        )
        {
            if (existingById.TryGetValue(segment.Id, out Segment? stored))
            {
                if (stored == SegmentChecks.KeepOwnerChoices(segment, stored))
                {
                    unchanged++;
                }
                else
                {
                    updated++;
                }
            }
            else if (existing.ContainsKey(segment.Id))
            {
                updated++;
            }
            else
            {
                created++;
            }
        }

        return new SegmentWriteCounts(created, updated, unchanged);
    }

    private static DateTimeOffset Trim(DateTimeOffset value) =>
        StoredInstant.FromEpochMilliseconds(
            StoredInstant.ToEpochMilliseconds(value)
        );
}
