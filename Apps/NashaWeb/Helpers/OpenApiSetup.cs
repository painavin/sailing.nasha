/*
 * Module Name
 *
 *      OpenApiSetup.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *
 * Abstract
 *
 *      The OpenAPI document the site's types are generated from: only the
 *      browser-facing /api routes, OpenAPI 3.1, and a stable title so the
 *      committed snapshot doesn't depend on the host's name.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using NashaApi.Apis;

namespace NashaWeb.Helpers;

public static class OpenApiSetup
{
    public const string Title = "SV Nasha API";

    public static IServiceCollection AddNashaOpenApi(
        this IServiceCollection services
    ) =>
        services.AddOpenApi(options =>
        {
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;

            // Not the dev sign-in, and not the roles function: only Static Web
            // Apps calls that, never the site.
            options.ShouldInclude = description =>
                description.RelativePath is { } path
                && path.StartsWith("api/", StringComparison.Ordinal)
                && !path.Equals(
                    "api/" + RolesApi.Route,
                    StringComparison.Ordinal
                );

            options.AddDocumentTransformer(
                (document, context, cancellationToken) =>
                {
                    document.Info = new OpenApiInfo
                    {
                        Title = Title,
                        Version = "v1",
                    };
                    return System.Threading.Tasks.Task.CompletedTask;
                }
            );
        });
}
