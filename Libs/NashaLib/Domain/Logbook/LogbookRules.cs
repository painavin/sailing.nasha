/*
 * Module Name
 *
 *      LogbookRules.cs
 *
 * Abstract
 *
 *      Pure rules for projects and tasks (P1–P3): validation and the dashboard panels.
 *      The contract only: stream A implements and tests each rule.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NashaLib.Domain.Logbook;

// What a dashboard panel holds (P3); the panel order on the page follows this enum.
[JsonConverter(typeof(JsonStringEnumConverter<DashboardPanel>))]
public enum DashboardPanel
{
    Active = 0,
    Planned = 1,
    Blocked = 2,
    HighPriority = 3,
    RecentlyUpdated = 4,
    RecentlyCompleted = 5,
}

public static class LogbookRules
{
    // Title, category, lengths, date order and non-negative money; categories come from LogbookOptions.
    // BlockedReason is required when Status is Blocked and must be empty otherwise.
    // Dates: CompletedDate and DueDate are on or after StartDate when both are set; DueDate is optional.
    // Q3: the API stores every date it receives as UTC (ToUniversalTime()).
    public static Result ValidateProject(Project project, LogbookOptions options) =>
        throw new NotImplementedException("Stream A implements LogbookRules.ValidateProject.");

    // Name, lengths, and AssignedTo either empty or one of the configured assignee keys.
    public static Result ValidateTask(ProjectTask task, LogbookOptions options) =>
        throw new NotImplementedException("Stream A implements LogbookRules.ValidateTask.");

    // Which panels a project belongs in, given the current time (RecentlyUpdated and RecentlyCompleted use it).
    public static IReadOnlySet<DashboardPanel> PanelsFor(Project project, DateTimeOffset now) =>
        throw new NotImplementedException("Stream A implements LogbookRules.PanelsFor.");
}
