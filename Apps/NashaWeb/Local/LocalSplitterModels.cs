/*
 * Module Name
 *
 *      LocalSplitterModels.cs
 *
 *      Local development only: the JSON shapes of the splitter analyzer's
 *      routes (docs/guides/splitter-analyzer.md).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using NashaLib.Tracking;

namespace NashaWeb.Local;

public sealed record StoredSegmentDto(
    string Id,
    SegmentKind Kind,
    DateTimeOffset Start,
    DateTimeOffset End,
    int GpsFixes,
    bool Open
);

public sealed record OverviewDto(
    string VesselId,
    int GpsFixCount,
    DateTimeOffset? FirstGpsFix,
    DateTimeOffset? LastGpsFix,
    ThresholdsDto Thresholds,
    IReadOnlyList<StoredSegmentDto> Segments
);

// The six thresholds the page may override; Overridden names the ones that
// differ from the settings.
public sealed record ThresholdsDto(
    double MovingSpeedKn,
    int MovingMinutes,
    double StayDiameterM,
    int StayMinMinutes,
    double GapHours,
    int MinLegGpsFixes,
    IReadOnlyList<string> Overridden
);

public sealed record GpsFixDto(
    int Idx,
    DateTimeOffset Time,
    double Latitude,
    double Longitude,
    double? SogMps,
    string Id
);

// FirstIdx and LastIdx are positions in the window's accepted GPS fixes. Centre
// and RadiusM are on a Stay only.
public sealed record SegmentDto(
    string Id,
    SegmentKind Kind,
    DateTimeOffset Start,
    DateTimeOffset End,
    int FirstIdx,
    int LastIdx,
    int GpsFixes,
    double DistanceM,
    double MovingSeconds,
    double StoppedSeconds,
    bool Open,
    GeoPoint? Centre,
    double? RadiusM
);

public sealed record CountsDto(
    int GpsFixesRead,
    int Invalid,
    int Duplicates,
    int Outliers,
    int Accepted,
    int Gaps,
    int DroppedLegs,
    int DroppedLegGpsFixes
);

public sealed record WindowDto(
    DateTimeOffset From,
    DateTimeOffset To,
    string? SegmentId,
    int RawGpsFixes
);

// The traced full run of a window (what a Reprocess of those GPS fixes would
// give), with the stored segments it overlaps and the diff against them.
public sealed record WindowAnswerDto(
    WindowDto Window,
    ThresholdsDto Thresholds,
    CountsDto Counts,
    IReadOnlyList<GpsFixDto> GpsFixes,
    IReadOnlyList<SplitTraceEvent> Events,
    IReadOnlyList<SegmentDto> Segments,
    IReadOnlyList<StoredSegmentDto> Stored,
    StoredDiffDto Diff
);

// AtWindowEdge marks a change whose segment touches the first or last GPS fix
// of the window, where the run lacks the context a real run has.
public sealed record WindowChangeDto(SegmentChange Change, bool AtWindowEdge);

public sealed record StoredDiffDto(
    IReadOnlyList<WindowChangeDto> Changes,
    int Unchanged
);

// What the splitter returns when the data ends at GPS fix K (K accepted
// GPS fixes), against the final result.
public sealed record PrefixAnswerDto(
    int K,
    int Accepted,
    CountsDto Counts,
    IReadOnlyList<SegmentDto> Segments,
    SegmentDto? OpenSegment,
    IReadOnlyList<SegmentChange> DiffersFromFinal,
    int Unchanged
);

public sealed record PrefixSummaryDto(
    int K,
    int SegmentCount,
    SegmentKind? OpenKind,
    int Differences
);

public sealed record PrefixesAnswerDto(
    int Accepted,
    IReadOnlyList<PrefixSummaryDto> Prefixes
);
