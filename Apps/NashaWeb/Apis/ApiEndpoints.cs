/*
 * Module Name
 *
 *      ApiEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      Maps /api routes onto NashaApi operations; the local counterpart of
 *      NashaFn's HTTP triggers.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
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

public static class ApiEndpoints
{
    public const string Prefix = "/api";

    // Before binding, so even a 400 or 415 from model binding is never cached
    // (staticwebapp.config.json does the same in Azure).
    public static WebApplication UseApiNoStore(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.Use(
            async (context, next) =>
            {
                if (
                    context.Request.Path.StartsWithSegments(
                        Prefix,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    PerUserResponse.MarkNoStore(context.Response);
                    TraceReference.Expose(context);
                }

                await next(context);
            }
        );

        return app;
    }

    // The roles function is Local only: in Azure only Static Web Apps calls it,
    // and NashaWeb has no Static Web Apps in front of it, so outside Local
    // anyone could post it made-up claims.
    public static IEndpointRouteBuilder MapNashaApis(
        this IEndpointRouteBuilder endpoints,
        bool isLocal
    )
    {
        RouteGroupBuilder api = endpoints.MapGroup(Prefix);

        api.MapGet(HealthApi.Route, (HealthApi healthApi) =>
                TypedResults.Ok(healthApi.Get())
            )
            .WithName("GetHealth");

        if (isLocal)
        {
            api.MapPost(
                RolesApi.Route,
                async (
                    HttpContext context,
                    RolesApi rolesApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    PerUserResponse.MarkNoStore(context.Response);
                    return TypedResults.Ok(
                        await rolesApi.GetRolesAsync(
                            context.Request.Body,
                            cancellationToken
                        )
                    );
                }
            );
        }

        api.MapGet(
                MeApi.Route,
                (HttpContext context, PrincipalReader reader, MeApi meApi) =>
                {
                    PerUserResponse.MarkNoStore(context.Response);
                    return TypedResults.Ok(
                        meApi.Get(reader.Read(context.Request))
                    );
                }
            )
            .WithName("GetMe");

        // The browser's failure reports; 204 and nothing else.
        api.MapPost(
                ClientLogApi.Route,
                (
                    ClientLogRequest request,
                    HttpContext context,
                    PrincipalReader reader,
                    ClientLogApi clientLogApi
                ) =>
                {
                    PerUserResponse.MarkNoStore(context.Response);
                    NashaPrincipal principal = reader.Read(context.Request);
                    Result<ClientLogOutcome> recorded = clientLogApi.Record(
                        principal,
                        request
                    );
                    if (recorded.IsFailure)
                    {
                        return (Results<
                            NoContent,
                            StatusCodeHttpResult,
                            ProblemHttpResult
                        >)
                            TypedResults.Problem(
                                ApiProblems.ToProblemDetails(
                                    recorded.Error,
                                    principal.IsAuthenticated
                                )
                            );
                    }

                    return recorded.Value == ClientLogOutcome.RateLimited
                        ? TypedResults.StatusCode(
                            StatusCodes.Status429TooManyRequests
                        )
                        : TypedResults.NoContent();
                }
            )
            .WithName("PostClientLog")
            .WithTags("Diagnostics")
            .WithMetadata(
                new RequestSizeLimitAttribute(ClientLogApi.MaxRequestBytes)
            )
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status429TooManyRequests);

        api.MapVisitsApis();
        api.MapAuditApis();
        api.MapLogbookApis();
        api.MapInventoryApis();
        api.MapMoneyApis();
        api.MapContentApis();
        api.MapReadingsApis();
        api.MapTrackingApis();
        api.MapStatsApis();
        api.MapPublicPassagesApis();
        api.MapPublicSiteApis();
        api.MapTimelapseApis();
        api.MapSettingsApis();
        api.MapAlertsApis();
        api.MapPublicFilesApi();

        if (isLocal)
        {
            api.MapLocalMediaApis();
        }

        return endpoints;
    }
}
