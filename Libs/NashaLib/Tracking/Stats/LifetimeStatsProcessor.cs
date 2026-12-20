/*
 * Module Name
 *
 *      LifetimeStatsProcessor.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      Reads only the stored segments: counts every Leg from the start date,
 *      the open one included, with no delay, works out the lifetime stats and
 *      stores them. It does not read the public passages or apply zones. A dry
 *      run unless asked to apply; an apply writes one audit entry. It never
 *      reprocesses the segments. The CLI verb and the processing run call this.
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

public sealed record LifetimeStatsRun(
    LifetimeStats Stats,
    LifetimeStats? Previous,
    int LegsRead,
    bool Applied
)
{
    public SegmentFreshness Freshness { get; init; } = new(null, null);

    public string RecordId { get; init; } = string.Empty;

    // The numbers differ from what was stored (or nothing was stored yet).
    public bool Changed => !Stats.SameResultAs(Previous);
}

public sealed class LifetimeStatsRunRequest(string vesselId, string actor)
{
    public string VesselId { get; } =
        vesselId ?? throw new ArgumentNullException(nameof(vesselId));

    public string Actor { get; } =
        actor ?? throw new ArgumentNullException(nameof(actor));

    public bool Apply { get; init; }

    // False for a recount that only needs the stored segments: no GPS fix is
    // read.
    public bool WithFreshness { get; init; } = true;

    // A hand run: "cli" puts `source:cli` on the audit entry, so a hand run has
    // one entry of the same shape as the passage log's.
    public string? Source { get; init; }

    // The lock the run holds; every store call renews it.
    public IRunLease? Lease { get; init; }
}

public sealed class LifetimeStatsProcessor(
    IGpsFixStore gpsFixStore,
    ISegmentStore segmentStore,
    ILifetimeStatsStore statsStore,
    IAuditLog auditLog,
    IOptionsMonitor<LifetimeStatsOptions> statsOptions,
    ISettingsReader settings,
    TimeProvider timeProvider
)
{
    internal bool Leased { get; init; }

    private LifetimeStatsProcessor WithLease(IRunLease lease) =>
        new(
            new LeasedGpsFixStore(gpsFixStore, lease),
            new LeasedSegmentStore(segmentStore, lease),
            new LeasedStatsStore(statsStore, lease),
            new LeasedAuditLog(auditLog, lease),
            statsOptions,
            new LeasedSettingsReader(settings, lease),
            timeProvider
        )
        {
            Leased = true,
        };

    public Task<Result<LifetimeStatsRun>> RunAsync(
        string vesselId,
        bool apply,
        string actor,
        CancellationToken cancellationToken
    ) =>
        RunAsync(
            new LifetimeStatsRunRequest(vesselId, actor) { Apply = apply },
            cancellationToken
        );

    public async Task<Result<LifetimeStatsRun>> RunAsync(
        LifetimeStatsRunRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Lease is { } lease && !Leased)
        {
            return await WithLease(lease).RunAsync(request, cancellationToken);
        }

        string vesselId = request.VesselId;
        bool apply = request.Apply;
        string actor = request.Actor;
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // The audit names who ran it, so a blank actor is refused before
        // anything is read or written.
        if (apply && string.IsNullOrWhiteSpace(actor))
        {
            return Error.Validation(
                "An applied run needs the name of whoever ran it."
            );
        }

        // The start date and the delay are the owner's settings: reload them,
        // and stop if the store can't be read or never loaded.
        SettingsSnapshot loaded = await settings.RefreshAsync(
            cancellationToken
        );
        if (!loaded.HasLoaded)
        {
            throw new InvalidOperationException(
                "The owner's settings never loaded; refusing to compute the public stats on the catalog defaults."
            );
        }

        DateTimeOffset now = Trim(timeProvider.GetUtcNow());
        DateTimeOffset since = statsOptions.CurrentValue.Since;

        Result<IReadOnlyList<Segment>> listed = await segmentStore.ListAsync(
            vesselId,
            new SegmentRange(),
            cancellationToken
        );
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        // Only closed Legs wholly inside the window count, with zones and the
        // hold-back not applied.
        List<Segment> legs = listed
            .Value.Where(segment => segment.Kind == SegmentKind.Leg)
            .ToList();
        LifetimeStats stats = LifetimeStatsCalculator.Calculate(
            new LifetimeStatsRequest(listed.Value, since, now)
        );

        // Freshness is only for a person at the command line; the queue's
        // recount reads no GPS fix at all.
        List<GpsFix> newestGpsFixes = [];
        if (request.WithFreshness)
        {
            Result<List<GpsFix>> newest = await GpsFixReads.ReadNewestAsync(
                gpsFixStore,
                vesselId,
                DateTimeOffset.MaxValue,
                now,
                cancellationToken
            );
            if (newest.IsFailure)
            {
                return newest.Error;
            }

            newestGpsFixes = newest.Value;
        }

        Result<LifetimeStats?> previous = await statsStore.GetAsync(
            vesselId,
            cancellationToken
        );
        if (previous.IsFailure)
        {
            return previous.Error;
        }

        LifetimeStatsRun run = new(stats, previous.Value, legs.Count, apply)
        {
            RecordId = $"{LifetimeStats.DocumentType}:{vesselId}",
            Freshness = request.WithFreshness
                ? SegmentFreshness.Of(listed.Value, newestGpsFixes)
                : new SegmentFreshness(null, null),
        };
        if (!apply)
        {
            return run;
        }

        Result saved = await statsStore.UpsertAsync(
            vesselId,
            stats,
            cancellationToken
        );
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        // Field names only. A failed append throws, so the caller never sees a
        // quiet success.
        await auditLog.AppendAsync(
            new AuditEntry(
                now,
                actor,
                vesselId,
                AuditActions.StatsLifetimeCompute,
                LifetimeStats.DocumentType,
                run.RecordId,
                request.Source is { } source
                    ?
                    [
                        $"source:{source}",
                        .. ChangedCounters(stats, previous.Value),
                    ]
                    : ChangedCounters(stats, previous.Value)
            ),
            cancellationToken
        );
        return run;
    }

    private static DateTimeOffset Trim(DateTimeOffset value) =>
        StoredInstant.FromEpochMilliseconds(
            StoredInstant.ToEpochMilliseconds(value)
        );

    private static List<string> ChangedCounters(
        LifetimeStats stats,
        LifetimeStats? previous
    )
    {
        List<string> changed = new();
        void Add(string counter, bool differs)
        {
            if (differs)
            {
                changed.Add(counter);
            }
        }

        Add(
            LifetimeCounters.MilesSailed,
            previous is null || stats.MilesSailedNm != previous.MilesSailedNm
        );
        Add(
            LifetimeCounters.Passages,
            previous is null || stats.Passages != previous.Passages
        );
        Add(
            LifetimeCounters.NightsAtAnchor,
            previous is null || stats.NightsAtAnchor != previous.NightsAtAnchor
        );
        Add(
            LifetimeCounters.NightsOnMooring,
            previous is null
                || stats.NightsOnMooring != previous.NightsOnMooring
        );
        Add(
            LifetimeCounters.NightsInMarina,
            previous is null || stats.NightsInMarina != previous.NightsInMarina
        );
        Add(
            LifetimeCounters.NightsOnPassage,
            previous is null
                || stats.NightsOnPassage != previous.NightsOnPassage
        );
        Add(
            LifetimeCounters.DaysSailed,
            previous is null || stats.DaysSailed != previous.DaysSailed
        );
        Add(
            LifetimeCounters.CountriesVisited,
            previous is null
                || stats.CountriesVisited != previous.CountriesVisited
        );
        return changed;
    }
}
