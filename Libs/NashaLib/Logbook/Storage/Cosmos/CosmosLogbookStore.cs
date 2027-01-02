/*
 * Module Name
 *
 *      CosmosLogbookStore.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/logbook/logbook.md section 11
 *      docs/architecture/logbook/logbook.md section 6
 *
 * Abstract
 *
 *      ILogbookStore on the Cosmos `logbook` container (partition /vesselId,
 *      logbook section 1), with the same results as InMemoryLogbookStore. ETags
 *      are Cosmos's _etag. Project delete marks, sweeps, then removes: see
 *      DeleteProjectAsync and logbook section 11.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Logbook;

internal sealed class CosmosLogbookStore : ILogbookStore, INoteCostSource
{
    // Each round deletes every child it found; another is only needed for a
    // child created mid-delete.
    [FixedLimit(
        FixedLimitArea.Retries,
        "Rounds of deleting the children of a deleted project until none are left",
        "rounds"
    )]
    internal const int MaxSweepRounds = 10;

    // Finishing a delete outlives its request, so a caller who gives up doesn't
    // leave the mark behind.
    [FixedLimit(
        FixedLimitArea.Retries,
        "How long finishing a project delete may run after the caller gives up"
    )]
    internal static readonly TimeSpan FinishTimeout = TimeSpan.FromSeconds(60);

    private static readonly ChildKind<ProjectTask> _tasks = new(
        "Task",
        "tasks",
        LogbookQueryKind.Tasks,
        LogbookLimits.MaxTasksPerProject,
        CosmosDocumentMapping.TaskDocumentId,
        CosmosDocumentMapping.ToDocument,
        CosmosDocumentMapping.ToTask,
        task => (task.VesselId, task.ProjectId, task.Id),
        LogbookStoreErrors.TaskNotFound
    );

    private static readonly ChildKind<ProjectNote> _notes = new(
        "Note",
        "notes",
        LogbookQueryKind.Notes,
        LogbookLimits.MaxNotesPerProject,
        CosmosDocumentMapping.NoteDocumentId,
        CosmosDocumentMapping.ToDocument,
        CosmosDocumentMapping.ToNote,
        note => (note.VesselId, note.ProjectId, note.Id),
        LogbookStoreErrors.NoteNotFound
    );

    private readonly ILogbookDocuments _documents;

    private readonly TimeProvider _time;

    public CosmosLogbookStore(ILogbookDocuments documents, TimeProvider time)
    {
        _documents = documents
            ?? throw new ArgumentNullException(nameof(documents));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public async Task<IReadOnlyList<Versioned<Project>>> ListProjectsAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<StoredDocument> stored = await _documents.QueryAsync(
            vesselId,
            new LogbookQuery(LogbookQueryKind.Projects),
            cancellationToken
        );
        return stored
            .Select(document => new Versioned<Project>(
                CosmosDocumentMapping.ToProject(document.Body),
                document.ETag
            ))
            .ToList();
    }

    public async Task<IReadOnlyList<Versioned<Project>>> ListProjectsAsync(
        string vesselId,
        ProjectFilter filter,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(filter);

        IReadOnlyList<StoredDocument> stored = await _documents.QueryAsync(
            vesselId,
            new LogbookQuery(LogbookQueryKind.Projects) { Filter = filter },
            cancellationToken
        );
        return stored.Select(ToVersionedProject).ToList();
    }

    public Task<int> CountProjectsAsync(
        string vesselId,
        ProjectFilter filter,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(filter);

        return _documents.CountAsync(
            vesselId,
            new LogbookQuery(LogbookQueryKind.Projects) { Filter = filter },
            cancellationToken
        );
    }

    // The total is a COUNT, so it stays cheap and exact; ordering needs the
    // matching rows' sort fields (no documents, no composite index), and only
    // the page's documents are then read.
    public async Task<ProjectPage> QueryProjectsAsync(
        string vesselId,
        ProjectPageRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        LogbookQuery query = new(LogbookQueryKind.Projects)
        {
            Filter = request.Filter,
        };
        int total = await _documents.CountAsync(
            vesselId,
            query,
            cancellationToken
        );
        if (request.Limit == 0 || total == 0)
        {
            return new ProjectPage([], total, null);
        }

        // Everything fits one page and starts at the top: the documents alone
        // give the order, with no row read first.
        if (request.After is null && total <= request.Limit)
        {
            List<Versioned<Project>> all = (
                await _documents.QueryAsync(vesselId, query, cancellationToken)
            )
                .Select(ToVersionedProject)
                .ToList();
            if (all.Count <= request.Limit)
            {
                ProjectSlice slice = ProjectSections.Page(
                    all.Select(ToRow),
                    request.Order,
                    null,
                    request.Limit
                );
                Dictionary<string, Versioned<Project>> byId = all.ToDictionary(
                    project => project.Value.Id,
                    StringComparer.Ordinal
                );
                return new ProjectPage(
                    [.. slice.Ids.Select(id => byId[id])],
                    Math.Max(total, all.Count),
                    slice.Next
                );
            }
        }

        IEnumerable<ProjectRow> rows = (
            await _documents.QueryAsync(
                vesselId,
                query with
                {
                    Kind = LogbookQueryKind.ProjectRows,
                },
                cancellationToken
            )
        ).Select(row => CosmosDocumentMapping.ToProjectRow(row.Body));
        ProjectSlice page = ProjectSections.Page(
            rows,
            request.Order,
            request.After,
            request.Limit
        );
        Dictionary<string, Versioned<Project>> found = (
            await GetProjectsAsync(vesselId, page.Ids, cancellationToken)
        ).ToDictionary(project => project.Value.Id, StringComparer.Ordinal);

        // A project deleted since the rows were read is left out.
        return new ProjectPage(
            [.. page.Ids.Where(found.ContainsKey).Select(id => found[id])],
            total,
            page.Next
        );
    }

    public async Task<IReadOnlyList<Versioned<Project>>> GetProjectsAsync(
        string vesselId,
        IReadOnlyCollection<string> projectIds,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(projectIds);

        List<string> ids = ValidIds(projectIds);
        if (ids.Count == 0)
        {
            return [];
        }

        IReadOnlyList<StoredDocument> stored = await _documents.QueryAsync(
            vesselId,
            new LogbookQuery(LogbookQueryKind.ProjectsByIds)
            {
                ProjectIds = ids,
            },
            cancellationToken
        );
        return stored.Select(ToVersionedProject).ToList();
    }

    public async Task<
        IReadOnlyDictionary<string, IReadOnlyList<Versioned<ProjectTask>>>
    > ListTasksOfProjectsAsync(
        string vesselId,
        IReadOnlyCollection<string> projectIds,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(projectIds);

        List<string> ids = ValidIds(projectIds);
        Dictionary<string, List<Versioned<ProjectTask>>> grouped = new(
            StringComparer.Ordinal
        );
        foreach (string? id in projectIds.Distinct(StringComparer.Ordinal))
        {
            grouped[id] = [];
        }

        if (ids.Count > 0)
        {
            IReadOnlyList<StoredDocument> stored = await _documents.QueryAsync(
                vesselId,
                new LogbookQuery(LogbookQueryKind.TasksOfProjects)
                {
                    ProjectIds = ids,
                },
                cancellationToken
            );
            foreach (StoredDocument document in stored)
            {
                ProjectTask task = CosmosDocumentMapping.ToTask(document.Body);
                if (
                    grouped.TryGetValue(
                        task.ProjectId,
                        out List<Versioned<ProjectTask>>? tasks
                    )
                )
                {
                    tasks.Add(new Versioned<ProjectTask>(task, document.ETag));
                }
            }
        }

        return grouped.ToDictionary(
            entry => entry.Key,
            entry =>
                (IReadOnlyList<Versioned<ProjectTask>>)
                    [
                        .. entry.Value.OrderBy(
                            task => task.Value.Id,
                            StringComparer.Ordinal
                        ),
                    ],
            StringComparer.Ordinal
        );
    }

    public async Task<IReadOnlyDictionary<string, NoteTally>> TallyNotesAsync(
        string vesselId,
        IReadOnlyCollection<string> projectIds,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(projectIds);

        List<string> ids = ValidIds(projectIds);
        Dictionary<
            string,
            List<(IReadOnlyList<NoteAttachment> Attachments, decimal? Cost)>
        > notesOf = projectIds
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(
                id => id,
                _ => new List<(
                    IReadOnlyList<NoteAttachment> Attachments,
                    decimal? Cost
                )>(),
                StringComparer.Ordinal
            );
        if (ids.Count > 0)
        {
            IReadOnlyList<StoredDocument> stored = await _documents.QueryAsync(
                vesselId,
                new LogbookQuery(LogbookQueryKind.NoteTallies)
                {
                    ProjectIds = ids,
                },
                cancellationToken
            );
            foreach (StoredDocument row in stored)
            {
                if (
                    notesOf.TryGetValue(
                        CosmosDocumentMapping.ProjectIdOf(row.Body),
                        out List<(
                            IReadOnlyList<NoteAttachment> Attachments,
                            decimal? Cost
                        )>? notes
                    )
                )
                {
                    notes.Add(
                        (
                            CosmosDocumentMapping.AttachmentsOf(row.Body),
                            CosmosDocumentMapping.CostOf(row.Body)
                        )
                    );
                }
            }
        }

        return notesOf.ToDictionary(
            entry => entry.Key,
            entry =>
                NoteTally.Of(
                    entry.Value.Count,
                    entry.Value.SelectMany(note => note.Attachments),
                    entry.Value.Select(note => note.Cost)
                ),
            StringComparer.Ordinal
        );
    }

    // Three fixed-text reads of the one partition, with no search text in any
    // of them: matching is in memory (LogbookSearch).
    public async Task<LogbookSearchData> ReadSearchDataAsync(
        string vesselId,
        ProjectKind kind,
        CancellationToken cancellationToken
    )
    {
        Task<IReadOnlyList<StoredDocument>> projectsRead =
            _documents.QueryAsync(
                vesselId,
                new LogbookQuery(LogbookQueryKind.Projects)
                {
                    Filter = ProjectFilter.Any with { Kind = kind },
                },
                cancellationToken
            );
        Task<IReadOnlyList<StoredDocument>> tasksRead = _documents.QueryAsync(
            vesselId,
            new LogbookQuery(LogbookQueryKind.TasksOfVessel),
            cancellationToken
        );
        Task<IReadOnlyList<StoredDocument>> notesRead = _documents.QueryAsync(
            vesselId,
            new LogbookQuery(LogbookQueryKind.NoteSearchRows),
            cancellationToken
        );
        List<Versioned<Project>> projects = (await projectsRead)
            .Select(ToVersionedProject)
            .ToList();
        HashSet<string> live = projects
            .Select(project => project.Value.Id)
            .ToHashSet(StringComparer.Ordinal);

        // A project being deleted has no live row, so what is left of its
        // children is skipped.
        Dictionary<string, IReadOnlyList<Versioned<ProjectTask>>> tasks = (
            await tasksRead
        )
            .Select(document => new Versioned<ProjectTask>(
                CosmosDocumentMapping.ToTask(document.Body),
                document.ETag
            ))
            .Where(task => live.Contains(task.Value.ProjectId))
            .GroupBy(task => task.Value.ProjectId, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group =>
                    (IReadOnlyList<Versioned<ProjectTask>>)
                        [
                            .. group.OrderBy(
                                task => task.Value.Id,
                                StringComparer.Ordinal
                            ),
                        ],
                StringComparer.Ordinal
            );
        Dictionary<string, IReadOnlyList<SearchNote>> notes = (await notesRead)
            .Where(row =>
                live.Contains(CosmosDocumentMapping.ProjectIdOf(row.Body))
            )
            .GroupBy(
                row => CosmosDocumentMapping.ProjectIdOf(row.Body),
                StringComparer.Ordinal
            )
            .ToDictionary(
                group => group.Key,
                group =>
                    (IReadOnlyList<SearchNote>)
                        [
                            .. group.Select(row => new SearchNote(
                                CosmosDocumentMapping.NoteTextOf(row.Body),
                                CosmosDocumentMapping.AttachmentsOf(row.Body),
                                CosmosDocumentMapping.CostOf(row.Body)
                            )),
                        ],
                StringComparer.Ordinal
            );
        return new LogbookSearchData(projects, tasks, notes);
    }

    // Two fixed-text reads of the one partition; the notes of projects of
    // another kind, or being deleted, are dropped here.
    public async Task<IReadOnlyList<NoteCost>> ListNoteCostsAsync(
        string vesselId,
        ProjectKind kind,
        CancellationToken cancellationToken
    )
    {
        Task<IReadOnlyList<StoredDocument>> projectsRead =
            _documents.QueryAsync(
                vesselId,
                new LogbookQuery(LogbookQueryKind.ProjectRows)
                {
                    Filter = ProjectFilter.Any with { Kind = kind },
                },
                cancellationToken
            );
        Task<IReadOnlyList<StoredDocument>> notesRead = _documents.QueryAsync(
            vesselId,
            new LogbookQuery(LogbookQueryKind.NoteCosts),
            cancellationToken
        );
        HashSet<string> live = (await projectsRead)
            .Select(row => CosmosDocumentMapping.ProjectIdOf(row.Body))
            .ToHashSet(StringComparer.Ordinal);
        return
        [
            .. (await notesRead)
                .Where(row =>
                    live.Contains(CosmosDocumentMapping.ProjectIdOf(row.Body))
                    && CosmosDocumentMapping.CostOf(row.Body) is not null
                )
                .Select(row => new NoteCost(
                    CosmosDocumentMapping.ProjectIdOf(row.Body),
                    CosmosDocumentMapping.RecordedAtOf(row.Body),
                    CosmosDocumentMapping.CostOf(row.Body)!.Value
                )
                {
                    SpentOn = CosmosDocumentMapping.SpentOnOf(row.Body),
                }),
        ];
    }

    public async Task<
        IReadOnlyList<string>
    > ListProjectIdsOfTasksDueBeforeAsync(
        string vesselId,
        DateTimeOffset before,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<StoredDocument> stored = await _documents.QueryAsync(
            vesselId,
            new LogbookQuery(LogbookQueryKind.TasksDueBefore)
            {
                Before = before,
            },
            cancellationToken
        );
        return
        [
            .. stored.Select(row =>
                CosmosDocumentMapping.ProjectIdOf(row.Body)
            ),
        ];
    }

    public async Task<Result<Versioned<Project>>> GetProjectAsync(
        string vesselId,
        string projectId,
        CancellationToken cancellationToken
    )
    {
        StoredDocument? stored = await ReadLiveProjectAsync(
            vesselId,
            projectId,
            cancellationToken
        );
        return stored is null
            ? LogbookStoreErrors.ProjectNotFound(projectId)
            : new Versioned<Project>(
                CosmosDocumentMapping.ToProject(stored.Body),
                stored.ETag
            );
    }

    public async Task<Result<Versioned<Project>>> CreateProjectAsync(
        Project project,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(project);

        if (!CosmosDocumentMapping.IsValidId(project.Id))
        {
            return InvalidId("Project", project.Id);
        }

        JsonObject document = CosmosDocumentMapping.ToDocument(project);
        DocumentWrite created = await _documents.CreateAsync(
            project.VesselId,
            document,
            cancellationToken
        );
        if (created.Status == DocumentStatus.AlreadyExists)
        {
            // The id may belong to an interrupted delete: finish it, then the
            // id is free again.
            StoredDocument? existing = await _documents.ReadAsync(
                project.VesselId,
                CosmosDocumentMapping.ProjectDocumentId(project.Id),
                cancellationToken
            );
            if (
                existing is null
                || CosmosDocumentMapping.IsDeleting(existing.Body)
            )
            {
                if (existing is not null)
                {
                    await FinishDeleteAsync(
                        project.VesselId,
                        project.Id,
                        existing.ETag
                    );
                }

                // Someone else may have re-created it first: theirs stands, and
                // this one already exists.
                created = await _documents.CreateAsync(
                    project.VesselId,
                    document,
                    cancellationToken
                );
            }
        }

        return created.Status switch
        {
            DocumentStatus.Ok => new Versioned<Project>(
                project,
                RequireETag(created)
            ),
            DocumentStatus.AlreadyExists or DocumentStatus.PreconditionFailed =>
                LogbookStoreErrors.AlreadyExists("Project", project.Id),
            _ => throw Unexpected(created, "create project"),
        };
    }

    public async Task<Result<Versioned<Project>>> ReplaceProjectAsync(
        Project project,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(project);

        if (!IsUsable(ifMatch))
        {
            return LogbookStoreErrors.Changed();
        }

        if (!CosmosDocumentMapping.IsValidId(project.Id))
        {
            return LogbookStoreErrors.ProjectNotFound(project.Id);
        }

        // A project being deleted has a new _etag from its mark, so no reader's
        // If-Match can replace it.
        DocumentWrite replaced = await _documents.ReplaceAsync(
            project.VesselId,
            CosmosDocumentMapping.ToDocument(project),
            ifMatch,
            cancellationToken
        );
        switch (replaced.Status)
        {
            case DocumentStatus.Ok:
                return new Versioned<Project>(project, RequireETag(replaced));
            case DocumentStatus.NotFound:
                return LogbookStoreErrors.ProjectNotFound(project.Id);
            case DocumentStatus.PreconditionFailed:
                StoredDocument? current = await ReadLiveProjectAsync(
                    project.VesselId,
                    project.Id,
                    cancellationToken
                );
                return current is null
                    ? LogbookStoreErrors.ProjectNotFound(project.Id)
                    : LogbookStoreErrors.Changed();
            default:
                throw Unexpected(replaced, "replace project");
        }
    }

    public async Task<Result<ProjectWithNext>> ReplaceProjectWithNextAsync(
        Project project,
        string ifMatch,
        NextJobPlan next,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(next);

        if (!IsUsable(ifMatch))
        {
            return LogbookStoreErrors.Changed();
        }

        if (!CosmosDocumentMapping.IsValidId(project.Id))
        {
            return LogbookStoreErrors.ProjectNotFound(project.Id);
        }

        if (
            !CosmosDocumentMapping.IsValidId(next.Job.Id)
            || next.Tasks.Any(task => !CosmosDocumentMapping.IsValidId(task.Id))
        )
        {
            return InvalidId("Project", next.Job.Id);
        }

        if (next.Tasks.Count > MaintenanceLimits.MaxRepeatedTasks)
        {
            return LogbookStoreErrors.TooMany(
                "tasks to repeat",
                MaintenanceLimits.MaxRepeatedTasks
            );
        }

        BatchWrite written = await _documents.ReplaceAndCreateAsync(
            project.VesselId,
            CosmosDocumentMapping.ToDocument(project),
            ifMatch,
            [
                CosmosDocumentMapping.ToDocument(next.Job),
                .. next.Tasks.Select(CosmosDocumentMapping.ToDocument),
            ],
            cancellationToken
        );
        switch (written.Status)
        {
            case DocumentStatus.Ok:
                IReadOnlyList<string> etags = written.ETags
                    ?? throw Unexpected(
                        new DocumentWrite(written.Status),
                        "replace project with next"
                    );
                return new ProjectWithNext(
                    new Versioned<Project>(project, etags[0]),
                    new Versioned<Project>(next.Job, etags[1])
                );
            case DocumentStatus.AlreadyExists:
                return LogbookStoreErrors.AlreadyExists("Project", next.Job.Id);
            case DocumentStatus.NotFound:
                return LogbookStoreErrors.ProjectNotFound(project.Id);
            case DocumentStatus.PreconditionFailed:
                // As ReplaceProjectAsync: a project being deleted is gone.
                StoredDocument? current = await ReadLiveProjectAsync(
                    project.VesselId,
                    project.Id,
                    cancellationToken
                );
                return current is null
                    ? LogbookStoreErrors.ProjectNotFound(project.Id)
                    : LogbookStoreErrors.Changed();
            default:
                throw Unexpected(
                    new DocumentWrite(written.Status),
                    "replace project with next"
                );
        }
    }

    // Too big for one batch: mark it deleted (reads answer 404), sweep its
    // children, then remove it.
    public async Task<Result> DeleteProjectAsync(
        string vesselId,
        string projectId,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        if (!IsUsable(ifMatch))
        {
            return LogbookStoreErrors.Changed();
        }

        if (!CosmosDocumentMapping.IsValidId(projectId))
        {
            return LogbookStoreErrors.ProjectNotFound(projectId);
        }

        StoredDocument? stored = await _documents.ReadAsync(
            vesselId,
            CosmosDocumentMapping.ProjectDocumentId(projectId),
            cancellationToken
        );
        if (stored is null)
        {
            return LogbookStoreErrors.ProjectNotFound(projectId);
        }

        if (CosmosDocumentMapping.IsDeleting(stored.Body))
        {
            await FinishDeleteAsync(vesselId, projectId, stored.ETag);

            // The retry of the delete that was interrupted succeeds; anyone
            // else was already looking at a 404.
            return
                CosmosDocumentMapping.DeleteAuthorisedBy(stored.Body) == ifMatch
                ? Result.Success()
                : LogbookStoreErrors.ProjectNotFound(projectId);
        }

        if (stored.ETag != ifMatch)
        {
            return LogbookStoreErrors.Changed();
        }

        DocumentWrite marked = await _documents.ReplaceAsync(
            vesselId,
            CosmosDocumentMapping.MarkDeleting(stored.Body, ifMatch),
            ifMatch,
            cancellationToken
        );
        switch (marked.Status)
        {
            case DocumentStatus.Ok:
                await FinishDeleteAsync(
                    vesselId,
                    projectId,
                    RequireETag(marked)
                );
                return Result.Success();
            case DocumentStatus.NotFound:
                return LogbookStoreErrors.ProjectNotFound(projectId);
            case DocumentStatus.PreconditionFailed:
                return LogbookStoreErrors.Changed();
            default:
                throw Unexpected(marked, "mark project deleted");
        }
    }

    public Task<Result<IReadOnlyList<Versioned<ProjectTask>>>> ListTasksAsync(
        string vesselId,
        string projectId,
        CancellationToken cancellationToken
    ) => ListChildrenAsync(_tasks, vesselId, projectId, cancellationToken);

    public Task<Result<Versioned<ProjectTask>>> GetTaskAsync(
        string vesselId,
        string projectId,
        string taskId,
        CancellationToken cancellationToken
    ) => GetChildAsync(_tasks, vesselId, projectId, taskId, cancellationToken);

    public Task<Result<Versioned<ProjectTask>>> CreateTaskAsync(
        ProjectTask task,
        CancellationToken cancellationToken
    ) => CreateChildAsync(_tasks, task, cancellationToken);

    public Task<Result<Versioned<ProjectTask>>> ReplaceTaskAsync(
        ProjectTask task,
        string ifMatch,
        CancellationToken cancellationToken
    ) => ReplaceChildAsync(_tasks, task, ifMatch, cancellationToken);

    public Task<Result> DeleteTaskAsync(
        string vesselId,
        string projectId,
        string taskId,
        string ifMatch,
        CancellationToken cancellationToken
    ) =>
        DeleteChildAsync(
            _tasks,
            vesselId,
            projectId,
            taskId,
            ifMatch,
            cancellationToken
        );

    public Task<Result<IReadOnlyList<Versioned<ProjectNote>>>> ListNotesAsync(
        string vesselId,
        string projectId,
        CancellationToken cancellationToken
    ) => ListChildrenAsync(_notes, vesselId, projectId, cancellationToken);

    public Task<Result<Versioned<ProjectNote>>> GetNoteAsync(
        string vesselId,
        string projectId,
        string noteId,
        CancellationToken cancellationToken
    ) => GetChildAsync(_notes, vesselId, projectId, noteId, cancellationToken);

    public Task<Result<Versioned<ProjectNote>>> CreateNoteAsync(
        ProjectNote note,
        CancellationToken cancellationToken
    ) => CreateChildAsync(_notes, note, cancellationToken);

    public Task<Result<Versioned<ProjectNote>>> ReplaceNoteAsync(
        ProjectNote note,
        string ifMatch,
        CancellationToken cancellationToken
    ) => ReplaceChildAsync(_notes, note, ifMatch, cancellationToken);

    public Task<Result> DeleteNoteAsync(
        string vesselId,
        string projectId,
        string noteId,
        string ifMatch,
        CancellationToken cancellationToken
    ) =>
        DeleteChildAsync(
            _notes,
            vesselId,
            projectId,
            noteId,
            ifMatch,
            cancellationToken
        );

    private async Task<
        Result<IReadOnlyList<Versioned<T>>>
    > ListChildrenAsync<T>(
        ChildKind<T> kind,
        string vesselId,
        string projectId,
        CancellationToken cancellationToken
    )
    {
        if (
            await ReadLiveProjectAsync(vesselId, projectId, cancellationToken)
            is null
        )
        {
            return LogbookStoreErrors.ProjectNotFound(projectId);
        }

        IReadOnlyList<StoredDocument> stored = await _documents.QueryAsync(
            vesselId,
            new LogbookQuery(kind.Query, projectId),
            cancellationToken
        );

        // A delete may have started its sweep during the query, so the list
        // could be half gone.
        if (
            await ReadLiveProjectAsync(vesselId, projectId, cancellationToken)
            is null
        )
        {
            return LogbookStoreErrors.ProjectNotFound(projectId);
        }

        IReadOnlyList<Versioned<T>> children = stored
            .Select(document => new Versioned<T>(
                kind.FromDocument(document.Body),
                document.ETag
            ))
            .ToList();
        return Result.Success(children);
    }

    // Children of a project being deleted are already gone as far as any caller
    // can tell.
    private async Task<Result<Versioned<T>>> GetChildAsync<T>(
        ChildKind<T> kind,
        string vesselId,
        string projectId,
        string childId,
        CancellationToken cancellationToken
    )
    {
        if (
            !CosmosDocumentMapping.IsValidId(childId)
            || await ReadLiveProjectAsync(
                vesselId,
                projectId,
                cancellationToken
            )
                is null
        )
        {
            return kind.NotFound(childId);
        }

        StoredDocument? stored = await _documents.ReadAsync(
            vesselId,
            kind.DocumentId(projectId, childId),
            cancellationToken
        );
        return stored is null
            ? kind.NotFound(childId)
            : new Versioned<T>(kind.FromDocument(stored.Body), stored.ETag);
    }

    private async Task<Result<Versioned<T>>> CreateChildAsync<T>(
        ChildKind<T> kind,
        T child,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(child);

        (string? vesselId, string? projectId, string? childId) = kind.Key(
            child
        );
        if (
            await ReadLiveProjectAsync(vesselId, projectId, cancellationToken)
            is null
        )
        {
            return LogbookStoreErrors.ProjectNotFound(projectId);
        }

        if (!CosmosDocumentMapping.IsValidId(childId))
        {
            return InvalidId(kind.Name, childId);
        }

        // Checked before writing, so two creates at the same moment can pass
        // one over; the delete sweeps any number.
        if (
            await _documents.CountAsync(
                vesselId,
                new LogbookQuery(kind.Query, projectId),
                cancellationToken
            ) >= kind.Limit
        )
        {
            return LogbookStoreErrors.TooMany(kind.Plural, kind.Limit);
        }

        DocumentWrite created = await _documents.CreateAsync(
            vesselId,
            kind.ToDocument(child),
            cancellationToken
        );
        if (created.Status == DocumentStatus.AlreadyExists)
        {
            return LogbookStoreErrors.AlreadyExists(kind.Name, childId);
        }

        if (created.Status != DocumentStatus.Ok)
        {
            throw Unexpected(created, $"create {kind.Name.ToLowerInvariant()}");
        }

        // A delete that started after the check above may have swept already:
        // take this child back out. If that fails it throws, and the child
        // stays orphaned (unreachable) until the project's next delete.
        if (
            await ReadLiveProjectAsync(vesselId, projectId, cancellationToken)
            is null
        )
        {
            DocumentWrite undone = await _documents.DeleteAsync(
                vesselId,
                kind.DocumentId(projectId, childId),
                ifMatch: null,
                cancellationToken
            );
            if (
                undone.Status
                is not (DocumentStatus.Ok or DocumentStatus.NotFound)
            )
            {
                throw Unexpected(
                    undone,
                    $"take back a {kind.Name.ToLowerInvariant()} created while its project was deleted"
                );
            }

            return LogbookStoreErrors.ProjectNotFound(projectId);
        }

        return new Versioned<T>(child, RequireETag(created));
    }

    private async Task<Result<Versioned<T>>> ReplaceChildAsync<T>(
        ChildKind<T> kind,
        T child,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(child);

        if (!IsUsable(ifMatch))
        {
            return LogbookStoreErrors.Changed();
        }

        (string? vesselId, string? projectId, string? childId) = kind.Key(
            child
        );
        if (
            !CosmosDocumentMapping.IsValidId(childId)
            || await ReadLiveProjectAsync(
                vesselId,
                projectId,
                cancellationToken
            )
                is null
        )
        {
            return kind.NotFound(childId);
        }

        DocumentWrite replaced = await _documents.ReplaceAsync(
            vesselId,
            kind.ToDocument(child),
            ifMatch,
            cancellationToken
        );
        return replaced.Status switch
        {
            DocumentStatus.Ok => new Versioned<T>(child, RequireETag(replaced)),
            DocumentStatus.NotFound => kind.NotFound(childId),
            DocumentStatus.PreconditionFailed => LogbookStoreErrors.Changed(),
            _ => throw Unexpected(
                replaced,
                $"replace {kind.Name.ToLowerInvariant()}"
            ),
        };
    }

    private async Task<Result> DeleteChildAsync<T>(
        ChildKind<T> kind,
        string vesselId,
        string projectId,
        string childId,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        if (!IsUsable(ifMatch))
        {
            return LogbookStoreErrors.Changed();
        }

        if (
            !CosmosDocumentMapping.IsValidId(childId)
            || await ReadLiveProjectAsync(
                vesselId,
                projectId,
                cancellationToken
            )
                is null
        )
        {
            return kind.NotFound(childId);
        }

        DocumentWrite deleted = await _documents.DeleteAsync(
            vesselId,
            kind.DocumentId(projectId, childId),
            ifMatch,
            cancellationToken
        );
        return deleted.Status switch
        {
            DocumentStatus.Ok => Result.Success(),
            DocumentStatus.NotFound => kind.NotFound(childId),
            DocumentStatus.PreconditionFailed => LogbookStoreErrors.Changed(),
            _ => throw Unexpected(
                deleted,
                $"delete {kind.Name.ToLowerInvariant()}"
            ),
        };
    }

    // Null when the project doesn't exist or is being deleted.
    private async Task<StoredDocument?> ReadLiveProjectAsync(
        string vesselId,
        string projectId,
        CancellationToken cancellationToken
    )
    {
        if (!CosmosDocumentMapping.IsValidId(projectId))
        {
            return null;
        }

        StoredDocument? stored = await _documents.ReadAsync(
            vesselId,
            CosmosDocumentMapping.ProjectDocumentId(projectId),
            cancellationToken
        );
        return stored is null || CosmosDocumentMapping.IsDeleting(stored.Body)
            ? null
            : stored;
    }

    // Idempotent, and bound to the marked version, so a project re-created with
    // the same id is never touched. Runs on its own timeout, not the request's;
    // a crash can still leave the mark.
    private async Task FinishDeleteAsync(
        string vesselId,
        string projectId,
        string markedETag
    )
    {
        using CancellationTokenSource finishing = new(FinishTimeout, _time);
        CancellationToken cancellationToken = finishing.Token;
        string projectDocumentId = CosmosDocumentMapping.ProjectDocumentId(
            projectId
        );
        LogbookQuery children = new(LogbookQueryKind.Children, projectId);
        for (int roundIdx = 0; roundIdx < MaxSweepRounds; roundIdx++)
        {
            // Gone, or no longer this mark: another attempt finished it, and
            // the id may belong to someone new.
            StoredDocument? current = await _documents.ReadAsync(
                vesselId,
                projectDocumentId,
                cancellationToken
            );
            if (current is null || current.ETag != markedETag)
            {
                return;
            }

            List<string> childIds = (
                await _documents.QueryAsync(
                    vesselId,
                    children,
                    cancellationToken
                )
            )
                .Select(child =>
                    child
                        .Body[CosmosDocumentMapping.IdProperty]
                        ?.GetValue<string>()
                    ?? throw new InvalidOperationException(
                        $"A child of project {projectId} has no id."
                    )
                )
                .ToList();
            if (childIds.Count == 0)
            {
                // NotFound or PreconditionFailed: another attempt got there
                // first.
                DocumentWrite removed = await _documents.DeleteAsync(
                    vesselId,
                    projectDocumentId,
                    markedETag,
                    cancellationToken
                );
                if (
                    removed.Status
                    is not (
                        DocumentStatus.Ok
                        or DocumentStatus.NotFound
                        or DocumentStatus.PreconditionFailed
                    )
                )
                {
                    throw Unexpected(removed, $"delete project {projectId}");
                }

                return;
            }

            foreach (
                string[] batch in childIds.Chunk(
                    ILogbookDocuments.MaxBatchOperations
                )
            )
            {
                // NotFound: another attempt deleted one of these first; the
                // next round's query sees what's left.
                DocumentWrite deleted = await _documents.DeleteBatchAsync(
                    vesselId,
                    batch,
                    cancellationToken
                );
                if (
                    deleted.Status
                    is not (DocumentStatus.Ok or DocumentStatus.NotFound)
                )
                {
                    throw Unexpected(
                        deleted,
                        $"delete the tasks and notes of project {projectId}"
                    );
                }
            }
        }

        throw new InvalidOperationException(
            $"Project {projectId} still had tasks or notes after {MaxSweepRounds} rounds of deleting; it stays deleted, and the next delete finishes it."
        );
    }

    private static Versioned<Project> ToVersionedProject(
        StoredDocument document
    ) => new(CosmosDocumentMapping.ToProject(document.Body), document.ETag);

    private static ProjectRow ToRow(Versioned<Project> project) =>
        new(
            project.Value.Id,
            project.Value.Status,
            project.Value.Priority,
            project.Value.Stamp.UpdatedAt,
            project.Value.CompletedDate
        );

    // An id that couldn't be a stored one matches nothing, so it never reaches
    // a query.
    private static List<string> ValidIds(IEnumerable<string> projectIds) =>
        [
            .. projectIds
                .Where(CosmosDocumentMapping.IsValidId)
                .Distinct(StringComparer.Ordinal),
        ];

    // Cosmos would read "*" as any version and an empty value as no condition
    // at all.
    private static bool IsUsable(string? ifMatch) =>
        !string.IsNullOrWhiteSpace(ifMatch) && ifMatch.Trim() != "*";

    private static Error InvalidId(string kind, string id) =>
        Error.Validation(
            $"{kind} id '{id}' isn't valid: 1 to {CosmosDocumentMapping.MaxIdLength} characters, without spaces, ':', '/', '\\', '?' or '#'."
        );

    private static string RequireETag(DocumentWrite write) =>
        write.ETag
        ?? throw new InvalidOperationException(
            "Cosmos returned no ETag for a write."
        );

    private static InvalidOperationException Unexpected(
        DocumentWrite write,
        string operation
    ) => new($"Cosmos answered {write.Status} to '{operation}'.");

    private sealed record ChildKind<T>(
        string Name,
        string Plural,
        LogbookQueryKind Query,
        int Limit,
        Func<string, string, string> DocumentId,
        Func<T, JsonObject> ToDocument,
        Func<JsonObject, T> FromDocument,
        Func<T, (string VesselId, string ProjectId, string Id)> Key,
        Func<string, Error> NotFound
    );
}
