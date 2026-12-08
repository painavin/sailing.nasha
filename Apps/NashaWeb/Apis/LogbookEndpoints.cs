/*
 * Module Name
 *
 *      LogbookEndpoints.cs
 *
 * Abstract
 *
 *      The logbook routes in NashaWeb (decision #37). Thin: read the principal, call LogbookApi, turn the
 *      Result into a typed HTTP result, so the OpenAPI document shows the real request and response shapes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using NashaApi.Apis;
using NashaApi.Helpers;

using NashaLib;

namespace NashaWeb.Apis;

public static class LogbookEndpoints
{
    public static RouteGroupBuilder MapLogbookApis(this RouteGroupBuilder api)
    {
        var logbook = api.MapGroup(string.Empty)
            .WithTags("Logbook")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .AddEndpointFilter(async (context, next) =>
            {
                PerUserResponse.MarkNoStore(context.HttpContext.Response);
                return await next(context);
            });

        logbook.MapGet(LogbookRoutes.Settings, async (string vesselId, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            return ToHttp(await logbookApi.GetSettingsAsync(principal, vesselId, cancellationToken), principal);
        }).WithName("GetLogbookSettings");

        logbook.MapGet(LogbookRoutes.Dashboard, async (string vesselId, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            return ToHttp(await logbookApi.GetDashboardAsync(principal, vesselId, cancellationToken), principal);
        }).WithName("GetLogbookDashboard");

        logbook.MapGet(LogbookRoutes.Projects, async (string vesselId, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            return ToHttp(await logbookApi.ListProjectsAsync(principal, vesselId, cancellationToken), principal);
        }).WithName("ListProjects");

        logbook.MapPost(LogbookRoutes.Projects, async (string vesselId, ProjectRequest request, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            return ToHttp(await logbookApi.CreateProjectAsync(principal, new CreateProjectCommand(vesselId, request), cancellationToken), principal);
        }).WithName("CreateProject");

        logbook.MapGet(LogbookRoutes.Project, async (string vesselId, string projectId, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            return ToHttp(await logbookApi.GetProjectAsync(principal, new ProjectRef(vesselId, projectId), cancellationToken), principal);
        }).WithName("GetProject");

        logbook.MapPut(LogbookRoutes.Project, async (string vesselId, string projectId, ProjectRequest request, [FromHeader(Name = LogbookRoutes.IfMatchHeader)] string ifMatch, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var command = new UpdateProjectCommand(new ProjectRef(vesselId, projectId), request, ifMatch);
            return ToHttp(await logbookApi.UpdateProjectAsync(principal, command, cancellationToken), principal);
        }).WithName("UpdateProject").ProducesProblem(StatusCodes.Status412PreconditionFailed);

        logbook.MapDelete(LogbookRoutes.Project, async (string vesselId, string projectId, [FromHeader(Name = LogbookRoutes.IfMatchHeader)] string ifMatch, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var command = new DeleteProjectCommand(new ProjectRef(vesselId, projectId), ifMatch);
            return ToHttp(await logbookApi.DeleteProjectAsync(principal, command, cancellationToken), principal);
        }).WithName("DeleteProject").ProducesProblem(StatusCodes.Status412PreconditionFailed);

        logbook.MapPost(LogbookRoutes.Tasks, async (string vesselId, string projectId, ProjectTaskRequest request, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var command = new CreateTaskCommand(new ProjectRef(vesselId, projectId), request);
            return ToHttp(await logbookApi.CreateTaskAsync(principal, command, cancellationToken), principal);
        }).WithName("CreateTask");

        logbook.MapPut(LogbookRoutes.Task, async (string vesselId, string projectId, string taskId, ProjectTaskRequest request, [FromHeader(Name = LogbookRoutes.IfMatchHeader)] string ifMatch, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var command = new UpdateTaskCommand(new TaskRef(vesselId, projectId, taskId), request, ifMatch);
            return ToHttp(await logbookApi.UpdateTaskAsync(principal, command, cancellationToken), principal);
        }).WithName("UpdateTask").ProducesProblem(StatusCodes.Status412PreconditionFailed);

        logbook.MapDelete(LogbookRoutes.Task, async (string vesselId, string projectId, string taskId, [FromHeader(Name = LogbookRoutes.IfMatchHeader)] string ifMatch, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var command = new DeleteTaskCommand(new TaskRef(vesselId, projectId, taskId), ifMatch);
            return ToHttp(await logbookApi.DeleteTaskAsync(principal, command, cancellationToken), principal);
        }).WithName("DeleteTask").ProducesProblem(StatusCodes.Status412PreconditionFailed);

        logbook.MapGet(LogbookRoutes.Notes, async (string vesselId, string projectId, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            return ToHttp(await logbookApi.ListNotesAsync(principal, new ProjectRef(vesselId, projectId), cancellationToken), principal);
        }).WithName("ListProjectNotes");

        logbook.MapPost(LogbookRoutes.Notes, async (string vesselId, string projectId, ProjectNoteRequest request, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var command = new CreateNoteCommand(new ProjectRef(vesselId, projectId), request);
            return ToHttp(await logbookApi.CreateNoteAsync(principal, command, cancellationToken), principal);
        }).WithName("CreateProjectNote");

        logbook.MapPut(LogbookRoutes.Note, async (string vesselId, string projectId, string noteId, ProjectNoteUpdateRequest request, [FromHeader(Name = LogbookRoutes.IfMatchHeader)] string ifMatch, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var command = new UpdateNoteCommand(new NoteRef(vesselId, projectId, noteId), request, ifMatch);
            return ToHttp(await logbookApi.UpdateNoteAsync(principal, command, cancellationToken), principal);
        }).WithName("UpdateProjectNote").ProducesProblem(StatusCodes.Status412PreconditionFailed);

        logbook.MapDelete(LogbookRoutes.Note, async (string vesselId, string projectId, string noteId, [FromHeader(Name = LogbookRoutes.IfMatchHeader)] string ifMatch, HttpContext http, PrincipalReader reader, LogbookApi logbookApi, CancellationToken cancellationToken) =>
        {
            var principal = reader.Read(http.Request);
            var command = new DeleteNoteCommand(new NoteRef(vesselId, projectId, noteId), ifMatch);
            return ToHttp(await logbookApi.DeleteNoteAsync(principal, command, cancellationToken), principal);
        }).WithName("DeleteProjectNote").ProducesProblem(StatusCodes.Status412PreconditionFailed);

        return logbook;
    }

    private static Results<Ok<T>, ProblemHttpResult> ToHttp<T>(Result<T> result, NashaPrincipal principal) =>
        result.IsSuccess
            ? TypedResults.Ok(result.Value)
            : TypedResults.Problem(ApiProblems.ToProblemDetails(result.Error, principal.IsAuthenticated));

    private static Results<NoContent, ProblemHttpResult> ToHttp(Result result, NashaPrincipal principal) =>
        result.IsSuccess
            ? TypedResults.NoContent()
            : TypedResults.Problem(ApiProblems.ToProblemDetails(result.Error, principal.IsAuthenticated));
}
