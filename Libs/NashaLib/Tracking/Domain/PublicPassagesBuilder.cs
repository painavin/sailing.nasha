/*
 * Module Name
 *
 *      PublicPassagesBuilder.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *      docs/architecture/tracking/timelapse.md section 1
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/tracking/gps-fix-privacy.md section 8
 *      docs/architecture/tracking/gps-fix-privacy.md section 11
 *
 * Abstract
 *
 *      Picks the legs the public may see, safety-critical for privacy. The legs
 *      are the stored Leg segments of the passage log, each with its cleaned
 *      line. A leg is public only if it is closed, ended by the cutoff, is not
 *      the latest leg, and no point or straight run of it is within the
 *      hold-back distance of the latest leg, of any GPS fix newer than the
 *      cutoff or of the newest GPS fix (the segments may be stale, so the
 *      newest GPS fix, not the clock, is the reference). Privacy zones are
 *      trimmed out with real GPS fixes only (ZoneTrimmer) and the simplified
 *      line is trimmed again. Each public passage is capped in points. With
 *      RulesOff (delay 0) none of that applies except the point caps and the
 *      data-hygiene cuts. Nothing about any other GPS fix leaves this class. A
 *      Leg the Owner hid (PublicLeg.PublicVisible false) is removed last. Pure:
 *      no I/O, no clock. Rules and limits: gps-fix-privacy.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Settings;

namespace NashaLib.Tracking;

// A stored Leg segment and its line: the cleaned GPS fixes from Start to End,
// oldest first. Open means the segment is still growing; it is never public.
// PublicVisible is the Owner's gps-fix-privacy section 9 flag, with no default
// so a caller cannot forget it.
public sealed record PublicLeg(
    DateTimeOffset Start,
    DateTimeOffset End,
    bool Open,
    IReadOnlyList<GpsFix> Line,
    bool PublicVisible
);

// A stored Stay and what the rules need of it: its span,
// centre, radius and the Owner's own flag, with no default so a caller cannot
// forget it.
public sealed record PublicStaySegment(
    DateTimeOffset Start,
    DateTimeOffset End,
    bool Open,
    double Latitude,
    double Longitude,
    double RadiusM,
    StayKind Kind,
    bool PublicVisible
)
{
    // The stored place name; it leaves only through PublicStay, after every
    // rule above has kept the Stay.
    public string? Place { get; init; }
}

public sealed class PublicPassagesRequest(
    IReadOnlyList<PublicLeg> legs,
    IReadOnlyList<GpsFix> referenceGpsFixes,
    DateTimeOffset since,
    DateTimeOffset cutoff
)
{
    public IReadOnlyList<PublicLeg> Legs { get; } =
        legs ?? throw new ArgumentNullException(nameof(legs));

    // The newest GPS fix of the store and every GPS fix newer than the cutoff,
    // read separately from the segments (GPS fixes dated ahead of the clock
    // included: their position still holds legs back). Older GPS fixes in it
    // are ignored.
    public IReadOnlyList<GpsFix> ReferenceGpsFixes { get; } =
        referenceGpsFixes
        ?? throw new ArgumentNullException(nameof(referenceGpsFixes));

    // Where the newest stored segment (any kind, open or closed) ends: it was
    // built from cleaned GPS fixes, so a glitch in the raw reference read
    // cannot fake it. Null when no segment is stored.
    public GeoPoint? NewestSegmentEnd { get; init; }

    public DateTimeOffset Since { get; } = since;

    // Now minus the public delay. A leg is public only if it ended at or before
    // this.
    public DateTimeOffset Cutoff { get; } = cutoff;

    // The clock. A GPS fix or leg dated more than
    // PublicPassagesBuilder.FutureTolerance after it has no trusted time and
    // only its position counts. Null means there is no clock to check against
    // (tests, a replay).
    public DateTimeOffset? Now { get; init; }

    // The stored Stays, put through the same rules as the Legs
    // (BuildStays). Empty means none.
    public IReadOnlyList<PublicStaySegment> Stays { get; init; } = [];

    public double HoldBackNm { get; init; } =
        PublicTrackingOptions.DefaultHoldBackNm;

    // Delay 0: the public privacy rules are off. Every leg is published, the
    // open one included, with no cutoff, hold-back or zones; only GPS fixes
    // dated ahead of the clock are left out. gps-fix-privacy section 8.
    public bool RulesOff { get; init; }

    // Everything inside any of these (plus the safety margin) is cut out. Empty
    // means no zones.
    public IReadOnlyList<PrivacyZoneArea> Zones { get; init; } = [];
}

// A circle, great-circle radius in nautical miles; a GPS fix exactly on the
// edge counts as inside.
public sealed record PrivacyZoneArea(
    double Latitude,
    double Longitude,
    double RadiusNm
);

// Counts only, so a run can say why legs were held back without saying where
// anything is.
public sealed record PublicPassagesResult(
    IReadOnlyList<PublicPassage> Passages,
    int LegsFound,
    int WithheldTooRecent,
    int WithheldLatest,
    int WithheldNearLatestGpsFix,
    int DroppedTooShort,
    int DroppedOldest,
    int ZoneGpsFixesRemoved,
    int ZonePiecesDropped
)
{
    // Pieces split at a zone: a run between two kept GPS fixes that passed
    // through one.
    public int ZoneSegmentSplits { get; init; }

    public int IgnoredFutureGpsFixes { get; init; }

    // Legs cut at an impossible speed or at the antimeridian.
    public int ImplausibleSplits { get; init; }

    // Legs that passed every rule and were then removed because the Owner hid
    // them. Never stored or served.
    public int HiddenByOwner { get; init; }

    // The Stays that passed the rules, oldest first.
    public IReadOnlyList<PublicStay> Stays { get; init; } = [];
}

public static class PublicPassagesBuilder
{
    // Per passage; the simplify tolerance doubles from 20 m until a leg fits.
    [FixedLimit(
        FixedLimitArea.Privacy,
        "Most points in one public passage; the line is simplified until it fits",
        "points"
    )]
    public const int MaxPointsPerPassage = 100;

    // The newest passages are kept, so the answer stays small.
    [FixedLimit(
        FixedLimitArea.Privacy,
        "Most passages in the public record; the newest are kept",
        "passages"
    )]
    public const int MaxPassages = 100;

    [FixedLimit(
        FixedLimitArea.Privacy,
        "First simplification tolerance of a public passage; it doubles until the passage fits",
        "m"
    )]
    public const double StartToleranceM = 20;

    // A GPS fix dated further ahead of the clock than this has no trusted time:
    // a real device clock is a little off, a glitch is not.
    [FixedLimit(
        FixedLimitArea.Privacy,
        "A GPS fix or Leg dated further ahead of the clock than this has an untrusted time"
    )]
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(15);

    // A zone is trimmed at its radius plus this. It also covers the rounding of
    // published positions (under 11 m) and the gap between a great-circle run
    // and the line the map draws over short runs.
    [FixedLimit(
        FixedLimitArea.Privacy,
        "Extra distance beyond a privacy zone's radius inside which GPS fixes are dropped from a public passage",
        "nm"
    )]
    public const double ZoneSegmentMarginNm = 0.2;

    // Faster between two GPS fixes than any boat goes: a glitch. Only guards
    // the geometry (no line is drawn through a jump); it is not a speed filter
    // on the data and is not used for anything else.
    [FixedLimit(
        FixedLimitArea.Privacy,
        "A step between two GPS fixes faster than this is a jump: no line is drawn through it",
        "kn"
    )]
    public const double MaxPlausibleSpeedKnots = 40;

    // GPS fixes this close at the same time are not an impossible speed.
    [FixedLimit(
        FixedLimitArea.Privacy,
        "GPS fixes with no time between them are a jump only if further apart than this",
        "m"
    )]
    private const double MinStepMetres = 25;

    [FixedLimit(
        FixedLimitArea.Privacy,
        "Decimal places kept in a published coordinate (about 11 m)",
        "decimals"
    )]
    private const int OutputDecimals = 4;

    public static PublicPassagesResult Build(PublicPassagesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        double holdBackM =
            request.HoldBackNm * LifetimeStatsCalculator.MetresPerNauticalMile;
        DateTimeOffset trusted = request.Now is { } clock
            ? clock + FutureTolerance
            : DateTimeOffset.MaxValue;

        // The reference GPS fixes: where the boat may be. A GPS fix dated ahead
        // has an untrusted time but its position still counts.
        List<GpsFix> recent = request
            .ReferenceGpsFixes.Where(gpsFix => gpsFix.Valid)
            .OrderBy(gpsFix => gpsFix.Time)
            .ToList();
        int ignoredFuture = recent.Count(gpsFix => gpsFix.Time > trusted);

        // A reference with a non-finite or out-of-range coordinate cannot say
        // where the boat is, so nothing is published (fail closed, never
        // skipped).
        if (
            recent.Any(gpsFix => !IsSane(gpsFix))
            || (
                request.NewestSegmentEnd is { } end
                && !IsSane(end.Latitude, end.Longitude)
            )
        )
        {
            return new PublicPassagesResult(
                [],
                request.Legs.Count,
                0,
                0,
                request.Legs.Count,
                0,
                0,
                0,
                0
            );
        }

        List<GpsFix> references = new(
            recent.Where(gpsFix => gpsFix.Time > request.Cutoff)
        );
        if (
            recent.LastOrDefault(gpsFix => gpsFix.Time <= trusted) is { } newest
        )
        {
            references.Add(newest);
        }

        if (request.NewestSegmentEnd is { } segmentEnd)
        {
            references.Add(
                new GpsFix(
                    string.Empty,
                    "segment",
                    GpsFixSourceKind.Import,
                    string.Empty,
                    request.Cutoff,
                    segmentEnd.Latitude,
                    segmentEnd.Longitude,
                    true
                )
            );
        }

        // Rules off: a GPS fix dated ahead of the clock has an untrusted time,
        // so it is not drawn either.
        List<LegLine> legs = request
            .Legs.Select(leg => new LegLine(
                leg,
                [
                    .. leg
                        .Line.Where(gpsFix =>
                            gpsFix.Valid
                            && gpsFix.Time >= request.Since
                            && (!request.RulesOff || gpsFix.Time <= trusted)
                        )
                        .OrderBy(gpsFix => gpsFix.Time),
                ]
            ))
            .ToList();
        // A Leg whose own line holds such a coordinate is withheld whole, not
        // drawn without that point.
        List<LegLine> real = legs.Where(item =>
                item.Line.Count >= 2 && item.Line.All(IsSane)
            )
            .ToList();
        int droppedShort = legs.Count - real.Count;

        // The leg that ends last (with a trusted time) is the one the boat is
        // on or has just finished.
        LegLine? latest = real.Where(item => item.End <= trusted)
            .MaxBy(item => item.End);
        foreach (LegLine item in real)
        {
            // The leg the boat is on, a leg that is still growing and a leg
            // with an untrusted time all say where it may be.
            if (
                ReferenceEquals(item, latest)
                || item.Leg.Open
                || item.End > trusted
            )
            {
                references.AddRange(item.Line);
            }
        }

        List<LegLine> candidates = new();
        int tooRecent = 0,
            latestLeg = 0,
            nearLatest = 0,
            hiddenByOwner = 0;
        foreach (LegLine item in real)
        {
            // Decided after the rules above, which already used this Leg's line
            // as a reference.
            bool hidden = !item.Leg.PublicVisible;
            if (request.RulesOff)
            {
                if (hidden)
                {
                    hiddenByOwner++;
                }
                else
                {
                    candidates.Add(item);
                }
            }
            else if (ReferenceEquals(item, latest) || item.Leg.Open)
            {
                latestLeg++;
            }
            else if (item.End > request.Cutoff)
            {
                tooRecent++;
            }
            else if (NearAny(item.Line, references, holdBackM))
            {
                nearLatest++;
            }
            else if (hidden)
            {
                hiddenByOwner++;
            }
            else
            {
                candidates.Add(item);
            }
        }

        IReadOnlyList<PrivacyZoneArea> zones = request.RulesOff
            ? []
            : request.Zones;
        List<PublicPassage> passages = new();
        ZoneTrimCounts counts = new();
        int jumpSplits = 0;
        List<PublicStaySegment> publicStays = PublicStaySegments(
            request,
            references,
            holdBackM,
            trusted,
            zones
        );
        foreach (LegLine candidate in candidates)
        {
            string? title = LegTitles.Compose(
                NeighbourPlace(
                    request,
                    candidate.Leg,
                    publicStays,
                    before: true
                ),
                NeighbourPlace(
                    request,
                    candidate.Leg,
                    publicStays,
                    before: false
                )
            );
            foreach (
                IReadOnlyList<GpsFix> leg in SplitImplausible(
                    candidate.Line,
                    ref jumpSplits
                )
            )
            {
                foreach (
                    List<GpsFix> piece in ZoneTrimmer.Trim(leg, zones, counts)
                )
                {
                    passages.AddRange(
                        ToPassages(piece, zones, counts)
                            .Select(passage => passage with { Title = title })
                    );
                }
            }
        }

        int droppedOldest = Math.Max(0, passages.Count - MaxPassages);
        List<PublicStay> stays = BuildStays(publicStays);
        return new PublicPassagesResult(
            [.. passages.Skip(droppedOldest)],
            legs.Count,
            tooRecent,
            latestLeg,
            nearLatest,
            droppedShort,
            droppedOldest,
            counts.Removed,
            counts.Dropped
        )
        {
            ZoneSegmentSplits = counts.Splits,
            ImplausibleSplits = jumpSplits,
            IgnoredFutureGpsFixes = ignoredFuture,
            HiddenByOwner = hiddenByOwner,
            Stays = stays,
        };
    }

    // A Stay goes through the Leg rules in the Leg order, using
    // the same reference list, NearAny, zones and rounding. The Stay the boat
    // is at (the one that ends last) and an open Stay are withheld with the
    // rules on, as a Leg's are; a Stay with an untrusted time in every mode. A
    // Stay is a circle: the zone test adds its radius. The one place that
    // decides which Stays are public: the Stays and the Leg titles both come
    // from this list.
    private static List<PublicStaySegment> PublicStaySegments(
        PublicPassagesRequest request,
        List<GpsFix> references,
        double holdBackM,
        DateTimeOffset trusted,
        IReadOnlyList<PrivacyZoneArea> zones
    )
    {
        // A Stay whose centre or radius is not a real number cannot be placed,
        // so it is withheld whole (fail closed); one starting before the start
        // date is withheld whole too.
        List<PublicStaySegment> real = request
            .Stays.Where(stay =>
                stay.Start >= request.Since
                && stay.End >= stay.Start
                && IsSane(stay.Latitude, stay.Longitude)
                && double.IsFinite(stay.RadiusM)
                && stay.RadiusM >= 0
            )
            .ToList();
        PublicStaySegment? latest = real.Where(stay => stay.End <= trusted)
            .MaxBy(stay => stay.End);
        List<PublicStaySegment> kept = new();
        foreach (PublicStaySegment stay in real.OrderBy(stay => stay.Start))
        {
            // An untrusted time is withheld in every mode: a Stay's end is
            // one time that cannot be trimmed off, as a Leg's GPS fixes are.
            if (stay.End > trusted)
            {
                continue;
            }

            if (!request.RulesOff)
            {
                // As a Leg: the newest and the open one are withheld, the
                // open one whatever its stored end.
                if (ReferenceEquals(stay, latest) || stay.Open)
                {
                    continue;
                }

                GpsFix centre = new(
                    string.Empty,
                    "stay",
                    GpsFixSourceKind.Import,
                    string.Empty,
                    stay.End,
                    stay.Latitude,
                    stay.Longitude,
                    true
                );
                if (
                    stay.End > request.Cutoff
                    || NearAny([centre], references, holdBackM)
                )
                {
                    continue;
                }
            }

            // The Stay's own flag, decided after the rules above, like a Leg's.
            if (!stay.PublicVisible)
            {
                continue;
            }

            if (
                zones.Any(zone =>
                    ZoneTrimmer.TouchesCircle(
                        zone,
                        stay.Latitude,
                        stay.Longitude,
                        stay.RadiusM
                    )
                )
            )
            {
                continue;
            }

            kept.Add(stay);
        }

        return kept;
    }

    private static List<PublicStay> BuildStays(List<PublicStaySegment> kept)
    {
        List<PublicStay> stays = kept.Select(stay => new PublicStay(
                ToSeconds(stay.Start),
                ToSeconds(stay.End),
                Math.Round(stay.Latitude, OutputDecimals),
                Math.Round(stay.Longitude, OutputDecimals),
                stay.Kind
            )
            {
                Place = SegmentPlaces.OrNull(stay.Place),
            })
            .ToList();
        return [.. stays.Skip(Math.Max(0, stays.Count - MaxPassages))];
    }

    // The place of the segment right before (or after) the Leg,
    // only when that segment is a Stay the public may see. Any other neighbour
    // (a hidden, zoned, held-back or open Stay, or another Leg) gives no name,
    // and the search never steps over it to a Stay further away.
    private static string? NeighbourPlace(
        PublicPassagesRequest request,
        PublicLeg leg,
        List<PublicStaySegment> publicStays,
        bool before
    )
    {
        DateTimeOffset legStart = leg.Start;
        IEnumerable<(DateTimeOffset Start, PublicStaySegment? Stay)> others =
            request
                .Legs.Where(other => !ReferenceEquals(other, leg))
                .Select(other => (other.Start, (PublicStaySegment?)null))
                .Concat(
                    request.Stays.Select(stay =>
                        (stay.Start, (PublicStaySegment?)stay)
                    )
                );
        (DateTimeOffset Start, PublicStaySegment? Stay) neighbour = before
            ? others
                .Where(other => other.Start < legStart)
                .OrderByDescending(other => other.Start)
                .FirstOrDefault()
            : others
                .Where(other => other.Start > legStart)
                .OrderBy(other => other.Start)
                .FirstOrDefault();
        return
            neighbour.Stay is { } stay
            && publicStays.Any(kept => ReferenceEquals(kept, stay))
            ? SegmentPlaces.OrNull(stay.Place)
            : null;
    }

    private static bool IsSane(GpsFix gpsFix) =>
        IsSane(gpsFix.Latitude, gpsFix.Longitude);

    private static bool IsSane(double latitude, double longitude) =>
        double.IsFinite(latitude)
        && double.IsFinite(longitude)
        && Math.Abs(latitude) <= 90
        && Math.Abs(longitude) <= 180;

    // The segment's end, or its last GPS fix if that is later: never trust the
    // end to be the earlier of the two.
    private sealed record LegLine(PublicLeg Leg, List<GpsFix> Line)
    {
        public DateTimeOffset End =>
            Leg.End > Line[^1].Time ? Leg.End : Line[^1].Time;
    }

    // True if any point of the leg, or any straight run between two of its
    // GPS fixes, is within the distance of any reference: a long run (a silent
    // gap) can pass a boat that is far from both of its ends.
    private static bool NearAny(
        IReadOnlyList<GpsFix> leg,
        List<GpsFix> references,
        double holdBackM
    )
    {
        for (int pointIdx = 0; pointIdx < leg.Count; pointIdx++)
        {
            foreach (GpsFix reference in references)
            {
                if (
                    TrackSimplifier.DistanceMetres(leg[pointIdx], reference)
                    <= holdBackM
                )
                {
                    return true;
                }

                if (
                    pointIdx > 0
                    && ArcDistance.ToPointMetres(
                        leg[pointIdx - 1].Latitude,
                        leg[pointIdx - 1].Longitude,
                        leg[pointIdx].Latitude,
                        leg[pointIdx].Longitude,
                        reference.Latitude,
                        reference.Longitude
                    ) <= holdBackM
                )
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Cuts a leg where two GPS fixes imply an impossible speed or sit either
    // side of the antimeridian (a line between them would be drawn across the
    // whole map). Pieces of fewer than two points are dropped.
    private static List<IReadOnlyList<GpsFix>> SplitImplausible(
        IReadOnlyList<GpsFix> leg,
        ref int splits
    )
    {
        List<IReadOnlyList<GpsFix>> pieces = new();
        List<GpsFix> current = new();
        foreach (GpsFix gpsFix in leg)
        {
            if (current.Count > 0 && Implausible(current[^1], gpsFix))
            {
                splits++;
                if (current.Count >= 2)
                {
                    pieces.Add([.. current]);
                }

                current.Clear();
            }

            current.Add(gpsFix);
        }

        if (current.Count >= 2)
        {
            pieces.Add([.. current]);
        }

        return pieces;
    }

    private static bool Implausible(GpsFix from, GpsFix to)
    {
        if (Math.Abs(to.Longitude - from.Longitude) > 180)
        {
            return true;
        }

        double metres = TrackSimplifier.DistanceMetres(from, to);
        double hours = (to.Time - from.Time).TotalHours;
        return hours <= 0
            ? metres > MinStepMetres
            : metres / LifetimeStatsCalculator.MetresPerNauticalMile / hours
                > MaxPlausibleSpeedKnots;
    }

    // Simplifies a piece to the cap, then trims the simplified line again: a
    // chord between two kept GPS fixes can pass through a zone. Published
    // positions are rounded; the zone margin covers that (under 11 m against
    // 370 m).
    private static List<PublicPassage> ToPassages(
        IReadOnlyList<GpsFix> piece,
        IReadOnlyList<PrivacyZoneArea> zones,
        ZoneTrimCounts counts
    )
    {
        List<List<GpsFix>> parts;
        ZoneTrimCounts again;
        for (double toleranceM = StartToleranceM; ; toleranceM *= 2)
        {
            again = new ZoneTrimCounts();
            parts = ZoneTrimmer.Trim(
                TrackSimplifier.Simplify(piece, toleranceM),
                zones,
                again
            );
            if (
                parts.All(part => part.Count <= MaxPointsPerPassage)
                || toleranceM > 1_000_000
            )
            {
                break;
            }
        }

        counts.Splits += again.Splits;
        counts.Dropped += again.Dropped;

        // Only a time and a position leave: no GPS fix id, source or altitude.
        // Whole seconds and 4 decimals, no jitter.
        return
        [
            .. parts.Select(part =>
            {
                List<PublicPoint> points = part.Select(
                        gpsFix => new PublicPoint(
                            ToSeconds(gpsFix.Time),
                            Math.Round(gpsFix.Latitude, OutputDecimals),
                            Math.Round(gpsFix.Longitude, OutputDecimals)
                        )
                    )
                    .ToList();
                return new PublicPassage(
                    points[0].Time,
                    points[^1].Time,
                    Math.Round(TrackSimplifier.LengthMetres(part)),
                    points
                );
            }),
        ];
    }

    private static DateTimeOffset ToSeconds(DateTimeOffset time)
    {
        DateTimeOffset utc = time.ToUniversalTime();
        return new DateTimeOffset(
            utc.Year,
            utc.Month,
            utc.Day,
            utc.Hour,
            utc.Minute,
            utc.Second,
            TimeSpan.Zero
        );
    }
}
