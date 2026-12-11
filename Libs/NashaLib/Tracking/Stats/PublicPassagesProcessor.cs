/*
 * Module Name
 *
 *      PublicPassagesProcessor.cs
 *
 * Abstract
 *
 *      Reads the fixes from the public start to the newest, picks the passages the public may see (hold-back, delay, privacy
 *      zones) and stores them (S3, S4, S9). A dry run unless asked to apply; an apply writes one audit entry (X4), counts
 *      only. The CLI verb calls this; it holds no schedule and there is no timer yet.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using NashaLib.Common;


namespace NashaLib.Tracking;

public sealed record PublicPassagesRun(PublicPassagesRecord Record, PublicPassagesRecord? Previous, PublicPassagesResult Counts, int FixesRead, bool Applied)
{
    public string RecordId { get; init; } = string.Empty;

    public bool Changed => !Record.SameResultAs(Previous);
}

public sealed class PublicPassagesProcessor(
    IFixStore fixStore,
    IPublicPassagesStore store,
    IAuditLog auditLog,
    IOptions<PublicTrackingOptions> publicOptions,
    IOptions<LifetimeStatsOptions> statsOptions,
    TimeProvider timeProvider)
{
    public const string Actor = "public-passages";

    public static readonly TimeSpan ReadWindow = TimeSpan.FromDays(31);

    public async Task<Result<PublicPassagesRun>> RunAsync(string vesselId, bool apply, CancellationToken cancellationToken)
    {
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        var now = Trim(timeProvider.GetUtcNow());
        var since = statsOptions.Value.Since;
        var options = publicOptions.Value;
        var cutoff = now - options.Delay;

        // Every fix up to the newest the store may hold (a device clock can be a day ahead): the newest fix, not the clock, is
        // the reference for the hold-back, and a leg still going on must be seen whole to be withheld.
        var fixes = new List<PositionFix>();
        var windowStart = since;
        var readEnd = now + PositionFix.MaxFutureSkew;
        while (windowStart < readEnd)
        {
            var windowEnd = windowStart + ReadWindow < readEnd ? windowStart + ReadWindow : readEnd;
            var read = await fixStore.ReadAsync(new FixRangeQuery(vesselId, windowStart, windowEnd), cancellationToken);
            if (read.IsFailure)
            {
                return read.Error;
            }

            fixes.AddRange(read.Value);
            windowStart = windowEnd;
        }

        var built = PublicPassagesBuilder.Build(new PublicPassagesRequest(fixes, since, cutoff)
        {
            HoldBackNm = options.HoldBackNm,
            Zones = options.ZoneAreas(),
        });
        var record = new PublicPassagesRecord(built.Passages, since, cutoff, now);
        var previous = await store.GetAsync(vesselId, cancellationToken);
        if (previous.IsFailure)
        {
            return previous.Error;
        }

        var run = new PublicPassagesRun(record, previous.Value, built, fixes.Count, apply) { RecordId = $"{PublicPassagesRecord.DocumentType}:{vesselId}" };
        if (!apply)
        {
            return run;
        }

        var saved = await store.UpsertAsync(vesselId, record, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        // X4: field names only, no counts of what was withheld and no position. A failed append throws.
        await auditLog.AppendAsync(
            new AuditEntry(now, Actor, vesselId, AuditActions.PublicPassagesCompute, PublicPassagesRecord.DocumentType, run.RecordId, run.Changed ? ["passages"] : []),
            cancellationToken);
        return run;
    }

    private static DateTimeOffset Trim(DateTimeOffset value) => StoredInstant.FromEpochMilliseconds(StoredInstant.ToEpochMilliseconds(value));
}
