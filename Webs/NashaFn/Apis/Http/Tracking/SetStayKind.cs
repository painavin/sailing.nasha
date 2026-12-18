/*
 * Module Name
 *
 *      SetStayKind.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *
 * Abstract
 *
 *      PUT /api/tracking/stays/{segmentId}/kind on the Functions host (open
 *      item #75). Owner only: the role is checked before the body is read.
 *      StayKindApi does the work.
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

public sealed class SetStayKind(PrincipalReader reader, StayKindApi stayKindApi)
{
    [Function(nameof(SetStayKind))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = StayKindRoutes.Kind
        )]
            HttpRequest request,
        string segmentId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = stayKindApi.CheckAccess(principal);
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<StayKindRequest> read =
            await LogbookHttp.ReadBodyAsync<StayKindRequest>(
                request,
                principal,
                cancellationToken,
                StayKindRoutes.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await stayKindApi.SetAsync(
                principal,
                segmentId,
                body,
                cancellationToken
            ),
            principal
        );
    }
}
