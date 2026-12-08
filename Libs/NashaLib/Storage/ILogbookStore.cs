/*
 * Module Name
 *
 *      ILogbookStore.cs
 *
 * Abstract
 *
 *      Storage for projects and tasks (P1, P2), per vessel (X7). Writes are optimistic: replace and delete
 *      take the ETag the caller read, and a mismatch is a Conflict, so two people editing never overwrite.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Domain.Logbook;

namespace NashaLib.Storage;

// ETag is opaque to callers: Cosmos's _etag in Azure, a counter in memory.
public sealed record Versioned<T>(T Value, string ETag);

public interface ILogbookStore
{
    Task<IReadOnlyList<Versioned<Project>>> ListProjectsAsync(string vesselId, CancellationToken cancellationToken);

    // NotFound when the project doesn't exist for this vessel.
    Task<Result<Versioned<Project>>> GetProjectAsync(string vesselId, string projectId, CancellationToken cancellationToken);

    // Validation when a project with this id already exists.
    Task<Result<Versioned<Project>>> CreateProjectAsync(Project project, CancellationToken cancellationToken);

    // NotFound if gone; Conflict if the stored ETag isn't ifMatch.
    Task<Result<Versioned<Project>>> ReplaceProjectAsync(Project project, string ifMatch, CancellationToken cancellationToken);

    // Deletes the project's tasks with it, all or nothing.
    Task<Result> DeleteProjectAsync(string vesselId, string projectId, string ifMatch, CancellationToken cancellationToken);

    // NotFound when the project doesn't exist.
    Task<Result<IReadOnlyList<Versioned<ProjectTask>>>> ListTasksAsync(
        string vesselId, string projectId, CancellationToken cancellationToken);

    Task<Result<Versioned<ProjectTask>>> GetTaskAsync(
        string vesselId, string projectId, string taskId, CancellationToken cancellationToken);

    // NotFound when the task's project doesn't exist; Validation when the project already has the most tasks allowed.
    Task<Result<Versioned<ProjectTask>>> CreateTaskAsync(ProjectTask task, CancellationToken cancellationToken);

    Task<Result<Versioned<ProjectTask>>> ReplaceTaskAsync(ProjectTask task, string ifMatch, CancellationToken cancellationToken);

    Task<Result> DeleteTaskAsync(
        string vesselId, string projectId, string taskId, string ifMatch, CancellationToken cancellationToken);
}
