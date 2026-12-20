/*
 * Module Name
 *
 *      GpsFixIngest.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *      docs/architecture/tracking/position-data.md section 1
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The one ingest core: every door (import, check-in, poller, simulator)
 *      hands it parsed GPS fixes and gets the same validation, dedupe, chunked
 *      write, raw payload and audit rules. Out-of-order, late and repeated
 *      delivery is harmless: ids are deterministic, time is the GPS fix's own,
 *      and a repeat writes nothing.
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
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Tracking;

public sealed partial class GpsFixIngest(
    IGpsFixStore store,
    IRawPayloadStore rawStore,
    IAuditLog auditLog,
    TimeProvider timeProvider,
    IProcessRequests? processRequests = null,
    ISegmentStore? segmentStore = null
) : IGpsFixIngest
{
    // GPS fixes per store call; the Cosmos store groups them by partition and
    // batches itself. Documented in tracking/position-data.md.
    [FixedLimit(
        FixedLimitArea.Processing,
        "GPS fixes written to the store in one call",
        "GPS fixes"
    )]
    public const int ChunkSize = 2000;

    // A raw payload larger than this is refused rather than held in memory and
    // compressed.
    [FixedLimit(
        FixedLimitArea.Processing,
        "Largest raw import file accepted; a larger one is refused (64 MiB)",
        "bytes"
    )]
    public const int MaxRawPayloadBytes = 64 * 1024 * 1024;

    [GeneratedRegex(
        @"^[a-z0-9][a-z0-9:_.-]{0,99}$",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex RequestedByPattern();

    internal readonly record struct Accepted(
        IReadOnlyList<GpsFix> GpsFixes,
        IReadOnlyDictionary<GpsFixRejectReason, int> Rejected
    );

    public async Task<Result<GpsFixIngestResult>> IngestAsync(
        GpsFixIngestRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        long startedAt = timeProvider.GetTimestamp();
        DateTimeOffset now = timeProvider.GetUtcNow();

        // 1: a bad request or GPS fix refuses everything before anything is
        // read or written.
        if (Validate(request) is { } invalid)
        {
            return invalid;
        }

        Accepted accepted = Classify(request, now);
        Result ready = await store.CheckReadyAsync(cancellationToken);
        if (ready.IsFailure)
        {
            return ready.Error;
        }

        // 2
        Result<HashSet<string>> stored = await ReadStoredIdsAsync(
            request.Source,
            accepted.GpsFixes,
            cancellationToken
        );
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        List<GpsFix> toWrite = accepted
            .GpsFixes.Where(gpsFix => !stored.Value.Contains(gpsFix.Id))
            .ToList();
        GpsFixIngestResult result = new()
        {
            DryRun = request.DryRun,
            Received = request.GpsFixes.Count,
            Rejected = accepted.Rejected,
            AlreadyStored = accepted.GpsFixes.Count - toWrite.Count,
            ToWrite = toWrite.Count,
            Written = 0,
            WriteDuplicates = 0,
            FirstGpsFix =
                accepted.GpsFixes.Count > 0 ? accepted.GpsFixes[0].Time : null,
            LastGpsFix =
                accepted.GpsFixes.Count > 0 ? accepted.GpsFixes[^1].Time : null,
        };
        if (request.DryRun)
        {
            return result with
            {
                Elapsed = timeProvider.GetElapsedTime(startedAt),
            };
        }

        // The late count is read before anything is written: if the segment
        // read fails, nothing is stored, and a retry still writes, audits and
        // requests. A written GPS fix at or before the end of the newest stored
        // segment is late: ordinary processing starts after that end, so only a
        // Reprocess picks it up.
        int lateCandidates = await CountLateAsync(
            request.Source.VesselId,
            toWrite,
            now,
            cancellationToken
        );

        // 4 comes before 3: a written GPS fix must point at a payload that
        // exists, and the name is the content hash so a retry reuses it.
        Result<StoredRawPayload?> raw = await KeepRawAsync(
            request,
            now,
            cancellationToken
        );
        if (raw.IsFailure)
        {
            return raw.Error;
        }

        if (raw.Value is { } kept)
        {
            toWrite =
            [
                .. toWrite.Select(gpsFix =>
                    gpsFix with
                    {
                        RawRef = $"{kept.Name}#{gpsFix.SourceGpsFixId}",
                    }
                ),
            ];
        }

        // 3
        long writeStartedAt = timeProvider.GetTimestamp();
        Result<GpsFixWriteCounts> written = await WriteInChunksAsync(
            toWrite,
            cancellationToken
        );
        if (written.IsFailure)
        {
            return written.Error;
        }

        TimeSpan writeElapsed = timeProvider.GetElapsedTime(writeStartedAt);

        int late = Math.Min(lateCandidates, written.Value.Written);

        // 5
        await AppendAuditAsync(
            request,
            written.Value.Written,
            late,
            now,
            cancellationToken
        );

        // D8: new GPS fixes mean the legs, public passages and stats are out of
        // date. Duplicates alone change nothing, so ask for nothing.
        if (written.Value.Written > 0 && processRequests is not null)
        {
            await processRequests.RequestAsync(
                request.Source.VesselId,
                late,
                cancellationToken
            );
        }

        return result with
        {
            Written = written.Value.Written,
            WriteDuplicates = written.Value.Duplicates,
            LateGpsFixes = late,
            RawPayloadName = raw.Value?.Name,
            RawBytesKept = raw.Value?.Bytes ?? 0,
            RawPayloadCreated = raw.Value is { AlreadyStored: false },
            WriteElapsed = writeElapsed,
            Elapsed = timeProvider.GetElapsedTime(startedAt),
        };
    }

    // The rules the store applies, plus the request's own; says which rule and
    // how many, never a value.
    internal static Error? Validate(GpsFixIngestRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!Vessels.IsKnown(request.Source.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        if (!RequestedByPattern().IsMatch(request.RequestedBy))
        {
            return Error.Validation(
                "RequestedBy must be a short lower-case label such as 'cli' or 'poller:inreach-1'."
            );
        }

        if (
            request.RawPayload is { } payload
            && (
                payload.Content.IsEmpty
                || payload.Content.Length > MaxRawPayloadBytes
            )
        )
        {
            return Error.Validation(
                $"A raw payload must be 1 byte to {MaxRawPayloadBytes} bytes."
            );
        }

        List<string> broken = request
            .GpsFixes.Select(gpsFix => RuleBroken(gpsFix, request.Source))
            .OfType<string>()
            .ToList();
        if (broken.Count == 0)
        {
            return null;
        }

        string rules = string.Join(
            " ",
            broken
                .GroupBy(message => message, StringComparer.Ordinal)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .Take(3)
                .Select(group =>
                    $"{group.Key} ({group.Count().ToString(CultureInfo.InvariantCulture)})"
                )
        );
        return Error.Validation(
            $"{broken.Count.ToString(CultureInfo.InvariantCulture)} of {request.GpsFixes.Count.ToString(CultureInfo.InvariantCulture)} GPS fix(es) broke a rule, so nothing was written. {rules}"
        );
    }

    private static string? RuleBroken(GpsFix gpsFix, SourceDescriptor source) =>
        gpsFix.Check()?.Message
        ?? (
            gpsFix.VesselId == source.VesselId
            && gpsFix.Source == source.Source
            && gpsFix.SourceKind == source.Kind
                ? null
                : "A GPS fix does not match the request's vessel, source or source kind."
        );

    // Leaves out GPS fixes before the cutoff, in the future, or repeated in the
    // request; the rest are oldest first.
    internal static Accepted Classify(
        GpsFixIngestRequest request,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        SortedDictionary<GpsFixRejectReason, int> rejected = new();
        List<GpsFix> kept = new(request.GpsFixes.Count);
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (
            GpsFix? gpsFix in request
                .GpsFixes.OrderBy(gpsFix => gpsFix.Time)
                .ThenBy(gpsFix => gpsFix.Id, StringComparer.Ordinal)
        )
        {
            if (request.NotBefore is { } cutoff && gpsFix.Time < cutoff)
            {
                Count(rejected, GpsFixRejectReason.BeforeCutoff);
            }
            else if (gpsFix.IsInFuture(now))
            {
                Count(rejected, GpsFixRejectReason.InFuture);
            }
            else if (!seen.Add(gpsFix.Id))
            {
                Count(rejected, GpsFixRejectReason.DuplicateInRequest);
            }
            else
            {
                kept.Add(gpsFix);
            }
        }

        return new Accepted(kept, rejected);
    }

    // One range read over the GPS fixes' own time span for this vessel and
    // source, so a push of a few GPS fixes reads a few rows.
    internal async Task<Result<HashSet<string>>> ReadStoredIdsAsync(
        SourceDescriptor source,
        IReadOnlyList<GpsFix> oldestFirst,
        CancellationToken cancellationToken
    )
    {
        if (oldestFirst.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        // Stored times are whole milliseconds, so the span is cut to them; To
        // is exclusive.
        DateTimeOffset from = DateTimeOffset.FromUnixTimeMilliseconds(
            oldestFirst[0].Time.ToUnixTimeMilliseconds()
        );
        DateTimeOffset to = DateTimeOffset
            .FromUnixTimeMilliseconds(
                oldestFirst[^1].Time.ToUnixTimeMilliseconds()
            )
            .AddMilliseconds(1);
        Result<IReadOnlyList<GpsFix>> existing = await store.ReadAsync(
            new GpsFixRangeQuery(source.VesselId, from, to)
            {
                Source = source.Source,
            },
            cancellationToken
        );
        return existing.IsFailure
            ? existing.Error
            : existing
                .Value.Select(gpsFix => gpsFix.Id)
                .ToHashSet(StringComparer.Ordinal);
    }

    internal async Task<Result<GpsFixWriteCounts>> WriteInChunksAsync(
        IReadOnlyList<GpsFix> gpsFixes,
        CancellationToken cancellationToken
    )
    {
        GpsFixWriteCounts total = new(0, 0);
        for (
            int chunkStart = 0;
            chunkStart < gpsFixes.Count;
            chunkStart += ChunkSize
        )
        {
            Result<GpsFixWriteCounts> written = await store.WriteAsync(
                gpsFixes.Skip(chunkStart).Take(ChunkSize).ToList(),
                cancellationToken
            );
            if (written.IsFailure)
            {
                return written.Error;
            }

            total += written.Value;
        }

        return total;
    }

    // The name's date is the UTC date of the earliest GPS fix handed in (not of
    // those later rejected, so a --since doesn't rename the file), else
    // receipt.
    internal async Task<Result<StoredRawPayload?>> KeepRawAsync(
        GpsFixIngestRequest request,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (request.RawPayload is not { } payload)
        {
            return (StoredRawPayload?)null;
        }

        DateTimeOffset date =
            request.GpsFixes.Count > 0
                ? request.GpsFixes.Min(gpsFix => gpsFix.Time)
                : now;
        Result<StoredRawPayload> stored = await rawStore.PutAsync(
            new RawPayloadUpload(request.Source.Source, date, payload),
            cancellationToken
        );
        return stored.IsFailure
            ? stored.Error
            : (StoredRawPayload?)stored.Value;
    }

    // One entry per request that wrote, counts only; a failed append throws so
    // the caller sees it.
    internal async Task AppendAuditAsync(
        GpsFixIngestRequest request,
        int written,
        int late,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (written == 0)
        {
            return;
        }

        await auditLog.AppendAsync(
            new AuditEntry(
                now,
                request.RequestedBy,
                request.Source.VesselId,
                request.Source.Kind == GpsFixSourceKind.Import
                    ? AuditActions.TelemetryImport
                    : AuditActions.TelemetryIngest,
                "gpsFixes",
                request.Source.Source,
                late > 0
                    ?
                    [
                        $"written:{written.ToString(CultureInfo.InvariantCulture)}",
                        $"late:{late.ToString(CultureInfo.InvariantCulture)}",
                    ]
                    :
                    [
                        $"written:{written.ToString(CultureInfo.InvariantCulture)}",
                    ]
            ),
            cancellationToken
        );
    }

    private async Task<int> CountLateAsync(
        string vesselId,
        IReadOnlyList<GpsFix> toWrite,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (segmentStore is null || toWrite.Count == 0)
        {
            return 0;
        }

        Result<Segment?> newest = await SegmentLookup.LatestStartingAsync(
            segmentStore,
            vesselId,
            now.AddDays(1),
            inclusive: true,
            cancellationToken
        );
        if (newest.IsFailure)
        {
            throw new InvalidOperationException(
                $"The newest segment couldn't be read: {newest.Error.Message}"
            );
        }

        return newest.Value is { } segment
            ? toWrite.Count(gpsFix => gpsFix.Time <= segment.End)
            : 0;
    }

    private static void Count(
        SortedDictionary<GpsFixRejectReason, int> counts,
        GpsFixRejectReason reason
    ) => counts[reason] = counts.GetValueOrDefault(reason) + 1;
}
