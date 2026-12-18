/*
 * Module Name
 *
 *      TimelapseApi.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/timelapse.md section 1
 *
 * Abstract
 *
 *      GET /api/timelapse/years and /api/timelapse/years/{year}: the Legs of a
 *      calendar year (in the boat's time zone) as one consolidated track. The
 *      caller's role picks the source on the server: Crew, Lookout and up read
 *      the stored Legs through SegmentsApi, everyone else reads the public
 *      passages through the one seam ITimelapsePublicLegs. This class filters
 *      nothing for privacy and never touches a GPS fix. Rules: timelapse.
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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Tracking;

namespace NashaApi.Apis;

public static class TimelapseRoutes
{
    public const string Years = "timelapse/years";

    public const string Year = "timelapse/years/{year:int}";
}

// Newest first. Only years with at least one passage the caller may see.
public sealed record TimelapseYearsResponse(IReadOnlyList<int> Years);

// Source is "public" (the live public passages) or "crew" (the stored Legs).
// TimeZone is the boat's IANA zone for crew and "UTC" for the public, whose
// browser shows its own zone (the boat's never reaches it). PrivacyRulesOff is
// true only for a public answer with the delay at 0. Legs are in time order and
// line up with Geometry.Coordinates (one line per Leg); Stays are never
// included.
public sealed record TimelapseYearResponse(
    int Year,
    string Source,
    string TimeZone,
    bool PrivacyRulesOff,
    double SailingSeconds,
    double DistanceNm,
    TimelapseGeometryResponse Geometry,
    IReadOnlyList<TimelapseLegResponse> Legs
);

// Type is "MultiLineString"; each line is [longitude, latitude] pairs.
public sealed record TimelapseGeometryResponse(
    string Type,
    IReadOnlyList<IReadOnlyList<double[]>> Coordinates
);

// Times holds one UTC time per coordinate of the Leg's line.
public sealed record TimelapseLegResponse(
    string Id,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    double DistanceNm,
    IReadOnlyList<DateTimeOffset> Times
);

// One Leg as a line: [longitude, latitude] pairs and one UTC time per pair.
// Both sources are mapped to this.
public sealed record TimelapseLegLine(
    string Id,
    DateTimeOffset Start,
    DateTimeOffset End,
    double DistanceNm,
    IReadOnlyList<double[]> Line,
    IReadOnlyList<DateTimeOffset> Times
);

public sealed record TimelapsePublicLegs(
    IReadOnlyList<TimelapseLegLine> Legs,
    bool PrivacyRulesOff
);

// The ONE seam to the public passages for anonymous callers: the delayed,
// trimmed Legs exactly as GET /api/public/passages serves them, and nothing
// else. TimelapseApi reads no stored record and no segment for an anonymous
// caller except through this.
public interface ITimelapsePublicLegs
{
    Task<Result<TimelapsePublicLegs>> GetAsync(
        string? callerAddress,
        CancellationToken cancellationToken
    );
}

// Today the seam is the public passages call itself (same rate limit, same
// cache, same stamp check).
public sealed class PublicPassagesTimelapseLegs(PublicPassagesApi publicApi)
    : ITimelapsePublicLegs
{
    public async Task<Result<TimelapsePublicLegs>> GetAsync(
        string? callerAddress,
        CancellationToken cancellationToken
    )
    {
        Result<PublicPassagesResponse> passages = await publicApi.GetAsync(
            callerAddress,
            cancellationToken
        );
        if (passages.IsFailure)
        {
            return passages.Error;
        }

        return new TimelapsePublicLegs(
            [
                .. passages.Value.Features.Select(
                    feature => new TimelapseLegLine(
                        feature.Id,
                        feature.Properties.StartedAt,
                        feature.Properties.EndedAt,
                        feature.Properties.DistanceNm,
                        feature.Geometry.Coordinates,
                        feature.Properties.Times
                    )
                ),
            ],
            passages.Value.PrivacyRulesOff
        );
    }
}

public sealed class TimelapseApi(
    SegmentsApi segmentsApi,
    ITimelapsePublicLegs publicLegs,
    IOptionsMonitor<LogbookOptions> logbook,
    RoleGuard roleGuard,
    TimeProvider timeProvider
)
{
    public const string PublicSource = "public";

    public const string CrewSource = "crew";

    private const string PublicZone = "UTC";

    public async Task<Result<TimelapseYearsResponse>> GetYearsAsync(
        NashaPrincipal principal,
        string? callerAddress,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(principal);

        // The public groups by UTC: the boat's zone says roughly where she is,
        // so it never reaches or shapes a public answer.
        TimeZoneInfo zone = TimeZoneInfo.Utc;
        IEnumerable<DateTimeOffset> starts;
        if (ReadsExactLegs(principal))
        {
            zone = BoatZone();
            Result<IReadOnlyList<Segment>> legs =
                await segmentsApi.ListLegsAsync(principal, cancellationToken);
            if (legs.IsFailure)
            {
                return legs.Error;
            }

            starts = legs.Value.Select(leg => leg.Start);
        }
        else
        {
            Result<TimelapsePublicLegs> passages = await publicLegs.GetAsync(
                callerAddress,
                cancellationToken
            );
            if (passages.IsFailure)
            {
                return passages.Error;
            }

            starts = passages.Value.Legs.Select(leg => leg.Start);
        }

        return new TimelapseYearsResponse([
            .. starts
                .Select(start => YearOf(start, zone))
                .Distinct()
                .OrderDescending(),
        ]);
    }

    public async Task<Result<TimelapseYearResponse>> GetYearAsync(
        NashaPrincipal principal,
        int year,
        string? callerAddress,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (
            year < GpsFix.Earliest.Year
            || year > timeProvider.GetUtcNow().Year + 1
        )
        {
            return Error.NotFound(NoPassages);
        }

        Result<TimelapseYearResponse> built = ReadsExactLegs(principal)
            ? await CrewYearAsync(
                principal,
                year,
                BoatZone(),
                cancellationToken
            )
            : await PublicYearAsync(year, callerAddress, cancellationToken);
        if (built.IsFailure)
        {
            return built.Error;
        }

        return built.Value.Legs.Count == 0
            ? Error.NotFound(NoPassages)
            : built.Value;
    }

    private const string NoPassages = "There are no passages in that year.";

    // The role decides the source here, once, before anything is read; the
    // client never chooses it.
    private bool ReadsExactLegs(NashaPrincipal principal) =>
        roleGuard.RequireLocationAccess(principal).IsSuccess;

    private async Task<Result<TimelapseYearResponse>> CrewYearAsync(
        NashaPrincipal principal,
        int year,
        TimeZoneInfo zone,
        CancellationToken cancellationToken
    )
    {
        SegmentsQuery query = new()
        {
            From = StartOf(year, zone)
                .ToString("o", CultureInfo.InvariantCulture),
            Until = StartOf(year + 1, zone)
                .ToString("o", CultureInfo.InvariantCulture),
        };
        Result<SegmentListResponse> listed = await segmentsApi.GetSegmentsAsync(
            principal,
            query,
            cancellationToken
        );
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        // A Leg belongs to the year it started in; Stays are never part of the
        // replay.
        List<TimelapseLegLine> legs =
        [
            .. listed
                .Value.Segments.Where(segment =>
                    segment.Kind == nameof(SegmentKind.Leg)
                    && segment.Track is not null
                    && YearOf(segment.Start, zone) == year
                )
                .Select(segment => new TimelapseLegLine(
                    segment.Id,
                    segment.Start,
                    segment.End,
                    segment.DistanceNm,
                    segment.Track!.Geometry.Coordinates,
                    segment.Track.Times
                )),
        ];
        return Assemble(year, CrewSource, zone.Id, false, legs);
    }

    private async Task<Result<TimelapseYearResponse>> PublicYearAsync(
        int year,
        string? callerAddress,
        CancellationToken cancellationToken
    )
    {
        Result<TimelapsePublicLegs> passages = await publicLegs.GetAsync(
            callerAddress,
            cancellationToken
        );
        if (passages.IsFailure)
        {
            return passages.Error;
        }

        List<TimelapseLegLine> legs =
        [
            .. passages.Value.Legs.Where(leg =>
                YearOf(leg.Start, TimeZoneInfo.Utc) == year
            ),
        ];
        return Assemble(
            year,
            PublicSource,
            PublicZone,
            passages.Value.PrivacyRulesOff,
            legs
        );
    }

    private static TimelapseYearResponse Assemble(
        int year,
        string source,
        string zoneId,
        bool rulesOff,
        IReadOnlyList<TimelapseLegLine> legs
    ) =>
        new(
            year,
            source,
            zoneId,
            rulesOff,
            Math.Round(legs.Sum(leg => (leg.End - leg.Start).TotalSeconds)),
            Math.Round(legs.Sum(leg => leg.DistanceNm), 1),
            new TimelapseGeometryResponse(
                "MultiLineString",
                [.. legs.Select(leg => leg.Line)]
            ),
            [
                .. legs.Select(leg => new TimelapseLegResponse(
                    leg.Id,
                    leg.Start,
                    leg.End,
                    leg.DistanceNm,
                    leg.Times
                )),
            ]
        );

    private TimeZoneInfo BoatZone() =>
        TimeZoneInfo.FindSystemTimeZoneById(logbook.CurrentValue.BoatTimeZone);

    private static int YearOf(DateTimeOffset instant, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(instant, zone).Year;

    // January 1st 00:00 in the boat's zone, as a UTC instant.
    private static DateTimeOffset StartOf(int year, TimeZoneInfo zone)
    {
        DateTime local = new(year, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(
            local,
            zone.GetUtcOffset(local)
        ).ToUniversalTime();
    }
}
