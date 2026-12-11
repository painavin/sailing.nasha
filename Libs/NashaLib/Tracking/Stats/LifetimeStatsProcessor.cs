/*
 * Module Name
 *
 *      LifetimeStatsProcessor.cs
 *
 * Abstract
 *
 *      Reads the stored public passages record (only while it matches the current settings and segments, else nothing is
 *      published), counts the passages that ended by the UTC day cutoff at or before now minus the public delay, works out the
 *      lifetime stats and stores them (L9, S3). A dry run unless asked to apply; an apply writes one audit
 *      entry (X4). It never rebuilds the segments. The CLI verb and the processing run call this.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using NashaLib.Common;
using NashaLib.Settings;


namespace NashaLib.Tracking;

public sealed record LifetimeStatsRun(LifetimeStats Stats, LifetimeStats? Previous, int LegsRead, bool Applied)
{
    public SegmentFreshness Freshness { get; init; } = new(null, null);

    public string RecordId { get; init; } = string.Empty;

    // The numbers differ from what was stored (or nothing was stored yet).
    public bool Changed => !Stats.SameResultAs(Previous);
}

public sealed class LifetimeStatsProcessor(
    IGpsFixStore gpsFixStore,
    ISegmentStore segmentStore,
    ILifetimeStatsStore statsStore,
    IPublicPassagesStore passagesStore,
    IAuditLog auditLog,
    IOptionsMonitor<PublicTrackingOptions> publicOptions,
    IOptionsMonitor<LifetimeStatsOptions> statsOptions,
    IOptionsMonitor<SegmentOptions> segmentOptions,
    ISettingsReader settings,
    TimeProvider timeProvider)
{
    public async Task<Result<LifetimeStatsRun>> RunAsync(string vesselId, bool apply, string actor, CancellationToken cancellationToken)
    {
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // X4: the audit names who ran it, so a blank actor is refused before anything is read or written.
        if (apply && string.IsNullOrWhiteSpace(actor))
        {
            return Error.Validation("An applied run needs the name of whoever ran it.");
        }

        // The start date and the delay are the owner's settings: reload them, and stop if the store can't be read or never loaded.
        var loaded = await settings.RefreshAsync(cancellationToken);
        if (!loaded.HasLoaded)
        {
            throw new InvalidOperationException("The owner's settings never loaded; refusing to compute the public stats on the catalog defaults.");
        }

        var now = Trim(timeProvider.GetUtcNow());
        var since = statsOptions.CurrentValue.Since;
        var cutoff = LifetimeStatsCalculator.PublicCutoff(now, publicOptions.CurrentValue.Delay);

        var listed = await segmentStore.ListAsync(vesselId, new SegmentRange(), cancellationToken);
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        // S3: only whole Legs that ended by the cutoff count. Legs of another splitter version would overlap the current ones.
        var legs = listed.Value.Where(segment => segment.Kind == SegmentKind.Leg).ToList();
        if (legs.Any(leg => leg.SplitterVersion != segmentOptions.CurrentValue.SplitterVersion))
        {
            return Error.Conflict(PublicPassagesProcessor.OtherVersionMessage);
        }

        // S3: miles are the published passages' miles. A record the public no longer sees (stamp mismatch) counts as nothing.
        var published = await passagesStore.GetAsync(vesselId, cancellationToken);
        if (published.IsFailure)
        {
            return published.Error;
        }

        var record = published.Value;
        if (record is not null && record.Stamp != PublicPassagesStamp.Of(publicOptions.CurrentValue, segmentOptions.CurrentValue.SplitterVersion, SegmentSetFingerprint.Of(legs)))
        {
            record = null;
        }

        var stats = LifetimeStatsCalculator.Calculate(new LifetimeStatsRequest(record?.Passages ?? [], record?.DroppedOldestDistanceM ?? 0, since, cutoff, now));
        var newest = await GpsFixReads.ReadNewestAsync(gpsFixStore, vesselId, DateTimeOffset.MaxValue, now, cancellationToken);
        if (newest.IsFailure)
        {
            return newest.Error;
        }

        var previous = await statsStore.GetAsync(vesselId, cancellationToken);
        if (previous.IsFailure)
        {
            return previous.Error;
        }

        var run = new LifetimeStatsRun(stats, previous.Value, legs.Count, apply)
        {
            RecordId = $"{LifetimeStats.DocumentType}:{vesselId}",
            Freshness = SegmentFreshness.Of(listed.Value, newest.Value),
        };
        if (!apply)
        {
            return run;
        }

        var saved = await statsStore.UpsertAsync(vesselId, stats, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        // X4: field names only. A failed append throws, so the caller never sees a quiet success.
        await auditLog.AppendAsync(
            new AuditEntry(now, actor, vesselId, AuditActions.StatsLifetimeCompute, LifetimeStats.DocumentType, run.RecordId, ChangedCounters(stats, previous.Value)),
            cancellationToken);
        return run;
    }

    private static DateTimeOffset Trim(DateTimeOffset value) => StoredInstant.FromEpochMilliseconds(StoredInstant.ToEpochMilliseconds(value));

    private static List<string> ChangedCounters(LifetimeStats stats, LifetimeStats? previous)
    {
        var changed = new List<string>();
        void Add(string counter, bool differs)
        {
            if (differs)
            {
                changed.Add(counter);
            }
        }

        Add(LifetimeCounters.MilesSailed, previous is null || stats.MilesSailedNm != previous.MilesSailedNm);
        Add(LifetimeCounters.Passages, previous is null || stats.Passages != previous.Passages);
        Add(LifetimeCounters.NightsAtAnchor, previous is null || stats.NightsAtAnchor != previous.NightsAtAnchor);
        Add(LifetimeCounters.NightsOnMooring, previous is null || stats.NightsOnMooring != previous.NightsOnMooring);
        Add(LifetimeCounters.NightsInMarina, previous is null || stats.NightsInMarina != previous.NightsInMarina);
        Add(LifetimeCounters.CountriesVisited, previous is null || stats.CountriesVisited != previous.CountriesVisited);
        return changed;
    }
}
