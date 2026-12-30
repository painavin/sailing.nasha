/*
 * Module Name
 *
 *      Maintenance.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 3
 *      docs/architecture/logbook/maintenance.md section 6
 *      docs/architecture/logbook/maintenance.md section 8
 *
 * Abstract
 *
 *      Maintenance jobs: a project of the kind Maintenance, one per time
 *      something comes due. The records, the limits and the pure rules: the
 *      next job, overdue and due soon, validation and the meter readings.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Logbook;

// Project is the default and what every older document is read as. The kind
// is fixed when a project is created.
[JsonConverter(typeof(JsonStringEnumConverter<ProjectKind>))]
public enum ProjectKind
{
    Project = 0,
    Maintenance = 1,
}

// What makes a project a maintenance job. SeriesId is set by the server (a new
// id for a first job, the same id for the jobs it creates). A job follows at
// most one meter: MeterId is the id of a counter series of Readings.
// DueReading and DoneReading are readings of that meter; DoneReading is the
// job's own history, never written to the series. RemindDays and RemindUsage say how long before the due date and the
// due reading the job shows as due soon.
public sealed record MaintenanceInfo(string SeriesId)
{
    public int? RepeatDays { get; init; }

    public int? RemindDays { get; init; }

    public string? MeterId { get; init; }

    public decimal? RepeatUsage { get; init; }

    public decimal? RemindUsage { get; init; }

    public decimal? DueReading { get; init; }

    public decimal? DoneReading { get; init; }

    // A renewal (insurance, passports, a life raft service): completing it
    // asks for the new date, and skipping it creates no next job.
    public bool Renewal { get; init; }
}

// What completing a renewal may carry: the new due date as sent, or that it
// is not renewing (no next job).
public sealed record RenewalChoice(DateTimeOffset? RenewedTo, bool NotRenewing);

public static class MaintenanceLimits
{
    [FixedLimit(FixedLimitArea.Logbook, "Fewest days a job repeats", "days")]
    public const int MinRepeatDays = 1;

    [FixedLimit(FixedLimitArea.Logbook, "Most days a job repeats", "days")]
    public const int MaxRepeatDays = 3650;

    [FixedLimit(FixedLimitArea.Logbook, "Fewest remind-me days", "days")]
    public const int MinRemindDays = 1;

    [FixedLimit(FixedLimitArea.Logbook, "Most remind-me days", "days")]
    public const int MaxRemindDays = 365;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Smallest repeat or remind-me usage",
        "units"
    )]
    public const decimal MinUsage = 1;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Largest repeat or remind-me usage",
        "units"
    )]
    public const decimal MaxUsage = 1_000_000;

    [FixedLimit(
        FixedLimitArea.Logbook,
        "Largest meter reading on a job",
        "units"
    )]
    public const decimal MaxReading = 10_000_000;

    // The next job's tasks go in one Cosmos batch with the two jobs.
    [FixedLimit(
        FixedLimitArea.Logbook,
        "Most tasks a repeating job can have",
        "tasks"
    )]
    public const int MaxRepeatedTasks = 98;
}

// Computed when read, never stored (maintenance.md section 6).
public sealed record MaintenanceState(bool Overdue, bool DueSoon);

// The next job and the tasks copied onto it, to be written together.
public sealed record NextJobPlan(Project Job, IReadOnlyList<ProjectTask> Tasks);

// The pure rules; the clock and the boat's calendar are passed in.
public static class MaintenanceRules
{
    // A job that goes from open to Complete or Cancelled creates its next job.
    public static bool IsTransition(Project before, Project after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        return after.Kind == ProjectKind.Maintenance
            && LogbookRules.IsOpen(before.Status)
            && !LogbookRules.IsOpen(after.Status);
    }

    // The next job of a Complete or Cancelled job, or null with no repeat
    // rule. Complete counts from the date and reading done; Cancelled (skipped)
    // from the job's own due date and reading, so a skip never pushes the next
    // one later.
    public static NextJobPlan? NextJob(
        Project job,
        IReadOnlyList<ProjectTask> tasks,
        Func<string> newId,
        DateTimeOffset now,
        TimeZoneInfo zone,
        RenewalChoice? renewal = null
    )
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(newId);
        ArgumentNullException.ThrowIfNull(zone);

        if (
            job.Maintenance is not { } info
            || job.Kind != ProjectKind.Maintenance
            || (info.RepeatDays is null && info.RepeatUsage is null)
            || LogbookRules.IsOpen(job.Status)
        )
        {
            return null;
        }

        bool done = job.Status == ProjectStatus.Complete;
        if (info.Renewal && (!done || renewal?.NotRenewing == true))
        {
            return null;
        }

        // A renewal counts from its own due date, or the date it was sent.
        DateTimeOffset? dueDate = info.RepeatDays is { } days
            ? info.Renewal
                ? renewal?.RenewedTo?.ToUniversalTime()
                    ?? AddBoatDays(
                        job.DueDate ?? job.CompletedDate ?? now,
                        days,
                        zone
                    )
                : AddBoatDays(
                    done
                        ? job.CompletedDate ?? now
                        : job.DueDate ?? job.CompletedDate ?? now,
                    days,
                    zone
                )
            : null;
        decimal? dueReading = info.RepeatUsage is { } usage
            ? (done ? info.DoneReading : info.DueReading) + usage
            : null;
        string id = newId();
        AuditStamp stamp = new(
            job.Stamp.UpdatedBy,
            now,
            job.Stamp.UpdatedBy,
            now
        );
        Project next = new(
            id,
            job.VesselId,
            job.Title,
            null,
            job.Category,
            job.Priority,
            ProjectStatus.Planned,
            null,
            null,
            null,
            dueDate,
            null,
            stamp
        )
        {
            AssignedTo = job.AssignedTo,
            Kind = ProjectKind.Maintenance,
            Maintenance = info with
            {
                DueReading = dueReading,
                DoneReading = null,
            },
        };
        return new NextJobPlan(
            next,
            [
                .. tasks
                    .OrderBy(task => task.Id, StringComparer.Ordinal)
                    .Select(task => new ProjectTask(
                        newId(),
                        job.VesselId,
                        id,
                        task.Name,
                        ProjectTaskStatus.ToDo,
                        null,
                        task.AssignedTo,
                        task.Notes,
                        stamp
                    )),
            ]
        );
    }

    // A renewal's new date or "not renewing" belongs to a job being completed
    // (not created), and only to a renewal.
    public static Result ValidateRenewal(
        Project? before,
        Project after,
        RenewalChoice? renewal
    )
    {
        ArgumentNullException.ThrowIfNull(after);

        if (
            renewal is null
            || (renewal.RenewedTo is null && !renewal.NotRenewing)
        )
        {
            return Result.Success();
        }

        string field = renewal.RenewedTo is not null
            ? "renewedTo"
            : "notRenewing";
        bool completing =
            before is not null
            && LogbookRules.IsOpen(before.Status)
            && after.Status == ProjectStatus.Complete;
        return completing && after.Maintenance?.Renewal == true
            ? Result.Success()
            : Error.Validation(
                $"maintenance.{field}",
                "Only a renewal being completed can carry this."
            );
    }

    // An open job with a repeat-days rule and no due date is due one
    // interval after its start date, else after now, on the boat's calendar.
    // A date already set is kept; a meter-only job gets none.
    public static Project WithDefaultDueDate(
        Project job,
        DateTimeOffset now,
        TimeZoneInfo zone
    )
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(zone);

        if (
            job.Kind != ProjectKind.Maintenance
            || job.DueDate is not null
            || job.Maintenance is not { RepeatDays: { } days }
            || !LogbookRules.IsOpen(job.Status)
        )
        {
            return job;
        }

        return job with
        {
            DueDate = AddBoatDays(job.StartDate ?? now, days, zone),
        };
    }

    // Overdue and due soon for an open job; currentReading is the meter's
    // reading now, or null when none is known.
    public static MaintenanceState StateOf(
        Project job,
        decimal? currentReading,
        BoatCalendar calendar,
        int defaultRemindDays
    )
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(calendar);

        if (job.Maintenance is not { } info || !LogbookRules.IsOpen(job.Status))
        {
            return new MaintenanceState(false, false);
        }

        bool followsMeter =
            info.MeterId is not null && currentReading is not null;
        int? daysUntilDue = job.DueDate is { } due
            ? (
                TimeZoneInfo.ConvertTime(due, calendar.Zone).Date
                - TimeZoneInfo.ConvertTime(calendar.Now, calendar.Zone).Date
            ).Days
            : null;
        bool overdue =
            daysUntilDue < 0
            || (
                followsMeter
                && info.DueReading is { } dueReading
                && currentReading >= dueReading
            );
        if (overdue)
        {
            return new MaintenanceState(true, false);
        }

        bool soonByDate =
            daysUntilDue <= (info.RemindDays ?? defaultRemindDays);
        bool soonByUsage =
            followsMeter
            && info.RemindUsage is { } remind
            && info.DueReading is { } target
            && target - currentReading <= remind;
        return new MaintenanceState(false, soonByDate || soonByUsage);
    }

    // The kind, the repeat rule, the readings and that a meter is named when
    // readings are given. That the series exists is checked by the API.
    public static Result Validate(Project project, BoatCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(calendar);

        Dictionary<string, string[]> errors = new(StringComparer.Ordinal);
        void Add(string field, string message) => errors[field] = [message];

        if (!Enum.IsDefined(project.Kind))
        {
            Add("kind", "Unknown kind.");
        }
        else if (project.Kind == ProjectKind.Project)
        {
            if (project.Maintenance is not null)
            {
                Add("maintenance", "Only a maintenance job has these fields.");
            }
        }
        else if (project.Maintenance is not { } info)
        {
            Add("maintenance", "A maintenance job needs its fields.");
        }
        else
        {
            AddJobErrors(project, info, calendar, Add);
        }

        return errors.Count == 0 ? Result.Success() : Error.Validation(errors);
    }

    private static void AddJobErrors(
        Project project,
        MaintenanceInfo info,
        BoatCalendar calendar,
        Action<string, string> add
    )
    {
        if (
            info.RepeatDays is { } days
            && days
                is < MaintenanceLimits.MinRepeatDays
                    or > MaintenanceLimits.MaxRepeatDays
        )
        {
            add(
                "maintenance.repeatDays",
                $"Repeat every {MaintenanceLimits.MinRepeatDays} to {MaintenanceLimits.MaxRepeatDays} days."
            );
        }

        if (
            info.RemindDays is { } remind
            && remind
                is < MaintenanceLimits.MinRemindDays
                    or > MaintenanceLimits.MaxRemindDays
        )
        {
            add(
                "maintenance.remindDays",
                $"Remind {MaintenanceLimits.MinRemindDays} to {MaintenanceLimits.MaxRemindDays} days before."
            );
        }

        AddUsageError(add, "repeatUsage", info.RepeatUsage);
        AddUsageError(add, "remindUsage", info.RemindUsage);
        AddReadingError(add, "dueReading", info.DueReading);
        AddReadingError(add, "doneReading", info.DoneReading);

        bool usesMeter =
            info.RepeatUsage is not null
            || info.RemindUsage is not null
            || info.DueReading is not null
            || info.DoneReading is not null;
        if (info.MeterId is null && usesMeter)
        {
            add(
                "maintenance.meterId",
                "Choose the meter these readings are of."
            );
        }

        if (
            project.Status == ProjectStatus.Complete
            && info.RepeatUsage is not null
            && info.DoneReading is null
        )
        {
            add(
                "maintenance.doneReading",
                "Enter the meter's reading when the job was done."
            );
        }

        if (
            project.CompletedDate is { } completed
            && calendar.DayOf(completed) > calendar.Today
        )
        {
            add(
                "completedDate",
                "The date done can't be after today on the boat's calendar."
            );
        }
    }

    private static void AddUsageError(
        Action<string, string> add,
        string name,
        decimal? value
    )
    {
        if (
            value is { } usage
            && (
                usage < MaintenanceLimits.MinUsage
                || usage > MaintenanceLimits.MaxUsage
                || usage != decimal.Truncate(usage)
            )
        )
        {
            add(
                $"maintenance.{name}",
                $"Use a whole number from {MaintenanceLimits.MinUsage:0} to {MaintenanceLimits.MaxUsage:0}."
            );
        }
    }

    private static void AddReadingError(
        Action<string, string> add,
        string name,
        decimal? value
    )
    {
        if (
            value is { } reading
            && (
                reading < 0
                || reading > MaintenanceLimits.MaxReading
                || reading != decimal.Round(reading, 2)
            )
        )
        {
            add(
                $"maintenance.{name}",
                $"Use a reading from 0 to {MaintenanceLimits.MaxReading:0}, with at most two decimals."
            );
        }
    }

    // Calendar days on the boat's clock, keeping the time of day.
    private static DateTimeOffset AddBoatDays(
        DateTimeOffset instant,
        int days,
        TimeZoneInfo zone
    )
    {
        DateTime local = TimeZoneInfo
            .ConvertTime(instant, zone)
            .DateTime.AddDays(days);
        if (zone.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        TimeSpan offset = zone.IsAmbiguousTime(local)
            ? zone.GetAmbiguousTimeOffsets(local).Max()
            : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
