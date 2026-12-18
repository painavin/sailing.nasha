/*
 * Module Name
 *
 *      RateLimiter.cs
 *
 * Reference
 *
 *      docs/architecture/common/rate-limiting.md
 *
 * Abstract
 *
 *      The one rate limiter for every anonymous or best-effort route: a fixed
 *      window per policy and per instance, counted per client key. Keys are
 *      held in memory for one window only and are never logged.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Options;

namespace NashaApi.Helpers;

// A plain implementation, not System.Threading.RateLimiting: that has no
// injectable clock, ties window resets to its own timers, and cannot read a
// limit the owner changes at run time.
public interface IRateLimiter
{
    // False when this call is over the limit. The caller maps that to
    // Error.RateLimited and its own message.
    bool TryAcquire(
        RateLimitPolicy policy,
        string? clientKey,
        int limit,
        DateTimeOffset now
    );
}

public sealed class RateLimiter(IOptions<RateLimiterOptions> options)
    : IRateLimiter
{
    public const string UnknownClient = "unknown";

    private readonly ConcurrentDictionary<string, PolicyState> _policies = new(
        StringComparer.Ordinal
    );

    public bool TryAcquire(
        RateLimitPolicy policy,
        string? clientKey,
        int limit,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(policy);

        string client = string.IsNullOrEmpty(clientKey)
            ? UnknownClient
            : clientKey;
        return _policies
            .GetOrAdd(policy.Name, _ => new PolicyState())
            .TryAcquire(
                policy,
                client,
                limit,
                now,
                options.Value.MaxTrackedClients
            );
    }

    private sealed class PolicyState
    {
        private readonly Lock _gate = new();

        private readonly Dictionary<string, int> _counts = new(
            StringComparer.Ordinal
        );

        // Oldest first, so a full table drops the oldest rather than refusing a
        // new visitor.
        private readonly Queue<string> _order = new();

        private DateTimeOffset _windowStart;

        private int _total;

        public bool TryAcquire(
            RateLimitPolicy policy,
            string client,
            int limit,
            DateTimeOffset now,
            int maxTracked
        )
        {
            lock (_gate)
            {
                // A clock that moves back starts a fresh window rather than
                // freezing the old one.
                if (now - _windowStart >= policy.Window || now < _windowStart)
                {
                    _windowStart = now;
                    _total = 0;
                    _counts.Clear();
                    _order.Clear();
                }

                bool known = _counts.TryGetValue(client, out int used);
                if (
                    used >= limit
                    || (
                        policy.TotalLimit is { } totalLimit
                        && _total >= totalLimit
                    )
                )
                {
                    return false;
                }

                // A flood of made-up keys pushes out the oldest, never the next
                // real visitor.
                if (!known)
                {
                    if (_counts.Count >= maxTracked)
                    {
                        _counts.Remove(_order.Dequeue());
                    }

                    _order.Enqueue(client);
                }

                _total++;
                _counts[client] = used + 1;
                return true;
            }
        }
    }
}
