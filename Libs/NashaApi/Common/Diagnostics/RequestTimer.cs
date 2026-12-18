/*
 * Module Name
 *
 *      RequestTimer.cs
 *
 * Abstract
 *
 *      Times one API call: total duration, named phases and the cold-start
 *      mark, rendered as a Server-Timing value. Coarse numbers and fixed names
 *      only, so it is the same for every role and carries no user data.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaApi.Helpers;

// Fields are request field names only; Reason is the message the caller was
// shown.
public sealed record RequestRefusal(
    ErrorKind Kind,
    string Fields,
    string Reason
);

public sealed class RequestTimer
{
    public const string ColdStartName = "coldstart";
    public const string TotalName = "total";

    // Bounds the header and the log line if a caller ever invents phase names.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Most timing phases one API call records",
        "phases"
    )]
    private const int MaxPhases = 8;

    private static readonly AsyncLocal<RequestTimer?> _current = new();

    private readonly TimeProvider _clock;
    private readonly long _startedAt;
    private readonly Dictionary<string, (long Ticks, int Count)> _phases = new(
        StringComparer.Ordinal
    );
    private readonly Lock _gate = new();

    public RequestTimer(
        string functionName,
        TimeProvider clock,
        ProcessInfo process
    )
    {
        FunctionName = functionName;
        _clock = clock;
        _startedAt = clock.GetTimestamp();
        // The first request of a process paid the cold start; the process age
        // at arrival says how long that took.
        ColdStart = process.TryClaimFirstRequest() ? process.Age : null;
    }

    // The timer of the call running on this async flow, or null outside a timed
    // call.
    public static RequestTimer? Current => _current.Value;

    public string FunctionName { get; }

    public TimeSpan? ColdStart { get; }

    public bool IsColdStart => ColdStart is not null;

    public TimeSpan Elapsed => _clock.GetElapsedTime(_startedAt);

    // Why the call was refused (first one wins), so ApiTiming can log the
    // reason beside the status.
    public RequestRefusal? Refusal { get; private set; }

    public void NoteRefusal(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);

        Refusal ??= new RequestRefusal(
            error.Kind,
            string.Join(
                ",",
                (error.FieldErrors?.Keys ?? [])
                    .OrderBy(field => field, StringComparer.Ordinal)
                    .Select(UntrustedText.ForLog)
            ),
            UntrustedText.ForLog(error.Message)
        );
    }

    public IReadOnlyDictionary<string, (TimeSpan Total, int Count)> Phases
    {
        get
        {
            lock (_gate)
            {
                return _phases.ToDictionary(
                    phase => phase.Key,
                    phase =>
                        (
                            TimeSpan.FromTicks(phase.Value.Ticks),
                            phase.Value.Count
                        )
                );
            }
        }
    }

    // Makes this the current timer for the async flow; dispose the result to
    // put the previous one back.
    public IDisposable MakeCurrent()
    {
        RequestTimer? previous = _current.Value;
        _current.Value = this;
        return new Scope(() => _current.Value = previous);
    }

    public IDisposable Phase(string name)
    {
        long started = _clock.GetTimestamp();
        return new Scope(() => AddPhase(name, _clock.GetElapsedTime(started)));
    }

    // Phases of overlapping calls add up, so a phase can exceed the total when
    // reads run in parallel.
    public void AddPhase(string name, TimeSpan elapsed)
    {
        string safeName = Sanitize(name);
        lock (_gate)
        {
            if (
                !_phases.TryGetValue(
                    safeName,
                    out (long Ticks, int Count) existing
                )
                && _phases.Count >= MaxPhases
            )
            {
                return;
            }

            _phases[safeName] = (
                existing.Ticks + elapsed.Ticks,
                existing.Count + 1
            );
        }
    }

    // e.g. "coldstart;dur=812, cosmos;dur=120, total;dur=951"
    public string ToServerTiming()
    {
        StringBuilder header = new();
        if (ColdStart is { } coldStart)
        {
            Append(header, ColdStartName, coldStart);
        }

        foreach (
            KeyValuePair<
                string,
                (TimeSpan Total, int Count)
            > phase in Phases.OrderBy(
                phase => phase.Key,
                StringComparer.Ordinal
            )
        )
        {
            Append(header, phase.Key, phase.Value.Total);
        }

        Append(header, TotalName, Elapsed);
        return header.ToString();
    }

    // e.g. "blob=4ms/1,cosmos=120ms/9" (name = summed time / call count).
    public string PhaseSummary() =>
        string.Join(
            ",",
            Phases
                .OrderBy(phase => phase.Key, StringComparer.Ordinal)
                .Select(phase =>
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{phase.Key}={Whole(phase.Value.Total)}ms/{phase.Value.Count}"
                    )
                )
        );

    private static void Append(
        StringBuilder header,
        string name,
        TimeSpan duration
    )
    {
        if (header.Length > 0)
        {
            header.Append(", ");
        }

        header
            .Append(name)
            .Append(";dur=")
            .Append(Whole(duration).ToString(CultureInfo.InvariantCulture));
    }

    private static long Whole(TimeSpan duration) =>
        (long)Math.Round(duration.TotalMilliseconds);

    // Server-Timing names are HTTP tokens; keep to lower-case letters and
    // digits so nothing odd is ever echoed.
    private static string Sanitize(string name)
    {
        string clean = new([
            .. name.ToLowerInvariant()
                .Where(char.IsAsciiLetterOrDigit)
                .Take(24),
        ]);
        return clean.Length == 0 ? "other" : clean;
    }

    private sealed class Scope(Action onDispose) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                onDispose();
            }
        }
    }
}
