/*
 * Module Name
 *
 *      LifetimeStatsProcessor.cs
 *
 * Abstract
 *
 *      Reads only the stored segments: counts every Leg from the start date, the open one included, with no delay, works
 *      out the lifetime stats and stores them (L9, S3). It does not read the public passages or apply zones. A dry run unless asked to apply; an apply writes one audit entry (X4). It never rebuilds the segments.
 *      The CLI verb and the processing run call this.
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
    IAuditLog auditLog,
    IOptionsMonitor<LifetimeStatsOptions> statsOptions,
    SplitRulesSource rulesSource,
    ISettingsReader settings,
    TimeProvider timeProvider)
{
    public const string OtherVersionMessage = "Segments of another splitter version are stored; run tracking process with --rebuild before the lifetime stats.";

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
        SettingsSnapshot loaded = await settings.RefreshAsync(cancellationToken);
        if (!loaded.HasLoaded)
        {
            throw new InvalidOperationException("The owner's settings never loaded; refusing to compute the public stats on the catalog defaults.");
        }

        DateTimeOffset now = Trim(timeProvider.GetUtcNow());
        DateTimeOffset since = statsOptions.CurrentValue.Since;

        Result<IReadOnlyList<Segment>> listed = await segmentStore.ListAsync(vesselId, new SegmentRange(), cancellationToken);
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        // Only closed Legs wholly inside the window count, with zones and the hold-back not applied. Segments of another splitter version would overlap the current ones.
        List<Segment> legs = listed.Value.Where(segment => segment.Kind == SegmentKind.Leg).ToList();
        if (listed.Value.Any(segment => segment.SplitterVersion != rulesSource.Current.SplitterVersion))
        {
            return Error.Conflict(OtherVersionMessage);
        }

        LifetimeStats stats = LifetimeStatsCalculator.Calculate(new LifetimeStatsRequest(listed.Value, since, now) { BoatTimeZone = rulesSource.Current.BoatTimeZone });
        Result<List<GpsFix>> newest = await GpsFixReads.ReadNewestAsync(gpsFixStore, vesselId, DateTimeOffset.MaxValue, now, cancellationToken);
        if (newest.IsFailure)
        {
            return newest.Error;
        }

        Result<LifetimeStats?> previous = await statsStore.GetAsync(vesselId, cancellationToken);
        if (previous.IsFailure)
        {
            return previous.Error;
        }

        LifetimeStatsRun run = new(stats, previous.Value, legs.Count, apply)
        {
            RecordId = $"{LifetimeStats.DocumentType}:{vesselId}",
            Freshness = SegmentFreshness.Of(listed.Value, newest.Value),
        };
        if (!apply)
        {
            return run;
        }

        Result saved = await statsStore.UpsertAsync(vesselId, stats, cancellationToken);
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
        List<string> changed = new();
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
