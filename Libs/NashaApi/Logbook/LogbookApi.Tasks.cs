/*
 * Module Name
 *
 *      LogbookApi.Tasks.cs
 *
 * Abstract
 *
 *      Creating, updating and deleting a project's tasks, part of LogbookApi.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaApi.Apis;

public sealed partial class LogbookApi
{
    public async Task<Result<ProjectTaskResponse>> CreateTaskAsync(
        NashaPrincipal principal,
        CreateTaskCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        Result<IReadOnlySet<Role>> access = AuthorizeProject(
            principal,
            command.Project,
            edit: true
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (command.Request is null)
        {
            return MissingBody();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string actor = Actor(principal);
        ProjectTask blank = new(
            LogbookIds.NewId(),
            command.Project.VesselId,
            command.Project.ProjectId,
            string.Empty,
            ProjectTaskStatus.ToDo,
            null,
            null,
            null,
            new AuditStamp(actor, now, actor, now)
        );
        LogbookPeople people = await PeopleAsync(cancellationToken);
        Result<ProjectTask> built = BuildTask(blank, command.Request, people);
        if (built.IsFailure)
        {
            return built.Error;
        }

        ProjectTask task = built.Value;
        Result<Versioned<Project>> owner = await store.GetProjectAsync(
            task.VesselId,
            task.ProjectId,
            cancellationToken
        );
        if (owner.IsFailure)
        {
            return owner.Error;
        }

        Result tasksFit = await CheckRepeatedTasksAsync(
            owner.Value.Value,
            addingOne: true,
            cancellationToken
        );
        if (tasksFit.IsFailure)
        {
            return tasksFit.Error;
        }

        Result<Versioned<ProjectTask>> created = await store.CreateTaskAsync(
            task,
            cancellationToken
        );
        if (created.IsFailure)
        {
            return created.Error;
        }

        await BumpProjectAsync(
            task.VesselId,
            task.ProjectId,
            now,
            cancellationToken
        );
        await AppendAuditAsync(
            new AuditEntry(
                now,
                actor,
                task.VesselId,
                AuditActions.TaskCreate,
                TaskTarget,
                task.Id,
                TaskChanges(null, task)
            )
            {
                ParentId = task.ProjectId,
            }
        );
        return ToResponse(created.Value, people);
    }

    public async Task<Result<ProjectTaskResponse>> UpdateTaskAsync(
        NashaPrincipal principal,
        UpdateTaskCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        TaskRef target = command.Task;
        Result<IReadOnlySet<Role>> access = AuthorizeIds(
            principal,
            target.VesselId,
            [target.ProjectId, target.TaskId]
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (command.Request is null)
        {
            return MissingBody();
        }

        Result allowed = CheckIfMatch(command.IfMatch);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        Result<Versioned<ProjectTask>> stored = await store.GetTaskAsync(
            target.VesselId,
            target.ProjectId,
            target.TaskId,
            cancellationToken
        );
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        if (stored.Value.ETag != command.IfMatch)
        {
            return Changed();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string actor = Actor(principal);
        ProjectTask before = stored.Value.Value;
        LogbookPeople people = await PeopleAsync(cancellationToken);
        Result<ProjectTask> built = BuildTask(
            before with
            {
                Stamp = before.Stamp with
                {
                    UpdatedBy = actor,
                    UpdatedAt = now,
                },
            },
            command.Request,
            people
        );
        if (built.IsFailure)
        {
            return built.Error;
        }

        ProjectTask task = built.Value;
        Result<Versioned<ProjectTask>> replaced = await store.ReplaceTaskAsync(
            task,
            command.IfMatch,
            cancellationToken
        );
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        await BumpProjectAsync(
            task.VesselId,
            task.ProjectId,
            now,
            cancellationToken
        );
        await AppendAuditAsync(
            new AuditEntry(
                now,
                actor,
                task.VesselId,
                AuditActions.TaskUpdate,
                TaskTarget,
                task.Id,
                TaskChanges(before, task)
            )
            {
                ParentId = task.ProjectId,
            }
        );
        return ToResponse(replaced.Value, people);
    }

    public async Task<Result> DeleteTaskAsync(
        NashaPrincipal principal,
        DeleteTaskCommand command,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        TaskRef target = command.Task;
        Result<IReadOnlySet<Role>> access = AuthorizeIds(
            principal,
            target.VesselId,
            [target.ProjectId, target.TaskId]
        );
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result allowed = CheckIfMatch(command.IfMatch);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        Result deleted = await store.DeleteTaskAsync(
            target.VesselId,
            target.ProjectId,
            target.TaskId,
            command.IfMatch,
            cancellationToken
        );
        if (deleted.IsFailure)
        {
            return deleted.Error;
        }

        await AppendAuditAsync(
            new AuditEntry(
                timeProvider.GetUtcNow(),
                Actor(principal),
                target.VesselId,
                AuditActions.TaskDelete,
                TaskTarget,
                target.TaskId,
                _noFields
            )
            {
                ParentId = target.ProjectId,
            }
        );
        return Result.Success();
    }
}
