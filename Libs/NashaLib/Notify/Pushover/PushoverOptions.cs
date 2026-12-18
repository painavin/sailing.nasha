/*
 * Module Name
 *
 *      PushoverOptions.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 8
 *
 * Abstract
 *
 *      Where Pushover's API is, and Pushover's own limits. Bound from
 *      Nasha:Pushover, validated at startup. The application token is not here:
 *      it is a secret (ISecretStore, SecretNames.PushoverToken).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Notify;

// Pushover's own limits and the retry rules, measured 2026-12-11.
public static class PushoverLimits
{
    [FixedLimit(
        FixedLimitArea.Requests,
        "Longest message body Pushover accepts",
        "characters"
    )]
    public const int MaxBodyLength = 1024;

    [FixedLimit(
        FixedLimitArea.Requests,
        "Longest message title Pushover accepts",
        "characters"
    )]
    public const int MaxTitleLength = 250;

    [FixedLimit(
        FixedLimitArea.Requests,
        "Shortest repeat interval Pushover accepts for an emergency message",
        "seconds"
    )]
    public const int MinRetrySeconds = 30;

    [FixedLimit(
        FixedLimitArea.Requests,
        "Longest time Pushover keeps repeating an emergency message",
        "seconds"
    )]
    public const int MaxExpireSeconds = 10_800;

    [FixedLimit(
        FixedLimitArea.Requests,
        "Most times Pushover repeats one emergency message",
        "repeats"
    )]
    public const int MaxRepeats = 50;

    [FixedLimit(
        FixedLimitArea.Requests,
        "Fastest the site reads a Pushover receipt",
        "seconds"
    )]
    public const int MinPollSeconds = 5;

    [FixedLimit(
        FixedLimitArea.Retries,
        "How many times a Pushover call is tried again after a server error or a timeout",
        "retries"
    )]
    public const int RetryAttempts = 2;

    [FixedLimit(
        FixedLimitArea.Retries,
        "How long to wait before trying a Pushover call again after a server error",
        "seconds"
    )]
    public const int RetryDelaySeconds = 5;

    [FixedLimit(
        FixedLimitArea.Retries,
        "How long one try of a Pushover call may take",
        "seconds"
    )]
    public const int AttemptTimeoutSeconds = 15;

    [FixedLimit(
        FixedLimitArea.Retries,
        "How long a Pushover call may take in all, with its retries",
        "seconds"
    )]
    public const int TotalTimeoutSeconds = 50;
}

public sealed class PushoverOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Pushover";

    public const string DefaultBaseAddress = "https://api.pushover.net/";

    public Uri BaseAddress { get; set; } = new(DefaultBaseAddress);
}

public sealed class PushoverOptionsValidator : IValidateOptions<PushoverOptions>
{
    public ValidateOptionsResult Validate(string? name, PushoverOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = new();
        if (
            !options.BaseAddress.IsAbsoluteUri
            || options.BaseAddress.Scheme != Uri.UriSchemeHttps
            || options.BaseAddress.AbsolutePath != "/"
        )
        {
            failures.Add(
                $"{PushoverOptions.SectionName}:{nameof(PushoverOptions.BaseAddress)} must be an https address with no path (the default is {PushoverOptions.DefaultBaseAddress})."
            );
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
