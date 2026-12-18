/*
 * Module Name
 *
 *      RateLimiterFacts.cs
 *
 * Abstract
 *
 *      The one shared rate limiter: the limit and the window, separate clients
 *      and policies, the bounded table, a clock that jumps, the settings each
 *      route keeps, and the startup check on its options.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class RateLimiterFacts
{
    private static readonly DateTimeOffset _start = new(
        2026,
        12,
        11,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly RateLimitPolicy _policy = new(
        "test",
        TimeSpan.FromMinutes(1)
    );

    private static int Allowed(
        RateLimiter limiter,
        RateLimitPolicy policy,
        string? client,
        int limit,
        int calls,
        DateTimeOffset now
    )
    {
        int allowed = 0;
        for (int callIdx = 0; callIdx < calls; callIdx++)
        {
            allowed += limiter.TryAcquire(policy, client, limit, now) ? 1 : 0;
        }

        return allowed;
    }

    [Fact]
    public void TheLimitAllowsNCallsAndRefusesTheNextOne()
    {
        RateLimiter limiter = TestRateLimiter.New();

        Assert.Equal(
            3,
            Allowed(limiter, _policy, "198.51.100.1", 3, 3, _start)
        );
        Assert.False(limiter.TryAcquire(_policy, "198.51.100.1", 3, _start));
        Assert.False(
            limiter.TryAcquire(
                _policy,
                "198.51.100.1",
                3,
                _start.AddSeconds(30)
            )
        );
    }

    [Fact]
    public void TheWindowResetsExactlyWhenItPasses()
    {
        RateLimiter limiter = TestRateLimiter.New();
        Allowed(limiter, _policy, "a", 2, 2, _start);

        Assert.False(
            limiter.TryAcquire(
                _policy,
                "a",
                2,
                _start + _policy.Window - TimeSpan.FromMilliseconds(1)
            )
        );
        Assert.True(
            limiter.TryAcquire(_policy, "a", 2, _start + _policy.Window)
        );
    }

    [Fact]
    public void SeparateClientsAndSeparatePoliciesHaveSeparateCounts()
    {
        RateLimiter limiter = TestRateLimiter.New();
        RateLimitPolicy other = new("other", TimeSpan.FromMinutes(1));
        Allowed(limiter, _policy, "a", 1, 1, _start);

        Assert.False(limiter.TryAcquire(_policy, "a", 1, _start));
        Assert.True(limiter.TryAcquire(_policy, "b", 1, _start));
        Assert.True(limiter.TryAcquire(other, "a", 1, _start));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ClientsWithNoKeyShareOneBucket(string? missing)
    {
        RateLimiter limiter = TestRateLimiter.New();

        Assert.True(limiter.TryAcquire(_policy, null, 2, _start));
        Assert.True(limiter.TryAcquire(_policy, "", 2, _start));
        Assert.False(limiter.TryAcquire(_policy, missing, 2, _start));
        Assert.False(
            limiter.TryAcquire(_policy, RateLimiter.UnknownClient, 2, _start)
        );
    }

    [Fact]
    public void AClockThatMovesBackStartsAFreshWindow()
    {
        RateLimiter limiter = TestRateLimiter.New();
        Allowed(limiter, _policy, "a", 1, 1, _start);
        Assert.False(
            limiter.TryAcquire(_policy, "a", 1, _start.AddSeconds(10))
        );

        Assert.True(limiter.TryAcquire(_policy, "a", 1, _start.AddHours(-1)));
        Assert.False(
            limiter.TryAcquire(
                _policy,
                "a",
                1,
                _start.AddHours(-1).AddSeconds(1)
            )
        );
    }

    [Fact]
    public void AClockThatJumpsFarForwardOpensAFreshWindowOnce()
    {
        RateLimiter limiter = TestRateLimiter.New();
        Allowed(limiter, _policy, "a", 1, 1, _start);
        DateTimeOffset later = _start.AddDays(3);

        Assert.True(limiter.TryAcquire(_policy, "a", 1, later));
        Assert.False(limiter.TryAcquire(_policy, "a", 1, later));
    }

    [Fact]
    public void AFloodOfMadeUpKeysIsBoundedAndNeverRefusesTheNextVisitor()
    {
        const int max = 100;
        RateLimiter limiter = TestRateLimiter.New(max);
        Allowed(limiter, _policy, "first", 1, 1, _start);

        for (int floodIdx = 0; floodIdx < max * 10; floodIdx++)
        {
            Assert.True(
                limiter.TryAcquire(_policy, $"fake-{floodIdx}", 1, _start)
            );
        }

        // The oldest entries were dropped (so "first" counts afresh) and the
        // newest are still counted: at most max are held.
        Assert.True(limiter.TryAcquire(_policy, "first", 1, _start));
        Assert.False(
            limiter.TryAcquire(_policy, $"fake-{(max * 10) - 1}", 1, _start)
        );
        Assert.True(limiter.TryAcquire(_policy, "a-real-visitor", 1, _start));
    }

    [Fact]
    public void TheTableIsEmptiedWhenTheWindowPasses()
    {
        RateLimiter limiter = TestRateLimiter.New(10);
        for (int keyIdx = 0; keyIdx < 10; keyIdx++)
        {
            limiter.TryAcquire(_policy, $"k{keyIdx}", 1, _start);
        }

        DateTimeOffset later = _start + _policy.Window;

        Assert.Equal(10, Allowed(limiter, _policy, "newer", 100, 10, later));
        Assert.True(limiter.TryAcquire(_policy, "k9", 1, later));
    }

    [Fact]
    public void ATotalLimitCapsEveryoneTogetherAndRefusedCallsAreNotCounted()
    {
        RateLimiter limiter = TestRateLimiter.New();
        RateLimitPolicy capped = new("capped", TimeSpan.FromMinutes(1))
        {
            TotalLimit = 5,
        };

        Assert.Equal(2, Allowed(limiter, capped, "a", 2, 10, _start));
        Assert.Equal(2, Allowed(limiter, capped, "b", 2, 10, _start));
        Assert.Equal(1, Allowed(limiter, capped, "c", 2, 10, _start));
        Assert.False(limiter.TryAcquire(capped, "d", 2, _start));
        Assert.True(limiter.TryAcquire(capped, "d", 2, _start + capped.Window));
    }

    [Fact]
    public void EachRouteKeepsItsWindowAndItsLimit()
    {
        Assert.All(
            [
                RateLimitPolicies.PublicStats,
                RateLimitPolicies.PublicPassages,
                RateLimitPolicies.ClientLog,
            ],
            policy => Assert.Equal(TimeSpan.FromMinutes(1), policy.Window)
        );
        Assert.Equal(60, new PublicContainerOptions().RateLimitPerMinute);
        Assert.Equal(60, new SiteOptions().PublicRateLimitPerMinute);
        Assert.Equal(60, StatsApi.RateLimitPerMinute);
        Assert.Equal(60, PublicPassagesApi.RateLimitPerMinute);
        Assert.Equal(30, ClientLogApi.PerCallerLimit);
        Assert.Equal(120, ClientLogApi.TotalLimit);
        Assert.Equal(120, RateLimitPolicies.ClientLog.TotalLimit);
        Assert.Null(RateLimitPolicies.PublicStats.TotalLimit);
        Assert.Null(RateLimitPolicies.PublicPassages.TotalLimit);
        Assert.Equal(10_000, new RateLimiterOptions().MaxTrackedClients);
    }

    [Fact]
    public void EveryRoutePolicyHasItsOwnName()
    {
        RateLimitPolicy[] names = new[]
        {
            RateLimitPolicies.PublicStats,
            RateLimitPolicies.PublicPassages,
            RateLimitPolicies.ClientLog,
        };

        Assert.Equal(
            names.Length,
            names
                .Select(policy => policy.Name)
                .Distinct(StringComparer.Ordinal)
                .Count()
        );
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(10_000, true)]
    [InlineData(1_000_000, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(1_000_001, false)]
    public void TheTableBoundIsValidatedAtStartup(int maxTracked, bool valid) =>
        Assert.Equal(
            valid,
            new RateLimiterOptionsValidator()
                .Validate(
                    null,
                    new RateLimiterOptions { MaxTrackedClients = maxTracked }
                )
                .Succeeded
        );
}
