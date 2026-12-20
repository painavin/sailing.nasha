/*
 * Module Name
 *
 *      PublicFilesContracts.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-files.md section 3
 *      docs/architecture/site/public-files.md section 4
 *
 * Abstract
 *
 *      The public files route, its answer and the profile a container may
 *      register. NashaWeb publishes the route as OpenAPI, and the site's
 *      TypeScript types are generated from that document (never hand-written).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaApi.Apis;

public static class PublicFilesRoutes
{
    // GET, anonymous, answer no-store. Query: container (required, one of the
    // allowlist), folder (optional).
    public const string Token = "public-files/token";

    public const string ContainerParameter = "container";

    public const string FolderParameter = "folder";

    // The containers of the first allowlist; the list itself is in
    // PublicFilesOptions.
    public const string BasemapContainer = "basemap";

    public const string SiteContainer = "site";

    // A folder is at most this long and made of a-z, 0-9, hyphen and slash,
    // never "..".
    public const int MaxFolderLength = 64;
}

// The names of the choices a profile may answer (the basemap's Owner-chosen
// dated files).
public static class PublicFilesSelections
{
    public const string Tiles = "tiles";

    public const string GeoNames = "geoNames";

    public const string Seamap = "seamap";
}

// BaseUrl has no trailing slash. Token is empty in Local. Files are the names
// under the folder asked for, relative to it ([] with no folder). Selected is
// the container profile's named choices ({} when it has none).
public sealed record PublicFilesTokenResponse(
    string BaseUrl,
    string Token,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<string> Files,
    IReadOnlyDictionary<string, string> Selected
);

// What the shared service offers a profile: the blob names under a prefix,
// cached for the listing cache time.
public interface IPublicContainerListing
{
    Task<IReadOnlyList<string>> ListAsync(
        string prefix,
        CancellationToken cancellationToken
    );

    // The same, but lists again when the cached listing is older than a few
    // seconds: for a file the cache does not show (just uploaded).
    Task<IReadOnlyList<string>> ListAgainAsync(
        string prefix,
        CancellationToken cancellationToken
    );
}

// One per container that has choices; a container with none needs no profile. A
// failure answers 404 (for the basemap: no chosen tiles file).
public interface IPublicContainerProfile
{
    string ContainerName { get; }

    Task<Result<IReadOnlyDictionary<string, string>>> SelectAsync(
        IPublicContainerListing listing,
        DateTimeOffset now,
        CancellationToken cancellationToken
    );
}
