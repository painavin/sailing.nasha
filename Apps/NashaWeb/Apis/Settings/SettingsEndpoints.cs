/*
 * Module Name
 *
 *      SettingsEndpoints.cs
 *
 *      NashaWeb routes for the owner's settings; every call is checked by
 *      SettingsApi, and none is cached.
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Threading;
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

public static class SettingsEndpoints
{
    public static RouteGroupBuilder MapSettingsApis(this RouteGroupBuilder api)
    {
        RouteGroupBuilder settings = api.MapGroup(string.Empty)
            .WithTags("Settings")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithMetadata(
                new RequestSizeLimitAttribute(SettingsApi.MaxRequestBytes)
            );

        settings
            .MapGet(
                SettingsRoutes.List,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    SettingsApi settingsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await settingsApi.ListAsync(
                            principal,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("ListSettings");

        settings
            .MapGet(
                SettingsRoutes.Changes,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    SettingsApi settingsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await settingsApi.ChangesAsync(
                            principal,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("ListSettingChanges");

        // Every parameter is text so a bad number can't be refused before the
        // role check (SettingsApi.PeopleAsync).
        settings
            .MapGet(
                SettingsRoutes.People,
                async (
                    [FromQuery] string? role,
                    [FromQuery(Name = "q")] string? search,
                    [FromQuery] string? take,
                    [FromQuery] string? after,
                    HttpContext http,
                    PrincipalReader reader,
                    SettingsApi settingsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await settingsApi.PeopleAsync(
                            principal,
                            role,
                            search,
                            take,
                            after,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("ListSettingPeople");

        settings
            .MapGet(
                SettingsRoutes.One,
                async (
                    string key,
                    HttpContext http,
                    PrincipalReader reader,
                    SettingsApi settingsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await settingsApi.GetAsync(
                            principal,
                            key,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("GetSetting");

        // The role is checked before the body is read (as in NashaFn), and the
        // read is bounded whatever Content-Length says.
        settings
            .MapPut(
                SettingsRoutes.One,
                async (
                    string key,
                    [FromHeader(Name = SettingsRoutes.IfMatchHeader)]
                        string? ifMatch,
                    HttpContext http,
                    PrincipalReader reader,
                    SettingsApi settingsApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<IReadOnlySet<Role>> access = settingsApi.CheckAccess(
                        principal,
                        edit: true
                    );
                    if (access.IsFailure)
                    {
                        return (Results<Ok<SettingView>, ProblemHttpResult>)
                            TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    access.Error,
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    BoundedBody<SaveSettingRequest> read =
                        await BoundedJson.ReadAsync<SaveSettingRequest>(
                            http.Request,
                            SettingsApi.MaxRequestBytes,
                            json.Value.SerializerOptions,
                            cancellationToken
                        );
                    switch (read.Problem)
                    {
                        case BoundedBodyProblem.TooLarge:
                            return TypedResults.Problem(
                                statusCode: StatusCodes.Status413PayloadTooLarge,
                                title: "Payload Too Large",
                                detail: $"The request body can be at most {SettingsApi.MaxRequestBytes} bytes."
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
                        default:
                            return ToHttp(
                                await settingsApi.SaveAsync(
                                    principal,
                                    key,
                                    read.Body,
                                    ifMatch,
                                    cancellationToken
                                ),
                                principal
                            );
                    }
                }
            )
            .WithName("SaveSetting")
            .Accepts<SaveSettingRequest>("application/json")
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        // DELETE is reset to default.
        settings
            .MapDelete(
                SettingsRoutes.One,
                async (
                    string key,
                    [FromQuery] bool? confirm,
                    [FromHeader(Name = SettingsRoutes.IfMatchHeader)]
                        string? ifMatch,
                    HttpContext http,
                    PrincipalReader reader,
                    SettingsApi settingsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await settingsApi.ResetAsync(
                            principal,
                            key,
                            ifMatch,
                            confirm ?? false,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("ResetSetting")
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);

        return api;
    }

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
}
