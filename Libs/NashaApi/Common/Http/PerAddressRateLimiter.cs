/*
 * Module Name
 *
 *      PerAddressRateLimiter.cs
 *
 * Abstract
 *
 *      Best-effort fixed-window call counter per client address, per instance, the same pattern as the basemap token
 *      endpoint. Addresses are held in memory for one window only and never logged.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;


namespace NashaApi.Helpers;

public sealed class PerAddressRateLimiter
{
    // Distinct callers tracked per window; past this, new callers are refused rather than growing memory.
    public const int MaxTrackedCallers = 10_000;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();

    private readonly Dictionary<string, int> _calls = new(StringComparer.Ordinal);

    private DateTimeOffset _windowStart;

    // False when this call is over the limit; a clock that moves back starts a fresh window.
    public bool TryCount(string? callerAddress, DateTimeOffset now, int limit)
    {
        lock (_gate)
        {
            if (now - _windowStart >= Window || now < _windowStart)
            {
                _windowStart = now;
                _calls.Clear();
            }

            var caller = string.IsNullOrEmpty(callerAddress) ? "unknown" : callerAddress;
            if (!_calls.TryGetValue(caller, out var count) && _calls.Count >= MaxTrackedCallers)
            {
                return false;
            }

            _calls[caller] = count + 1;
            return count < limit;
        }
    }
}
