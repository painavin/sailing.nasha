/*
 * Module Name
 *
 *      PublicPassagesApi.cs
 *
 * Abstract
 *
 *      GET /api/public/passages (S3, S9): the stored public passages as GeoJSON-like data, for anyone. It only reads the
 *      derived record the processor wrote, and is never given the GPS fix store, so it cannot reach a GPS fix that was held back.
 *      Positions go out to four decimals and times to whole seconds. No parameter is read. Rules: docs/guides/public-passages.md.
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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;


namespace NashaApi.Apis;

public static class PublicPassagesRoutes
{
    public const string Passages = "public/passages";
}

// Type is "FeatureCollection". Nothing here says where the boat is now, how many legs were held back or why.
// PrivacyRulesOff is true only while the stored record was built with the delay at 0 (the Owner switched the rules off).
public sealed record PublicPassagesResponse(string Type, IReadOnlyList<PublicPassageFeatureResponse> Features, bool PrivacyRulesOff);

public sealed record PublicPassageFeatureResponse(string Type, string Id, PublicPassageGeometryResponse Geometry, PublicPassagePropertiesResponse Properties);

// Coordinates are [longitude, latitude] pairs.
public sealed record PublicPassageGeometryResponse(string Type, IReadOnlyList<double[]> Coordinates);

// Times holds one UTC time per coordinate (whole seconds). DistanceNm is the leg's length to 0.1 nautical mile.
public sealed record PublicPassagePropertiesResponse(
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    IReadOnlyList<DateTimeOffset> Times,
    double DistanceNm);

public sealed partial class PublicPassagesApi(
    IPublicPassagesStore store,
    IOptionsMonitor<PublicTrackingOptions> options,
    SplitRulesSource rulesSource,
    SegmentSetFingerprint fingerprint,
    IPassageVisibilityStore visibility,
    IOptionsMonitor<SiteOptions> site,
    TimeProvider timeProvider,
    IRateLimiter limiter,
    ILogger<PublicPassagesApi> logger)
{
    // Five minutes: the record changes only when the processor runs, and the delay already blurs it.
    [FixedLimit(FixedLimitArea.Requests, "How long browsers and the edge may keep the public passages answer")]
    public const string CacheControl = "public, max-age=300";

    public const string FeatureCollectionType = "FeatureCollection";

    [FixedLimit(FixedLimitArea.Privacy, "Decimal places in the public passages answer", "decimals")]
    public const int CoordinateDecimals = 4;

    // The stored record changes only when the processor runs, so one read serves everyone for this long. The query string
    // is never part of the key: a random one cannot cause another read.
    [FixedLimit(FixedLimitArea.Requests, "How long the public passages answer is kept in memory per instance")]
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(60);

    // Per caller address and window, the same pattern as the basemap token; an anonymous route must not be able to burn
    // the database's request units.
    public const int RateLimitPerMinute = SiteOptions.DefaultPublicRateLimitPerMinute;

    private readonly SemaphoreSlim _readGate = new(1, 1);

    // An immutable entry behind a volatile reference: a reader outside the gate sees the old one or the new one, never a mix.
    private volatile CacheEntry? _cached;

    // A failed or corrupt read is remembered this long, so a failing store is not read once per request.
    [FixedLimit(FixedLimitArea.Requests, "How long a failed or corrupt public record read is remembered")]
    public static readonly TimeSpan FailureCacheLifetime = TimeSpan.FromSeconds(5);

    private sealed record CacheEntry(PublicPassagesResponse? Response, Error? Failure, ExceptionDispatchInfo? Thrown, DateTimeOffset At)
    {
        public Result<PublicPassagesResponse> Replay()
        {
            Thrown?.Throw();
            return Failure is { } error ? error : Response!;
        }
    }

    public async Task<Result<PublicPassagesResponse>> GetAsync(string? callerAddress, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (!limiter.TryAcquire(RateLimitPolicies.PublicPassages, callerAddress, site.CurrentValue.PublicRateLimitPerMinute, now))
        {
            return Error.RateLimited("Too many requests; try again in a minute.");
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

            CacheEntry entry = await ReadAsync(now, cancellationToken);
            _cached = entry;
            return entry.Replay();
        }
        finally
        {
            _readGate.Release();
        }
    }

    private async Task<CacheEntry> ReadAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            Result<PublicPassagesRecord?> stored = await store.GetAsync(Vessels.Nasha, cancellationToken);
            if (stored.IsFailure)
            {
                return new CacheEntry(null, stored.Error, null, now);
            }

            // No record is an empty list, never an error, but a warning so a missing run or a wrong store is visible.
            if (stored.Value is null)
            {
                LogNoRecord(logger);
            }

            // Any difference between what the record was built with and what is stored now (the settings, the splitter version,
            // the segment set or the hidden set) empties the answer until tracking public is run again: a bigger zone or delay, or a rebuilt
            // log, must retract what was published, and a smaller one must not be trusted. An old record with no stamp is treated
            // the same. Only the hash of the segments is read here, never a position.
            PublicPassagesRecord? record = stored.Value;
            if (record is { StampUnreadable: true })
            {
                LogUnreadableStamp(logger);
                record = null;
            }

            if (record is not null)
            {
                Result<string> segmentsHash = await fingerprint.ComputeAsync(Vessels.Nasha, cancellationToken);
                if (segmentsHash.IsFailure)
                {
                    return new CacheEntry(null, segmentsHash.Error, null, now);
                }

                // S5: only a hash of the hidden spans is taken here; a record built for another hidden set is never served.
                Result<IReadOnlyList<HiddenPassage>> hidden = await visibility.ListAsync(Vessels.Nasha, cancellationToken);
                if (hidden.IsFailure)
                {
                    return new CacheEntry(null, hidden.Error, null, now);
                }

                PublicPassagesStampInputs inputs = new(rulesSource.Current.SplitterVersion, segmentsHash.Value, HiddenPassages.Fingerprint(hidden.Value));
                if (record.Stamp != PublicPassagesStamp.Of(options.CurrentValue, inputs))
                {
                    LogStaleSettings(logger);
                    record = null;
                }
            }

            return new CacheEntry(ToResponse(record?.Passages ?? [], record?.Stamp is { DelayMinutes: 0 }), null, null, now);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // A corrupt record throws: it is infrastructure, so the host answers its fixed 500 (trace id, no detail).
            return new CacheEntry(null, null, ExceptionDispatchInfo.Capture(failure), now);
        }
    }

    // A clock that moved back counts as stale, so a bad clock can't pin an old answer.
    private CacheEntry? Fresh(DateTimeOffset now)
    {
        CacheEntry? cached = _cached;
        if (cached is null || now < cached.At)
        {
            return null;
        }

        return now - cached.At < (cached.Response is null ? FailureCacheLifetime : CacheLifetime) ? cached : null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The stored public passages were built with different settings or segments (delay, hold-back, privacy zones, splitter version, segment set or hidden set); serving an empty list until tracking public is run again.")]
    private static partial void LogStaleSettings(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The stored public passages record has an unreadable stamp; serving an empty list until tracking public is run again.")]
    private static partial void LogUnreadableStamp(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No public passages record is stored; serving an empty list. Has tracking public been run?")]
    private static partial void LogNoRecord(ILogger logger);

    private static PublicPassagesResponse ToResponse(IReadOnlyList<PublicPassage> passages, bool rulesOff) =>
        new(
            FeatureCollectionType,
            [.. passages.Select((passage, passageIdx) => new PublicPassageFeatureResponse(
                "Feature",
                $"passage-{passageIdx}",
                new PublicPassageGeometryResponse(
                    "LineString",
                    [.. passage.Points.Select(point => new[] { Math.Round(point.Longitude, CoordinateDecimals), Math.Round(point.Latitude, CoordinateDecimals) })]),
                new PublicPassagePropertiesResponse(
                    ToSeconds(passage.StartedAt),
                    ToSeconds(passage.EndedAt),
                    [.. passage.Points.Select(point => ToSeconds(point.Time))],
                    Math.Round(passage.DistanceM / 1852, 1))))],
            rulesOff);

    // Only a good answer is cacheable; a failure must be asked again.
    public static void MarkPublicCache(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = CacheControl;
    }

    private static DateTimeOffset ToSeconds(DateTimeOffset time)
    {
        DateTimeOffset utc = time.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, utc.Second, TimeSpan.Zero);
    }
}
