/*
 * Module Name
 *
 *      PublicPassagesApi.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/timelapse.md section 1
 *      docs/architecture/tracking/gps-fix-serving.md section 5
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      GET /api/public/passages: the public passages as GeoJSON-like data, for
 *      anyone, computed at request time by IPublicPassageSource. It is given
 *      that one source and no segment or GPS fix store, so it cannot reach a
 *      Leg or a GPS fix. Positions go out to four decimals and times to whole
 *      seconds. No parameter is read. Rules: gps-fix-privacy; serving:
 *      gps-fix-serving section 5.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaApi.Apis;

public static class PublicPassagesRoutes
{
    public const string Passages = "public/passages";
}

// Type is "FeatureCollection". Nothing here says where the boat is now, how
// many legs were held back or why. PrivacyRulesOff is true only while the delay
// is 0 (the Owner switched the rules off).
public sealed record PublicPassagesResponse(
    string Type,
    IReadOnlyList<PublicPassageFeatureResponse> Features,
    bool PrivacyRulesOff
)
{
    // Open item #75: Stays that passed the same rules as the features. Empty
    // when there are none.
    public IReadOnlyList<PublicStayResponse> Stays { get; init; } = [];
}

// Kind is Anchor, Mooring or Marina. Times are UTC to whole seconds, the
// position is rounded like a passage's points. Place is the GeoNames name at
// the Stay's centre (null when none). Nothing else.
public sealed record PublicStayResponse(
    string Id,
    string Kind,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    double Latitude,
    double Longitude,
    string? Place = null
);

public sealed record PublicPassageFeatureResponse(
    string Type,
    string Id,
    PublicPassageGeometryResponse Geometry,
    PublicPassagePropertiesResponse Properties
);

// Coordinates are [longitude, latitude] pairs.
public sealed record PublicPassageGeometryResponse(
    string Type,
    IReadOnlyList<double[]> Coordinates
);

// Times holds one UTC time per coordinate (whole seconds). DistanceNm is the
// leg's length to 0.1 nautical mile. Title is the journey ("X to Y", "From X")
// built only from the places of Stays the public may see; null when no end may
// be named.
public sealed record PublicPassagePropertiesResponse(
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    IReadOnlyList<DateTimeOffset> Times,
    double DistanceNm,
    string? Title = null
);

// The toggle clears the answer kept in memory on its own host, so a hide shows
// up there at once; other hosts catch up within the cache windows.
public interface IPublicAnswerCache
{
    void Clear();
}

// gps-fix-privacy section 5 to gps-fix-privacy section 9 and timelapse section
// 1: computed at request time by IPublicPassageSource, the only way in. This
// class holds no segment or GPS fix store.
public sealed class PublicPassagesApi(
    IPublicPassageSource source,
    IOptionsMonitor<SiteOptions> site,
    TimeProvider timeProvider,
    IRateLimiter limiter
) : IPublicAnswerCache
{
    private IDisposable? _settingsWatch;

    // A change to any stored setting (the delay, the hold-back, a zone) drops
    // the kept answer on this host at once.
    public PublicPassagesApi WatchSettings(ISettingsReader settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        _settingsWatch?.Dispose();
        _settingsWatch = ChangeToken.OnChange(settings.GetChangeToken, Clear);
        return this;
    }

    // Five minutes: the delay already blurs the answer.
    [FixedLimit(
        FixedLimitArea.Requests,
        "How long browsers and the edge may keep the public passages answer"
    )]
    public const string CacheControl = "public, max-age=300";

    // The answer while the rules are off (delay 0) holds the live position, so
    // no browser or edge may keep it.
    [FixedLimit(
        FixedLimitArea.Privacy,
        "Cache header of the public passages answer while the privacy rules are off"
    )]
    public const string CacheControlRulesOff = "no-store";

    public const string FeatureCollectionType = "FeatureCollection";

    [FixedLimit(
        FixedLimitArea.Privacy,
        "Decimal places in the public passages answer",
        "decimals"
    )]
    public const int CoordinateDecimals = 4;

    // One computation serves everyone for this long. The query string is never
    // part of the key: a random one cannot cause another.
    [FixedLimit(
        FixedLimitArea.Requests,
        "How long the public passages answer is kept in memory per instance"
    )]
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(60);

    // Per caller address and window, the same pattern as the basemap token; an
    // anonymous route must not be able to burn the database's request units.
    public const int RateLimitPerMinute =
        SiteOptions.DefaultPublicRateLimitPerMinute;

    private readonly SemaphoreSlim _readGate = new(1, 1);

    // An immutable entry behind a volatile reference: a reader outside the gate
    // sees the old one or the new one, never a mix.
    private volatile CacheEntry? _cached;

    // A failed or corrupt read is remembered this long, so a failing store is
    // not read once per request.
    [FixedLimit(
        FixedLimitArea.Requests,
        "How long a failed or corrupt public passages computation is remembered"
    )]
    public static readonly TimeSpan FailureCacheLifetime = TimeSpan.FromSeconds(
        5
    );

    private sealed record CacheEntry(
        PublicPassagesResponse? Response,
        Error? Failure,
        ExceptionDispatchInfo? Thrown,
        DateTimeOffset At
    )
    {
        public Result<PublicPassagesResponse> Replay()
        {
            Thrown?.Throw();
            return Failure is { } error ? error : Response!;
        }
    }

    public async Task<Result<PublicPassagesResponse>> GetAsync(
        string? callerAddress,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (
            !limiter.TryAcquire(
                RateLimitPolicies.PublicPassages,
                callerAddress,
                site.CurrentValue.PublicRateLimitPerMinute,
                now
            )
        )
        {
            return Error.RateLimited(
                "Too many requests; try again in a minute."
            );
        }

        if (Fresh(now) is { } known)
        {
            return known.Replay();
        }

        await _readGate.WaitAsync(cancellationToken);
        try
        {
            now = timeProvider.GetUtcNow();
            if (Fresh(now) is { } raced)
            {
                return raced.Replay();
            }

            long generation = Interlocked.Read(ref _generation);
            CacheEntry entry = await ReadAsync(now, cancellationToken);

            // A computation that began before a Clear (a hide, a setting
            // change) must not put its older answer back.
            if (generation == Interlocked.Read(ref _generation))
            {
                _cached = entry;
            }

            return entry.Replay();
        }
        finally
        {
            _readGate.Release();
        }
    }

    private long _generation;

    public void Clear()
    {
        Interlocked.Increment(ref _generation);
        _cached = null;
    }

    private async Task<CacheEntry> ReadAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        try
        {
            Result<PublicPassageSet> set = await source.GetAsync(
                Vessels.Nasha,
                cancellationToken
            );
            return set.IsFailure
                ? new CacheEntry(null, set.Error, null, now)
                : new CacheEntry(ToResponse(set.Value), null, null, now);
        }
        catch (Exception failure)
            when (failure is not OperationCanceledException)
        {
            // A corrupt segment throws: it is infrastructure, so the host
            // answers its fixed 500 (trace id, no detail).
            return new CacheEntry(
                null,
                null,
                ExceptionDispatchInfo.Capture(failure),
                now
            );
        }
    }

    // A clock that moved back counts as stale, so a bad clock can't pin an old
    // answer.
    private CacheEntry? Fresh(DateTimeOffset now)
    {
        CacheEntry? cached = _cached;
        if (cached is null || now < cached.At)
        {
            return null;
        }

        return
            now - cached.At
            < (cached.Response is null ? FailureCacheLifetime : CacheLifetime)
            ? cached
            : null;
    }

    private static PublicPassagesResponse ToResponse(PublicPassageSet set) =>
        new(
            FeatureCollectionType,
            [
                .. set.Passages.Select(
                    (passage, passageIdx) =>
                        new PublicPassageFeatureResponse(
                            "Feature",
                            $"passage-{passageIdx}",
                            new PublicPassageGeometryResponse(
                                "LineString",
                                [
                                    .. passage.Points.Select(point =>
                                        new[]
                                        {
                                            Math.Round(
                                                point.Longitude,
                                                CoordinateDecimals
                                            ),
                                            Math.Round(
                                                point.Latitude,
                                                CoordinateDecimals
                                            ),
                                        }
                                    ),
                                ]
                            ),
                            new PublicPassagePropertiesResponse(
                                ToSeconds(passage.StartedAt),
                                ToSeconds(passage.EndedAt),
                                [
                                    .. passage.Points.Select(point =>
                                        ToSeconds(point.Time)
                                    ),
                                ],
                                Math.Round(passage.DistanceM / 1852, 1),
                                passage.Title
                            )
                        )
                ),
            ],
            set.RulesOff
        )
        {
            // Open item #75: ids are positions in this answer, never the stored
            // id.
            Stays =
            [
                .. set.Stays.Select(
                    (stay, stayIdx) =>
                        new PublicStayResponse(
                            $"stay-{stayIdx}",
                            stay.Kind.ToString(),
                            ToSeconds(stay.StartedAt),
                            ToSeconds(stay.EndedAt),
                            Math.Round(stay.Latitude, CoordinateDecimals),
                            Math.Round(stay.Longitude, CoordinateDecimals),
                            stay.Place
                        )
                ),
            ],
        };

    // Only a good answer is cacheable; a failure must be asked again.
    public static void MarkPublicCache(
        HttpResponse response,
        bool rulesOff = false
    )
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = rulesOff
            ? CacheControlRulesOff
            : CacheControl;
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
