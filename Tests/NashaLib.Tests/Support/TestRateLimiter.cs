/*
 * Module Name
 *
 *      TestRateLimiter.cs
 *
 * Abstract
 *
 *      Tests: the test rate limiter helper.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// A real RateLimiter with default options, for tests that build an API by hand.
using Microsoft.Extensions.Options;
using NashaApi.Helpers;

namespace NashaLib.Tests;

internal static class TestRateLimiter
{
    public static RateLimiter New(int? maxTrackedClients = null) =>
        new(
            Options.Create(
                maxTrackedClients is { } max
                    ? new RateLimiterOptions { MaxTrackedClients = max }
                    : new RateLimiterOptions()
            )
        );
}
