/*
 * Module Name
 *
 *      LogbookApi.Projects.cs
 *
 * Abstract
 *
 *      Listing, reading, creating, updating and deleting projects, part of LogbookApi.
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

using NashaLib;
using NashaLib.Directory;
using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

namespace NashaApi.Apis;

public sealed partial class LogbookApi
{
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
}
