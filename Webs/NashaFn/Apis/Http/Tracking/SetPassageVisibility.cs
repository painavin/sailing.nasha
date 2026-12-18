/*
 * Module Name
 *
 *      SetPassageVisibility.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      PUT /api/tracking/passages/{segmentId}/visibility on the Functions host.
 *      Owner only: the role is checked before the body is read.
 *      PassageVisibilityApi does the work.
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

public sealed class SetPassageVisibility(
    PrincipalReader reader,
    PassageVisibilityApi visibilityApi
)
{
    [Function(nameof(SetPassageVisibility))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "put",
            Route = PassageVisibilityRoutes.Visibility
        )]
            HttpRequest request,
        string segmentId,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        Result<IReadOnlySet<Role>> access = visibilityApi.CheckAccess(
            principal
        );
        if (access.IsFailure)
        {
            return LogbookHttp.Problem(access.Error, principal);
        }

        BodyRead<PassageVisibilityRequest> read =
            await LogbookHttp.ReadBodyAsync<PassageVisibilityRequest>(
                request,
                principal,
                cancellationToken,
                PassageVisibilityRoutes.MaxRequestBytes
            );
        if (read.Body is not { } body)
        {
            return read.Refusal!;
        }

        return LogbookHttp.ToHttp(
            await visibilityApi.SetAsync(
                principal,
                segmentId,
                body,
                cancellationToken
            ),
            principal
        );
    }
}
