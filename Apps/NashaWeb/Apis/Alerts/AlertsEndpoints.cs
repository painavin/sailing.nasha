/*
 * Module Name
 *
 *      AlertsEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 10
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Abstract
 *
 *      NashaWeb routes for the test alarm and the alarm channels. Thin: read
 *      the principal, check the role BEFORE any body is read, read the body
 *      with a size cap, call the Api class, turn the Result into a typed
 *      result.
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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Notify;

namespace NashaWeb.Apis;

public static class AlertsEndpoints
{
    public static RouteGroupBuilder MapAlertsApis(this RouteGroupBuilder api)
    {
        RouteGroupBuilder alerts = api.MapGroup(string.Empty)
            .WithTags("Alerts")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Owner only; the role is checked before the body is read, and the read
        // is bounded.
        alerts
            .MapPost(
                TestAlarmRoutes.Test,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    TestAlarmApi testAlarmApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<IReadOnlySet<Role>> access =
                        testAlarmApi.CheckAccess(principal);
                    if (access.IsFailure)
                    {
                        return (Results<
                            Ok<TestAlarmResponse>,
                            ProblemHttpResult
                        >)
                            TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    access.Error,
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    BoundedBody<StartTestAlarmRequest> read =
                        await BoundedJson.ReadAsync<StartTestAlarmRequest>(
                            http.Request,
                            TestAlarmRoutes.MaxRequestBytes,
                            json.Value.SerializerOptions,
                            cancellationToken
                        );
                    switch (read.Problem)
                    {
                        case BoundedBodyProblem.TooLarge:
                            return TypedResults.Problem(
                                statusCode: StatusCodes.Status413PayloadTooLarge,
                                title: "Payload Too Large",
                                detail: $"The request body can be at most {TestAlarmRoutes.MaxRequestBytes} bytes."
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
                                await testAlarmApi.StartAsync(
                                    principal,
                                    read.Body,
                                    cancellationToken
                                ),
                                principal
                            );
                    }
                }
            )
            .WithName("SendTestAlarm")
            .Accepts<StartTestAlarmRequest>("application/json")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        alerts
            .MapGet(
                TestAlarmRoutes.Test,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    TestAlarmApi testAlarmApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await testAlarmApi.GetAsync(
                            principal,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("GetTestAlarm");

        alerts
            .MapGet(
                AlertsRoutes.PushoverMe,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    AlertsApi alertsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await alertsApi.GetStatusAsync(
                            principal,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("GetPushoverStatus");

        alerts
            .MapPost(
                AlertsRoutes.PushoverSubscribe,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    AlertsApi alertsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return await WithoutBodyAsync(
                        http,
                        principal,
                        alertsApi.CheckSelfAccess(principal),
                        token => alertsApi.SubscribeAsync(principal, token),
                        cancellationToken
                    );
                }
            )
            .WithName("SubscribePushover")
            .RejectCrossSite()
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        alerts
            .MapPost(
                AlertsRoutes.PushoverUnsubscribe,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    AlertsApi alertsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return await WithoutBodyAsync(
                        http,
                        principal,
                        alertsApi.CheckSelfAccess(principal),
                        token => alertsApi.UnsubscribeAsync(principal, token),
                        cancellationToken
                    );
                }
            )
            .WithName("UnsubscribePushover")
            .RejectCrossSite()
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        // The role is checked before the body is read, and the read is bounded
        // whatever Content-Length says.
        alerts
            .MapPost(
                AlertsRoutes.PushoverReturn,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    AlertsApi alertsApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return await WithBodyAsync<
                        PushoverReturnRequest,
                        PushoverReturnResponse
                    >(
                        http,
                        principal,
                        alertsApi.CheckSelfAccess(principal),
                        AlertsRoutes.MaxReturnBytes,
                        json,
                        (body, token) =>
                            alertsApi.ReturnAsync(principal, body, token),
                        cancellationToken
                    );
                }
            )
            .WithName("ReturnFromPushover")
            .Accepts<PushoverReturnRequest>("application/json")
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        alerts
            .MapGet(
                AlertsRoutes.People,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    AlertsApi alertsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await alertsApi.ListPeopleAsync(
                            principal,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("ListAlertPeople");

        alerts
            .MapPut(
                AlertsRoutes.PersonEmail,
                async (
                    string personId,
                    HttpContext http,
                    PrincipalReader reader,
                    AlertsApi alertsApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return await WithBodyAsync<
                        AlertEmailRequest,
                        AlertPersonView
                    >(
                        http,
                        principal,
                        alertsApi.CheckOwnerAccess(principal),
                        AlertsRoutes.MaxEmailBytes,
                        json,
                        (body, token) =>
                            alertsApi.SetEmailAsync(
                                principal,
                                personId,
                                body,
                                token
                            ),
                        cancellationToken
                    );
                }
            )
            .WithName("SetAlertEmail")
            .Accepts<AlertEmailRequest>("application/json")
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        alerts
            .MapDelete(
                AlertsRoutes.PersonEmail,
                async (
                    string personId,
                    HttpContext http,
                    PrincipalReader reader,
                    AlertsApi alertsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return await WithoutBodyAsync(
                        http,
                        principal,
                        alertsApi.CheckOwnerAccess(principal),
                        token =>
                            alertsApi.ClearEmailAsync(
                                principal,
                                personId,
                                token
                            ),
                        cancellationToken
                    );
                }
            )
            .WithName("ClearAlertEmail")
            .RejectCrossSite()
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        alerts
            .MapDelete(
                AlertsRoutes.PersonPushover,
                async (
                    string personId,
                    HttpContext http,
                    PrincipalReader reader,
                    AlertsApi alertsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return await WithoutBodyAsync(
                        http,
                        principal,
                        alertsApi.CheckOwnerAccess(principal),
                        token =>
                            alertsApi.RemoveSubscriberAsync(
                                principal,
                                personId,
                                token
                            ),
                        cancellationToken
                    );
                }
            )
            .WithName("RemovePushoverSubscriber")
            .RejectCrossSite()
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        alerts
            .MapPost(
                AlertsRoutes.CheckSubscribers,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    AlertsApi alertsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return await WithoutBodyAsync(
                        http,
                        principal,
                        alertsApi.CheckOwnerAccess(principal),
                        token =>
                            alertsApi.CheckSubscribersAsync(principal, token),
                        cancellationToken
                    );
                }
            )
            .WithName("CheckPushoverSubscribers")
            .RejectCrossSite()
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        alerts
            .MapGet(
                AlertsRoutes.PushoverToken,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    AlertsApi alertsApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await alertsApi.GetTokenAsync(
                            principal,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("GetPushoverToken");

        alerts
            .MapPut(
                AlertsRoutes.PushoverToken,
                async (
                    HttpContext http,
                    PrincipalReader reader,
                    AlertsApi alertsApi,
                    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return await WithBodyAsync<
                        PushoverTokenRequest,
                        PushoverTokenStatus
                    >(
                        http,
                        principal,
                        alertsApi.CheckOwnerAccess(principal),
                        AlertsRoutes.MaxTokenBytes,
                        json,
                        (body, token) =>
                            alertsApi.SetTokenAsync(principal, body, token),
                        cancellationToken
                    );
                }
            )
            .WithName("SetPushoverToken")
            .Accepts<PushoverTokenRequest>("application/json")
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        return api;
    }

    // The role check comes first, then a body that says it is larger than the
    // limit is refused unread (these calls take none).
    private static async Task<
        Results<Ok<TResponse>, ProblemHttpResult>
    > WithoutBodyAsync<TResponse>(
        HttpContext http,
        NashaPrincipal principal,
        Result<IReadOnlySet<Role>> access,
        Func<CancellationToken, Task<Result<TResponse>>> run,
        CancellationToken cancellationToken
    )
    {
        if (access.IsFailure)
        {
            return TypedResults.Problem(
                ApiProblems.ToProblemDetails(
                    access.Error,
                    principal.IsAuthenticated
                )
            );
        }

        if (http.Request.ContentLength > AlertsRoutes.MaxEmptyBodyBytes)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "Payload Too Large",
                detail: $"The request body can be at most {AlertsRoutes.MaxEmptyBodyBytes} bytes."
            );
        }

        return ToHttp(await run(cancellationToken), principal);
    }

    // The role check has already run; this reads the body (bounded) only for a
    // caller who passed it.
    private static async Task<
        Results<Ok<TResponse>, ProblemHttpResult>
    > WithBodyAsync<TRequest, TResponse>(
        HttpContext http,
        NashaPrincipal principal,
        Result<IReadOnlySet<Role>> access,
        int maxBytes,
        IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
        Func<TRequest, CancellationToken, Task<Result<TResponse>>> run,
        CancellationToken cancellationToken
    )
        where TRequest : class
    {
        if (access.IsFailure)
        {
            return TypedResults.Problem(
                ApiProblems.ToProblemDetails(
                    access.Error,
                    principal.IsAuthenticated
                )
            );
        }

        BoundedBody<TRequest> read = await BoundedJson.ReadAsync<TRequest>(
            http.Request,
            maxBytes,
            json.Value.SerializerOptions,
            cancellationToken
        );
        switch (read.Problem)
        {
            case BoundedBodyProblem.TooLarge:
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status413PayloadTooLarge,
                    title: "Payload Too Large",
                    detail: $"The request body can be at most {maxBytes} bytes."
                );
            case BoundedBodyProblem.NotJson:
                return TypedResults.Problem(
                    ApiProblems.ToProblemDetails(
                        Error.Validation("The request needs a JSON body."),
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
                    await run(read.Body!, cancellationToken),
                    principal
                );
        }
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
