/*
 * Module Name
 *
 *      LocalMediaEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      Local only: PUT and GET of a signed `/api/local-media/<blob>` link,
 *      NashaWeb's stand-in for Azure Blob's SAS endpoints so the upload flow
 *      works without Azure. The signature in the link is the only credential,
 *      as with a SAS; mapped only when the environment is Local and never in
 *      the OpenAPI document.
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
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaWeb.Apis;

public static class LocalMediaEndpoints
{
    public static RouteGroupBuilder MapLocalMediaApis(
        this RouteGroupBuilder api
    )
    {
        string route = $"{ILocalMediaEndpoint.Route}/{{**blobName}}";

        api.MapPut(
                route,
                async (
                    string blobName,
                    HttpContext http,
                    ILocalMediaEndpoint endpoint,
                    CancellationToken cancellationToken
                ) =>
                {
                    Result result = await endpoint.PutAsync(
                        blobName,
                        name =>
                            http.Request.Query[name].ToString()
                                is { Length: > 0 } value
                                ? value
                                : null,
                        http.Request.Body,
                        cancellationToken
                    );
                    return result.IsSuccess
                        ? Results.StatusCode(StatusCodes.Status201Created)
                        : Refused(result.Error!);
                }
            )
            .WithMetadata(
                new RequestSizeLimitAttribute(MediaLimits.MaxAttachmentBytes)
            )
            .ExcludeFromDescription();

        api.MapGet(
                route,
                async (
                    string blobName,
                    HttpContext http,
                    ILocalMediaEndpoint endpoint,
                    CancellationToken cancellationToken
                ) =>
                {
                    Result<LocalMediaFile> result = await endpoint.GetAsync(
                        blobName,
                        name =>
                            http.Request.Query[name].ToString()
                                is { Length: > 0 } value
                                ? value
                                : null,
                        cancellationToken
                    );
                    if (result.IsFailure)
                    {
                        return Refused(result.Error!);
                    }

                    http.Response.Headers.CacheControl = result
                        .Value
                        .CacheControl;
                    http.Response.Headers.ContentDisposition =
                        MediaFiles.ContentDisposition(result.Value.FileName);
                    return Results.Stream(
                        result.Value.Content,
                        result.Value.ContentType
                    );
                }
            )
            .ExcludeFromDescription();

        return api;
    }

    // The same problem details as every other /api answer; the caller is
    // anonymous here, so a refusal is a 403 and never a 401.
    private static IResult Refused(Error error) =>
        TypedResults.Problem(
            ApiProblems.ToProblemDetails(error, signedIn: true)
        );
}
