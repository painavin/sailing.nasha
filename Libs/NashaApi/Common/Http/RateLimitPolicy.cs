/*
 * Module Name
 *
 *      RateLimitPolicy.cs
 *
 * Reference
 *
 *      docs/architecture/common/rate-limiting.md
 *
 * Abstract
 *
 *      Names and windows of every rate-limited route, and the option that
 *      bounds the limiter's memory. Limits stay with the options that already
 *      own them.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.Extensions.Options;
using NashaApi.Apis;

namespace NashaApi.Helpers;

// TotalLimit, when set, also caps all clients together within the window.
public sealed record RateLimitPolicy(string Name, TimeSpan Window)
{
    public int? TotalLimit { get; init; }
}

public static class RateLimitPolicies
{
    public static readonly RateLimitPolicy PublicStats = new(
        "public-stats",
        TimeSpan.FromMinutes(1)
    );

    public static readonly RateLimitPolicy PublicReadings = new(
        "public-readings",
        TimeSpan.FromMinutes(1)
    );

    public static readonly RateLimitPolicy ReadingsWrite = new(
        "readings-write",
        TimeSpan.FromMinutes(1)
    );

    public static readonly RateLimitPolicy PublicPassages = new(
        "public-passages",
        TimeSpan.FromMinutes(1)
    );

    public static readonly RateLimitPolicy PublicSite = new(
        "public-site",
        TimeSpan.FromMinutes(1)
    );

    public static readonly RateLimitPolicy LogbookSearch = new(
        "logbook-search",
        TimeSpan.FromMinutes(1)
    );

    public static readonly RateLimitPolicy ClientLog = new(
        "client-log",
        TimeSpan.FromMinutes(1)
    )
    {
        TotalLimit = ClientLogApi.TotalLimit,
    };
}

public sealed class RateLimiterOptions
{
    public const string SectionName = "Nasha:RateLimiter";

    // Distinct clients tracked per policy and window; past this the oldest is
    // dropped, so memory stays bounded.
    public int MaxTrackedClients { get; set; } = 10_000;
}

public sealed class RateLimiterOptionsValidator
    : IValidateOptions<RateLimiterOptions>
{
    public ValidateOptionsResult Validate(
        string? name,
        RateLimiterOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.MaxTrackedClients is < 1 or > 1_000_000
            ? ValidateOptionsResult.Fail(
                $"{RateLimiterOptions.SectionName}:MaxTrackedClients must be 1 to 1000000."
            )
            : ValidateOptionsResult.Success;
    }
}
