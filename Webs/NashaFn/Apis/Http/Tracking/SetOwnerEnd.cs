/*
 * Module Name
 *
 *      SetOwnerEnd.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *
 * Abstract
 *
 *      PUT /api/tracking/passages/{segmentId}/owner-end on the Functions host.
 *      Owner only: the role is checked before the body is read.
 *      OwnerEndApi does the work.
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

public sealed class SetOwnerEnd(PrincipalReader reader, OwnerEndApi ownerEndApi)
{
    [Function(nameof(SetOwnerEnd))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = OwnerEndRoutes.OwnerEnd
        )]
            HttpRequest request,
        string segmentId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = ownerEndApi.CheckAccess(principal);
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<OwnerEndRequest> read =
            await LogbookHttp.ReadBodyAsync<OwnerEndRequest>(
                request,
                principal,
                cancellationToken,
                OwnerEndRoutes.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await ownerEndApi.SetAsync(
                principal,
                segmentId,
                body,
                cancellationToken
            ),
            principal
        );
    }
}
