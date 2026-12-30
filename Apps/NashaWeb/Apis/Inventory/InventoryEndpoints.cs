/*
 * Module Name
 *
 *      InventoryEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      The inventory routes in NashaWeb. Thin: read the principal, call
 *      InventoryApi, turn the Result into a typed HTTP result.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.Extensions.DependencyInjection;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaWeb.Apis;

public static class InventoryEndpoints
{
    public static RouteGroupBuilder MapInventoryApis(this RouteGroupBuilder api)
    {
        RouteGroupBuilder inventory = api.MapGroup(string.Empty)
            .WithTags("Inventory")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithMetadata(
                new RequestSizeLimitAttribute(LogbookApi.MaxRequestBytes)
            );

        inventory
            .MapGet(
                InventoryRoutes.Spares,
                async (
                    string vesselId,
                    [FromQuery(Name = InventoryRoutes.ViewParameter)]
                        string? view,
                    [FromQuery(Name = InventoryRoutes.QueryParameter)]
                        string? q,
                    HttpContext http,
                    PrincipalReader reader,
                    InventoryApi inventoryApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await inventoryApi.ListAsync(
                            principal,
                            vesselId,
                            view,
                            q,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("GetInventory");

        inventory
            .MapPost(
                InventoryRoutes.Spares,
                async (
                    string vesselId,
                    CreateSpareRequest request,
                    HttpContext http,
                    PrincipalReader reader,
                    InventoryApi inventoryApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await inventoryApi.CreateAsync(
                            principal,
                            vesselId,
                            request,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("CreateSpare");

        inventory
            .MapPut(
                InventoryRoutes.Spare,
                async (
                    string vesselId,
                    string spareId,
                    UpdateSpareRequest request,
                    HttpContext http,
                    PrincipalReader reader,
                    InventoryApi inventoryApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await inventoryApi.UpdateAsync(
                            principal,
                            vesselId,
                            spareId,
                            request,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("UpdateSpare");

        inventory
            .MapDelete(
                InventoryRoutes.Spare,
                async (
                    string vesselId,
                    string spareId,
                    HttpContext http,
                    PrincipalReader reader,
                    InventoryApi inventoryApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await inventoryApi.DeleteAsync(
                            principal,
                            vesselId,
                            spareId,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("DeleteSpare");

        inventory
            .MapPost(
                InventoryRoutes.Use,
                async (
                    string vesselId,
                    string spareId,
                    UseSpareRequest request,
                    HttpContext http,
                    PrincipalReader reader,
                    InventoryApi inventoryApi,
                    CancellationToken cancellationToken
                ) =>
                {
                    NashaPrincipal principal = reader.Read(http.Request);
                    return ToHttp(
                        await inventoryApi.UseAsync(
                            principal,
                            vesselId,
                            spareId,
                            request,
                            cancellationToken
                        ),
                        principal
                    );
                }
            )
            .WithName("UseSpare");

        return api;
    }

    // Vessel and roles before binding, so a refused caller gets a 404 even
    // for a malformed body; a write is any method but GET and HEAD.
    public static WebApplication UseInventoryAccess(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.Use(
            async (context, next) =>
            {
                if (MatchInventoryRoute(context.Request.Path) is { } vesselId)
                {
                    NashaPrincipal principal = context
                        .RequestServices.GetRequiredService<PrincipalReader>()
                        .Read(context.Request);
                    bool edit =
                        !HttpMethods.IsGet(context.Request.Method)
                        && !HttpMethods.IsHead(context.Request.Method);
                    Result access = context
                        .RequestServices.GetRequiredService<InventoryApi>()
                        .CheckAccess(principal, vesselId, edit);
                    if (access.IsFailure)
                    {
                        await TypedResults
                            .Problem(
                                ApiProblems.ToProblemDetails(
                                    access.Error,
                                    principal.IsAuthenticated
                                )
                            )
                            .ExecuteAsync(context);
                        return;
                    }
                }

                await next(context);
            }
        );

        return app;
    }

    private static string? MatchInventoryRoute(PathString path)
    {
        foreach (TemplateMatcher matcher in _routeMatchers)
        {
            RouteValueDictionary values = new();
            if (matcher.TryMatch(path, values))
            {
                return values["vesselId"] as string ?? string.Empty;
            }
        }

        return null;
    }

    private static readonly TemplateMatcher[] _routeMatchers =
    [
        .. new[]
        {
            InventoryRoutes.Spares,
            InventoryRoutes.Spare,
            InventoryRoutes.Use,
        }.Select(route => new TemplateMatcher(
            TemplateParser.Parse(
                $"{ApiEndpoints.Prefix.TrimStart('/')}/{route}"
            ),
            new RouteValueDictionary()
        )),
    ];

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

    private static Results<NoContent, ProblemHttpResult> ToHttp(
        Result result,
        NashaPrincipal principal
    ) =>
        result.IsSuccess
            ? TypedResults.NoContent()
            : TypedResults.Problem(
                ApiProblems.ToProblemDetails(
                    result.Error,
                    principal.IsAuthenticated
                )
            );
}
