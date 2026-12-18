/*
 * Module Name
 *
 *      PushoverAttempts.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Abstract
 *
 *      The rules for one subscribe or unsubscribe attempt: the random value
 *      that ties Pushover's return to the person who started it, how long it
 *      lives, and the shape of a key. No I/O; the clock is a parameter. Flow:
 *      alarm-delivery.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NashaLib.People;
using NashaLib.Settings;

namespace NashaLib.Notify;

public static partial class PushoverAttempts
{
    [FixedLimit(
        FixedLimitArea.Time,
        "How long a Pushover subscribe or unsubscribe link stays valid after the person pressed the button"
    )]
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    // How far a server clock may be corrected backwards without ending an
    // attempt that has only just started.
    private static readonly TimeSpan _clockSkew = TimeSpan.FromMinutes(1);

    // 128 bits.
    private const int RandBytes = 16;

    // base64url of 16 bytes is 22 characters; a longer value cannot be ours.
    private const int MaxRandLength = 64;

    // What a Pushover user key looks like: 30 letters and digits.
    public const int KeyLength = 30;

    public static (string Rand, PendingPushoverAttempt Attempt) Begin(
        PendingPushoverKind kind,
        DateTimeOffset now
    )
    {
        string rand = Base64Url.EncodeToString(
            RandomNumberGenerator.GetBytes(RandBytes)
        );
        return (
            rand,
            new PendingPushoverAttempt(
                HashOf(rand),
                now.ToUniversalTime() + Lifetime,
                kind
            )
        );
    }

    // Only this hash is stored, so a copy of the database does not hold a link
    // that works.
    public static string HashOf(string rand) =>
        Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(rand)));

    // Constant time, so how much of a wrong value matched is not visible in how
    // long this takes.
    public static bool Matches(PendingPushoverAttempt attempt, string? rand)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        if (
            string.IsNullOrEmpty(rand)
            || rand.Length > MaxRandLength
            || !Base64Url.IsValid(rand)
        )
        {
            return false;
        }

        byte[] stored;
        try
        {
            stored = Base64Url.DecodeFromChars(attempt.RandHash);
        }
        catch (FormatException)
        {
            return false;
        }

        byte[] supplied = SHA256.HashData(Encoding.UTF8.GetBytes(rand));
        return CryptographicOperations.FixedTimeEquals(stored, supplied);
    }

    // At the moment of expiry the link is already dead. A clock that moved back
    // by more than a minute leaves it dead too, so a bad clock cannot keep a
    // link alive.
    public static bool IsLive(
        PendingPushoverAttempt attempt,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(attempt);

        DateTimeOffset at = now.ToUniversalTime();
        return at < attempt.ExpiresAt
            && attempt.ExpiresAt - at <= Lifetime + _clockSkew;
    }

    public static bool IsKeyShape(string? key) =>
        key is not null && KeyShape().IsMatch(key);

    [GeneratedRegex(@"^[A-Za-z0-9]{30}\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyShape();
}
