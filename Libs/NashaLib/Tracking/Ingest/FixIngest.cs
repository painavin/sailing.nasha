/*
 * Module Name
 *
 *      FixIngest.cs
 *
 * Abstract
 *
 *      The one ingest core (decision #84): every door (import, check-in, poller, simulator) hands it parsed fixes and gets
 *      the same validation, dedupe, chunked write, raw payload and audit rules (T4, T5, X4). Out-of-order, late and repeated
 *      delivery is harmless: ids are deterministic, time is the fix's own, and a repeat writes nothing.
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


namespace NashaLib.Tracking;

public sealed partial class FixIngest(
    IFixStore store, IRawPayloadStore rawStore, IAuditLog auditLog, TimeProvider timeProvider, IProcessRequests? processRequests = null) : IFixIngest
{
    // Fixes per store call; the Cosmos store groups them by partition and batches itself. Documented in position-data.md.
    public const int ChunkSize = 2000;

    // A raw payload larger than this is refused rather than held in memory and compressed.
    public const int MaxRawPayloadBytes = 64 * 1024 * 1024;

    [GeneratedRegex(@"^[a-z0-9][a-z0-9:_.-]{0,99}$", RegexOptions.CultureInvariant)]
    private static partial Regex RequestedByPattern();

    internal readonly record struct Accepted(IReadOnlyList<PositionFix> Fixes, IReadOnlyDictionary<FixRejectReason, int> Rejected);

    public async Task<Result<FixIngestResult>> IngestAsync(FixIngestRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var startedAt = timeProvider.GetTimestamp();
        var now = timeProvider.GetUtcNow();

        // 1: a bad request or fix refuses everything before anything is read or written.
        if (Validate(request) is { } invalid)
        {
            return invalid;
        }

        var accepted = Classify(request, now);
        var ready = await store.CheckReadyAsync(cancellationToken);
        if (ready.IsFailure)
        {
            return ready.Error;
        }

        // 2
        var stored = await ReadStoredIdsAsync(request.Source, accepted.Fixes, cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        var toWrite = accepted.Fixes.Where(fix => !stored.Value.Contains(fix.Id)).ToList();
        var result = new FixIngestResult
        {
            DryRun = request.DryRun,
            Received = request.Fixes.Count,
            Rejected = accepted.Rejected,
            AlreadyStored = accepted.Fixes.Count - toWrite.Count,
            ToWrite = toWrite.Count,
            Written = 0,
            WriteDuplicates = 0,
            FirstFix = accepted.Fixes.Count > 0 ? accepted.Fixes[0].Time : null,
            LastFix = accepted.Fixes.Count > 0 ? accepted.Fixes[^1].Time : null,
        };
        if (request.DryRun)
        {
            return result with { Elapsed = timeProvider.GetElapsedTime(startedAt) };
        }

        // 4 comes before 3: a written fix must point at a payload that exists, and the name is the content hash so a retry reuses it.
        var raw = await KeepRawAsync(request, now, cancellationToken);
        if (raw.IsFailure)
        {
            return raw.Error;
        }

        if (raw.Value is { } kept)
        {
            toWrite = [.. toWrite.Select(fix => fix with { RawRef = $"{kept.Name}#{fix.SourceFixId}" })];
        }

        // 3
        var writeStartedAt = timeProvider.GetTimestamp();
        var written = await WriteInChunksAsync(toWrite, cancellationToken);
        if (written.IsFailure)
        {
            return written.Error;
        }

        var writeElapsed = timeProvider.GetElapsedTime(writeStartedAt);

        // 5
        await AppendAuditAsync(request, written.Value.Written, now, cancellationToken);

        // D8: new fixes mean the legs, public passages and stats are out of date. Duplicates alone change nothing, so ask for nothing.
        if (written.Value.Written > 0 && processRequests is not null)
        {
            await processRequests.RequestAsync(request.Source.VesselId, cancellationToken);
        }

        return result with
        {
            Written = written.Value.Written,
            WriteDuplicates = written.Value.Duplicates,
            RawPayloadName = raw.Value?.Name,
            RawBytesKept = raw.Value?.Bytes ?? 0,
            RawPayloadCreated = raw.Value is { AlreadyStored: false },
            WriteElapsed = writeElapsed,
            Elapsed = timeProvider.GetElapsedTime(startedAt),
        };
    }

    // The rules the store applies, plus the request's own; says which rule and how many, never a value.
    internal static Error? Validate(FixIngestRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!Vessels.IsKnown(request.Source.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        if (!RequestedByPattern().IsMatch(request.RequestedBy))
        {
            return Error.Validation("RequestedBy must be a short lower-case label such as 'cli' or 'poller:inreach-1'.");
        }

        if (request.RawPayload is { } payload && (payload.Content.IsEmpty || payload.Content.Length > MaxRawPayloadBytes))
        {
            return Error.Validation($"A raw payload must be 1 byte to {MaxRawPayloadBytes} bytes.");
        }

        var broken = request.Fixes.Select(fix => RuleBroken(fix, request.Source)).OfType<string>().ToList();
        if (broken.Count == 0)
        {
            return null;
        }

        var rules = string.Join(
            " ",
            broken.GroupBy(message => message, StringComparer.Ordinal)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .Take(3)
                .Select(group => $"{group.Key} ({group.Count().ToString(CultureInfo.InvariantCulture)})"));
        return Error.Validation(
            $"{broken.Count.ToString(CultureInfo.InvariantCulture)} of {request.Fixes.Count.ToString(CultureInfo.InvariantCulture)} fix(es) broke a rule, so nothing was written. {rules}");
    }

    private static string? RuleBroken(PositionFix fix, SourceDescriptor source) =>
        fix.Check()?.Message
            ?? (fix.VesselId == source.VesselId && fix.Source == source.Source && fix.SourceKind == source.Kind
                ? null
                : "A fix does not match the request's vessel, source or source kind.");

    // Leaves out fixes before the cutoff, in the future, or repeated in the request; the rest are oldest first.
    internal static Accepted Classify(FixIngestRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);

        var rejected = new SortedDictionary<FixRejectReason, int>();
        var kept = new List<PositionFix>(request.Fixes.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fix in request.Fixes.OrderBy(fix => fix.Time).ThenBy(fix => fix.Id, StringComparer.Ordinal))
        {
            if (request.NotBefore is { } cutoff && fix.Time < cutoff)
            {
                Count(rejected, FixRejectReason.BeforeCutoff);
            }
            else if (fix.IsInFuture(now))
            {
                Count(rejected, FixRejectReason.InFuture);
            }
            else if (!seen.Add(fix.Id))
            {
                Count(rejected, FixRejectReason.DuplicateInRequest);
            }
            else
            {
                kept.Add(fix);
            }
        }

        return new Accepted(kept, rejected);
    }

    // One range read over the fixes' own time span for this vessel and source, so a push of a few fixes reads a few rows.
    internal async Task<Result<HashSet<string>>> ReadStoredIdsAsync(
        SourceDescriptor source, IReadOnlyList<PositionFix> oldestFirst, CancellationToken cancellationToken)
    {
        if (oldestFirst.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        // Stored times are whole milliseconds, so the span is cut to them; To is exclusive.
        var from = DateTimeOffset.FromUnixTimeMilliseconds(oldestFirst[0].Time.ToUnixTimeMilliseconds());
        var to = DateTimeOffset.FromUnixTimeMilliseconds(oldestFirst[^1].Time.ToUnixTimeMilliseconds()).AddMilliseconds(1);
        var existing = await store.ReadAsync(new FixRangeQuery(source.VesselId, from, to) { Source = source.Source }, cancellationToken);
        return existing.IsFailure
            ? existing.Error
            : existing.Value.Select(fix => fix.Id).ToHashSet(StringComparer.Ordinal);
    }

    internal async Task<Result<FixWriteCounts>> WriteInChunksAsync(IReadOnlyList<PositionFix> fixes, CancellationToken cancellationToken)
    {
        var total = new FixWriteCounts(0, 0);
        for (var chunkStart = 0; chunkStart < fixes.Count; chunkStart += ChunkSize)
        {
            var written = await store.WriteAsync(fixes.Skip(chunkStart).Take(ChunkSize).ToList(), cancellationToken);
            if (written.IsFailure)
            {
                return written.Error;
            }

            total += written.Value;
        }

        return total;
    }

    // The name's date is the UTC date of the earliest fix handed in (not of those later rejected, so a --since doesn't rename the file), else receipt.
    internal async Task<Result<StoredRawPayload?>> KeepRawAsync(FixIngestRequest request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (request.RawPayload is not { } payload)
        {
            return (StoredRawPayload?)null;
        }

        var date = request.Fixes.Count > 0 ? request.Fixes.Min(fix => fix.Time) : now;
        var stored = await rawStore.PutAsync(new RawPayloadUpload(request.Source.Source, date, payload), cancellationToken);
        return stored.IsFailure ? stored.Error : (StoredRawPayload?)stored.Value;
    }

    // X4: one entry per request that wrote, counts only; a failed append throws so the caller sees it.
    internal async Task AppendAuditAsync(FixIngestRequest request, int written, DateTimeOffset now, CancellationToken cancellationToken)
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
                request.Source.Kind == FixSourceKind.Import ? AuditActions.TelemetryImport : AuditActions.TelemetryIngest,
                "fixes",
                request.Source.Source,
                [$"written:{written.ToString(CultureInfo.InvariantCulture)}"]),
            cancellationToken);
    }

    private static void Count(SortedDictionary<FixRejectReason, int> counts, FixRejectReason reason) =>
        counts[reason] = counts.GetValueOrDefault(reason) + 1;
}
