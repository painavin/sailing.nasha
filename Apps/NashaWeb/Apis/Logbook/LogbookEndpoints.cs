/*
 * Module Name
 *
 *      LogbookEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/logbook/logbook.md section 3
 *
 * Abstract
 *
 *      The logbook routes in NashaWeb. Thin: read the principal, call
 *      LogbookApi, turn the Result into a typed HTTP result, so the OpenAPI
 *      document shows the real request and response shapes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.Extensions.DependencyInjection;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaWeb.Apis;

public static class LogbookEndpoints
{
    public static RouteGroupBuilder MapLogbookApis(this RouteGroupBuilder api)
    {
        RouteGroupBuilder logbook = api.MapGroup(string.Empty)
            .WithTags("Logbook")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithMetadata(
                new RequestSizeLimitAttribute(LogbookApi.MaxRequestBytes)
            );

        logbook
            .MapGet(
                LogbookRoutes.Settings,
                async (
                    string vesselId,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await logbookApi.GetSettingsAsync(
                            principal,
                            vesselId,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("GetLogbookSettings");

        logbook
            .MapGet(
                LogbookRoutes.Dashboard,
                async (
                    string vesselId,
                    [FromQuery] string? kind,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await logbookApi.GetDashboardAsync(
                            principal,
                            vesselId,
                            kind,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("GetLogbookDashboard");

        logbook
            .MapGet(
                LogbookRoutes.Search,
                async (
                    string vesselId,
                    [FromQuery] string? q,
                    [FromQuery] string? kind,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await logbookApi.SearchAsync(
                            principal,
                            new SearchLogbookQuery(vesselId, q) { Kind = kind },
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("SearchLogbook")
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        logbook
            .MapGet(
                LogbookRoutes.Projects,
                async (
                    string vesselId,
                    [FromQuery] string? section,
                    [FromQuery] string? view,
                    [FromQuery] string? cursor,
                    [FromQuery] string? limit,
                    [FromQuery] string? kind,
                    [FromQuery] string? series,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    ListProjectsQuery query = new(vesselId)
                    {
                        Section = section,
                        View = view,
                        Cursor = cursor,
                        Limit = limit,
                        Kind = kind,
                        Series = series,
                    };
                    return ToHttp(
                        await logbookApi.ListProjectsAsync(
                            principal,
                            query,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("ListProjects");

        logbook
            .MapPost(
                LogbookRoutes.Projects,
                async (
                    string vesselId,
                    ProjectRequest request,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await logbookApi.CreateProjectAsync(
                            principal,
                            new CreateProjectCommand(vesselId, request),
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("CreateProject");

        logbook
            .MapGet(
                LogbookRoutes.Project,
                async (
                    string vesselId,
                    string projectId,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await logbookApi.GetProjectAsync(
                            principal,
                            new ProjectRef(vesselId, projectId),
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("GetProject");

        logbook
            .MapPut(
                LogbookRoutes.Project,
                async (
                    string vesselId,
                    string projectId,
                    ProjectRequest request,
                    [FromHeader(Name = LogbookRoutes.IfMatchHeader)]
                        string ifMatch,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    UpdateProjectCommand command = new(
                        new ProjectRef(vesselId, projectId),
                        request,
                        ifMatch
                    );
                    return ToHttp(
                        await logbookApi.UpdateProjectAsync(
                            principal,
                            command,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("UpdateProject")
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);

        logbook
            .MapDelete(
                LogbookRoutes.Project,
                async (
                    string vesselId,
                    string projectId,
                    [FromHeader(Name = LogbookRoutes.IfMatchHeader)]
                        string ifMatch,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    DeleteProjectCommand command = new(
                        new ProjectRef(vesselId, projectId),
                        ifMatch
                    );
                    return ToHttp(
                        await logbookApi.DeleteProjectAsync(
                            principal,
                            command,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("DeleteProject")
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);

        logbook
            .MapPost(
                LogbookRoutes.Tasks,
                async (
                    string vesselId,
                    string projectId,
                    ProjectTaskRequest request,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    CreateTaskCommand command = new(
                        new ProjectRef(vesselId, projectId),
                        request
                    );
                    return ToHttp(
                        await logbookApi.CreateTaskAsync(
                            principal,
                            command,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("CreateTask");

        logbook
            .MapPut(
                LogbookRoutes.Task,
                async (
                    string vesselId,
                    string projectId,
                    string taskId,
                    ProjectTaskRequest request,
                    [FromHeader(Name = LogbookRoutes.IfMatchHeader)]
                        string ifMatch,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    UpdateTaskCommand command = new(
                        new TaskRef(vesselId, projectId, taskId),
                        request,
                        ifMatch
                    );
                    return ToHttp(
                        await logbookApi.UpdateTaskAsync(
                            principal,
                            command,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("UpdateTask")
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);

        logbook
            .MapDelete(
                LogbookRoutes.Task,
                async (
                    string vesselId,
                    string projectId,
                    string taskId,
                    [FromHeader(Name = LogbookRoutes.IfMatchHeader)]
                        string ifMatch,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    DeleteTaskCommand command = new(
                        new TaskRef(vesselId, projectId, taskId),
                        ifMatch
                    );
                    return ToHttp(
                        await logbookApi.DeleteTaskAsync(
                            principal,
                            command,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("DeleteTask")
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);

        logbook
            .MapGet(
                LogbookRoutes.Notes,
                async (
                    string vesselId,
                    string projectId,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await logbookApi.ListNotesAsync(
                            principal,
                            new ProjectRef(vesselId, projectId),
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("ListProjectNotes");

        logbook
            .MapPost(
                LogbookRoutes.Notes,
                async (
                    string vesselId,
                    string projectId,
                    ProjectNoteRequest request,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    CreateNoteCommand command = new(
                        new ProjectRef(vesselId, projectId),
                        request
                    );
                    return ToHttp(
                        await logbookApi.CreateNoteAsync(
                            principal,
                            command,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("CreateProjectNote");

        logbook
            .MapPut(
                LogbookRoutes.Note,
                async (
                    string vesselId,
                    string projectId,
                    string noteId,
                    ProjectNoteUpdateRequest request,
                    [FromHeader(Name = LogbookRoutes.IfMatchHeader)]
                        string ifMatch,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    UpdateNoteCommand command = new(
                        new NoteRef(vesselId, projectId, noteId),
                        request,
                        ifMatch
                    );
                    return ToHttp(
                        await logbookApi.UpdateNoteAsync(
                            principal,
                            command,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("UpdateProjectNote")
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);

        logbook
            .MapDelete(
                LogbookRoutes.Note,
                async (
                    string vesselId,
                    string projectId,
                    string noteId,
                    [FromHeader(Name = LogbookRoutes.IfMatchHeader)]
                        string ifMatch,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    DeleteNoteCommand command = new(
                        new NoteRef(vesselId, projectId, noteId),
                        ifMatch
                    );
                    return ToHttp(
                        await logbookApi.DeleteNoteAsync(
                            principal,
                            command,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("DeleteProjectNote")
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);

        logbook
            .MapPost(
                LogbookRoutes.Attachments,
                async (
                    string vesselId,
                    string projectId,
                    string noteId,
                    UploadAttachmentRequest request,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    UploadAttachmentCommand command = new(
                        new NoteRef(vesselId, projectId, noteId),
                        request
                    );
                    return ToHttp(
                        await logbookApi.RequestUploadAsync(
                            principal,
                            command,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("RequestAttachmentUpload");

        logbook
            .MapPost(
                LogbookRoutes.AttachmentUpload,
                async (
                    string vesselId,
                    string projectId,
                    string noteId,
                    string attachmentId,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await logbookApi.RenewUploadAsync(
                            principal,
                            new AttachmentRef(
                                vesselId,
                                projectId,
                                noteId,
                                attachmentId
                            ),
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("RenewAttachmentUpload")
            .RejectCrossSite();

        logbook
            .MapPost(
                LogbookRoutes.AttachmentComplete,
                async (
                    string vesselId,
                    string projectId,
                    string noteId,
                    string attachmentId,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await logbookApi.CompleteUploadAsync(
                            principal,
                            new AttachmentRef(
                                vesselId,
                                projectId,
                                noteId,
                                attachmentId
                            ),
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("CompleteAttachmentUpload")
            .RejectCrossSite();

        logbook
            .MapGet(
                LogbookRoutes.Attachment,
                async (
                    string vesselId,
                    string projectId,
                    string noteId,
                    string attachmentId,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await logbookApi.GetAttachmentReadAsync(
                            principal,
                            new AttachmentRef(
                                vesselId,
                                projectId,
                                noteId,
                                attachmentId
                            ),
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("GetAttachmentReadLink");

        logbook
            .MapPut(
                LogbookRoutes.Attachment,
                async (
                    string vesselId,
                    string projectId,
                    string noteId,
                    string attachmentId,
                    UpdateAttachmentRequest request,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await logbookApi.UpdateAttachmentAsync(
                            principal,
                            new UpdateAttachmentCommand(
                                new AttachmentRef(
                                    vesselId,
                                    projectId,
                                    noteId,
                                    attachmentId
                                ),
                                request
                            ),
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("UpdateAttachment");

        logbook
            .MapDelete(
                LogbookRoutes.Attachment,
                async (
                    string vesselId,
                    string projectId,
                    string noteId,
                    string attachmentId,
                    HttpContext http,
                    PrincipalReader reader,
                    LogbookApi logbookApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await logbookApi.DeleteAttachmentAsync(
                            principal,
                            new AttachmentRef(
                                vesselId,
                                projectId,
                                noteId,
                                attachmentId
                            ),
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("DeleteAttachment");

        return logbook;
    }

    // Architecture logbook section 3: vessel and roles before binding, so a
    // refused caller gets 404 and their body is never read. By route
    // template, not endpoint metadata: routing's 415 for a non-JSON body
    // matches no logbook endpoint.
    public static WebApplication UseLogbookAccess(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.Use(
            async (context, next) =>
            {
                if (MatchLogbookRoute(context.Request.Path) is { } vesselId)
                {
                    NashaPrincipal principal = context
                        .RequestServices.GetRequiredService<PrincipalReader>()
                        .Read(context.Request);
                    bool edit =
                        !HttpMethods.IsGet(context.Request.Method)
                        && !HttpMethods.IsHead(context.Request.Method);
                    Result access = context
                        .RequestServices.GetRequiredService<LogbookApi>()
                        .CheckAccess(principal, vesselId, edit);
                    if (access.IsFailure)
                    {
                        await TypedResults
                            .Problem(
                                ApiProblems.ToProblemDetails(
                                    access.Error,
                                    principal.IsAuthenticated
                                )
                            )
                            .ExecuteAsync(context);
                        return;
                    }
                }

                await next(context);
            }
        );

        return app;
    }

    // The vesselId when the path is one of the logbook routes, else null.
    private static string? MatchLogbookRoute(PathString path)
    {
        foreach (TemplateMatcher matcher in _routeMatchers)
        {
            RouteValueDictionary values = new();
            if (matcher.TryMatch(path, values))
            {
                return values["vesselId"] as string ?? string.Empty;
            }
        }

        return null;
    }

    private static readonly TemplateMatcher[] _routeMatchers =
    [
        .. new[]
        {
            LogbookRoutes.Settings,
            LogbookRoutes.Dashboard,
            LogbookRoutes.Projects,
            LogbookRoutes.Project,
            LogbookRoutes.Tasks,
            LogbookRoutes.Task,
            LogbookRoutes.Notes,
            LogbookRoutes.Note,
            LogbookRoutes.Attachments,
            LogbookRoutes.Attachment,
            LogbookRoutes.AttachmentComplete,
            LogbookRoutes.AttachmentUpload,
        }.Select(route => new TemplateMatcher(
            TemplateParser.Parse(
                $"{ApiEndpoints.Prefix.TrimStart('/')}/{route}"
            ),
            new RouteValueDictionary()
        )),
    ];

    private static Results<Ok<T>, ProblemHttpResult> ToHttp<T>(
        Result<T> result,
        NashaPrincipal principal
    ) =>
        result.IsSuccess
            ? TypedResults.Ok(result.Value)
            : TypedResults.Problem(
                ApiProblems.ToProblemDetails(
                    result.Error,
                    principal.IsAuthenticated
                )
            );

    private static Results<NoContent, ProblemHttpResult> ToHttp(
        Result result,
        NashaPrincipal principal
    ) =>
        result.IsSuccess
            ? TypedResults.NoContent()
            : TypedResults.Problem(
                ApiProblems.ToProblemDetails(
                    result.Error,
                    principal.IsAuthenticated
                )
            );
}
