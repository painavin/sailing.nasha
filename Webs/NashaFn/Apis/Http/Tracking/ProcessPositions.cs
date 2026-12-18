/*
 * Module Name
 *
 *      ProcessPositions.cs
 *
 * Abstract
 *
 *      POST /api/tracking/process (the Process positions button) and GET
 *      /api/tracking/process/last on the Functions host. Owner only: the role
 *      is checked before the body is read. ProcessApi does the work.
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
using Microsoft.Azure.Functions.Worker;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaFn.Apis.Http;

public sealed class ProcessPositions(
    PrincipalReader reader,
    ProcessApi processApi
)
{
    [Function(nameof(ProcessPositions))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = ProcessRoutes.Process
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = processApi.CheckAccess(principal);
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<ProcessPositionsRequest> read =
            await LogbookHttp.ReadBodyAsync<ProcessPositionsRequest>(
                request,
                principal,
                cancellationToken,
                ProcessRoutes.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        Result<ProcessQueuedResponse> queued = await processApi.RequestAsync(
            principal,
            body,
            cancellationToken
        );
        return queued.IsSuccess
            ? new ObjectResult(queued.Value)
            {
                StatusCode = StatusCodes.Status202Accepted,
            }
            : LogbookHttp.Problem(queued.Error, principal);
    }
}

public sealed class GetLastProcessRun(
    PrincipalReader reader,
    ProcessApi processApi
)
{
    [Function(nameof(GetLastProcessRun))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = ProcessRoutes.Last
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await processApi.LastAsync(principal, cancellationToken),
            principal
        );
    }
}

public sealed class AcknowledgeProcessFailure(
    PrincipalReader reader,
    ProcessApi processApi
)
{
    [Function(nameof(AcknowledgeProcessFailure))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = ProcessRoutes.Acknowledge
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = processApi.CheckAccess(principal);
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<ProcessAcknowledgeRequest> read =
            await LogbookHttp.ReadBodyAsync<ProcessAcknowledgeRequest>(
                request,
                principal,
                cancellationToken,
                ProcessRoutes.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await processApi.AcknowledgeFailureAsync(
                principal,
                body,
                cancellationToken
            ),
            principal
        );
    }
}
