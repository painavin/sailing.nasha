/*
 * Module Name
 *
 *      HealthApi.cs
 *
 * Abstract
 *
 *      GET /api/health, written once for both NashaWeb and NashaFn.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaApi.Apis;

// Serialised with web (camelCase) JSON by both hosts:
// {"status","service","version","environment"}.
public sealed record HealthResponse(
    string Status,
    string Service,
    string Version,
    string Environment
);

public sealed class HealthApi(
    ServiceIdentity identity,
    IOptions<NashaOptions> options
)
{
    public const string Route = "health";

    public const string StatusOk = "ok";

    public HealthResponse Get() =>
        new(
            StatusOk,
            identity.Name,
            identity.Version,
            options.Value.Environment.ToString()
        );
}
