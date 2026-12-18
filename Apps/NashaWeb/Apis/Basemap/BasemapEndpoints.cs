/*
 * Module Name
 *
 *      BasemapEndpoints.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md
 *
 * Abstract
 *
 *      Local only: /basemap/tiles.pmtiles (with Range), glyph PBFs and sprites
 *      from the folder in Nasha:Basemap. Public map data; in Azure these come
 *      from a private blob container behind short-lived tokens.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Mapping.Basemap;

namespace NashaWeb.Apis;

public static class BasemapEndpoints
{
    // Rarely changes, so the browser keeps it a day and revalidates with ETag
    // after that.
    private const string TilesCacheControl =
        "public, max-age=86400, must-revalidate";

    private const string AssetCacheControl = "public, max-age=86400";

    private static readonly string[] _headAndGet =
    [
        HttpMethods.Get,
        HttpMethods.Head,
    ];

    public static IEndpointRouteBuilder MapBasemap(
        this IEndpointRouteBuilder endpoints
    )
    {
        RouteGroupBuilder group = endpoints.MapGroup(BasemapFiles.Prefix);

        // MapGet alone would not answer HEAD.
        group
            .MapMethods(
                "/tiles.pmtiles",
                _headAndGet,
                (BasemapFiles files, HttpContext http) =>
                    Serve(files.Tiles(), http, TilesCacheControl)
            )
            .ExcludeFromDescription();
        group
            .MapMethods(
                "/" + LocalPublicFiles.GeoNamesFile,
                _headAndGet,
                (BasemapFiles files, HttpContext http) =>
                    Serve(files.GeoNames(), http, TilesCacheControl)
            )
            .ExcludeFromDescription();
        group
            .MapMethods(
                "/" + LocalPublicFiles.SeamapFile,
                _headAndGet,
                (BasemapFiles files, HttpContext http) =>
                    Serve(files.Seamap(), http, TilesCacheControl)
            )
            .ExcludeFromDescription();
        group
            .MapMethods(
                "/fonts/{fontStack}/{file}",
                _headAndGet,
                (
                    string fontStack,
                    string file,
                    BasemapFiles files,
                    HttpContext http
                ) =>
                    Serve(
                        files.Glyphs(fontStack, file),
                        http,
                        AssetCacheControl
                    )
            )
            .ExcludeFromDescription();
        group
            .MapMethods(
                "/sprites/{name}",
                _headAndGet,
                (string name, BasemapFiles files, HttpContext http) =>
                    Serve(files.Sprite(name), http, AssetCacheControl)
            )
            .ExcludeFromDescription();
        return endpoints;
    }

    private static IResult Serve(
        Result<BasemapFile> file,
        HttpContext http,
        string cacheControl
    )
    {
        if (file.IsFailure)
        {
            return TypedResults.Problem(
                ApiProblems.ToProblemDetails(file.Error, signedIn: true)
            );
        }

        FileInfo info = new(file.Value.PhysicalPath);
        DateTimeOffset lastModified = new(info.LastWriteTimeUtc, TimeSpan.Zero);

        // Weak-free validator from size and mtime, the same inputs the static
        // file middleware uses.
        EntityTagHeaderValue etag = new(
            $"\"{info.Length:x}-{lastModified.ToUnixTimeSeconds():x}\""
        );
        http.Response.Headers.CacheControl = cacheControl;
        return Results.File(
            file.Value.PhysicalPath,
            file.Value.ContentType,
            lastModified: lastModified,
            entityTag: etag,
            enableRangeProcessing: true
        );
    }
}
