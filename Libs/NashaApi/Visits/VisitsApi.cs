/*
 * Module Name
 *
 *      VisitsApi.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 2
 *      docs/architecture/common/visit-telemetry.md section 3
 *      docs/architecture/common/visit-telemetry.md section 6
 *
 * Abstract
 *
 *      POST /api/visits, anonymous: validates one of the two beacon shapes,
 *      flags a bot from the browser string (which is not kept) and forwards
 *      the event. The visitor's address goes to the sink only as the event's
 *      location and is held nowhere else except, in memory, by the rate
 *      limiter. A refused body records nothing and is never echoed back.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Common.Visits;

namespace NashaApi.Apis;

// What the sink is given. The visitor's address is a separate argument, so no
// event field can carry it.
public sealed record VisitEvent(
    string Name,
    string VisitId,
    string? Path,
    bool IsBot,
    long? VisibleMs
);

public interface IVisitSink
{
    // The address is used only as the event's location: the platform looks
    // up the place and then masks it.
    void Record(VisitEvent visit, string? address);
}

public sealed partial class VisitsApi(
    IVisitSink sink,
    IRateLimiter limiter,
    TimeProvider timeProvider
)
{
    public const int PerAddressPerMinute = 120;

    public static readonly RateLimitPolicy Policy = new(
        "visits",
        TimeSpan.FromMinutes(1)
    );

    private static readonly JsonSerializerOptions _options = new(
        JsonSerializerDefaults.Web
    )
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    // Refusals are fixed words: nothing the caller sent is repeated.
    public async Task<Result> RecordAsync(
        HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        string? address = ClientAddress.From(request);
        if (
            !limiter.TryAcquire(
                Policy,
                address,
                PerAddressPerMinute,
                timeProvider.GetUtcNow()
            )
        )
        {
            return Error.RateLimited("Too many requests; try again later.");
        }

        VisitBeacon? beacon = await ReadAsync(request, cancellationToken);
        if (beacon is null || Validate(beacon) is not { } visit)
        {
            return Error.Validation("The visit isn't valid.");
        }

        bool isBot = VisitBots.IsBot(request.Headers.UserAgent.ToString());
        sink.Record(visit with { IsBot = isBot }, address);
        return Result.Success();
    }

    // Null when the body is too large, not JSON or not a beacon.
    private static async Task<VisitBeacon?> ReadAsync(
        HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        if (request.ContentLength > VisitsRoutes.MaxBodyBytes)
        {
            return null;
        }

        // One byte more than allowed tells a larger body from a full one.
        byte[] buffer = new byte[VisitsRoutes.MaxBodyBytes + 1];
        int used = 0;
        int read;
        while (
            used < buffer.Length
            && (
                read = await request.Body.ReadAsync(
                    buffer.AsMemory(used),
                    cancellationToken
                )
            ) > 0
        )
        {
            used += read;
        }

        if (used > VisitsRoutes.MaxBodyBytes)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<VisitBeacon>(
                buffer.AsSpan(0, used),
                _options
            );
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The event to record, or null when a field breaks its rule.
    public static VisitEvent? Validate(VisitBeacon beacon)
    {
        ArgumentNullException.ThrowIfNull(beacon);

        if (
            beacon.VisitId is not { } visitId
            || !VisitIdPattern().IsMatch(visitId)
        )
        {
            return null;
        }

        return beacon.Kind switch
        {
            VisitBeaconKinds.Open
                when beacon.VisibleMs is null
                    && CleanPath(beacon.Path) is { } path => new VisitEvent(
                VisitEventNames.Open,
                visitId,
                path,
                false,
                null
            ),
            VisitBeaconKinds.Leave
                when beacon.Path is null
                    && beacon.VisibleMs is >= 0 and { } visibleMs =>
                new VisitEvent(
                    VisitEventNames.Leave,
                    visitId,
                    null,
                    false,
                    Math.Min(visibleMs, VisitsRoutes.MaxVisibleMs)
                ),
            _ => null,
        };
    }

    // No query, no fragment, no control characters, cut to its limit; it must
    // be a path.
    public static string? CleanPath(string? path)
    {
        if (path is null)
        {
            return null;
        }

        int end = path.AsSpan().IndexOfAny('?', '#');
        string trimmed = end < 0 ? path : path[..end];
        string clean = string.Concat(
            Array.FindAll(trimmed.ToCharArray(), c => !char.IsControl(c))
        );
        if (clean.Length > VisitsRoutes.MaxPathLength)
        {
            clean = clean[..VisitsRoutes.MaxPathLength];
        }

        return clean.StartsWith('/') ? clean : null;
    }

    [GeneratedRegex(
        @"\A[A-Za-z0-9-]{8,40}\z",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100
    )]
    private static partial Regex VisitIdPattern();
}
