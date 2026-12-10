/*
 * Module Name
 *
 *      LogbookApi.cs
 *
 * Abstract
 *
 *      Project tracking operations (P1–P3, decision #40), independent of the host. Every operation checks the vessel
 *      (Vessels.ReadRole) and its area (AreaRules: Logbook to read, Editor to edit, Money for the money
 *      fields), then calls ILogbookStore, then appends to IAuditLog after any successful write (X4).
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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using NashaApi.Helpers;

using NashaLib;
using NashaLib.Directory;
using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

namespace NashaApi.Apis;

// The directory call throws on an infrastructure failure, which reaches the host as a 5xx (decision #43): never a made-up list.
public sealed partial class LogbookApi(
    ILogbookStore store,
    IMediaStore media,
    IOptions<MediaOptions> mediaOptions,
    IAuditLog auditLog,
    IPeopleDirectory directory,
    RoleGuard roleGuard,
    IOptions<LogbookOptions> options,
    TimeProvider timeProvider,
    ILogger<LogbookApi> logger)
{
    // Hosts refuse a larger body unread; the value and its reasoning are in architecture §8.
    public const int MaxRequestBytes = 32 * 1024;

    // X4: the append outlives a caller who disconnects after the write, but never hangs a request.
    public static readonly TimeSpan AuditAppendTimeout = TimeSpan.FromSeconds(30);

    private const string ProjectTarget = "project";

    private const string TaskTarget = "task";

    private const string NoteTarget = "note";

    private static readonly IReadOnlyList<string> _noFields = [];

    private LogbookOptions Settings => options.Value;

    // The vessel and area check every operation starts with, so a host can run it before reading a request body.
    public Result CheckAccess(NashaPrincipal principal, string vesselId, bool edit)
    {
        var access = Authorize(principal, vesselId, edit);
        return access.IsSuccess ? Result.Success() : access.Error;
    }

    public async Task<Result<LogbookSettingsResponse>> GetSettingsAsync(
        NashaPrincipal principal, string vesselId, CancellationToken cancellationToken)
    {
        var access = Authorize(principal, vesselId, edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var roles = access.Value;
        var people = await PeopleAsync(cancellationToken);

        // Decision #43: person keys and display names only; object ids never leave the server.
        return new LogbookSettingsResponse(
            [.. Settings.EffectiveCategories],
            [.. people.Assignable.Select(person => new LogbookAssigneeResponse(person.Key, person.Name))],
            Enum.GetValues<ProjectStatus>(),
            Enum.GetValues<ProjectPriority>(),
            Enum.GetValues<ProjectTaskStatus>(),
            AreaRules.CanEdit(roles, Area.Logbook),
            AreaRules.CanRead(roles, Area.Money),
            Settings.BoatTimeZone,
            CurrentAssignee(principal, people));
    }

    // Decision #49: the caller's own person key, derived one way like every key; null when they can't be assigned.
    private static LogbookAssigneeResponse? CurrentAssignee(NashaPrincipal principal, LogbookPeople people)
    {
        if (principal.User is not { } user)
        {
            return null;
        }

        var key = PersonKeys.For(user);
        return people.Assignable.FirstOrDefault(person => person.Key == key) is { } found ? new LogbookAssigneeResponse(found.Key, found.Name) : null;
    }

    // Read after authorising, so a refused caller never costs a directory call.
    private async Task<LogbookPeople> PeopleAsync(CancellationToken cancellationToken) =>
        LogbookPeople.From(await directory.ListAsync(cancellationToken), Settings);

    // Every number comes from a count and every panel from one paged read, never from listing the projects (decision #44).
    public async Task<Result<DashboardResponse>> GetDashboardAsync(
        NashaPrincipal principal, string vesselId, CancellationToken cancellationToken)
    {
        var access = Authorize(principal, vesselId, edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var canSeeMoney = AreaRules.CanRead(access.Value, Area.Money);
        var calendar = new BoatCalendar(TimeZoneInfo.FindSystemTimeZoneById(Settings.BoatTimeZone), timeProvider.GetUtcNow());
        // The panels, the overdue list and the open list are independent reads: run together (one round trip, not ~25 in a row).
        var overdueRead = OverdueAsync(vesselId, calendar, cancellationToken);
        var openRead = canSeeMoney ? store.ListProjectsAsync(vesselId, ProjectFilter.Open, cancellationToken) : null;
        var panelReads = Enum.GetValues<DashboardPanel>()
            .Where(panel => panel != DashboardPanel.OverdueTasks)
            .ToDictionary(panel => panel, panel => store.QueryProjectsAsync(
                vesselId,
                // Cancelled is a count only (Limit 0), the same COUNT the Cancelled view's total is.
                new ProjectPageRequest(ProjectSections.FilterOf(panel), ProjectSections.OrderOf(panel), panel == DashboardPanel.Cancelled ? 0 : LogbookLimits.DashboardPanelSize),
                cancellationToken));
        var overdue = await overdueRead;
        var panelProjects = new List<(DashboardPanel Panel, int Total, List<Versioned<Project>> Projects)>();
        foreach (var panel in Enum.GetValues<DashboardPanel>())
        {
            if (panel == DashboardPanel.OverdueTasks)
            {
                panelProjects.Add((panel, overdue.Projects.Count, [.. overdue.Projects.Take(LogbookLimits.DashboardPanelSize)]));
                continue;
            }

            var page = await panelReads[panel];
            panelProjects.Add((panel, page.Total, [.. page.Items]));
        }

        // Decision #52: the spent totals come from one notes projection over the panels' and the open projects' ids; Crew skip it.
        IReadOnlyDictionary<string, NoteTally> tallies = new Dictionary<string, NoteTally>(StringComparer.Ordinal);
        List<Project>? open = null;
        if (openRead is not null)
        {
            open = [.. (await openRead).Select(project => project.Value)];
            var ids = open.Select(project => project.Id).Concat(panelProjects.SelectMany(entry => entry.Projects.Select(project => project.Value.Id)))
                .Distinct(StringComparer.Ordinal).ToList();
            tallies = await store.TallyNotesAsync(vesselId, ids, cancellationToken);
        }

        var panels = panelProjects
            .Select(entry => new DashboardPanelResponse(
                entry.Panel, entry.Total, [.. entry.Projects.Select(project => ToResponse(project, canSeeMoney, null, SpentOf(tallies, project.Value.Id)))]))
            .ToList();
        return new DashboardResponse(panels, overdue.TaskCount, open is null ? null : MoneyTotals(open, tallies));
    }

    // The open projects with an overdue task (priority, then latest update) and how many overdue tasks they hold.
    private async Task<(List<Versioned<Project>> Projects, int TaskCount)> OverdueAsync(
        string vesselId, BoatCalendar calendar, CancellationToken cancellationToken)
    {
        var projectIds = await store.ListProjectIdsOfTasksDueBeforeAsync(vesselId, calendar.StartOfToday, cancellationToken);
        if (projectIds.Count == 0)
        {
            return ([], 0);
        }

        var perProject = projectIds.GroupBy(id => id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        var open = (await store.GetProjectsAsync(vesselId, [.. perProject.Keys], cancellationToken))
            .Where(project => LogbookRules.IsOpen(project.Value.Status))
            .OrderByDescending(project => project.Value.Priority)
            .ThenByDescending(project => project.Value.Stamp.UpdatedAt)
            .ThenByDescending(project => project.Value.Id, StringComparer.Ordinal)
            .ToList();
        return (open, open.Sum(project => perProject[project.Value.Id]));
    }

    // Prototype D's money tile: open projects only, summed per currency.
    // A project with notes' costs but no budget still counts, in the default currency.
    private static List<DashboardMoneyResponse> MoneyTotals(IEnumerable<Project> projects, IReadOnlyDictionary<string, NoteTally> tallies) =>
    [
        .. projects
            .Where(project => LogbookRules.IsOpen(project.Status) && (project.Money is not null || SpentOf(tallies, project.Id) is not null))
            .GroupBy(project => (project.Money?.Currency ?? ProjectMoney.DefaultCurrency), StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new DashboardMoneyResponse(
                group.Key,
                group.Sum(project => project.Money?.Budget ?? 0m),
                group.Sum(project => SpentOf(tallies, project.Id) ?? 0m),
                group.Count())),
    ];

    private static decimal? SpentOf(IReadOnlyDictionary<string, NoteTally> tallies, string projectId) =>
        tallies.TryGetValue(projectId, out var tally) ? tally.Cost : null;

    // One notes projection for the one project, and none for Crew, who never get a total.
    private async Task<decimal?> SpentAsync(string vesselId, string projectId, bool canSeeMoney, CancellationToken cancellationToken) =>
        canSeeMoney ? SpentOf(await store.TallyNotesAsync(vesselId, [projectId], cancellationToken), projectId) : null;

    // Sections hold each project once (ProjectSections). A page costs a count, an ordering read and the page's documents
    // per section, plus one read of the shown projects' tasks and one of their note tallies: no per-project reads.
    // `view` asks for the single pane instead (decision #46), through ListViewAsync.
    public async Task<Result<ProjectListResponse>> ListProjectsAsync(
        NashaPrincipal principal, ListProjectsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var access = Authorize(principal, query.VesselId, edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var parsed = ParseListQuery(query);
        if (parsed.IsFailure)
        {
            return parsed.Error;
        }

        var roles = access.Value;
        var canSeeMoney = AreaRules.CanRead(roles, Area.Money);
        var plan = parsed.Value;
        if (plan.View is { } view)
        {
            return await ListViewAsync(query.VesselId, view, plan, canSeeMoney, cancellationToken);
        }

        // Sections are independent reads: run together.
        var reads = plan.Sections.Select(section => (Section: section, Page: store.QueryProjectsAsync(
            query.VesselId,
            new ProjectPageRequest(ProjectSections.FilterOf(section), ProjectSections.OrderOf(section), plan.Limit ?? Settings.PageSizeFor(section))
            {
                After = plan.After,
            },
            cancellationToken))).ToList();
        var pages = new List<(ProjectSection Section, ProjectPage Page)>(reads.Count);
        foreach (var read in reads)
        {
            pages.Add((read.Section, await read.Page));
        }

        var shown = pages.SelectMany(entry => entry.Page.Items.Select(project => project.Value.Id)).ToList();
        var tasksRead = store.ListTasksOfProjectsAsync(query.VesselId, shown, cancellationToken);
        var talliesRead = store.TallyNotesAsync(query.VesselId, shown, cancellationToken);
        var peopleRead = PeopleAsync(cancellationToken);
        var tasks = await tasksRead;
        var tallies = await talliesRead;
        var people = await peopleRead;
        return new ProjectListResponse(
        [
            .. pages.Select(entry => new ProjectSectionResponse(
                entry.Section,
                [.. entry.Page.Items.Select(project => ToListItem(project, tasks, tallies, people, canSeeMoney))],
                entry.Page.Total,
                entry.Page.Next is { } next ? ProjectCursor.Encode(query.VesselId, entry.Section, next) : null)),
        ]);
    }

    // The single pane: one page of the view, with the view's exact total (a COUNT, the same filter as the tile's dashboard
    // count; the overdue view is counted as the dashboard counts it).
    private async Task<Result<ProjectListResponse>> ListViewAsync(
        string vesselId, ProjectView view, ListPlan plan, bool canSeeMoney, CancellationToken cancellationToken)
    {
        var order = ProjectViews.OrderOf(view);
        var limit = plan.Limit ?? (plan.After is null ? await FirstPageSizeAsync(vesselId, view, cancellationToken) : Settings.PageSizeFor(view));
        ProjectPage page;
        if (view == ProjectView.Overdue)
        {
            var calendar = new BoatCalendar(TimeZoneInfo.FindSystemTimeZoneById(Settings.BoatTimeZone), timeProvider.GetUtcNow());
            var overdue = (await OverdueAsync(vesselId, calendar, cancellationToken)).Projects;
            var slice = ProjectSections.Page(
                overdue.Select(project => new ProjectRow(
                    project.Value.Id, project.Value.Status, project.Value.Priority, project.Value.Stamp.UpdatedAt, project.Value.CompletedDate)),
                order,
                plan.After,
                limit);
            var byId = overdue.ToDictionary(project => project.Value.Id, StringComparer.Ordinal);
            page = new ProjectPage([.. slice.Ids.Select(id => byId[id])], overdue.Count, slice.Next);
        }
        else
        {
            page = await store.QueryProjectsAsync(
                vesselId, new ProjectPageRequest(ProjectViews.FilterOf(view), order, limit) { After = plan.After }, cancellationToken);
        }

        var shown = page.Items.Select(project => project.Value.Id).ToList();
        var tasks = await store.ListTasksOfProjectsAsync(vesselId, shown, cancellationToken);
        var tallies = await store.TallyNotesAsync(vesselId, shown, cancellationToken);
        var people = await PeopleAsync(cancellationToken);
        return new ProjectListResponse(
            [],
            new ProjectPaneResponse(
                view,
                [.. page.Items.Select(project => ToListItem(project, tasks, tallies, people, canSeeMoney))],
                page.Total,
                page.Next is { } next ? ProjectCursor.Encode(vesselId, view, next) : null));
    }

    // Open and All start with every Blocked, Active and High-priority project and then one page of Planned, up to the
    // open-section limit; every other view's first page is its own page size.
    private async Task<int> FirstPageSizeAsync(string vesselId, ProjectView view, CancellationToken cancellationToken)
    {
        if (view is not (ProjectView.Open or ProjectView.All))
        {
            return Settings.PageSizeFor(view);
        }

        var leading = 0;
        foreach (var section in new[] { ProjectSection.Blocked, ProjectSection.Active, ProjectSection.HighPriority })
        {
            leading += await store.CountProjectsAsync(vesselId, ProjectSections.FilterOf(section), cancellationToken);
        }

        return Math.Min(Settings.OpenSectionLimit, leading + Settings.PlannedPageSize);
    }

    private sealed record ListPlan(IReadOnlyList<ProjectSection> Sections, ProjectView? View, ProjectPosition? After, int? Limit);

    private Result<ListPlan> ParseListQuery(ListProjectsQuery query)
    {
        var hasSection = !string.IsNullOrEmpty(query.Section);
        var hasView = !string.IsNullOrEmpty(query.View);
        if (hasSection && hasView)
        {
            return Error.Validation(LogbookRoutes.ViewParameter, "Ask for a 'section' or a 'view', not both.");
        }

        if (!hasSection && !hasView)
        {
            var stray = !string.IsNullOrEmpty(query.Cursor) ? LogbookRoutes.CursorParameter : !string.IsNullOrEmpty(query.Limit) ? LogbookRoutes.LimitParameter : null;
            return stray is null
                ? new ListPlan(ProjectSections.All, null, null, null)
                : Error.Validation(stray, $"'{stray}' needs a 'section' or a 'view'.");
        }

        ProjectSection? named = null;
        ProjectView? chosen = null;
        if (hasSection)
        {
            named = ProjectSections.All.Cast<ProjectSection?>().FirstOrDefault(
                candidate => string.Equals(candidate.ToString(), query.Section, StringComparison.OrdinalIgnoreCase));
            if (named is null)
            {
                return Error.Validation(
                    LogbookRoutes.SectionParameter, $"The section must be one of: {string.Join(", ", ProjectSections.All)}.");
            }
        }
        else
        {
            chosen = ProjectViews.All.Cast<ProjectView?>().FirstOrDefault(
                candidate => string.Equals(candidate.ToString(), query.View, StringComparison.OrdinalIgnoreCase));
            if (chosen is null)
            {
                return Error.Validation(
                    LogbookRoutes.ViewParameter, $"The view must be one of: {string.Join(", ", ProjectViews.All)}.");
            }
        }

        int? limit = null;
        if (!string.IsNullOrEmpty(query.Limit))
        {
            if (!int.TryParse(query.Limit, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var asked) || asked < 1)
            {
                return Error.Validation(LogbookRoutes.LimitParameter, "The limit must be a whole number of 1 or more.");
            }

            limit = Math.Min(asked, Settings.MaxPageSize);
        }

        ProjectPosition? after = null;
        if (!string.IsNullOrEmpty(query.Cursor))
        {
            var decoded = named is { } section
                ? ProjectCursor.Decode(query.Cursor, query.VesselId, section)
                : ProjectCursor.Decode(query.Cursor, query.VesselId, chosen!.Value);
            if (decoded.IsFailure)
            {
                return decoded.Error;
            }

            after = decoded.Value;
        }

        return new ListPlan(named is { } only ? [only] : [], chosen, after, limit);
    }

    private static ProjectListItemResponse ToListItem(
        Versioned<Project> project,
        IReadOnlyDictionary<string, IReadOnlyList<Versioned<ProjectTask>>> tasks,
        IReadOnlyDictionary<string, NoteTally> tallies,
        LogbookPeople people,
        bool canSeeMoney)
    {
        var projectTasks = tasks.TryGetValue(project.Value.Id, out var found) ? found : [];
        var tally = tallies.TryGetValue(project.Value.Id, out var counted) ? counted : NoteTally.None;
        return new ProjectListItemResponse(
            ToResponse(project, canSeeMoney, people, canSeeMoney ? tally.Cost : null),
            [.. projectTasks.Take(LogbookLimits.TasksOnProjectList).Select(task => ToSummary(task.Value, people))],
            projectTasks.Count,
            tally.Notes,
            tally.Photos + (canSeeMoney ? tally.MoneyPhotos : 0),
            tally.Documents + (canSeeMoney ? tally.MoneyDocuments : 0));
    }

    public async Task<Result<ProjectDetailResponse>> GetProjectAsync(
        NashaPrincipal principal, ProjectRef project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);

        var access = AuthorizeProject(principal, project, edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var roles = access.Value;
        var stored = await store.GetProjectAsync(project.VesselId, project.ProjectId, cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        var tasks = await store.ListTasksAsync(project.VesselId, project.ProjectId, cancellationToken);
        if (tasks.IsFailure)
        {
            return tasks.Error;
        }

        var notes = await store.ListNotesAsync(project.VesselId, project.ProjectId, cancellationToken);
        if (notes.IsFailure)
        {
            return notes.Error;
        }

        var people = await PeopleAsync(cancellationToken);
        var canSeeMoney = AreaRules.CanRead(roles, Area.Money);
        return new ProjectDetailResponse(
            ToResponse(stored.Value, canSeeMoney, people, await SpentAsync(project.VesselId, project.ProjectId, canSeeMoney, cancellationToken)),
            [.. tasks.Value.Select(task => ToResponse(task, people))],
            [.. notes.Value.Take(LogbookLimits.NotesOnProjectDetail).Select(note => ToResponse(note, roles, people))],
            notes.Value.Count);
    }

    public async Task<Result<ProjectResponse>> CreateProjectAsync(
        NashaPrincipal principal, CreateProjectCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var access = Authorize(principal, command.VesselId, edit: true);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var roles = access.Value;
        var request = command.Request;
        var allowed = CheckProjectRequest(roles, request);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var people = await PeopleAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var actor = Actor(principal);
        var blank = new Project(
            LogbookIds.NewId(), command.VesselId, string.Empty, null, string.Empty, ProjectPriority.Normal, ProjectStatus.Planned,
            null, null, null, null, null, new AuditStamp(actor, now, actor, now));
        var built = BuildProject(Apply(blank, request, AreaRules.CanEdit(roles, Area.Money)), request, blank.AssignedTo, people);
        if (built.IsFailure)
        {
            return built.Error;
        }

        var project = built.Value;

        var created = await store.CreateProjectAsync(project, cancellationToken);
        if (created.IsFailure)
        {
            return created.Error;
        }

        await AppendAuditAsync(
            new AuditEntry(now, actor, project.VesselId, AuditActions.ProjectCreate, ProjectTarget, project.Id, ProjectChanges(null, project)));
        return ToResponse(created.Value, AreaRules.CanRead(roles, Area.Money), people, null);
    }

    public async Task<Result<ProjectResponse>> UpdateProjectAsync(
        NashaPrincipal principal, UpdateProjectCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var access = AuthorizeProject(principal, command.Project, edit: true);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var roles = access.Value;
        var allowed = CheckIfMatch(command.IfMatch);
        if (allowed.IsSuccess)
        {
            allowed = CheckProjectRequest(roles, command.Request);
        }

        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var stored = await store.GetProjectAsync(command.Project.VesselId, command.Project.ProjectId, cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        if (stored.Value.ETag != command.IfMatch)
        {
            return Changed();
        }

        var people = await PeopleAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var actor = Actor(principal);
        var before = stored.Value.Value;
        var applied = Apply(before, command.Request, AreaRules.CanEdit(roles, Area.Money)) with
        {
            Stamp = before.Stamp with { UpdatedBy = actor, UpdatedAt = now },
        };
        var built = BuildProject(applied, command.Request, before.AssignedTo, people);
        if (built.IsFailure)
        {
            return built.Error;
        }

        var project = built.Value;

        var replaced = await store.ReplaceProjectAsync(project, command.IfMatch, cancellationToken);
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        await AppendAuditAsync(
            new AuditEntry(now, actor, project.VesselId, AuditActions.ProjectUpdate, ProjectTarget, project.Id, ProjectChanges(before, project)));
        var canSeeMoney = AreaRules.CanRead(roles, Area.Money);
        return ToResponse(replaced.Value, canSeeMoney, people, await SpentAsync(project.VesselId, project.Id, canSeeMoney, cancellationToken));
    }

    // The store removes the project's tasks and notes with it.
    public async Task<Result> DeleteProjectAsync(
        NashaPrincipal principal, DeleteProjectCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var access = AuthorizeProject(principal, command.Project, edit: true);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var allowed = CheckIfMatch(command.IfMatch);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        // Their files go once the project does; a project that can't be listed is still deleted below and then answers its own 404.
        var fileNotes = await store.ListNotesAsync(command.Project.VesselId, command.Project.ProjectId, cancellationToken);
        var deleted = await store.DeleteProjectAsync(command.Project.VesselId, command.Project.ProjectId, command.IfMatch, cancellationToken);
        if (deleted.IsFailure)
        {
            return deleted.Error;
        }

        if (fileNotes.IsSuccess)
        {
            foreach (var note in fileNotes.Value.Where(note => (note.Value.Attachments ?? []).Any(attachment => !NoteLinks.IsLink(attachment.Kind))))
            {
                await DeleteFilesAsync(command.Project.VesselId, note.Value.Id);
            }
        }

        await AppendAuditAsync(
            new AuditEntry(
                timeProvider.GetUtcNow(), Actor(principal), command.Project.VesselId, AuditActions.ProjectDelete, ProjectTarget,
                command.Project.ProjectId, _noFields));
        return Result.Success();
    }

    public async Task<Result<ProjectTaskResponse>> CreateTaskAsync(
        NashaPrincipal principal, CreateTaskCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var access = AuthorizeProject(principal, command.Project, edit: true);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (command.Request is null)
        {
            return MissingBody();
        }

        var now = timeProvider.GetUtcNow();
        var actor = Actor(principal);
        var blank = new ProjectTask(
            LogbookIds.NewId(), command.Project.VesselId, command.Project.ProjectId, string.Empty, ProjectTaskStatus.ToDo,
            null, null, null, new AuditStamp(actor, now, actor, now));
        var people = await PeopleAsync(cancellationToken);
        var built = BuildTask(blank, command.Request, people);
        if (built.IsFailure)
        {
            return built.Error;
        }

        var task = built.Value;
        var created = await store.CreateTaskAsync(task, cancellationToken);
        if (created.IsFailure)
        {
            return created.Error;
        }

        await AppendAuditAsync(
            new AuditEntry(now, actor, task.VesselId, AuditActions.TaskCreate, TaskTarget, task.Id, TaskChanges(null, task)));
        return ToResponse(created.Value, people);
    }

    public async Task<Result<ProjectTaskResponse>> UpdateTaskAsync(
        NashaPrincipal principal, UpdateTaskCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var target = command.Task;
        var access = AuthorizeIds(principal, target.VesselId, [target.ProjectId, target.TaskId]);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (command.Request is null)
        {
            return MissingBody();
        }

        var allowed = CheckIfMatch(command.IfMatch);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var stored = await store.GetTaskAsync(target.VesselId, target.ProjectId, target.TaskId, cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        if (stored.Value.ETag != command.IfMatch)
        {
            return Changed();
        }

        var now = timeProvider.GetUtcNow();
        var actor = Actor(principal);
        var before = stored.Value.Value;
        var people = await PeopleAsync(cancellationToken);
        var built = BuildTask(before with { Stamp = before.Stamp with { UpdatedBy = actor, UpdatedAt = now } }, command.Request, people);
        if (built.IsFailure)
        {
            return built.Error;
        }

        var task = built.Value;
        var replaced = await store.ReplaceTaskAsync(task, command.IfMatch, cancellationToken);
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        await AppendAuditAsync(
            new AuditEntry(now, actor, task.VesselId, AuditActions.TaskUpdate, TaskTarget, task.Id, TaskChanges(before, task)));
        return ToResponse(replaced.Value, people);
    }

    public async Task<Result> DeleteTaskAsync(
        NashaPrincipal principal, DeleteTaskCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var target = command.Task;
        var access = AuthorizeIds(principal, target.VesselId, [target.ProjectId, target.TaskId]);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var allowed = CheckIfMatch(command.IfMatch);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var deleted = await store.DeleteTaskAsync(target.VesselId, target.ProjectId, target.TaskId, command.IfMatch, cancellationToken);
        if (deleted.IsFailure)
        {
            return deleted.Error;
        }

        await AppendAuditAsync(
            new AuditEntry(timeProvider.GetUtcNow(), Actor(principal), target.VesselId, AuditActions.TaskDelete, TaskTarget, target.TaskId, _noFields));
        return Result.Success();
    }

    // Newest first, as the store lists them.
    public async Task<Result<ProjectNoteListResponse>> ListNotesAsync(
        NashaPrincipal principal, ProjectRef project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);

        var access = AuthorizeProject(principal, project, edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var notes = await store.ListNotesAsync(project.VesselId, project.ProjectId, cancellationToken);
        if (notes.IsFailure)
        {
            return notes.Error;
        }

        var people = await PeopleAsync(cancellationToken);
        return new ProjectNoteListResponse([.. notes.Value.Select(note => ToResponse(note, access.Value, people))]);
    }

    // File attachments are refused (400): they go through the upload routes (decision #58); links are stored (decision #57).
    public async Task<Result<ProjectNoteResponse>> CreateNoteAsync(
        NashaPrincipal principal, CreateNoteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var access = AuthorizeProject(principal, command.Project, edit: true);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var roles = access.Value;
        if (command.Request is null)
        {
            return MissingBody();
        }

        var attachments = command.Request.Attachments ?? [];

        // Defence in depth: today every Logbook writer may edit Money; a future role that may not is refused here.
        var money = LogbookRules.CheckMoneyEdit(attachments.Any(attachment => attachment?.IsMoney == true) || command.Request.Cost is not null, roles);
        if (money.IsFailure)
        {
            return money.Error;
        }

        if (attachments.Count > 0)
        {
            return Error.Validation("attachments", "Add a photo or a PDF with the note's upload route, after the note exists; links can be sent here.");
        }

        var links = NoteLinks.Build(ToInputs(command.Request.Links), otherAttachments: 0);
        if (links.IsFailure)
        {
            return links.Error;
        }

        var now = timeProvider.GetUtcNow();
        var actor = Actor(principal);
        var note = new ProjectNote(
            LogbookIds.NewId(), command.Project.VesselId, command.Project.ProjectId, command.Request.Text ?? string.Empty, now, links.Value,
            RoleRules.Satisfies(roles, Role.Owner) ? Role.Owner : Role.Editor,
            new AuditStamp(actor, now, actor, now))
        {
            Cost = command.Request.Cost,
        };
        var valid = LogbookRules.ValidateNote(note, command.Request.FilesFollow);
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        var created = await store.CreateNoteAsync(note, cancellationToken);
        if (created.IsFailure)
        {
            return created.Error;
        }

        LogNoteWritten(logger, "create", note.Id, note.Text.Length, links.Value.Count, note.Attachments.Count, note.Cost is not null, command.Request.FilesFollow);
        await AppendAuditAsync(
            new AuditEntry(now, actor, note.VesselId, AuditActions.NoteCreate, NoteTarget, note.Id, Present(
            [
                "text",
                note.Cost is null ? null : "cost",
                links.Value.Count == 0 ? null : "links",
            ])));
        return ToResponse(created.Value, roles, await PeopleAsync(cancellationToken));
    }

    // Replaces the text, the cost (decision #52) and, when sent, the links (decision #57); RecordedAt, AuthorRole, file attachments and Stamp.CreatedBy/CreatedAt come from the stored note.
    public async Task<Result<ProjectNoteResponse>> UpdateNoteAsync(
        NashaPrincipal principal, UpdateNoteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var target = command.Note;
        var access = AuthorizeIds(principal, target.VesselId, [target.ProjectId, target.NoteId]);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (command.Request is null)
        {
            return MissingBody();
        }

        var allowed = CheckIfMatch(command.IfMatch);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var stored = await store.GetNoteAsync(target.VesselId, target.ProjectId, target.NoteId, cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        if (stored.Value.ETag != command.IfMatch)
        {
            return Changed();
        }

        var now = timeProvider.GetUtcNow();
        var actor = Actor(principal);
        var before = stored.Value.Value;

        // Defence in depth, as for create: changing or clearing a cost is a Money edit.
        var money = LogbookRules.CheckMoneyEdit(command.Request.Cost != before.Cost, access.Value);
        if (money.IsFailure)
        {
            return money.Error;
        }

        var kept = before.Attachments ?? [];
        var attachments = kept;
        if (command.Request.Links is not null)
        {
            var files = kept.Where(attachment => !NoteLinks.IsLink(attachment.Kind)).ToList();
            var links = NoteLinks.Build(ToInputs(command.Request.Links), files.Count);
            if (links.IsFailure)
            {
                return links.Error;
            }

            attachments = [.. files, .. links.Value];
        }

        var note = before with { Text = command.Request.Text ?? string.Empty, Cost = command.Request.Cost, Attachments = attachments, Stamp = before.Stamp with { UpdatedBy = actor, UpdatedAt = now } };
        var valid = LogbookRules.ValidateNote(note);
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        var replaced = await store.ReplaceNoteAsync(note, command.IfMatch, cancellationToken);
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        IReadOnlyList<string> changed = Present(
        [
            IfChanged("text", before.Text, note.Text),
            IfChanged("cost", before.Cost, note.Cost),
            LinkUrls(kept).SequenceEqual(LinkUrls(attachments), StringComparer.Ordinal) ? null : "links",
        ]);
        LogNoteWritten(logger, "update", note.Id, note.Text.Length, attachments.Count(attachment => NoteLinks.IsLink(attachment.Kind)), attachments.Count, note.Cost is not null, filesFollow: false);
        await AppendAuditAsync(
            new AuditEntry(now, actor, note.VesselId, AuditActions.NoteUpdate, NoteTarget, note.Id, changed));
        return ToResponse(replaced.Value, access.Value, await PeopleAsync(cancellationToken));
    }

    public async Task<Result> DeleteNoteAsync(
        NashaPrincipal principal, DeleteNoteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var target = command.Note;
        var access = AuthorizeIds(principal, target.VesselId, [target.ProjectId, target.NoteId]);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var allowed = CheckIfMatch(command.IfMatch);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var deleted = await store.DeleteNoteAsync(target.VesselId, target.ProjectId, target.NoteId, command.IfMatch, cancellationToken);
        if (deleted.IsFailure)
        {
            return deleted.Error;
        }

        await DeleteFilesAsync(target.VesselId, target.NoteId);

        await AppendAuditAsync(
            new AuditEntry(timeProvider.GetUtcNow(), Actor(principal), target.VesselId, AuditActions.NoteDelete, NoteTarget, target.NoteId, _noFields));
        return Result.Success();
    }

    // Vessel first (unknown is 404, sim needs Editor), then the Logbook area (decision #36).
    private Result<IReadOnlySet<Role>> Authorize(NashaPrincipal principal, string vesselId, bool edit)
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        var vessel = roleGuard.RequireRole(principal, Vessels.ReadRole(vesselId));
        if (vessel.IsFailure)
        {
            return vessel;
        }

        return roleGuard.RequireRole(principal, edit ? AreaRules.EditRole(Area.Logbook) : AreaRules.ReadRole(Area.Logbook));
    }

    private Result<IReadOnlySet<Role>> AuthorizeProject(NashaPrincipal principal, ProjectRef project, bool edit)
    {
        ArgumentNullException.ThrowIfNull(project);

        var access = Authorize(principal, project.VesselId, edit);
        return access.IsSuccess && !IsId(project.ProjectId) ? ProjectNotFound() : access;
    }

    // Writes to a task or note: editing rights, and ids that could exist.
    private Result<IReadOnlySet<Role>> AuthorizeIds(NashaPrincipal principal, string vesselId, string[] ids, bool edit = true)
    {
        var access = Authorize(principal, vesselId, edit);
        return access.IsSuccess && !ids.All(IsId) ? Error.NotFound("It was not found.") : access;
    }

    // Defence in depth, as for notes: no role today writes the Logbook without being able to edit Money.
    private static Result CheckProjectRequest(IReadOnlySet<Role> roles, ProjectRequest? request) =>
        request is null ? MissingBody() : LogbookRules.CheckMoneyEdit(request.Money is not null, roles);

    // "*" would match any version, which is what If-Match is here to prevent.
    private static Result CheckIfMatch(string? ifMatch) =>
        string.IsNullOrWhiteSpace(ifMatch) || ifMatch.Trim() == "*"
            ? Error.Validation(LogbookRoutes.IfMatchHeader, $"Send the etag you read in an {LogbookRoutes.IfMatchHeader} header.")
            : Result.Success();

    // Ids are LogbookIds.NewId(): anything else can't name a record.
    private static bool IsId(string? id) => id is { Length: 32 } && Guid.TryParseExact(id, "N", out _);

    private static string Actor(NashaPrincipal principal) =>
        principal.User?.Value ?? throw new InvalidOperationException("A write reached the store without a signed-in actor.");

    // A caller who can't edit money keeps what is stored; CheckProjectRequest has already refused any they sent.
    private static Project Apply(Project baseline, ProjectRequest request, bool canEditMoney) => baseline with
    {
        Title = request.Title,
        Description = EmptyToNull(request.Description),
        Category = request.Category,
        Priority = request.Priority,
        Status = request.Status,
        BlockedReason = EmptyToNull(request.BlockedReason),
        StartDate = request.StartDate?.ToUniversalTime(),
        CompletedDate = request.CompletedDate?.ToUniversalTime(),
        DueDate = request.DueDate?.ToUniversalTime(),
        Money = canEditMoney ? request.Money : baseline.Money,
    };

    private static ProjectTask Apply(ProjectTask baseline, ProjectTaskRequest request) => baseline with
    {
        Name = request.Name,
        Status = request.Status,
        DueDate = request.DueDate?.ToUniversalTime(),
        Notes = EmptyToNull(request.Notes),
    };

    // Decision #43: the request's person key becomes the object id stored; every bad field is reported together.
    private static Result<ProjectTask> BuildTask(ProjectTask baseline, ProjectTaskRequest request, LogbookPeople people)
    {
        var assignee = ResolveAssignee(request.AssignedTo, baseline.AssignedTo, people, "task");
        var task = Apply(baseline, request) with { AssignedTo = assignee.IsSuccess ? assignee.Value : null };
        var merged = MergeErrors(assignee, LogbookRules.ValidateTask(task));
        return merged.IsSuccess ? task : merged.Error;
    }

    // Decision #49: a project's owner is resolved exactly as a task's assignee is.
    private Result<Project> BuildProject(Project applied, ProjectRequest request, string? currentObjectId, LogbookPeople people)
    {
        var assignee = ResolveAssignee(request.AssignedTo, currentObjectId, people, "project");
        var project = applied with { AssignedTo = assignee.IsSuccess ? assignee.Value : null };
        var merged = MergeErrors(assignee, LogbookRules.ValidateProject(project, Settings));
        return merged.IsSuccess ? project : merged.Error;
    }

    private static Result MergeErrors(Result<string?> assignee, Result valid)
    {
        if (assignee.IsSuccess)
        {
            return valid;
        }

        var fields = new Dictionary<string, string[]>(assignee.Error.FieldErrors!, StringComparer.Ordinal);
        foreach (var (field, messages) in valid.Error?.FieldErrors ?? new Dictionary<string, string[]>())
        {
            fields[field] = fields.TryGetValue(field, out var earlier) ? [.. earlier, .. messages] : messages;
        }

        return Error.Validation(fields);
    }

    // Someone assignable now, or the current assignee kept as they are, even if they've since lost their role.
    private static Result<string?> ResolveAssignee(string? key, string? currentObjectId, LogbookPeople people, string noun)
    {
        if (string.IsNullOrEmpty(key))
        {
            return Result.Success<string?>(null);
        }

        if (IdentityKey.TryParse(currentObjectId, out var current) && PersonKeys.For(current) == key)
        {
            return current.Value;
        }

        if (people.AssignableObjectId(key) is { } id)
        {
            return id.Value;
        }

        // Decision #63: only a change to a former person is refused; keeping the current one returned above.
        return people.IsFormerKey(key)
            ? Error.Validation("assignedTo", $"That person has left, so the {noun} can't be assigned to them. Choose someone else, or no one.")
            : Error.Validation("assignedTo", $"Assign the {noun} to someone in the logbook settings, or to no one.");
    }

    // X4: field names only, never values. A create lists every field it set.
    private static List<string> ProjectChanges(Project? before, Project after) =>
        Present(
        [
            IfChanged("title", before?.Title, after.Title),
            IfChanged("description", before?.Description, after.Description),
            IfChanged("category", before?.Category, after.Category),
            IfChanged("priority", before?.Priority, after.Priority),
            IfChanged("status", before?.Status, after.Status),
            IfChanged("blockedReason", before?.BlockedReason, after.BlockedReason),
            IfChanged("startDate", before?.StartDate, after.StartDate),
            IfChanged("completedDate", before?.CompletedDate, after.CompletedDate),
            IfChanged("dueDate", before?.DueDate, after.DueDate),
            IfChanged("money", before?.Money, after.Money),
            IfChanged("assignedTo", before?.AssignedTo, after.AssignedTo),
        ]);

    private static List<string> TaskChanges(ProjectTask? before, ProjectTask after) =>
        Present(
        [
            IfChanged("name", before?.Name, after.Name),
            IfChanged("status", before?.Status, after.Status),
            IfChanged("dueDate", before?.DueDate, after.DueDate),
            IfChanged("assignedTo", before?.AssignedTo, after.AssignedTo),
            IfChanged("notes", before?.Notes, after.Notes),
        ]);

    private static string? IfChanged<T>(string field, T before, T after) =>
        EqualityComparer<T>.Default.Equals(before, after) ? null : field;

    private static List<string> Present(string?[] fields) => [.. fields.OfType<string>()];

    // Decision #36: money is null for anyone who can't read the Money area, whatever is stored.
    // The dashboard reads no directory (decision #44), so with no `people` a project carries its owner's key and no name.
    // Decision #52: `spent` is the sum of the notes' costs (null: none, or Crew); nothing stored stands in for it.
    private static ProjectResponse ToResponse(Versioned<Project> stored, bool canSeeMoney, LogbookPeople? people, decimal? spent)
    {
        var project = stored.Value;
        var money = canSeeMoney && (project.Money is not null || spent is not null)
            ? new ProjectMoneyResponse(project.Money?.Budget, spent, project.Money?.Currency ?? ProjectMoney.DefaultCurrency)
            : null;
        var (assignee, assigneeName) = people is not null
            ? LogbookRules.AssigneeOf(project, people)
            : (IdentityKey.TryParse(project.AssignedTo, out var owner) ? PersonKeys.For(owner) : null, (string?)null);
        return new ProjectResponse(
            project.Id, project.VesselId, project.Title, project.Description, project.Category, project.Priority, project.Status,
            project.BlockedReason, project.StartDate, project.CompletedDate, project.DueDate, money, assignee, assigneeName,
            project.Stamp.CreatedAt, project.Stamp.UpdatedAt, stored.ETag)
        {
            AssignedToFormer = people is null ? null : LogbookRules.FormerFlag(project.AssignedTo, people),
        };
    }

    private static ProjectTaskSummaryResponse ToSummary(ProjectTask task, LogbookPeople people)
    {
        var (key, name) = LogbookRules.AssigneeOf(task, people);
        return new(task.Id, task.Name, task.Status, key, name, task.DueDate) { AssignedToFormer = LogbookRules.FormerFlag(task.AssignedTo, people) };
    }

    private static ProjectTaskResponse ToResponse(Versioned<ProjectTask> stored, LogbookPeople people)
    {
        var task = stored.Value;
        var (key, name) = LogbookRules.AssigneeOf(task, people);
        return new ProjectTaskResponse(
            task.Id, task.ProjectId, task.Name, task.Status, task.DueDate, key, name, task.Notes, task.Stamp.UpdatedAt, stored.ETag)
        {
            AssignedToFormer = LogbookRules.FormerFlag(task.AssignedTo, people),
        };
    }

    private static IReadOnlyList<NoteLinkInput?>? ToInputs(IReadOnlyList<NoteLinkRequest>? links) =>
        links?.Select(link => link is null ? null : new NoteLinkInput(link.Url, link.Title)).ToList();

    private static IEnumerable<string> LinkUrls(IReadOnlyList<NoteAttachment> attachments) =>
        attachments.Where(attachment => NoteLinks.IsLink(attachment.Kind)).Select(attachment => $"{attachment.Url}\n{attachment.Title}");

    private static ProjectNoteResponse ToResponse(Versioned<ProjectNote> stored, IReadOnlySet<Role> roles, LogbookPeople people)
    {
        var note = stored.Value;
        var attachments = LogbookRules.VisibleAttachments(note, roles).Select(attachment => ToResponse(attachment, roles)).ToList();
        return new ProjectNoteResponse(
            note.Id, note.ProjectId, note.Text, note.RecordedAt, LogbookRules.AuthorName(note, people), attachments, note.Stamp.UpdatedAt, stored.ETag)
        {
            Cost = AreaRules.CanRead(roles, Area.Money) ? note.Cost : null,
            AuthorFormer = LogbookRules.FormerFlag(note.Stamp.CreatedBy, people),
        };
    }

    // S2: Caption goes to everyone who may see the attachment; Capture only to Owner and Editors (decision #58).
    private static NoteAttachmentResponse ToResponse(NoteAttachment attachment, IReadOnlySet<Role> roles) =>
        new(attachment.Id, attachment.Kind, attachment.FileName, attachment.ContentType, attachment.SizeBytes, attachment.IsMoney, attachment.Status)
        {
            Url = attachment.Url,
            Title = attachment.Title,
            VideoId = attachment.VideoId,
            Caption = attachment.Caption,
            Capture = NoteMedia.CanSeeCapture(roles) ? attachment.Capture : null,
        };

    // X4: the write has happened, but an edit that can't be audited must not look successful, so this rethrows (a 500).
    // Not the request's token: a caller who disconnects now must not leave the write unaudited.
    private async Task AppendAuditAsync(AuditEntry entry)
    {
        using var timeout = new CancellationTokenSource(AuditAppendTimeout, timeProvider);
        try
        {
            await auditLog.AppendAsync(entry, timeout.Token);
        }
        catch (Exception exception)
        {
            LogAuditFailed(logger, exception, entry.Action, entry.TargetType, entry.TargetId);
            throw;
        }
    }

    private static string? EmptyToNull(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static Error MissingBody() => Error.Validation("The request needs a body.");

    private static Error ProjectNotFound() => Error.NotFound("The project was not found.");

    private static Error Changed() => Error.Conflict("It was changed by someone else since you opened it. Reload and try again.");

    // Decision #73: counts and flags only, never the text or a link.
    [LoggerMessage(Level = LogLevel.Information, Message = "NoteWritten {Action} note {NoteId}: text {TextLength} chars, {LinkCount} link(s), {AttachmentCount} attachment(s), cost {HasCost}, filesFollow {FilesFollow}")]
    private static partial void LogNoteWritten(ILogger logger, string action, string noteId, int textLength, int linkCount, int attachmentCount, bool hasCost, bool filesFollow);

    [LoggerMessage(Level = LogLevel.Error, Message = "Logbook: the audit append failed after a successful {Action} of {TargetType} {TargetId}")]
    private static partial void LogAuditFailed(ILogger logger, Exception exception, string action, string targetType, string targetId);
}
