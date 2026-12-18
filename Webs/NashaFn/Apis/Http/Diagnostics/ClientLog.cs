/*
 * Module Name
 *
 *      ClientLog.cs
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      POST /api/client-log on the Functions host; ClientLogApi checks the
 *      role, validates and logs. The answer is 204 whatever was reported.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaFn.Apis.Http;

public sealed class ClientLog(PrincipalReader reader, ClientLogApi clientLogApi)
{
    [Function(nameof(ClientLog))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "post",
            Route = ClientLogApi.Route
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);

        // Role first, so a caller without one never has its body read.
        Result access = clientLogApi.CheckAccess(principal);
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<ClientLogRequest> read =
            await LogbookHttp.ReadBodyAsync<ClientLogRequest>(
                request,
                principal,
                cancellationToken,
                ClientLogApi.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        Result<ClientLogOutcome> recorded = clientLogApi.Record(
            principal,
            body
        );
        if (recorded.IsFailure)
        {
            return LogbookHttp.Problem(recorded.Error, principal);
        }

        return recorded.Value == ClientLogOutcome.RateLimited
            ? new StatusCodeResult(StatusCodes.Status429TooManyRequests)
            : new NoContentResult();
    }
}
