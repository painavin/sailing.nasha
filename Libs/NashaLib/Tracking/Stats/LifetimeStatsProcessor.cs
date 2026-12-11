/*
 * Module Name
 *
 *      LifetimeStatsProcessor.cs
 *
 * Abstract
 *
 *      Reads the fixes from the public start to the UTC day cutoff at or before now minus the public delay, works out the lifetime stats and stores them
 *      (L9, S3). A dry run unless asked to apply; an apply writes one audit entry (X4). The CLI verb and, later, the
 *      timer in NashaFn call this; it holds no schedule itself.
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

public sealed record LifetimeStatsRun(LifetimeStats Stats, LifetimeStats? Previous, int FixesRead, bool Applied)
{
    public string RecordId { get; init; } = string.Empty;

    // The numbers differ from what was stored (or nothing was stored yet).
    public bool Changed => !Stats.SameResultAs(Previous);
}

public sealed class LifetimeStatsProcessor(
    IFixStore fixStore,
    ILifetimeStatsStore statsStore,
    IAuditLog auditLog,
    IOptionsMonitor<PublicTrackingOptions> publicOptions,
    IOptionsMonitor<LifetimeStatsOptions> statsOptions,
    ISettingsReader settings,
    TimeProvider timeProvider)
{
    // Reads go in windows so one query never has to hold years of fixes.
    public static readonly TimeSpan ReadWindow = TimeSpan.FromDays(31);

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

        // S3: only fixes at least the delay old; the read end is exclusive, so one millisecond past the cutoff keeps it in.
        var fixes = new List<PositionFix>();
        var windowStart = since;
        var readEnd = cutoff.AddMilliseconds(1);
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

        var stats = LifetimeStatsCalculator.Calculate(new LifetimeStatsRequest(fixes, since, cutoff, now));
        var previous = await statsStore.GetAsync(vesselId, cancellationToken);
        if (previous.IsFailure)
        {
            return previous.Error;
        }

        var run = new LifetimeStatsRun(stats, previous.Value, fixes.Count, apply) { RecordId = $"{LifetimeStats.DocumentType}:{vesselId}" };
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
