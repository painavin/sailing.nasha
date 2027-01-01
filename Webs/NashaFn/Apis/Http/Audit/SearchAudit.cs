/*
 * Module Name
 *
 *      SearchAudit.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 5
 *
 * Abstract
 *
 *      GET /api/audit on the Functions host; AuditSearchApi does the work and
 *      the Owner check (a 404 for everyone else).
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

namespace NashaFn.Apis.Http;

public sealed class SearchAudit(
    PrincipalReader reader,
    AuditSearchApi auditSearchApi
)
{
    [Function(nameof(SearchAudit))]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Anonymous,
            "get",
            Route = AuditRoutes.Search
        )]
            HttpRequest request,
        CancellationToken cancellationToken
    )
    {
        PerUserResponse.MarkNoStore(request.HttpContext.Response);
        NashaPrincipal principal = reader.Read(request);
        return LogbookHttp.ToHttp(
            await auditSearchApi.SearchAsync(
                principal,
                new AuditSearchRequest
                {
                    From = request.Query[AuditRoutes.FromParameter],
                    To = request.Query[AuditRoutes.ToParameter],
                    Action = request.Query[AuditRoutes.ActionParameter],
                    ActionPrefix = request.Query[
                        AuditRoutes.ActionPrefixParameter
                    ],
                    TargetType = request.Query[AuditRoutes.TargetTypeParameter],
                    TargetId = request.Query[AuditRoutes.TargetIdParameter],
                    ParentId = request.Query[AuditRoutes.ParentIdParameter],
                    RelatedTo = request.Query[AuditRoutes.RelatedToParameter],
                    Actor = request.Query[AuditRoutes.ActorParameter],
                    PageSize = request.Query[AuditRoutes.PageSizeParameter],
                    Cursor = request.Query[AuditRoutes.CursorParameter],
                },
                cancellationToken
            ),
            principal
        );
    }
}
