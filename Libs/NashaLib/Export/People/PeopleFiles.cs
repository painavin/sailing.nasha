/*
 * Module Name
 *
 *      PeopleFiles.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 6
 *
 * Abstract
 *
 *      The records of the readable JSON files of the people part, and the
 *      date format they share. Plain field names, dates as ISO 8601 UTC.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;

namespace NashaLib.Export;

internal static class PeopleFiles
{
    public const string Projects = "logbook-projects.json";

    public const string MaintenanceJobs = "maintenance-jobs.json";

    public const string ReadingsSeries = "readings-series.json";

    public const string Passages = "passages.json";

    public const string GpsFixes = "gps-fixes.json";

    public const string People = "people.json";

    public const string TracksFolder = "tracks";

    public const string JournalFolder = "journal";

    public static string Iso(DateTimeOffset time) =>
        time.ToUniversalTime()
            .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    // For GPS fixes: the time to the millisecond, as stored.
    public static string IsoMs(long epochMs) =>
        DateTimeOffset
            .FromUnixTimeMilliseconds(epochMs)
            .ToString(
                "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                CultureInfo.InvariantCulture
            );

    public static string? Iso(DateTimeOffset? time) =>
        time is { } value ? Iso(value) : null;
}

internal sealed record PersonEntry(
    string Id,
    string DisplayName,
    string? Email,
    IReadOnlyList<string> Roles,
    string LastSeen,
    string? LeftAt
);

internal sealed record AttachmentEntry(
    string FileName,
    string Kind,
    string ContentType,
    long SizeBytes,
    bool IsMoney,
    string? Caption
);

internal sealed record NoteEntry(
    string Id,
    string RecordedAt,
    string Text,
    decimal? Cost,
    IReadOnlyList<AttachmentEntry> Attachments
);

internal sealed record TaskEntry(
    string Id,
    string Name,
    string Status,
    string? DueDate,
    string? AssignedTo,
    string? AssignedToName,
    string? Notes
);

internal sealed record ProjectEntry(
    string Id,
    string Title,
    string Kind,
    string Status,
    string Priority,
    string Category,
    string? Description,
    string? BlockedReason,
    string? StartDate,
    string? DueDate,
    string? CompletedDate,
    decimal? Budget,
    decimal Spent,
    string? Currency,
    string? AssignedTo,
    string? AssignedToName,
    string CreatedAt,
    string UpdatedAt,
    IReadOnlyList<TaskEntry> Tasks,
    IReadOnlyList<NoteEntry> Notes
);

internal sealed record JobEntry(
    string ProjectId,
    string Title,
    string SeriesId,
    string Status,
    string? DueDate,
    string? CompletedDate,
    int? RepeatDays,
    int? RemindDays,
    decimal? RepeatUsage,
    decimal? RemindUsage,
    string? MeterId,
    decimal? DueReading,
    decimal? DoneReading,
    string? AssignedTo,
    string? AssignedToName
);

internal sealed record SeriesEntry(
    string Id,
    string Name,
    string Kind,
    string Unit,
    string Category,
    string Audience,
    double? LatestValue,
    string? LatestAt
);

internal sealed record PositionEntry(double Latitude, double Longitude);

internal sealed record PassageEntry(
    string Id,
    string Kind,
    string Start,
    string End,
    string? StartTimeZone,
    string? EndTimeZone,
    double DistanceM,
    double DistanceNm,
    int GpsFixes,
    PositionEntry StartPosition,
    PositionEntry EndPosition,
    string? StayKind,
    string? Place,
    string? Country,
    bool PublicVisible,
    bool Open
);

internal sealed record GpsFixEntry(
    string Time,
    double Latitude,
    double Longitude,
    string Source,
    bool Valid
);
