/*
 * Module Name
 *
 *      SiteFilesEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-files-api.md section 5
 *
 * Abstract
 *
 *      Local only: /site-files/{folder}/{file} from the database's blobs table,
 *      the stand-in for the private site container.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;
using NashaApi.Apis;
using NashaLib.Common;

namespace NashaWeb.Apis;

public static class SiteFilesEndpoints
{
    private static readonly string[] _headAndGet =
    [
        HttpMethods.Get,
        HttpMethods.Head,
    ];

    private static readonly Dictionary<string, string> _types = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp",
        [".pdf"] = "application/pdf",
    };

    public static IEndpointRouteBuilder MapSiteFiles(
        this IEndpointRouteBuilder endpoints
    )
    {
        endpoints
            .MapMethods(
                LocalPublicFiles.SiteBaseUrl + "/{**path}",
                _headAndGet,
                async (
                    string path,
                    [FromServices] ILocalSiteFiles? siteFiles,
                    CancellationToken cancellationToken
                ) =>
                {
                    // The folder is the path without its file name, held to
                    // the same rule as the token route's.
                    string folder = Path.GetDirectoryName(path)
                        ?.Replace('\\', '/')
                        ?? string.Empty;
                    string file = Path.GetFileName(path);
                    if (
                        siteFiles is null
                        || file.Length == 0
                        || !PublicFilesApi.IsValidFolder(folder)
                        || !_types.TryGetValue(
                            Path.GetExtension(file),
                            out string? contentType
                        )
                        || await siteFiles.OpenAsync(
                            folder,
                            file,
                            cancellationToken
                        )
                            is not { } found
                    )
                    {
                        return Results.NotFound();
                    }

                    EntityTagHeaderValue etag = new(
                        $"\"{found.Length:x}-{found.UpdatedAt.ToUnixTimeSeconds():x}\""
                    );
                    return Results.Stream(
                        found.Content,
                        contentType,
                        lastModified: found.UpdatedAt,
                        entityTag: etag,
                        enableRangeProcessing: true
                    );
                }
            )
            .ExcludeFromDescription();
        return endpoints;
    }
}
