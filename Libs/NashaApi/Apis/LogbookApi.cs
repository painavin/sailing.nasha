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
using System.Threading;
using System.Threading.Tasks;

using NashaApi.Helpers;

using NashaLib;

namespace NashaApi.Apis;

// Contract only. Stream A adds the constructor (ILogbookStore, IAuditLog, RoleGuard, IOptions<LogbookOptions>,
// TimeProvider, ILogger<LogbookApi>) and the bodies, with a role test for every operation.
public sealed class LogbookApi
{
    public Task<Result<LogbookSettingsResponse>> GetSettingsAsync(
        NashaPrincipal principal, string vesselId, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<DashboardResponse>> GetDashboardAsync(
        NashaPrincipal principal, string vesselId, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<ProjectListResponse>> ListProjectsAsync(
        NashaPrincipal principal, string vesselId, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<ProjectDetailResponse>> GetProjectAsync(
        NashaPrincipal principal, ProjectRef project, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<ProjectResponse>> CreateProjectAsync(
        NashaPrincipal principal, CreateProjectCommand command, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<ProjectResponse>> UpdateProjectAsync(
        NashaPrincipal principal, UpdateProjectCommand command, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result> DeleteProjectAsync(
        NashaPrincipal principal, DeleteProjectCommand command, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<ProjectTaskResponse>> CreateTaskAsync(
        NashaPrincipal principal, CreateTaskCommand command, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<ProjectTaskResponse>> UpdateTaskAsync(
        NashaPrincipal principal, UpdateTaskCommand command, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result> DeleteTaskAsync(
        NashaPrincipal principal, DeleteTaskCommand command, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<ProjectNoteListResponse>> ListNotesAsync(
        NashaPrincipal principal, ProjectRef project, CancellationToken cancellationToken) => throw NotBuilt();

    // Slice 1: a request with any attachments is refused (400) until slice 2 can upload and store them.
    public Task<Result<ProjectNoteResponse>> CreateNoteAsync(
        NashaPrincipal principal, CreateNoteCommand command, CancellationToken cancellationToken) => throw NotBuilt();

    // Replaces the text only; RecordedAt, AuthorRole, Attachments and Stamp.CreatedBy/CreatedAt come from the stored note.
    public Task<Result<ProjectNoteResponse>> UpdateNoteAsync(
        NashaPrincipal principal, UpdateNoteCommand command, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result> DeleteNoteAsync(
        NashaPrincipal principal, DeleteNoteCommand command, CancellationToken cancellationToken) => throw NotBuilt();

    private static NotImplementedException NotBuilt() => new("Stream A implements LogbookApi (decision #37).");
}
