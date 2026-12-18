/*
 * Module Name
 *
 *      PublicPassageSource.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/tracking/timelapse.md section 1
 *
 * Abstract
 *
 *      The one door the anonymous passages API uses. At request time it reads
 *      the stored Leg segments (with the Owner's public flag), each Leg's
 *      cleaned line, the newest GPS fixes and the settings, runs the pure
 *      PublicPassagesBuilder and returns only its output type, so no segment or
 *      GPS fix leaves it. Anything unreadable, or a setting that is missing or
 *      invalid, gives an empty answer or an error, never an unchecked one. Logs
 *      carry fixed text only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Tracking;

// What the public may see and nothing else. RulesOff is true while the delay is
// 0 (the Owner switched the public privacy rules off).
public sealed record PublicPassageSet(
    IReadOnlyList<PublicPassage> Passages,
    bool RulesOff
)
{
    // Open item #75: the Stays that passed the same rules as the Passages.
    public IReadOnlyList<PublicStay> Stays { get; init; } = [];

    public static PublicPassageSet Empty(bool rulesOff) => new([], rulesOff);
}

public interface IPublicPassageSource
{
    Task<Result<PublicPassageSet>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    );
}

public sealed partial class PublicPassageSource(
    IGpsFixStore gpsFixStore,
    ISegmentStore segmentStore,
    IOptionsMonitor<PublicTrackingOptions> publicOptions,
    IOptionsMonitor<LifetimeStatsOptions> statsOptions,
    SplitRulesSource rulesSource,
    ISettingsReader settings,
    TimeProvider timeProvider,
    ILogger<PublicPassageSource>? logger = null
) : IPublicPassageSource
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public async Task<Result<PublicPassageSet>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        // The zones, hold-back and delay come from the stored settings.
        // Never publish on catalog defaults, which would drop every zone: this
        // throws when the settings never loaded or cannot be read.
        await settings.GetAsync(cancellationToken);
        DateTimeOffset now = Trim(timeProvider.GetUtcNow());
        PublicTrackingOptions options = publicOptions.CurrentValue;
        if (!options.RulesOff && options.PrivacyZones.Count == 0)
        {
            // With no zone the home berth would be published, so nothing is.
            LogNoZones(_logger);
            return PublicPassageSet.Empty(false);
        }

        SplitRules rules = rulesSource.Current;
        Result<IReadOnlyList<Segment>> listed = await segmentStore.ListAsync(
            vesselId,
            new SegmentRange(),
            cancellationToken
        );
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        List<Segment> legs = listed
            .Value.Where(segment => segment.Kind == SegmentKind.Leg)
            .ToList();
        DateTimeOffset since = statsOptions.CurrentValue.Since;
        DateTimeOffset cutoff = now - options.Delay;
        Result<List<PublicLeg>> lines = await ReadLinesAsync(
            vesselId,
            legs,
            since,
            rules.Segments,
            cancellationToken
        );
        if (lines.IsFailure)
        {
            return lines.Error;
        }

        // The newest GPS fix is read apart from the segments: they may be
        // stale, and it is the hold-back reference either way.
        List<PublicStaySegment> stays = listed
            .Value.Where(segment => segment.Kind == SegmentKind.Stay)
            .Select(ToPublicStay)
            .ToList();
        List<GpsFix> reference = [];
        if (legs.Count > 0 || stays.Count > 0)
        {
            Result<List<GpsFix>> newest = await GpsFixReads.ReadNewestAsync(
                gpsFixStore,
                vesselId,
                cutoff,
                now,
                cancellationToken
            );
            if (newest.IsFailure)
            {
                return newest.Error;
            }

            reference = newest.Value;
        }

        PublicPassagesResult built = PublicPassagesBuilder.Build(
            new PublicPassagesRequest(lines.Value, reference, since, cutoff)
            {
                Now = now,
                HoldBackNm = options.HoldBackNm,
                Zones = options.ZoneAreas(),
                RulesOff = options.RulesOff,
                Stays = stays,
                NewestSegmentEnd = listed
                    .Value.MaxBy(segment => segment.End)
                    ?.EndPosition,
            }
        );
        return new PublicPassageSet(built.Passages, options.RulesOff)
        {
            Stays = built.Stays,
        };
    }

    private static PublicStaySegment ToPublicStay(Segment stay) =>
        stay.Centre is { } centre && stay.RadiusM is { } radius
            ? new PublicStaySegment(
                stay.Start,
                stay.End,
                stay.Open,
                centre.Latitude,
                centre.Longitude,
                radius,
                stay.StayKind ?? StayKind.Marina,
                stay.PublicVisible
            )
            {
                Place = stay.Place,
            }
            : throw new InvalidDataException(
                "A stored Stay has no centre or radius."
            );

    // One read of the GPS fixes spanning the Legs, cleaned as the splitter
    // cleaned them, then each Leg's own stretch of it.
    private async Task<Result<List<PublicLeg>>> ReadLinesAsync(
        string vesselId,
        List<Segment> legs,
        DateTimeOffset since,
        SegmentOptions segmentSettings,
        CancellationToken cancellationToken
    )
    {
        List<Segment> wanted = legs.Where(leg => leg.End >= since).ToList();
        if (wanted.Count == 0)
        {
            return new List<PublicLeg>();
        }

        DateTimeOffset first = wanted.Min(leg => leg.Start);
        Result<List<GpsFix>> read = await GpsFixReads.ReadRangeAsync(
            gpsFixStore,
            vesselId,
            first > since ? first : since,
            wanted.Max(leg => leg.End).AddMilliseconds(1),
            cancellationToken
        );
        if (read.IsFailure)
        {
            return read.Error;
        }

        IReadOnlyList<GpsFix> accepted = PositionLogCleaner
            .Clean(read.Value, segmentSettings)
            .Accepted;
        return wanted
            .Select(leg => new PublicLeg(
                leg.Start,
                leg.End,
                leg.Open,
                Slice(accepted, leg.Start, leg.End),
                leg.PublicVisible
            ))
            .ToList();
    }

    // The GPS fixes from start to end inclusive; `accepted` is oldest first, so
    // a binary search finds where they begin.
    private static List<GpsFix> Slice(
        IReadOnlyList<GpsFix> accepted,
        DateTimeOffset start,
        DateTimeOffset end
    )
    {
        int low = 0,
            high = accepted.Count;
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
        for (
            int gpsFixIdx = low;
            gpsFixIdx < accepted.Count && accepted[gpsFixIdx].Time <= end;
            gpsFixIdx++
        )
        {
            slice.Add(accepted[gpsFixIdx]);
        }

        return slice;
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "No privacy zone is configured and the public rules are on; serving an empty list of public passages."
    )]
    private static partial void LogNoZones(ILogger logger);

    private static DateTimeOffset Trim(DateTimeOffset value) =>
        StoredInstant.FromEpochMilliseconds(
            StoredInstant.ToEpochMilliseconds(value)
        );
}
