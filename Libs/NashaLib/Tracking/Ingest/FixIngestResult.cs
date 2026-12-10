/*
 * Module Name
 *
 *      FixIngestResult.cs
 *
 * Abstract
 *
 *      What one ingest request did: counts only, never a position (decision #84).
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

public enum FixRejectReason
{
    // Before FixIngestRequest.NotBefore.
    BeforeCutoff = 1,

    // More than PositionFix.MaxFutureSkew ahead of the clock.
    InFuture = 2,

    // The same source fix id appeared earlier in the same request.
    DuplicateInRequest = 3,
}

public sealed record FixIngestResult
{
    public required bool DryRun { get; init; }

    public required int Received { get; init; }

    public required IReadOnlyDictionary<FixRejectReason, int> Rejected { get; init; }

    // Found by the one range read, before anything was written.
    public required int AlreadyStored { get; init; }

    // New fixes: what a dry run would write and what a real run sent to the store.
    public required int ToWrite { get; init; }

    public required int Written { get; init; }

    // The store answered "already there" for fixes the read had not seen: another writer won the race (T5).
    public required int WriteDuplicates { get; init; }

    // Time of the earliest and latest fix that was not rejected; null when none was.
    public DateTimeOffset? FirstFix { get; init; }

    public DateTimeOffset? LastFix { get; init; }

    public string? RawPayloadName { get; init; }

    // Size of the raw payload as received (uncompressed); 0 when none was kept.
    public long RawBytesKept { get; init; }

    // False when the identical payload was already stored.
    public bool RawPayloadCreated { get; init; }

    public TimeSpan Elapsed { get; init; }

    public TimeSpan WriteElapsed { get; init; }

    public int RejectedTotal => Rejected.Values.Sum();

    public int Accepted => Received - RejectedTotal;

    public int RejectedFor(FixRejectReason reason) => Rejected.GetValueOrDefault(reason);
}
