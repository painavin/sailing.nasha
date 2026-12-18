/*
 * Module Name
 *
 *      BasemapFiles.cs
 *
 * Abstract
 *
 *      Maps a /basemap request onto a file under the configured folder. Only
 *      names matching an allow pattern resolve, so a traversal or a directory
 *      listing is impossible by construction. Public map data only: no Nasha
 *      positions live here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Mapping.GeoNames;

namespace NashaLib.Mapping.Basemap;

public sealed record BasemapFile(string PhysicalPath, string ContentType);

public sealed partial class BasemapFiles(
    IOptions<BasemapOptions> options,
    IOptions<PlacesOptions> places
)
{
    public const string Prefix = "/basemap";

    public const string DocPath =
        "docs/architecture/mapping/basemap-and-places.md";

    // A font stack is font names joined by commas: letters, digits, space,
    // hyphen; never a separator or a dot.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 ,_\-]{0,119}$")]
    private static partial Regex FontStackPattern();

    [GeneratedRegex(@"^[0-9]{1,5}-[0-9]{1,5}\.pbf$")]
    private static partial Regex GlyphRangePattern();

    [GeneratedRegex(@"^[a-z][a-z0-9_\-]{0,39}(@2x)?\.(?<ext>json|png)$")]
    private static partial Regex SpritePattern();

    public Result<BasemapFile> Tiles()
    {
        BasemapOptions value = options.Value;
        return Existing(
            Path.Combine(value.ResolvedDirectory, value.File),
            "application/octet-stream"
        );
    }

    // The GeoNames file the country lookup reads, served so the Owner's
    // analyzer map can draw its places.
    public Result<BasemapFile> GeoNames()
    {
        string path = places.Value.ResolvedFile;
        return System.IO.File.Exists(path)
            ? new BasemapFile(path, "application/octet-stream")
            : Error.NotFound(
                $"GeoNames file not found. Looked in {path}. See docs/architecture/mapping/basemap-and-places.md."
            );
    }

    // The Seamap seamark tiles for the Owner's analyzer map (Local only).
    public Result<BasemapFile> Seamap()
    {
        string path = options.Value.ResolvedLocalSeamapFile;
        return System.IO.File.Exists(path)
            ? new BasemapFile(path, "application/octet-stream")
            : Error.NotFound(
                $"Seamap file not found. Looked in {path}. See {DocPath}."
            );
    }

    public Result<BasemapFile> Glyphs(string? fontStack, string? file)
    {
        if (
            fontStack is null
            || file is null
            || !FontStackPattern().IsMatch(fontStack)
            || !GlyphRangePattern().IsMatch(file)
        )
        {
            return Error.NotFound("Not a basemap glyph file.");
        }

        return Existing(
            Path.Combine(
                options.Value.ResolvedDirectory,
                "fonts",
                fontStack,
                file
            ),
            "application/x-protobuf"
        );
    }

    public Result<BasemapFile> Sprite(string? name)
    {
        Match match = SpritePattern().Match(name ?? "");
        if (!match.Success)
        {
            return Error.NotFound("Not a basemap sprite file.");
        }

        string contentType =
            match.Groups["ext"].Value == "json"
                ? "application/json"
                : "image/png";
        return Existing(
            Path.Combine(options.Value.ResolvedDirectory, "sprites", name!),
            contentType
        );
    }

    private Result<BasemapFile> Existing(string path, string contentType)
    {
        string root =
            options.Value.ResolvedDirectory.TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(path).StartsWith(root, StringComparison.Ordinal))
        {
            return Error.NotFound("Not a basemap file.");
        }

        return System.IO.File.Exists(path)
            ? new BasemapFile(path, contentType)
            : Error.NotFound(
                $"Basemap file not found. Looked in {path}. See {DocPath} for how to create it."
            );
    }
}
