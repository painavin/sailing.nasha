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
using System.Threading;
using System.Threading.Tasks;

using NashaApi.Helpers;

using NashaLib;
using NashaLib.Domain;
using NashaLib.Domain.Logbook;
using NashaLib.Storage;

namespace NashaApi.Apis;

public sealed partial class LogbookApi
{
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
}
