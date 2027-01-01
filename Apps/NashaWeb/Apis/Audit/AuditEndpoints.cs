/*
 * Module Name
 *
 *      AuditEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 5
 *
 * Abstract
 *
 *      Maps GET /api/audit for NashaWeb. Thin: read the principal, call
 *      AuditSearchApi, turn the Result into a typed HTTP result.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaWeb.Apis;

public static class AuditEndpoints
{
    public static RouteGroupBuilder MapAuditApis(this RouteGroupBuilder api)
    {
        api.MapGet(
                AuditRoutes.Search,
                async (
                    [FromQuery(Name = AuditRoutes.FromParameter)] string? from,
                    [FromQuery(Name = AuditRoutes.ToParameter)] string? to,
                    [FromQuery(Name = AuditRoutes.ActionParameter)]
                        string? action,
                    [FromQuery(Name = AuditRoutes.ActionPrefixParameter)]
                        string? actionPrefix,
                    [FromQuery(Name = AuditRoutes.TargetTypeParameter)]
                        string? targetType,
                    [FromQuery(Name = AuditRoutes.TargetIdParameter)]
                        string? targetId,
                    [FromQuery(Name = AuditRoutes.ParentIdParameter)]
                        string? parentId,
                    [FromQuery(Name = AuditRoutes.RelatedToParameter)]
                        string? relatedTo,
                    [FromQuery(Name = AuditRoutes.ActorParameter)]
                        string? actor,
                    [FromQuery(Name = AuditRoutes.PageSizeParameter)]
                        string? pageSize,
                    [FromQuery(Name = AuditRoutes.CursorParameter)]
                        string? cursor,
                    HttpContext http,
                    PrincipalReader reader,
                    AuditSearchApi auditSearchApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    Result<AuditSearchResponse> result =
                        await auditSearchApi.SearchAsync(
                            principal,
                            new AuditSearchRequest
                            {
                                From = from,
                                To = to,
                                Action = action,
                                ActionPrefix = actionPrefix,
                                TargetType = targetType,
                                TargetId = targetId,
                                ParentId = parentId,
                                RelatedTo = relatedTo,
                                Actor = actor,
                                PageSize = pageSize,
                                Cursor = cursor,
                            },
                            cancellationToken
                        );
                    return result.IsSuccess
                        ? (Results<Ok<AuditSearchResponse>, ProblemHttpResult>)
                            TypedResults.Ok(result.Value)
                        : TypedResults.Problem(
                            ApiProblems.ToProblemDetails(
                                result.Error,
                                principal.IsAuthenticated
                            )
                        );
                }
            )
            .WithName("SearchAudit")
            .WithTags("Audit")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }
}
