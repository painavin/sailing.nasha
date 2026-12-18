/*
 * Module Name
 *
 *      PushoverFailure.cs
 *
 * Abstract
 *
 *      Why a Pushover call failed, so a caller can tell a dead user key from a
 *      bad application token from an outage. The kind rides in Error.Details;
 *      the Error's own text is Pushover's, with the token and the key removed.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Common;

namespace NashaLib.Notify;

public enum PushoverFailureKind
{
    // Pushover says this person's key is dead: clear it and ask them to
    // subscribe again.
    InvalidUserKey,

    // Pushover refuses the application token: every alarm would fail.
    InvalidToken,

    // The secret store has no token, or cannot be read.
    TokenMissing,

    // HTTP 429: the account's monthly messages are used up.
    LimitReached,

    // Pushover answered but said no (status 0 for another reason).
    Rejected,

    // A timeout, a network error, a 5xx or an unreadable answer: Pushover may
    // be down.
    Unavailable,

    // Refused here before anything was sent (over-long text, an emergency with
    // no retry or expire).
    InvalidMessage,
}

public sealed record PushoverFailure(PushoverFailureKind Kind);

public static class PushoverErrors
{
    public static Error Create(PushoverFailureKind kind, string message)
    {
        ErrorKind errorKind = kind switch
        {
            PushoverFailureKind.InvalidUserKey
            or PushoverFailureKind.InvalidMessage => ErrorKind.Validation,
            PushoverFailureKind.LimitReached => ErrorKind.RateLimited,
            _ => ErrorKind.Conflict,
        };
        return new Error(errorKind, message)
        {
            Details = new PushoverFailure(kind),
        };
    }

    public static PushoverFailureKind? KindOf(Error? error) =>
        (error?.Details as PushoverFailure)?.Kind;

    // Never lets a secret into an error, a log line or an audit entry: every
    // named secret is replaced by this text.
    public static string Scrub(string? text, params string?[] secrets)
    {
        string result = text ?? string.Empty;
        foreach (string? secret in secrets)
        {
            if (!string.IsNullOrEmpty(secret))
            {
                result = result.Replace(
                    secret,
                    "[removed]",
                    StringComparison.Ordinal
                );
            }
        }

        return result;
    }
}
