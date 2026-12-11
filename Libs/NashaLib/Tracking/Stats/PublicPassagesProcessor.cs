/*
 * Module Name
 *
 *      PublicPassagesProcessor.cs
 *
 * Abstract
 *
 *      Reads the stored Leg segments of the passage log and, for each, its cleaned line, plus the newest GPS fix as the hold-back
 *      reference, picks the passages the public may see (hold-back, delay, privacy zones) and stores them (S3, S4, S9). A dry
 *      run unless asked to apply; an apply writes one audit entry (X4), counts only. It never rebuilds the segments. The CLI
 *      verb and the processing run call this.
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

public sealed record PublicPassagesRun(PublicPassagesRecord Record, PublicPassagesRecord? Previous, PublicPassagesResult Counts, int GpsFixesRead, bool Applied)
{
    public string RecordId { get; init; } = string.Empty;

    public int ZonesConfigured { get; init; }

    // S5: how many hidden passages the Owner has, and how many of those match no stored Leg (kept, never dropped). Counts only.
    public int HiddenTotal { get; init; }

    public int HiddenUnmatched { get; init; }

    public SegmentFreshness Freshness { get; init; } = new(null, null);

    public bool Changed => !Record.SameResultAs(Previous);
}

// Apply stores the result; AllowNoZones is the explicit "yes, publish with no privacy zone configured" (S4).
public sealed record PublicPassagesRunOptions
{
    public bool Apply { get; init; }

    public bool AllowNoZones { get; init; }
}

public sealed class PublicPassagesProcessor(
    IGpsFixStore gpsFixStore,
    ISegmentStore segmentStore,
    IPublicPassagesStore store,
    IPassageVisibilityStore visibilityStore,
    IAuditLog auditLog,
    IOptionsMonitor<PublicTrackingOptions> publicOptions,
    IOptionsMonitor<LifetimeStatsOptions> statsOptions,
    SplitRulesSource rulesSource,
    ISettingsReader settings,
    TimeProvider timeProvider)
{
    public const string Actor = "public-passages";

    public const string NoZonesMessage =
        "No privacy zone is configured (Nasha:Public:PrivacyZones is empty), so every public passage would start and end exactly where the boat was, "
        + "including its home berth. Configure a zone, or pass --allow-no-zones to publish anyway.";

    public const string OtherVersionMessage =
        "Segments of another splitter version are stored; run tracking process with --rebuild before the public passages.";

    public async Task<Result<PublicPassagesRun>> RunAsync(string vesselId, PublicPassagesRunOptions run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        bool apply = run.Apply;
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // The owner's zones, hold-back and delay come from the settings store. Reload them now and let a store that can't be read (or
        // that never loaded) stop the run: publishing on the catalog defaults would drop every zone. Nothing is published or stored.
        SettingsSnapshot loaded = await settings.RefreshAsync(cancellationToken);
        if (!loaded.HasLoaded)
        {
            throw new InvalidOperationException("The owner's settings never loaded; refusing to publish passages without the privacy zones.");
        }

        DateTimeOffset now = Trim(timeProvider.GetUtcNow());
        DateTimeOffset since = statsOptions.CurrentValue.Since;
        PublicTrackingOptions options = publicOptions.CurrentValue;
        SplitRules rules = rulesSource.Current;
        SegmentOptions segmentSettings = rules.Segments;
        string splitterVersion = rules.SplitterVersion;
        DateTimeOffset cutoff = now - options.Delay;

        // F1: an apply with no zone publishes the home berth, so it needs an explicit yes. A dry run only reports it.
        if (apply && !options.RulesOff && options.PrivacyZones.Count == 0 && !run.AllowNoZones)
        {
            return Error.Validation("zones", NoZonesMessage);
        }

        Result<IReadOnlyList<Segment>> listed = await segmentStore.ListAsync(vesselId, new SegmentRange(), cancellationToken);
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        // Legs only: a Stay is never published, and the open segment goes to the builder, which never publishes it.
        List<Segment> legs = listed.Value.Where(segment => segment.Kind == SegmentKind.Leg).ToList();
        if (legs.Any(leg => leg.SplitterVersion != splitterVersion))
        {
            return Error.Conflict(OtherVersionMessage);
        }

        Result<IReadOnlyList<HiddenPassage>> hiddenRead = await visibilityStore.ListAsync(vesselId, cancellationToken);
        if (hiddenRead.IsFailure)
        {
            return hiddenRead.Error;
        }

        IReadOnlyList<HiddenPassage> hidden = hiddenRead.Value;
        Result<Lines> lines = await ReadLinesAsync(vesselId, legs, since, segmentSettings, cancellationToken);
        if (lines.IsFailure)
        {
            return lines.Error;
        }

        // The newest GPS fix is read apart from the segments: they may be stale, and it is the hold-back reference either way.
        List<GpsFix> reference = [];
        if (legs.Count > 0)
        {
            Result<List<GpsFix>> newest = await GpsFixReads.ReadNewestAsync(gpsFixStore, vesselId, cutoff, now, cancellationToken);
            if (newest.IsFailure)
            {
                return newest.Error;
            }

            reference = newest.Value;
        }

        PublicPassagesResult built = PublicPassagesBuilder.Build(new PublicPassagesRequest(lines.Value.Legs, reference, since, cutoff)
        {
            Now = now,
            HoldBackNm = options.HoldBackNm,
            Zones = options.ZoneAreas(),
            RulesOff = options.RulesOff,
            NewestSegmentEnd = listed.Value.MaxBy(segment => segment.End)?.EndPosition,
            Hidden = hidden,
        });
        PublicPassagesStamp stamp = PublicPassagesStamp.Of(options, new PublicPassagesStampInputs(splitterVersion, SegmentSetFingerprint.Of(legs), HiddenPassages.Fingerprint(hidden)));
        PublicPassagesRecord record = new(built.Passages, since, cutoff, now) { Stamp = stamp };
        Result<PublicPassagesRecord?> previous = await store.GetAsync(vesselId, cancellationToken);
        if (previous.IsFailure)
        {
            return previous.Error;
        }

        PublicPassagesRun outcome = new(record, previous.Value, built, lines.Value.GpsFixesRead + reference.Count, apply)
        {
            RecordId = $"{PublicPassagesRecord.DocumentType}:{vesselId}",
            ZonesConfigured = options.PrivacyZones.Count,
            HiddenTotal = hidden.Count,
            HiddenUnmatched = HiddenPassages.CountUnmatched(hidden, legs.Select(leg => (leg.Start, leg.End))),
            Freshness = SegmentFreshness.Of(listed.Value, reference),
        };
        if (!apply)
        {
            return outcome;
        }

        Result saved = await store.UpsertAsync(vesselId, record, cancellationToken);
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

    private sealed record Lines(List<PublicLeg> Legs, int GpsFixesRead);

    // One read of the GPS fixes spanning the Legs, cleaned as the splitter cleaned them, then each Leg's own stretch of it.
    private async Task<Result<Lines>> ReadLinesAsync(
        string vesselId, List<Segment> legs, DateTimeOffset since, SegmentOptions segmentSettings, CancellationToken cancellationToken)
    {
        List<Segment> wanted = legs.Where(leg => leg.End >= since).ToList();
        if (wanted.Count == 0)
        {
            return new Lines([], 0);
        }

        DateTimeOffset first = wanted.Min(leg => leg.Start);
        Result<List<GpsFix>> read = await GpsFixReads.ReadRangeAsync(gpsFixStore, vesselId, first > since ? first : since, wanted.Max(leg => leg.End).AddMilliseconds(1), cancellationToken);
        if (read.IsFailure)
        {
            return read.Error;
        }

        IReadOnlyList<GpsFix> accepted = PositionLogCleaner.Clean(read.Value, segmentSettings).Accepted;
        return new Lines(
            [.. wanted.Select(leg => new PublicLeg(leg.Start, leg.End, leg.Open, Slice(accepted, leg.Start, leg.End)))],
            read.Value.Count);
    }

    // The GPS fixes from start to end inclusive; `accepted` is oldest first, so a binary search finds where they begin.
    private static List<GpsFix> Slice(IReadOnlyList<GpsFix> accepted, DateTimeOffset start, DateTimeOffset end)
    {
        int low = 0, high = accepted.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (accepted[middle].Time < start)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        List<GpsFix> slice = new();
        for (int gpsFixIdx = low; gpsFixIdx < accepted.Count && accepted[gpsFixIdx].Time <= end; gpsFixIdx++)
        {
            slice.Add(accepted[gpsFixIdx]);
        }

        return slice;
    }

    private static DateTimeOffset Trim(DateTimeOffset value) => StoredInstant.FromEpochMilliseconds(StoredInstant.ToEpochMilliseconds(value));
}
