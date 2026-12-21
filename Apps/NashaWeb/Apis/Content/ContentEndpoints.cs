/*
 * Module Name
 *
 *      ContentEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/content/post-api.md section 1
 *      docs/architecture/content/post-api.md section 8
 *
 * Abstract
 *
 *      The posts routes in NashaWeb (read, save, delete, photo upload and
 *      complete). Thin: read the principal, call ContentApi, turn the Result
 *      into a typed HTTP result, set the cache header the API's flag asks for.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaWeb.Apis;

public static class ContentEndpoints
{
    public static RouteGroupBuilder MapContentApis(this RouteGroupBuilder api)
    {
        RouteGroupBuilder content = api.MapGroup(string.Empty)
            .WithTags("Content")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithMetadata(
                new RequestSizeLimitAttribute(ContentApi.MaxRequestBytes)
            );

        // Every value is text so a bad one can't be refused before the role
        // check.
        content
            .MapGet(
                ContentRoutes.Journal,
                async (
                    string vesselId,
                    [FromQuery] string? kind,
                    [FromQuery] string? excludeKind,
                    [FromQuery] string? postId,
                    [FromQuery] string? state,
                    [FromQuery] string? cursor,
                    [FromQuery] string? limit,
                    HttpContext http,
                    PrincipalReader reader,
                    ContentApi contentApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    JournalQuery query = new(vesselId)
                    {
                        Kind = kind,
                        ExcludeKind = excludeKind,
                        PostId = postId,
                        State = state,
                        Cursor = cursor,
                        Limit = limit,
                        CallerAddress = ClientAddress.From(http.Request),
                    };
                    Result<JournalReadResult> result =
                        await contentApi.ReadJournalAsync(
                            principal,
                            query,
                            cancellationToken
                        );
                    if (result.IsFailure)
                    {
                        return (Results<
                            Ok<PostPageResponse>,
                            ProblemHttpResult
                        >)
                            TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    result.Error,
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    if (result.Value.Cacheable)
                    {
                        ContentApi.MarkPublicCache(http.Response);
                    }

                    return TypedResults.Ok(result.Value.Page);
                }
            )
            .WithName("GetJournal")
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        // The role is checked before the body is read (as in NashaFn), and the
        // read is bounded whatever Content-Length says.
        content
            .MapPut(
                ContentRoutes.Post,
                async (
                    string vesselId,
                    string postId,
                    HttpContext http,
                    PrincipalReader reader,
                    ContentApi contentApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result access = contentApi.CheckAccess(
                        principal,
                        vesselId,
                        edit: true
                    );
                    if (access.IsFailure)
                    {
                        return (Results<
                            Ok<PostResponse>,
                            Created<PostResponse>,
                            ProblemHttpResult
                        >)
                            TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    access.Error,
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    BoundedBody<PostWriteRequest> read =
                        await BoundedJson.ReadAsync<PostWriteRequest>(
                            http.Request,
                            ContentApi.MaxRequestBytes,
                            json.Value.SerializerOptions,
                            cancellationToken
                        );
                    switch (read.Problem)
                    {
                        case BoundedBodyProblem.TooLarge:
                            return TypedResults.Problem(
                                statusCode: StatusCodes.Status413PayloadTooLarge,
                                title: "Payload Too Large",
                                detail: $"The request body can be at most {ContentApi.MaxRequestBytes} bytes."
                            );
                        case BoundedBodyProblem.NotJson:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request needs a JSON body."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                        case BoundedBodyProblem.Invalid:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request body isn't valid for this call."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    Result<PostWriteResult> result =
                        await contentApi.SavePostAsync(
                            principal,
                            new SavePostCommand(vesselId, postId, read.Body),
                            cancellationToken
                        );
                    if (result.IsFailure)
                    {
                        return TypedResults.Problem(
                            ApiProblems.ToProblemDetails(
                                result.Error,
                                principal.IsAuthenticated
                            )
                        );
                    }

                    return result.Value.Created
                        ? TypedResults.Created(
                            $"/api/vessels/{vesselId}/posts/{postId}",
                            result.Value.Post
                        )
                        : TypedResults.Ok(result.Value.Post);
                }
            )
            .WithName("SavePost")
            .Accepts<PostWriteRequest>("application/json")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        content
            .MapDelete(
                ContentRoutes.Post,
                async (
                    string vesselId,
                    string postId,
                    HttpContext http,
                    PrincipalReader reader,
                    ContentApi contentApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result result = await contentApi.DeletePostAsync(
                        principal,
                        new DeletePostCommand(vesselId, postId),
                        cancellationToken
                    );
                    return result.IsSuccess
                        ? (Results<NoContent, ProblemHttpResult>)
                            TypedResults.NoContent()
                        : TypedResults.Problem(
                            ApiProblems.ToProblemDetails(
                                result.Error,
                                principal.IsAuthenticated
                            )
                        );
                }
            )
            .WithName("DeletePost")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        content
            .MapPost(
                ContentRoutes.Media,
                async (
                    string vesselId,
                    string postId,
                    HttpContext http,
                    PrincipalReader reader,
                    ContentApi contentApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result access = contentApi.CheckAccess(
                        principal,
                        vesselId,
                        edit: true
                    );
                    if (access.IsFailure)
                    {
                        return (Results<
                            Ok<PostMediaUploadResponse>,
                            ProblemHttpResult
                        >)
                            TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    access.Error,
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    BoundedBody<PostMediaUploadRequest> read =
                        await BoundedJson.ReadAsync<PostMediaUploadRequest>(
                            http.Request,
                            ContentApi.MaxRequestBytes,
                            json.Value.SerializerOptions,
                            cancellationToken
                        );
                    switch (read.Problem)
                    {
                        case BoundedBodyProblem.TooLarge:
                            return TypedResults.Problem(
                                statusCode: StatusCodes.Status413PayloadTooLarge,
                                title: "Payload Too Large",
                                detail: $"The request body can be at most {ContentApi.MaxRequestBytes} bytes."
                            );
                        case BoundedBodyProblem.NotJson:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request needs a JSON body."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                        case BoundedBodyProblem.Invalid:
                            return TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    Error.Validation(
                                        "The request body isn't valid for this call."
                                    ),
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    Result<PostMediaUploadResponse> result =
                        await contentApi.RequestPhotoUploadAsync(
                            principal,
                            new PostPhotoUploadCommand(
                                vesselId,
                                postId,
                                read.Body
                            ),
                            cancellationToken
                        );
                    return result.IsSuccess
                        ? TypedResults.Ok(result.Value)
                        : TypedResults.Problem(
                            ApiProblems.ToProblemDetails(
                                result.Error,
                                principal.IsAuthenticated
                            )
                        );
                }
            )
            .WithName("RequestPostPhotoUpload")
            .Accepts<PostMediaUploadRequest>("application/json")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        content
            .MapPost(
                ContentRoutes.MediaComplete,
                async (
                    string vesselId,
                    string postId,
                    string mediaId,
                    HttpContext http,
                    PrincipalReader reader,
                    ContentApi contentApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<PostMediaCompleteResponse> result =
                        await contentApi.CompletePhotoUploadAsync(
                            principal,
                            new PostPhotoCompleteCommand(
                                vesselId,
                                postId,
                                mediaId
                            ),
                            cancellationToken
                        );
                    return result.IsSuccess
                        ? (Results<
                            Ok<PostMediaCompleteResponse>,
                            ProblemHttpResult
                        >)
                            TypedResults.Ok(result.Value)
                        : TypedResults.Problem(
                            ApiProblems.ToProblemDetails(
                                result.Error,
                                principal.IsAuthenticated
                            )
                        );
                }
            )
            .WithName("CompletePostPhotoUpload")
            .RejectCrossSite()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return api;
    }
}
