/*
 * Module Name
 *
 *      IPushoverClient.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 8
 *
 * Abstract
 *
 *      The Pushover calls the alarms need: send, read a receipt, cancel,
 *      validate a key. Every failure is a loud Result with Pushover's own text,
 *      never swallowed. Pushover's acknowledged_by is an account key and is not
 *      carried.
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
using NashaLib.Common;

namespace NashaLib.Notify;

public enum PushoverPriority
{
    Lowest = -2,
    Low = -1,
    Normal = 0,
    High = 1,
    Emergency = 2,
}

public sealed class PushoverMessage(string userKey, string body)
{
    public string UserKey { get; } = userKey;

    public string Body { get; } = body;

    public string? Title { get; init; }

    public PushoverPriority Priority { get; init; } = PushoverPriority.Normal;

    // Emergency only: Pushover needs a repeat of at least 30 seconds and a stop
    // of at most 3 hours.
    public TimeSpan? Retry { get; init; }

    public TimeSpan? Expire { get; init; }

    // Lets one call cancel every receipt of the same alarm.
    public string? Tag { get; init; }
}

// Receipt is set for emergency priority only.
public sealed record PushoverSent(string RequestId, string? Receipt);

public sealed record PushoverReceipt(
    bool Acknowledged,
    DateTimeOffset? AcknowledgedAt,
    bool Expired,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? LastDeliveredAt
);

public sealed record PushoverUserCheck(
    bool Valid,
    IReadOnlyList<string> Devices
);

// What Pushover says about an application's monthly messages; only its being
// answered at all is used to check a token.
public sealed record PushoverAppLimits(int Limit, int Remaining);

public interface IPushoverClient
{
    // Asks Pushover whether this application token is real, with the
    // application-limits call, which needs no user key and sends nothing.
    Task<Result<PushoverAppLimits>> CheckTokenAsync(
        string token,
        CancellationToken cancellationToken
    );

    Task<Result<PushoverSent>> SendAsync(
        PushoverMessage message,
        CancellationToken cancellationToken
    );

    // Pushover allows a poll no faster than every 5 seconds.
    Task<Result<PushoverReceipt>> GetReceiptAsync(
        string receipt,
        CancellationToken cancellationToken
    );

    Task<Result> CancelAsync(
        string receipt,
        CancellationToken cancellationToken
    );

    // Cancels every open receipt carrying the tag, for a send whose outcome is
    // unknown (no receipt came back). Cancelling twice is harmless.
    Task<Result> CancelByTagAsync(
        string tag,
        CancellationToken cancellationToken
    );

    // Sends nothing: says whether a stored key still works and lists the
    // devices behind it.
    Task<Result<PushoverUserCheck>> ValidateAsync(
        string userKey,
        CancellationToken cancellationToken
    );
}
