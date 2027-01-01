/*
 * Module Name
 *
 *      McpEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 1
 *
 * Abstract
 *
 *      The connector on the local host: the SDK's own MapMcp endpoint behind
 *      the same bearer check NashaFn makes, and the metadata document.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NashaApi.Mcp;

namespace NashaWeb.Apis;

public static class McpEndpoints
{
    private const string Path =
        ApiEndpoints.Prefix + "/" + McpHttpHandler.Route;

    private const string MetadataPath =
        ApiEndpoints.Prefix + "/" + McpHttpHandler.MetadataRoute;

    // Before MapMcp: no token, no tools, whatever the path under /api/mcp.
    public static WebApplication UseNashaMcp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseWhen(
            context =>
                context.Request.Path.StartsWithSegments(
                    Path,
                    StringComparison.OrdinalIgnoreCase
                )
                && !context.Request.Path.Equals(
                    MetadataPath,
                    StringComparison.OrdinalIgnoreCase
                ),
            branch =>
                branch.Use(
                    async (context, next) =>
                    {
                        McpHttpHandler handler =
                            context.RequestServices.GetRequiredService<McpHttpHandler>();
                        ClaimsPrincipal? user = await handler.AuthenticateAsync(
                            context,
                            context.RequestAborted
                        );
                        if (user is null)
                        {
                            return;
                        }

                        context.User = user;
                        await next(context);
                    }
                )
        );
        return app;
    }

    public static IEndpointRouteBuilder MapNashaMcp(
        this IEndpointRouteBuilder endpoints
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        foreach (
            string path in new[]
            {
                MetadataPath,
                McpHttpHandler.WellKnownPath,
                McpHttpHandler.WellKnownResourcePath,
            }
        )
        {
            endpoints
                .MapGet(path, (HttpContext context, McpHttpHandler handler) =>
                    TypedResults.Ok(handler.ResourceMetadata(context.Request))
                )
                .ExcludeFromDescription();
        }

        endpoints.MapMcp(Path).ExcludeFromDescription();
        return endpoints;
    }
}
