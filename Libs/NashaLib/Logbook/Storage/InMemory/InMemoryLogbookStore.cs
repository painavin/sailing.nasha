/*
 * Module Name
 *
 *      InMemoryLogbookStore.cs
 *
 * Abstract
 *
 *      ILogbookStore in memory, for Local and tests: the same ETag, not-found
 *      and cascade semantics as the Cosmos store, so tests written against it
 *      hold in Azure too.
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
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Logbook;

public sealed class InMemoryLogbookStore : ILogbookStore, INoteCostSource
{
    private readonly Lock _gate = new();

    private readonly Dictionary<
        (string VesselId, string ProjectId),
        Versioned<Project>
    > _projects = [];

    private readonly Dictionary<
        (string VesselId, string ProjectId, string TaskId),
        Versioned<ProjectTask>
    > _tasks = [];

    private readonly Dictionary<
        (string VesselId, string ProjectId, string NoteId),
        Versioned<ProjectNote>
    > _notes = [];

    private long _version;

    public Task<IReadOnlyList<Versioned<Project>>> ListProjectsAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            IReadOnlyList<Versioned<Project>> projects = _projects
                .Where(entry => entry.Key.VesselId == vesselId)
                .Select(entry => entry.Value)
                .OrderBy(project => project.Value.Id, StringComparer.Ordinal)
                .ToList();
            return Task.FromResult(projects);
        }
    }

    public Task<IReadOnlyList<Versioned<Project>>> ListProjectsAsync(
        string vesselId,
        ProjectFilter filter,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(filter);

        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<Versioned<Project>>>(
                Matching(vesselId, filter)
                    .OrderBy(
                        project => project.Value.Id,
                        StringComparer.Ordinal
                    )
                    .ToList()
            );
        }
    }

    public Task<ProjectPage> QueryProjectsAsync(
        string vesselId,
        ProjectPageRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        lock (_gate)
        {
            List<Versioned<Project>> matching = Matching(
                    vesselId,
                    request.Filter
                )
                .ToList();
            ProjectSlice slice = ProjectSections.Page(
                matching.Select(ToRow),
                request.Order,
                request.After,
                request.Limit
            );
            Dictionary<string, Versioned<Project>> byId = matching.ToDictionary(
                project => project.Value.Id,
                StringComparer.Ordinal
            );
            return Task.FromResult(
                new ProjectPage(
                    [.. slice.Ids.Select(id => byId[id])],
                    matching.Count,
                    slice.Next
                )
            );
        }
    }

    public Task<int> CountProjectsAsync(
        string vesselId,
        ProjectFilter filter,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(filter);

        lock (_gate)
        {
            return Task.FromResult(Matching(vesselId, filter).Count());
        }
    }

    public Task<IReadOnlyList<Versioned<Project>>> GetProjectsAsync(
        string vesselId,
        IReadOnlyCollection<string> projectIds,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(projectIds);

        lock (_gate)
        {
            IReadOnlyList<Versioned<Project>> projects =
            [
                .. projectIds
                    .Distinct(StringComparer.Ordinal)
                    .Select(id =>
                        _projects.TryGetValue(
                            (vesselId, id),
                            out Versioned<Project>? project
                        )
                            ? project
                            : null
                    )
                    .OfType<Versioned<Project>>()
                    .OrderBy(
                        project => project.Value.Id,
                        StringComparer.Ordinal
                    ),
            ];
            return Task.FromResult(projects);
        }
    }

    public Task<
        IReadOnlyDictionary<string, IReadOnlyList<Versioned<ProjectTask>>>
    > ListTasksOfProjectsAsync(
        string vesselId,
        IReadOnlyCollection<string> projectIds,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(projectIds);

        lock (_gate)
        {
            IReadOnlyDictionary<
                string,
                IReadOnlyList<Versioned<ProjectTask>>
            > tasks = projectIds
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(
                    id => id,
                    id =>
                        (IReadOnlyList<Versioned<ProjectTask>>)
                            [
                                .. TasksOf(vesselId, id)
                                    .OrderBy(
                                        task => task.Value.Id,
                                        StringComparer.Ordinal
                                    ),
                            ],
                    StringComparer.Ordinal
                );
            return Task.FromResult(tasks);
        }
    }

    public Task<IReadOnlyDictionary<string, NoteTally>> TallyNotesAsync(
        string vesselId,
        IReadOnlyCollection<string> projectIds,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(projectIds);

        lock (_gate)
        {
            IReadOnlyDictionary<string, NoteTally> tallies = projectIds
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(
                    id => id,
                    id =>
                    {
                        List<Versioned<ProjectNote>> notes = NotesOf(
                                vesselId,
                                id
                            )
                            .ToList();
                        return NoteTally.Of(
                            notes.Count,
                            notes.SelectMany(note =>
                                note.Value.Attachments ?? []
                            ),
                            notes.Select(note => note.Value.Cost)
                        );
                    },
                    StringComparer.Ordinal
                );
            return Task.FromResult(tallies);
        }
    }

    public Task<LogbookSearchData> ReadSearchDataAsync(
        string vesselId,
        ProjectKind kind,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            List<Versioned<Project>> projects = _projects
                .Where(entry =>
                    entry.Key.VesselId == vesselId
                    && entry.Value.Value.Kind == kind
                )
                .Select(entry => entry.Value)
                .OrderBy(project => project.Value.Id, StringComparer.Ordinal)
                .ToList();
            Dictionary<string, IReadOnlyList<Versioned<ProjectTask>>> tasks =
                projects.ToDictionary(
                    project => project.Value.Id,
                    project =>
                        (IReadOnlyList<Versioned<ProjectTask>>)
                            [
                                .. TasksOf(vesselId, project.Value.Id)
                                    .OrderBy(
                                        task => task.Value.Id,
                                        StringComparer.Ordinal
                                    ),
                            ],
                    StringComparer.Ordinal
                );
            Dictionary<string, IReadOnlyList<SearchNote>> notes =
                projects.ToDictionary(
                    project => project.Value.Id,
                    project =>
                        (IReadOnlyList<SearchNote>)
                            [
                                .. NotesOf(vesselId, project.Value.Id)
                                    .Select(note => new SearchNote(
                                        note.Value.Text,
                                        note.Value.Attachments ?? [],
                                        note.Value.Cost
                                    )),
                            ],
                    StringComparer.Ordinal
                );
            return Task.FromResult(
                new LogbookSearchData(projects, tasks, notes)
            );
        }
    }

    public Task<IReadOnlyList<NoteCost>> ListNoteCostsAsync(
        string vesselId,
        ProjectKind kind,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            IReadOnlyList<NoteCost> costs =
            [
                .. _notes
                    .Where(entry =>
                        entry.Key.VesselId == vesselId
                        && entry.Value.Value.Cost is not null
                        && _projects.TryGetValue(
                            (vesselId, entry.Key.ProjectId),
                            out Versioned<Project>? project
                        )
                        && project.Value.Kind == kind
                    )
                    .Select(entry => new NoteCost(
                        entry.Key.ProjectId,
                        entry.Value.Value.RecordedAt,
                        entry.Value.Value.Cost!.Value
                    )
                    {
                        SpentOn = entry.Value.Value.SpentOn,
                    }),
            ];
            return Task.FromResult(costs);
        }
    }

    public Task<IReadOnlyList<string>> ListProjectIdsOfTasksDueBeforeAsync(
        string vesselId,
        DateTimeOffset before,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            IReadOnlyList<string> ids =
            [
                .. _tasks
                    .Where(entry =>
                        entry.Key.VesselId == vesselId
                        && _projects.ContainsKey(
                            (vesselId, entry.Key.ProjectId)
                        )
                    )
                    .Where(entry =>
                        entry.Value.Value.Status != ProjectTaskStatus.Done
                        && entry.Value.Value.DueDate is { } due
                        && due < before
                    )
                    .Select(entry => entry.Key.ProjectId),
            ];
            return Task.FromResult(ids);
        }
    }

    public Task<Result<Versioned<Project>>> GetProjectAsync(
        string vesselId,
        string projectId,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            return Task.FromResult(
                _projects.TryGetValue(
                    (vesselId, projectId),
                    out Versioned<Project>? project
                )
                    ? Result.Success(project)
                    : Result.Failure<Versioned<Project>>(
                        ProjectNotFound(projectId)
                    )
            );
        }
    }

    public Task<Result<Versioned<Project>>> CreateProjectAsync(
        Project project,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(project);

        lock (_gate)
        {
            (string VesselId, string Id) key = (project.VesselId, project.Id);
            if (_projects.ContainsKey(key))
            {
                return Task.FromResult(
                    Result.Failure<Versioned<Project>>(
                        LogbookStoreErrors.AlreadyExists("Project", project.Id)
                    )
                );
            }

            Versioned<Project> stored = new(project, NextETag());
            _projects[key] = stored;
            return Task.FromResult(Result.Success(stored));
        }
    }

    public Task<Result<Versioned<Project>>> ReplaceProjectAsync(
        Project project,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(project);

        lock (_gate)
        {
            (string VesselId, string Id) key = (project.VesselId, project.Id);
            if (!_projects.TryGetValue(key, out Versioned<Project>? current))
            {
                return Task.FromResult(
                    Result.Failure<Versioned<Project>>(
                        ProjectNotFound(project.Id)
                    )
                );
            }

            if (current.ETag != ifMatch)
            {
                return Task.FromResult(
                    Result.Failure<Versioned<Project>>(Changed())
                );
            }

            Versioned<Project> stored = new(project, NextETag());
            _projects[key] = stored;
            return Task.FromResult(Result.Success(stored));
        }
    }

    public Task<Result<ProjectWithNext>> ReplaceProjectWithNextAsync(
        Project project,
        string ifMatch,
        NextJobPlan next,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(next);

        lock (_gate)
        {
            (string VesselId, string Id) key = (project.VesselId, project.Id);
            (string VesselId, string Id) nextKey = (
                next.Job.VesselId,
                next.Job.Id
            );
            if (!_projects.TryGetValue(key, out Versioned<Project>? current))
            {
                return Task.FromResult(
                    Result.Failure<ProjectWithNext>(ProjectNotFound(project.Id))
                );
            }

            if (current.ETag != ifMatch)
            {
                return Task.FromResult(
                    Result.Failure<ProjectWithNext>(Changed())
                );
            }

            if (next.Tasks.Count > MaintenanceLimits.MaxRepeatedTasks)
            {
                return Task.FromResult(
                    Result.Failure<ProjectWithNext>(
                        LogbookStoreErrors.TooMany(
                            "tasks to repeat",
                            MaintenanceLimits.MaxRepeatedTasks
                        )
                    )
                );
            }

            if (_projects.ContainsKey(nextKey))
            {
                return Task.FromResult(
                    Result.Failure<ProjectWithNext>(
                        LogbookStoreErrors.AlreadyExists("Project", next.Job.Id)
                    )
                );
            }

            Versioned<Project> stored = new(project, NextETag());
            Versioned<Project> created = new(next.Job, NextETag());
            _projects[key] = stored;
            _projects[nextKey] = created;
            foreach (ProjectTask task in next.Tasks)
            {
                _tasks[(task.VesselId, task.ProjectId, task.Id)] = new(
                    task,
                    NextETag()
                );
            }

            return Task.FromResult(
                Result.Success(new ProjectWithNext(stored, created))
            );
        }
    }

    public Task<Result> DeleteProjectAsync(
        string vesselId,
        string projectId,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            if (
                !_projects.TryGetValue(
                    (vesselId, projectId),
                    out Versioned<Project>? current
                )
            )
            {
                return Task.FromResult(
                    Result.Failure(ProjectNotFound(projectId))
                );
            }

            if (current.ETag != ifMatch)
            {
                return Task.FromResult(Result.Failure(Changed()));
            }

            _projects.Remove((vesselId, projectId));
            foreach (
                (
                    string VesselId,
                    string ProjectId,
                    string TaskId
                ) taskKey in _tasks
                    .Keys.Where(key =>
                        key.VesselId == vesselId && key.ProjectId == projectId
                    )
                    .ToList()
            )
            {
                _tasks.Remove(taskKey);
            }

            foreach (
                (
                    string VesselId,
                    string ProjectId,
                    string NoteId
                ) noteKey in _notes
                    .Keys.Where(key =>
                        key.VesselId == vesselId && key.ProjectId == projectId
                    )
                    .ToList()
            )
            {
                _notes.Remove(noteKey);
            }

            return Task.FromResult(Result.Success());
        }
    }

    public Task<Result<IReadOnlyList<Versioned<ProjectTask>>>> ListTasksAsync(
        string vesselId,
        string projectId,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            if (!_projects.ContainsKey((vesselId, projectId)))
            {
                return Task.FromResult(
                    Result.Failure<IReadOnlyList<Versioned<ProjectTask>>>(
                        ProjectNotFound(projectId)
                    )
                );
            }

            IReadOnlyList<Versioned<ProjectTask>> tasks = TasksOf(
                    vesselId,
                    projectId
                )
                .OrderBy(task => task.Value.Id, StringComparer.Ordinal)
                .ToList();
            return Task.FromResult(Result.Success(tasks));
        }
    }

    public Task<Result<Versioned<ProjectTask>>> GetTaskAsync(
        string vesselId,
        string projectId,
        string taskId,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            return Task.FromResult(
                _tasks.TryGetValue(
                    (vesselId, projectId, taskId),
                    out Versioned<ProjectTask>? task
                )
                    ? Result.Success(task)
                    : Result.Failure<Versioned<ProjectTask>>(
                        TaskNotFound(taskId)
                    )
            );
        }
    }

    public Task<Result<Versioned<ProjectTask>>> CreateTaskAsync(
        ProjectTask task,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(task);

        lock (_gate)
        {
            if (!_projects.ContainsKey((task.VesselId, task.ProjectId)))
            {
                return Task.FromResult(
                    Result.Failure<Versioned<ProjectTask>>(
                        ProjectNotFound(task.ProjectId)
                    )
                );
            }

            (string VesselId, string ProjectId, string Id) key = (
                task.VesselId,
                task.ProjectId,
                task.Id
            );
            if (_tasks.ContainsKey(key))
            {
                return Task.FromResult(
                    Result.Failure<Versioned<ProjectTask>>(
                        LogbookStoreErrors.AlreadyExists("Task", task.Id)
                    )
                );
            }

            if (
                TasksOf(task.VesselId, task.ProjectId).Count()
                >= LogbookLimits.MaxTasksPerProject
            )
            {
                return Task.FromResult(
                    Result.Failure<Versioned<ProjectTask>>(
                        LogbookStoreErrors.TooMany(
                            "tasks",
                            LogbookLimits.MaxTasksPerProject
                        )
                    )
                );
            }

            Versioned<ProjectTask> stored = new(task, NextETag());
            _tasks[key] = stored;
            return Task.FromResult(Result.Success(stored));
        }
    }

    public Task<Result<Versioned<ProjectTask>>> ReplaceTaskAsync(
        ProjectTask task,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(task);

        lock (_gate)
        {
            (string VesselId, string ProjectId, string Id) key = (
                task.VesselId,
                task.ProjectId,
                task.Id
            );
            if (!_tasks.TryGetValue(key, out Versioned<ProjectTask>? current))
            {
                return Task.FromResult(
                    Result.Failure<Versioned<ProjectTask>>(
                        TaskNotFound(task.Id)
                    )
                );
            }

            if (current.ETag != ifMatch)
            {
                return Task.FromResult(
                    Result.Failure<Versioned<ProjectTask>>(Changed())
                );
            }

            Versioned<ProjectTask> stored = new(task, NextETag());
            _tasks[key] = stored;
            return Task.FromResult(Result.Success(stored));
        }
    }

    public Task<Result> DeleteTaskAsync(
        string vesselId,
        string projectId,
        string taskId,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            (string vesselId, string projectId, string taskId) key = (
                vesselId,
                projectId,
                taskId
            );
            if (!_tasks.TryGetValue(key, out Versioned<ProjectTask>? current))
            {
                return Task.FromResult(Result.Failure(TaskNotFound(taskId)));
            }

            if (current.ETag != ifMatch)
            {
                return Task.FromResult(Result.Failure(Changed()));
            }

            _tasks.Remove(key);
            return Task.FromResult(Result.Success());
        }
    }

    public Task<Result<IReadOnlyList<Versioned<ProjectNote>>>> ListNotesAsync(
        string vesselId,
        string projectId,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            if (!_projects.ContainsKey((vesselId, projectId)))
            {
                return Task.FromResult(
                    Result.Failure<IReadOnlyList<Versioned<ProjectNote>>>(
                        ProjectNotFound(projectId)
                    )
                );
            }

            IReadOnlyList<Versioned<ProjectNote>> notes = NotesOf(
                    vesselId,
                    projectId
                )
                .OrderByDescending(note => note.Value.RecordedAt)
                .ThenByDescending(note => note.Value.Id, StringComparer.Ordinal)
                .ToList();
            return Task.FromResult(Result.Success(notes));
        }
    }

    public Task<Result<Versioned<ProjectNote>>> GetNoteAsync(
        string vesselId,
        string projectId,
        string noteId,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            return Task.FromResult(
                _notes.TryGetValue(
                    (vesselId, projectId, noteId),
                    out Versioned<ProjectNote>? note
                )
                    ? Result.Success(note)
                    : Result.Failure<Versioned<ProjectNote>>(
                        NoteNotFound(noteId)
                    )
            );
        }
    }

    public Task<Result<Versioned<ProjectNote>>> CreateNoteAsync(
        ProjectNote note,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(note);

        lock (_gate)
        {
            if (!_projects.ContainsKey((note.VesselId, note.ProjectId)))
            {
                return Task.FromResult(
                    Result.Failure<Versioned<ProjectNote>>(
                        ProjectNotFound(note.ProjectId)
                    )
                );
            }

            (string VesselId, string ProjectId, string Id) key = (
                note.VesselId,
                note.ProjectId,
                note.Id
            );
            if (_notes.ContainsKey(key))
            {
                return Task.FromResult(
                    Result.Failure<Versioned<ProjectNote>>(
                        LogbookStoreErrors.AlreadyExists("Note", note.Id)
                    )
                );
            }

            if (
                NotesOf(note.VesselId, note.ProjectId).Count()
                >= LogbookLimits.MaxNotesPerProject
            )
            {
                return Task.FromResult(
                    Result.Failure<Versioned<ProjectNote>>(
                        LogbookStoreErrors.TooMany(
                            "notes",
                            LogbookLimits.MaxNotesPerProject
                        )
                    )
                );
            }

            Versioned<ProjectNote> stored = new(note, NextETag());
            _notes[key] = stored;
            return Task.FromResult(Result.Success(stored));
        }
    }

    public Task<Result<Versioned<ProjectNote>>> ReplaceNoteAsync(
        ProjectNote note,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(note);

        lock (_gate)
        {
            (string VesselId, string ProjectId, string Id) key = (
                note.VesselId,
                note.ProjectId,
                note.Id
            );
            if (!_notes.TryGetValue(key, out Versioned<ProjectNote>? current))
            {
                return Task.FromResult(
                    Result.Failure<Versioned<ProjectNote>>(
                        NoteNotFound(note.Id)
                    )
                );
            }

            if (current.ETag != ifMatch)
            {
                return Task.FromResult(
                    Result.Failure<Versioned<ProjectNote>>(Changed())
                );
            }

            Versioned<ProjectNote> stored = new(note, NextETag());
            _notes[key] = stored;
            return Task.FromResult(Result.Success(stored));
        }
    }

    public Task<Result> DeleteNoteAsync(
        string vesselId,
        string projectId,
        string noteId,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            (string vesselId, string projectId, string noteId) key = (
                vesselId,
                projectId,
                noteId
            );
            if (!_notes.TryGetValue(key, out Versioned<ProjectNote>? current))
            {
                return Task.FromResult(Result.Failure(NoteNotFound(noteId)));
            }

            if (current.ETag != ifMatch)
            {
                return Task.FromResult(Result.Failure(Changed()));
            }

            _notes.Remove(key);
            return Task.FromResult(Result.Success());
        }
    }

    private IEnumerable<Versioned<ProjectNote>> NotesOf(
        string vesselId,
        string projectId
    ) =>
        _notes
            .Where(entry =>
                entry.Key.VesselId == vesselId
                && entry.Key.ProjectId == projectId
            )
            .Select(entry => entry.Value);

    private IEnumerable<Versioned<ProjectTask>> TasksOf(
        string vesselId,
        string projectId
    ) =>
        _tasks
            .Where(entry =>
                entry.Key.VesselId == vesselId
                && entry.Key.ProjectId == projectId
            )
            .Select(entry => entry.Value);

    // Quoted, as HTTP ETags are, so the same value can go straight into an ETag
    // or If-Match header.
    private IEnumerable<Versioned<Project>> Matching(
        string vesselId,
        ProjectFilter filter
    ) =>
        _projects
            .Where(entry =>
                entry.Key.VesselId == vesselId
                && filter.Matches(entry.Value.Value)
            )
            .Select(entry => entry.Value);

    private static ProjectRow ToRow(Versioned<Project> project) =>
        new(
            project.Value.Id,
            project.Value.Status,
            project.Value.Priority,
            project.Value.Stamp.UpdatedAt,
            project.Value.CompletedDate
        );

    private string NextETag() =>
        $"\"{(++_version).ToString(CultureInfo.InvariantCulture)}\"";

    private static Error ProjectNotFound(string projectId) =>
        LogbookStoreErrors.ProjectNotFound(projectId);

    private static Error TaskNotFound(string taskId) =>
        LogbookStoreErrors.TaskNotFound(taskId);

    private static Error NoteNotFound(string noteId) =>
        LogbookStoreErrors.NoteNotFound(noteId);

    private static Error Changed() => LogbookStoreErrors.Changed();
}
