/*
 * Module Name
 *
 *      GpsFixIngestResult.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      What one ingest request did: counts only, never a position.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

namespace NashaLib.Tracking;

public enum GpsFixRejectReason
{
    // Before GpsFixIngestRequest.NotBefore.
    BeforeCutoff = 1,

    // More than GpsFix.MaxFutureSkew ahead of the clock.
    InFuture = 2,

    // The same source GPS fix id appeared earlier in the same request.
    DuplicateInRequest = 3,
}

public sealed record GpsFixIngestResult
{
    public required bool DryRun { get; init; }

    public required int Received { get; init; }

    public required IReadOnlyDictionary<
        GpsFixRejectReason,
        int
    > Rejected { get; init; }

    // Found by the one range read, before anything was written.
    public required int AlreadyStored { get; init; }

    // New GPS fixes: what a dry run would write and what a real run sent to the
    // store.
    public required int ToWrite { get; init; }

    public required int Written { get; init; }

    // The store answered "already there" for GPS fixes the read had not seen:
    // another writer won the race.
    public required int WriteDuplicates { get; init; }

    // Time of the earliest and latest GPS fix that was not rejected; null when
    // none was.
    public DateTimeOffset? FirstGpsFix { get; init; }

    public DateTimeOffset? LastGpsFix { get; init; }

    // Written GPS fixes at or before the end of the newest stored segment; only
    // a Reprocess reprocesses them.
    public int LateGpsFixes { get; init; }

    public string? RawPayloadName { get; init; }

    // Size of the raw payload as received (uncompressed); 0 when none was kept.
    public long RawBytesKept { get; init; }

    // False when the identical payload was already stored.
    public bool RawPayloadCreated { get; init; }

    public TimeSpan Elapsed { get; init; }

    public TimeSpan WriteElapsed { get; init; }

    public int RejectedTotal => Rejected.Values.Sum();

    public int Accepted => Received - RejectedTotal;

    public int RejectedFor(GpsFixRejectReason reason) =>
        Rejected.GetValueOrDefault(reason);
}
