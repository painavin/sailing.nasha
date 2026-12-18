/*
 * Module Name
 *
 *      SplitTrace.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      An optional observer of the leg and stay splitter. It reports what the
 *      cleaner and the two loops know only in local variables, so a developer
 *      tool can show why a GPS fix was labelled as it was. Null in production;
 *      with or without it Split returns the same segments (gps-fix-processing
 *      5.3). Pure data, no I/O.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NashaLib.Tracking;

public interface ISplitTrace
{
    void Emit(SplitTraceEvent traceEvent);
}

// Keeps the events in the order they were emitted: the cleaner's first, then
// LabelMotion's, then MarkStays' and the segments'.
public sealed class SplitTraceLog : ISplitTrace
{
    private readonly List<SplitTraceEvent> _events = [];

    public IReadOnlyList<SplitTraceEvent> Events => _events;

    public void Emit(SplitTraceEvent traceEvent)
    {
        ArgumentNullException.ThrowIfNull(traceEvent);

        _events.Add(traceEvent);
    }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CleanVerdict
{
    Kept = 1,
    Invalid = 2,
    Duplicate = 3,
    Outlier = 4,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SpeedSource
{
    // The GPS fix's own speed over ground.
    Sog = 1,

    // Distance over time to the GPS fix before (the first uses the one after).
    Derived = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StayVerdict
{
    Stay = 1,
    TooShort = 2,
    NoMidnight = 3,
}

// Indexes are positions in the accepted GPS fixes (the cleaner's output),
// except OrderedIdx, the position in the cleaner's input after sorting.
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(CleanVerdictEvent), "clean")]
[JsonDerivedType(typeof(LabelStepEvent), "label")]
[JsonDerivedType(typeof(BackdateEvent), "backdate")]
[JsonDerivedType(typeof(StopRunEvent), "stopRun")]
[JsonDerivedType(typeof(StayAttemptEvent), "stayAttempt")]
[JsonDerivedType(typeof(SegmentBuiltEvent), "segment")]
[JsonDerivedType(typeof(LegDroppedEvent), "legDropped")]
[JsonDerivedType(typeof(CheckpointEvent), "checkpoint")]
public abstract record SplitTraceEvent;

// One per input GPS fix. AcceptedIdx is set only when Kept; ImpliedSpeedMps is
// the speed from the last accepted GPS fix (null when none was compared, as
// over a gap).
public sealed record CleanVerdictEvent(
    int OrderedIdx,
    string GpsFixId,
    DateTimeOffset Time,
    CleanVerdict Verdict,
    string? Reason,
    int? AcceptedIdx,
    double? ImpliedSpeedMps,
    double GateMps
) : SplitTraceEvent;

// One per accepted GPS fix, from LabelMotion. On the GPS fix after a gap, IsGap
// and GapSpeedMps are the verdict on the GPS fix before it; the GPS fix itself
// is judged on its own speed. Moving is the loop's label now, which a later
// Backdate may change for the GPS fixes from CandidateFirstIdx.
// CandidateFirstIdx is -1 when no hysteresis candidate is running; otherwise
// the GPS fixes from there hold the opposite state since CandidateSeconds,
// against MovingSpanSeconds. A candidate towards moving is the state called
// Unknown (gps-fix-processing 5.3); a candidate towards stopped inside a Leg is
// not.
public sealed record LabelStepEvent(
    int GpsFixIdx,
    DateTimeOffset Time,
    double SpeedMps,
    SpeedSource SpeedSource,
    double ThresholdMps,
    bool Fast,
    bool IsGap,
    double? GapSpeedMps,
    bool Moving,
    int CandidateFirstIdx,
    double CandidateSeconds,
    double MovingSpanSeconds
) : SplitTraceEvent;

// The candidate was confirmed at ConfirmedAtIdx, so the state is no longer
// Unknown: the GPS fixes FirstIdx to ConfirmedAtIdx are relabelled Moving.
public sealed record BackdateEvent(
    int FirstIdx,
    int ConfirmedAtIdx,
    bool Moving
) : SplitTraceEvent;

// A stopped stretch handed to MarkStays; LastIdx is inclusive.
public sealed record StopRunEvent(int FirstIdx, int LastIdx) : SplitTraceEvent;

// One Stay candidate: from AnchorIdx to LastIdx (inclusive) every GPS fix fit
// the diameter; BrokenByIdx is the first that did not (null when the stopped
// stretch ended). The midnight is tested only when DurationSeconds reaches
// StayMinSeconds; then ZoneId and the local times of the first and last GPS fix
// are set. NextAnchorIdx is where the loop goes on: past the Stay, or one
// GPS fix on when the candidate is rejected.
public sealed record StayAttemptEvent(
    int AnchorIdx,
    int LastIdx,
    int? BrokenByIdx,
    double? BrokenByDistanceM,
    int Count,
    double DurationSeconds,
    double StayMinSeconds,
    double DiameterM,
    double StayDiameterM,
    bool MidnightTested,
    string? ZoneId,
    DateTimeOffset? LocalFirst,
    DateTimeOffset? LocalLast,
    bool SpansMidnight,
    StayVerdict Verdict,
    int NextAnchorIdx
) : SplitTraceEvent;

// A segment as built; the zones are the lookups made for it.
public sealed record SegmentBuiltEvent(
    SegmentKind Kind,
    int FirstIdx,
    int LastIdx,
    DateTimeOffset Start,
    DateTimeOffset End,
    int GpsFixes,
    double DistanceM,
    string? StartTimeZone,
    string? EndTimeZone
) : SplitTraceEvent;

// A Leg of fewer than MinLegGpsFixes GPS fixes is not a segment.
public sealed record LegDroppedEvent(
    int FirstIdx,
    int LastIdx,
    int Count,
    int MinLegGpsFixes
) : SplitTraceEvent;

// An open Leg kept a checkpoint at the settled GPS fix SettledIdx.
public sealed record CheckpointEvent(int SettledIdx, int GpsFixes)
    : SplitTraceEvent;
