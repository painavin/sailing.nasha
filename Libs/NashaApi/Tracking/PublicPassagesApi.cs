/*
 * Module Name
 *
 *      PublicPassagesApi.cs
 *
 * Abstract
 *
 *      GET /api/public/passages (S3, S9): the stored public passages as GeoJSON-like data, for anyone. It only reads the
 *      derived record the processor wrote, and is never given the fix store, so it cannot reach a fix that was held back.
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
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using NashaLib.Common;
using NashaLib.Tracking;


namespace NashaApi.Apis;

public static class PublicPassagesRoutes
{
    public const string Passages = "public/passages";
}

// Type is "FeatureCollection". Nothing here says where the boat is now, how many legs were held back or why.
public sealed record PublicPassagesResponse(string Type, IReadOnlyList<PublicPassageFeatureResponse> Features);

public sealed record PublicPassageFeatureResponse(string Type, string Id, PublicPassageGeometryResponse Geometry, PublicPassagePropertiesResponse Properties);

// Coordinates are [longitude, latitude] pairs.
public sealed record PublicPassageGeometryResponse(string Type, IReadOnlyList<double[]> Coordinates);

// Times holds one UTC time per coordinate (whole seconds). DistanceNm is the leg's length to 0.1 nautical mile.
public sealed record PublicPassagePropertiesResponse(
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    IReadOnlyList<DateTimeOffset> Times,
    double DistanceNm);

public sealed class PublicPassagesApi(IPublicPassagesStore store)
{
    // Five minutes: the record changes only when the processor runs, and the delay already blurs it.
    public const string CacheControl = "public, max-age=300";

    public const string FeatureCollectionType = "FeatureCollection";

    public const int CoordinateDecimals = 4;

    public async Task<Result<PublicPassagesResponse>> GetAsync(CancellationToken cancellationToken)
    {
        var stored = await store.GetAsync(Vessels.Nasha, cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        // No record yet is an empty list, never an error.
        var passages = stored.Value?.Passages ?? [];
        return new PublicPassagesResponse(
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
                    Math.Round(passage.DistanceM / 1852, 1))))]);
    }

    // Only a good answer is cacheable; a failure must be asked again.
    public static void MarkPublicCache(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = CacheControl;
    }

    private static DateTimeOffset ToSeconds(DateTimeOffset time)
    {
        var utc = time.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, utc.Second, TimeSpan.Zero);
    }
}
