/*
 * Module Name
 *
 *      LogbookApi.Dashboard.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/logbook/logbook.md section 5
 *
 * Abstract
 *
 *      The logbook settings and the dashboard counts, part of LogbookApi.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaApi.Apis;

public sealed partial class LogbookApi
{
    public async Task<Result<LogbookSettingsResponse>> GetSettingsAsync(
        NashaPrincipal principal,
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            vesselId,
            edit: false
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        IReadOnlySet<Role> roles = access.Value;
        LogbookPeople people = await PeopleAsync(cancellationToken);

        // Person keys and display names only; object ids never leave the
        // server.
        return new LogbookSettingsResponse(
            [.. Settings.EffectiveCategories],
            [
                .. people.Assignable.Select(
                    person => new LogbookAssigneeResponse(
                        person.Key,
                        person.Name
                    )
                ),
            ],
            Enum.GetValues<ProjectStatus>(),
            Enum.GetValues<ProjectPriority>(),
            Enum.GetValues<ProjectTaskStatus>(),
            AreaRules.CanEdit(roles, Area.Logbook),
            AreaRules.CanRead(roles, Area.Money),
            Settings.BoatTimeZone,
            MediaLimitsNow(),
            CurrentAssignee(principal, people)
        )
        {
            MaintenanceRemindDays = Settings.RemindDays,
        };
    }

    private MediaLimitsResponse MediaLimitsNow()
    {
        MediaOptions current = mediaOptions.CurrentValue;
        return new MediaLimitsResponse(
            current.Limits.MaxPhotoBytes,
            current.Limits.MaxDocumentBytes,
            current.PhotoLongEdgePx
        );
    }

    // The caller's own person key, derived one way like every key; null when
    // they can't be assigned.
    private static LogbookAssigneeResponse? CurrentAssignee(
        NashaPrincipal principal,
        LogbookPeople people
    )
    {
        if (principal.User is not { } user)
        {
            return null;
        }

        string key = PersonKeys.For(user);
        return
            people.Assignable.FirstOrDefault(person => person.Key == key)
                is { } found
            ? new LogbookAssigneeResponse(found.Key, found.Name)
            : null;
    }

    // Read after authorising, so a refused caller never costs a directory call.
    private async Task<LogbookPeople> PeopleAsync(
        CancellationToken cancellationToken
    ) =>
        LogbookPeople.From(
            await directory.ListAsync(cancellationToken),
            Settings
        );

    // Every number comes from a count and every panel from one paged read,
    // never from listing the projects.
    public Task<Result<DashboardResponse>> GetDashboardAsync(
        NashaPrincipal principal,
        string vesselId,
        CancellationToken cancellationToken
    ) => GetDashboardAsync(principal, vesselId, null, cancellationToken);

    // kind is the raw query string: Project (the default) or Maintenance.
    public async Task<Result<DashboardResponse>> GetDashboardAsync(
        NashaPrincipal principal,
        string vesselId,
        string? kind,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = Authorize(
            principal,
            vesselId,
            edit: false
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<ProjectKind> parsedKind = ParseKind(kind);
        if (parsedKind.IsFailure)
        {
            return parsedKind.Error;
        }

        ProjectKind projectKind = parsedKind.Value;
        bool isJobs = projectKind == ProjectKind.Maintenance;
        bool canSeeMoney = AreaRules.CanRead(access.Value, Area.Money);
        BoatCalendar calendar = BoatCalendarNow();
        MaintenanceContext? context = await MaintenanceContextAsync(
            vesselId,
            isJobs,
            access.Value,
            cancellationToken
        );
        // The renewals card needs the jobs' state on either kind.
        MaintenanceContext renewalContext = context
            ?? (
                await MaintenanceContextAsync(
                    vesselId,
                    true,
                    access.Value,
                    cancellationToken
                )
            )!;
        List<Versioned<Project>> renewals = await OpenRenewalsAsync(
            vesselId,
            cancellationToken
        );
        // The panels, the overdue list and the open list are independent reads:
        // run together (one round trip, not ~25 in a row).
        Task<(List<Versioned<Project>> Projects, int TaskCount)> overdueRead =
            context is null
                ? OverdueAsync(vesselId, calendar, cancellationToken)
                : OverdueJobCountsAsync(vesselId, context, cancellationToken);
        Task<IReadOnlyList<Versioned<Project>>>? openRead = canSeeMoney
            ? store.ListProjectsAsync(
                vesselId,
                ProjectFilter.Open with
                {
                    Kind = projectKind,
                },
                cancellationToken
            )
            : null;
        Task<IReadOnlyList<Versioned<Project>>>? completeRead = canSeeMoney
            ? store.ListProjectsAsync(
                vesselId,
                new ProjectFilter([ProjectStatus.Complete])
                {
                    Kind = projectKind,
                },
                cancellationToken
            )
            : null;
        Dictionary<DashboardPanel, Task<ProjectPage>> panelReads =
            Enum.GetValues<DashboardPanel>()
                .Where(panel => panel != DashboardPanel.OverdueTasks)
                .ToDictionary(
                    panel => panel,
                    panel =>
                        store.QueryProjectsAsync(
                            vesselId,
                            // Cancelled is a count only (Limit 0), the same COUNT the
                            // Cancelled view's total is.
                            new ProjectPageRequest(
                                ProjectSections.FilterOf(panel) with
                                {
                                    Kind = projectKind,
                                },
                                ProjectSections.OrderOf(panel),
                                panel == DashboardPanel.Cancelled
                                    ? 0
                                    : LogbookLimits.DashboardPanelSize
                            ),
                            cancellationToken
                        )
                );
        (List<Versioned<Project>> Projects, int TaskCount) overdue =
            await overdueRead;
        List<(
            DashboardPanel Panel,
            int Total,
            List<Versioned<Project>> Projects
        )> panelProjects = new();
        foreach (DashboardPanel panel in Enum.GetValues<DashboardPanel>())
        {
            if (panel == DashboardPanel.OverdueTasks)
            {
                panelProjects.Add(
                    (
                        panel,
                        overdue.Projects.Count,
                        [
                            .. overdue.Projects.Take(
                                LogbookLimits.DashboardPanelSize
                            ),
                        ]
                    )
                );
                continue;
            }

            ProjectPage page = await panelReads[panel];
            panelProjects.Add((panel, page.Total, [.. page.Items]));
        }

        // The spent totals come from one notes projection over the panels' and
        // the open projects' ids; Crew skip it.
        IReadOnlyDictionary<string, NoteTally> tallies = new Dictionary<
            string,
            NoteTally
        >(StringComparer.Ordinal);
        List<Project>? open = null;
        List<Project> complete = [];
        if (openRead is not null && completeRead is not null)
        {
            open = [.. (await openRead).Select(project => project.Value)];
            complete = [.. (await completeRead).Select(p => p.Value)];
            List<string> ids = open.Select(project => project.Id)
                .Concat(complete.Select(project => project.Id))
                .Concat(
                    panelProjects.SelectMany(entry =>
                        entry.Projects.Select(project => project.Value.Id)
                    )
                )
                .Distinct(StringComparer.Ordinal)
                .ToList();
            tallies = await store.TallyNotesAsync(
                vesselId,
                ids,
                cancellationToken
            );
        }

        List<DashboardPanelResponse> panels = panelProjects
            .Select(entry => new DashboardPanelResponse(
                entry.Panel,
                entry.Total,
                [
                    .. entry.Projects.Select(project =>
                        ToResponse(
                            project,
                            canSeeMoney,
                            null,
                            SpentOf(tallies, project.Value.Id),
                            context
                        )
                    ),
                ]
            ))
            .ToList();
        return new DashboardResponse(
            panels,
            overdue.TaskCount,
            open is null ? null : MoneyTotals(open, complete, tallies)
        )
        {
            NextRenewals =
            [
                .. renewals
                    .Take(NextRenewalsShown)
                    .Select(job =>
                        ToResponse(job, canSeeMoney, null, null, renewalContext)
                    ),
            ],
        };
    }

    // The open projects with an overdue task (priority, then latest update) and
    // how many overdue tasks they hold.
    private async Task<(
        List<Versioned<Project>> Projects,
        int TaskCount
    )> OverdueAsync(
        string vesselId,
        BoatCalendar calendar,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string> projectIds =
            await store.ListProjectIdsOfTasksDueBeforeAsync(
                vesselId,
                calendar.StartOfToday,
                cancellationToken
            );
        if (projectIds.Count == 0)
        {
            return ([], 0);
        }

        Dictionary<string, int> perProject = projectIds
            .GroupBy(id => id, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Count(),
                StringComparer.Ordinal
            );
        List<Versioned<Project>> open = (
            await store.GetProjectsAsync(
                vesselId,
                [.. perProject.Keys],
                cancellationToken
            )
        )
            .Where(project =>
                project.Value.Kind == ProjectKind.Project
                && LogbookRules.IsOpen(project.Value.Status)
            )
            .OrderByDescending(project => project.Value.Priority)
            .ThenByDescending(project => project.Value.Stamp.UpdatedAt)
            .ThenByDescending(
                project => project.Value.Id,
                StringComparer.Ordinal
            )
            .ToList();
        return (open, open.Sum(project => perProject[project.Value.Id]));
    }

    // The Maintenance Overdue panel counts jobs, not tasks.
    private async Task<(
        List<Versioned<Project>> Projects,
        int TaskCount
    )> OverdueJobCountsAsync(
        string vesselId,
        MaintenanceContext context,
        CancellationToken cancellationToken
    )
    {
        List<Versioned<Project>> jobs = await OverdueJobsAsync(
            vesselId,
            null,
            context,
            cancellationToken
        );
        return (jobs, jobs.Count);
    }

    // Open jobs past their due day or at their due reading, the oldest due
    // date first (a job with only a reading last), the id breaking ties.
    private async Task<List<Versioned<Project>>> OverdueJobsAsync(
        string vesselId,
        string? seriesId,
        MaintenanceContext context,
        CancellationToken cancellationToken
    ) =>
        (
            await store.ListProjectsAsync(
                vesselId,
                ProjectFilter.Open with
                {
                    Kind = ProjectKind.Maintenance,
                    SeriesId = seriesId,
                },
                cancellationToken
            )
        )
            .Where(job =>
                MaintenanceRules
                    .StateOf(
                        job.Value,
                        ReadingOf(job.Value, context),
                        context.Calendar,
                        context.DefaultRemindDays
                    )
                    .Overdue
            )
            .OrderBy(job => job.Value.DueDate ?? DateTimeOffset.MaxValue)
            .ThenBy(job => job.Value.Id, StringComparer.Ordinal)
            .ToList();

    private const int NextRenewalsShown = 3;

    // Open renewals, the oldest due date first (none last), the id breaking
    // ties.
    private async Task<List<Versioned<Project>>> OpenRenewalsAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        (
            await store.ListProjectsAsync(
                vesselId,
                ProjectFilter.Open with
                {
                    Kind = ProjectKind.Maintenance,
                },
                cancellationToken
            )
        )
            .Where(job => job.Value.Maintenance?.Renewal == true)
            .OrderBy(job => job.Value.DueDate ?? DateTimeOffset.MaxValue)
            .ThenBy(job => job.Value.Id, StringComparer.Ordinal)
            .ToList();

    // The money card: open and Complete projects, per currency. Budget,
    // Spent and ProjectCount cover budgeted projects only (budget above 0),
    // so left is never set against spending that has no budget; the rest
    // goes in SpentWithoutBudget. No-budget costs count in the default
    // currency. Cancelled projects are in neither group.
    private static List<DashboardMoneyResponse> MoneyTotals(
        IEnumerable<Project> open,
        IEnumerable<Project> complete,
        IReadOnlyDictionary<string, NoteTally> tallies
    )
    {
        ILookup<string, Project> openByCurrency = MoneyGroups(open, tallies);
        ILookup<string, Project> doneByCurrency = MoneyGroups(
            complete,
            tallies
        );
        return
        [
            .. openByCurrency
                .Select(group => group.Key)
                .Union(doneByCurrency.Select(group => group.Key))
                .OrderBy(currency => currency, StringComparer.Ordinal)
                .Select(currency =>
                {
                    MoneySum openSum = SumOf(openByCurrency[currency], tallies);
                    MoneySum doneSum = SumOf(doneByCurrency[currency], tallies);
                    return new DashboardMoneyResponse(
                        currency,
                        openSum.Budget,
                        openSum.Spent,
                        openSum.Count,
                        openSum.SpentWithoutBudget
                    )
                    {
                        CompletedBudget = doneSum.Budget,
                        CompletedSpent = doneSum.Spent,
                        CompletedProjectCount = doneSum.Count,
                        CompletedSpentWithoutBudget =
                            doneSum.SpentWithoutBudget,
                    };
                }),
        ];
    }

    private readonly record struct MoneySum(
        decimal Budget,
        decimal Spent,
        int Count,
        decimal SpentWithoutBudget
    );

    private static ILookup<string, Project> MoneyGroups(
        IEnumerable<Project> projects,
        IReadOnlyDictionary<string, NoteTally> tallies
    ) =>
        projects
            .Where(project =>
                IsBudgeted(project) || SpentOf(tallies, project.Id) is not null
            )
            .ToLookup(
                project =>
                    project.Money?.Currency ?? ProjectMoney.DefaultCurrency,
                StringComparer.Ordinal
            );

    private static MoneySum SumOf(
        IEnumerable<Project> group,
        IReadOnlyDictionary<string, NoteTally> tallies
    )
    {
        List<Project> budgeted = [.. group.Where(IsBudgeted)];
        return new MoneySum(
            budgeted.Sum(project => project.Money!.Budget!.Value),
            budgeted.Sum(project => SpentOf(tallies, project.Id) ?? 0m),
            budgeted.Count,
            group
                .Where(project => !IsBudgeted(project))
                .Sum(project => SpentOf(tallies, project.Id) ?? 0m)
        );
    }

    private static bool IsBudgeted(Project project) =>
        project.Money is { Budget: > 0m };

    private static decimal? SpentOf(
        IReadOnlyDictionary<string, NoteTally> tallies,
        string projectId
    ) =>
        tallies.TryGetValue(projectId, out NoteTally? tally)
            ? tally.Cost
            : null;

    // One notes projection for the one project, and none for Crew, who never
    // get a total.
    private async Task<decimal?> SpentAsync(
        string vesselId,
        string projectId,
        bool canSeeMoney,
        CancellationToken cancellationToken
    ) =>
        canSeeMoney
            ? SpentOf(
                await store.TallyNotesAsync(
                    vesselId,
                    [projectId],
                    cancellationToken
                ),
                projectId
            )
            : null;
}
