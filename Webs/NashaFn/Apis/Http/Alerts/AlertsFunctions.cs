/*
 * Module Name
 *
 *      AlertsFunctions.cs
 *
 *      The alarm channel routes as Azure Functions: thin triggers that call
 *      AlertsApi, which checks the role before any body is read. Responses are
 *      never cached.
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Azure.Functions.Worker;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaFn.Apis.Http;

internal static class AlertsHttp
{
    // For the calls that take no body: one that says it is bigger than the
    // limit is refused unread.
    public static IActionResult? RefuseBody(HttpRequest request)
    {
        if (request.ContentLength is not > AlertsRoutes.MaxEmptyBodyBytes)
        {
            return null;
        }

        return new ObjectResult(
            new ProblemDetails
            {
                Status = StatusCodes.Status413PayloadTooLarge,
                Title = ReasonPhrases.GetReasonPhrase(
                    StatusCodes.Status413PayloadTooLarge
                ),
                Detail =
                    $"The request body can be at most {AlertsRoutes.MaxEmptyBodyBytes} bytes.",
            }
        )
        {
            StatusCode = StatusCodes.Status413PayloadTooLarge,
            ContentTypes = { "application/problem+json" },
        };
    }
}

public sealed class GetPushoverStatus(
    PrincipalReader reader,
    AlertsApi alertsApi
)
{
    [Function(nameof(GetPushoverStatus))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = AlertsRoutes.PushoverMe
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await alertsApi.GetStatusAsync(principal, cancellationToken),
            principal
        );
    }
}

public sealed class SubscribePushover(
    PrincipalReader reader,
    CrossSiteCheck crossSite,
    AlertsApi alertsApi
)
{
    [Function(nameof(SubscribePushover))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = AlertsRoutes.PushoverSubscribe
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        if (LogbookHttp.RefuseCrossSite(crossSite, request) is { } refused)
        {
            return refused;
        }

        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = alertsApi.CheckSelfAccess(
            principal
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        return AlertsHttp.RefuseBody(request)
            ?? LogbookHttp.ToHttp(
                await alertsApi.SubscribeAsync(principal, cancellationToken),
                principal
            );
    }
}

public sealed class UnsubscribePushover(
    PrincipalReader reader,
    CrossSiteCheck crossSite,
    AlertsApi alertsApi
)
{
    [Function(nameof(UnsubscribePushover))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = AlertsRoutes.PushoverUnsubscribe
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        if (LogbookHttp.RefuseCrossSite(crossSite, request) is { } refused)
        {
            return refused;
        }

        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = alertsApi.CheckSelfAccess(
            principal
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        return AlertsHttp.RefuseBody(request)
            ?? LogbookHttp.ToHttp(
                await alertsApi.UnsubscribeAsync(principal, cancellationToken),
                principal
            );
    }
}

public sealed class ReturnFromPushover(
    PrincipalReader reader,
    AlertsApi alertsApi
)
{
    [Function(nameof(ReturnFromPushover))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = AlertsRoutes.PushoverReturn
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = alertsApi.CheckSelfAccess(
            principal
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<PushoverReturnRequest> read =
            await LogbookHttp.ReadBodyAsync<PushoverReturnRequest>(
                request,
                principal,
                cancellationToken,
                AlertsRoutes.MaxReturnBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await alertsApi.ReturnAsync(principal, body, cancellationToken),
            principal
        );
    }
}

public sealed class ListAlertPeople(PrincipalReader reader, AlertsApi alertsApi)
{
    [Function(nameof(ListAlertPeople))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = AlertsRoutes.People
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await alertsApi.ListPeopleAsync(principal, cancellationToken),
            principal
        );
    }
}

public sealed class SetAlertEmail(PrincipalReader reader, AlertsApi alertsApi)
{
    [Function(nameof(SetAlertEmail))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = AlertsRoutes.PersonEmail
        )]
            HttpRequest request,
        string personId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = alertsApi.CheckOwnerAccess(
            principal
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<AlertEmailRequest> read =
            await LogbookHttp.ReadBodyAsync<AlertEmailRequest>(
                request,
                principal,
                cancellationToken,
                AlertsRoutes.MaxEmailBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await alertsApi.SetEmailAsync(
                principal,
                personId,
                body,
                cancellationToken
            ),
            principal
        );
    }
}

public sealed class ClearAlertEmail(
    PrincipalReader reader,
    CrossSiteCheck crossSite,
    AlertsApi alertsApi
)
{
    [Function(nameof(ClearAlertEmail))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "delete",
            Route = AlertsRoutes.PersonEmail
        )]
            HttpRequest request,
        string personId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        if (LogbookHttp.RefuseCrossSite(crossSite, request) is { } refused)
        {
            return refused;
        }

        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = alertsApi.CheckOwnerAccess(
            principal
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        return AlertsHttp.RefuseBody(request)
            ?? LogbookHttp.ToHttp(
                await alertsApi.ClearEmailAsync(
                    principal,
                    personId,
                    cancellationToken
                ),
                principal
            );
    }
}

public sealed class RemovePushoverSubscriber(
    PrincipalReader reader,
    CrossSiteCheck crossSite,
    AlertsApi alertsApi
)
{
    [Function(nameof(RemovePushoverSubscriber))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "delete",
            Route = AlertsRoutes.PersonPushover
        )]
            HttpRequest request,
        string personId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        if (LogbookHttp.RefuseCrossSite(crossSite, request) is { } refused)
        {
            return refused;
        }

        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = alertsApi.CheckOwnerAccess(
            principal
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        return AlertsHttp.RefuseBody(request)
            ?? LogbookHttp.ToHttp(
                await alertsApi.RemoveSubscriberAsync(
                    principal,
                    personId,
                    cancellationToken
                ),
                principal
            );
    }
}

public sealed class CheckPushoverSubscribers(
    PrincipalReader reader,
    CrossSiteCheck crossSite,
    AlertsApi alertsApi
)
{
    [Function(nameof(CheckPushoverSubscribers))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = AlertsRoutes.CheckSubscribers
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        if (LogbookHttp.RefuseCrossSite(crossSite, request) is { } refused)
        {
            return refused;
        }

        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = alertsApi.CheckOwnerAccess(
            principal
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        return AlertsHttp.RefuseBody(request)
            ?? LogbookHttp.ToHttp(
                await alertsApi.CheckSubscribersAsync(
                    principal,
                    cancellationToken
                ),
                principal
            );
    }
}

public sealed class GetPushoverToken(
    PrincipalReader reader,
    AlertsApi alertsApi
)
{
    [Function(nameof(GetPushoverToken))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = AlertsRoutes.PushoverToken
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await alertsApi.GetTokenAsync(principal, cancellationToken),
            principal
        );
    }
}

public sealed class SetPushoverToken(
    PrincipalReader reader,
    AlertsApi alertsApi
)
{
    [Function(nameof(SetPushoverToken))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = AlertsRoutes.PushoverToken
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = alertsApi.CheckOwnerAccess(
            principal
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<PushoverTokenRequest> read =
            await LogbookHttp.ReadBodyAsync<PushoverTokenRequest>(
                request,
                principal,
                cancellationToken,
                AlertsRoutes.MaxTokenBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await alertsApi.SetTokenAsync(principal, body, cancellationToken),
            principal
        );
    }
}
