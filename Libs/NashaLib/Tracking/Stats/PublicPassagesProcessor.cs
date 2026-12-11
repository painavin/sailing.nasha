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
using NashaLib.Settings;


namespace NashaLib.Tracking;

public sealed record PublicPassagesRun(PublicPassagesRecord Record, PublicPassagesRecord? Previous, PublicPassagesResult Counts, int FixesRead, bool Applied)
{
    public string RecordId { get; init; } = string.Empty;

    public int ZonesConfigured { get; init; }

    public bool Changed => !Record.SameResultAs(Previous);
}

// Apply stores the result; AllowNoZones is the explicit "yes, publish with no privacy zone configured" (S4).
public sealed record PublicPassagesRunOptions
{
    public bool Apply { get; init; }

    public bool AllowNoZones { get; init; }
}

public sealed class PublicPassagesProcessor(
    IFixStore fixStore,
    IPublicPassagesStore store,
    IAuditLog auditLog,
    IOptionsMonitor<PublicTrackingOptions> publicOptions,
    IOptionsMonitor<LifetimeStatsOptions> statsOptions,
    ISettingsReader settings,
    TimeProvider timeProvider)
{
    public const string Actor = "public-passages";

    public static readonly TimeSpan ReadWindow = TimeSpan.FromDays(31);

    public const string NoZonesMessage =
        "No privacy zone is configured (Nasha:Public:PrivacyZones is empty), so every public passage would start and end exactly where the boat was, "
        + "including its home berth. Configure a zone, or pass --allow-no-zones to publish anyway.";

    public async Task<Result<PublicPassagesRun>> RunAsync(string vesselId, PublicPassagesRunOptions run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        var apply = run.Apply;
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // The owner's zones, hold-back and delay come from the settings store. Reload them now and let a store that can't be read (or
        // that never loaded) stop the run: publishing on the catalog defaults would drop every zone. Nothing is published or stored.
        var loaded = await settings.RefreshAsync(cancellationToken);
        if (!loaded.HasLoaded)
        {
            throw new InvalidOperationException("The owner's settings never loaded; refusing to publish passages without the privacy zones.");
        }

        var now = Trim(timeProvider.GetUtcNow());
        var since = statsOptions.CurrentValue.Since;
        var options = publicOptions.CurrentValue;
        var cutoff = now - options.Delay;

        // F1: an apply with no zone publishes the home berth, so it needs an explicit yes. A dry run only reports it.
        if (apply && options.PrivacyZones.Count == 0 && !run.AllowNoZones)
        {
            return Error.Validation("zones", NoZonesMessage);
        }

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
            Now = now,
            HoldBackNm = options.HoldBackNm,
            Zones = options.ZoneAreas(),
        });
        var record = new PublicPassagesRecord(built.Passages, since, cutoff, now) { Stamp = PublicPassagesStamp.Of(options) };
        var previous = await store.GetAsync(vesselId, cancellationToken);
        if (previous.IsFailure)
        {
            return previous.Error;
        }

        var outcome = new PublicPassagesRun(record, previous.Value, built, fixes.Count, apply) { RecordId = $"{PublicPassagesRecord.DocumentType}:{vesselId}", ZonesConfigured = options.PrivacyZones.Count };
        if (!apply)
        {
            return outcome;
        }

        var saved = await store.UpsertAsync(vesselId, record, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        // X4: field names only, no counts of what was withheld and no position. A failed append throws.
        await auditLog.AppendAsync(
            new AuditEntry(now, Actor, vesselId, AuditActions.PublicPassagesCompute, PublicPassagesRecord.DocumentType, outcome.RecordId, outcome.Changed ? ["passages"] : []),
            cancellationToken);
        return outcome;
    }

    private static DateTimeOffset Trim(DateTimeOffset value) => StoredInstant.FromEpochMilliseconds(StoredInstant.ToEpochMilliseconds(value));
}
