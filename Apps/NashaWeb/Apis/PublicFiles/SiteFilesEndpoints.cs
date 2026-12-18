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
 *      Local only: /site-files/{folder}/{file} from .nasha-data/site-files, the
 *      stand-in for the private site container.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;
using NashaApi.Apis;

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
                (string path, LocalPublicFiles local) =>
                {
                    // The folder is the path without its file name; SiteFolderPath
                    // refuses anything that escapes the root.
                    string folder = Path.GetDirectoryName(path)
                        ?.Replace('\\', '/')
                        ?? string.Empty;
                    string file = Path.GetFileName(path);
                    string? directory = local.SiteFolderPath(folder);
                    string? physical = directory is null
                        ? null
                        : Path.Combine(directory, file);
                    if (
                        physical is null
                        || file.Length == 0
                        || !_types.TryGetValue(
                            Path.GetExtension(file),
                            out string? contentType
                        )
                        || !File.Exists(physical)
                    )
                    {
                        return Results.NotFound();
                    }

                    FileInfo info = new(physical);
                    DateTimeOffset lastModified = new(
                        info.LastWriteTimeUtc,
                        TimeSpan.Zero
                    );
                    EntityTagHeaderValue etag = new(
                        $"\"{info.Length:x}-{lastModified.ToUnixTimeSeconds():x}\""
                    );
                    return Results.File(
                        physical,
                        contentType,
                        lastModified: lastModified,
                        entityTag: etag,
                        enableRangeProcessing: true
                    );
                }
            )
            .ExcludeFromDescription();
        return endpoints;
    }
}
