/*
 * Module Name
 *
 *      LocalSplitterEndpoints.cs
 *
 * Abstract
 *
 *      Local development only: the splitter analyzer's routes under
 *      /local/splitter. Registered only when the host runs in Development on
 *      Local data, and every request must come from the loopback address with a
 *      loopback Host header, otherwise
 *      404. No sign-in, nothing public, nothing written, nothing logged. Never
 *           referenced by NashaFn or NashaApi.
 *      docs/guides/splitter-analyzer.md.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Tracking;

namespace NashaWeb.Local;

public static class LocalSplitterEndpoints
{
    public const string Prefix = "/local/splitter";

    private static readonly string _pageFolder = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "Local", "page")
    );

    private static readonly FileExtensionContentTypeProvider _contentTypes =
        new();

    // The routes exist only on a developer's machine: Development, and the
    // Local data environment.
    public static bool IsEnabled(IHostEnvironment environment, bool isLocalData)
    {
        ArgumentNullException.ThrowIfNull(environment);

        return environment.IsDevelopment() && isLocalData;
    }

    public static IServiceCollection AddLocalSplitter(
        this IServiceCollection services
    )
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddMemoryCache();
        services.AddSingleton<SplitterWindows>();
        services.AddSingleton<SplitterReplay>();
        return services;
    }

    // Loopback only: the peer address, and a Host header naming this machine (a
    // page on another site cannot reach it by a rebound name).
    public static bool IsLoopbackRequest(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPAddress? peer = context.Connection.RemoteIpAddress;
        if (
            peer is null
            || !IPAddress.IsLoopback(
                peer.IsIPv4MappedToIPv6 ? peer.MapToIPv4() : peer
            )
        )
        {
            return false;
        }

        string host = context.Request.Host.Host;
        return string.Equals(
                host,
                "localhost",
                StringComparison.OrdinalIgnoreCase
            )
            || (
                IPAddress.TryParse(host, out IPAddress? address)
                && IPAddress.IsLoopback(address)
            );
    }

    public static IEndpointRouteBuilder MapLocalSplitter(
        this IEndpointRouteBuilder endpoints
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints.MapGroup(Prefix);
        group.AddEndpointFilter(
            async (invocation, next) =>
            {
                HttpContext context = invocation.HttpContext;
                if (!IsLoopbackRequest(context))
                {
                    return Results.NotFound();
                }

                context.Response.Headers.CacheControl = "no-store";
                return await next(invocation);
            }
        );

        group.MapGet("/api/overview", OverviewAsync);
        group.MapGet("/api/window", WindowAsync);
        group.MapGet("/api/prefix", PrefixAsync);
        group.MapGet("/api/prefixes", PrefixesAsync);
        group.MapGet("/", () => PageFile("index.html"));
        group.MapGet("/{**path}", (string path) => PageFile(path));
        return endpoints;
    }

    private static async Task<IResult> OverviewAsync(
        HttpContext context,
        SplitterWindows windows,
        SplitterReplay replay,
        CancellationToken cancellationToken
    )
    {
        Result<WindowSpec> spec = WindowSpec.Parse(
            context.Request.Query,
            windowRequired: false
        );
        if (spec.IsFailure)
        {
            return Problem(spec.Error);
        }

        Result<GpsFixSummary> summary = await windows.SummaryAsync(
            spec.Value.VesselId,
            cancellationToken
        );
        Result<System.Collections.Generic.IReadOnlyList<StoredSegment>> stored =
            await windows.ListStoredAsync(
                spec.Value.VesselId,
                cancellationToken
            );
        if (summary.IsFailure || stored.IsFailure)
        {
            return Problem(summary.IsFailure ? summary.Error : stored.Error!);
        }

        Result<SegmentOptions> options = spec.Value.Overrides.ApplyTo(
            replay.BaseRules.Segments
        );
        if (options.IsFailure)
        {
            return Problem(options.Error);
        }

        return TypedResults.Ok(
            new OverviewDto(
                spec.Value.VesselId,
                summary.Value.Count,
                summary.Value.First,
                summary.Value.Last,
                SplitterReplay.ThresholdsOf(
                    options.Value,
                    spec.Value.Overrides
                ),
                stored
                    .Value.Select(segment => new StoredSegmentDto(
                        segment.Id,
                        segment.Kind,
                        segment.Start,
                        segment.End,
                        segment.GpsFixes,
                        segment.Open
                    ))
                    .ToList()
            )
        );
    }

    private static async Task<IResult> WindowAsync(
        HttpContext context,
        SplitterReplay replay,
        CancellationToken cancellationToken
    )
    {
        Result<WindowSpec> spec = WindowSpec.Parse(context.Request.Query);
        if (spec.IsFailure)
        {
            return Problem(spec.Error);
        }

        Result<WindowAnswerDto> answer = await replay.WindowAsync(
            spec.Value,
            cancellationToken
        );
        return answer.IsFailure
            ? Problem(answer.Error)
            : TypedResults.Ok(answer.Value);
    }

    private static async Task<IResult> PrefixAsync(
        HttpContext context,
        SplitterReplay replay,
        CancellationToken cancellationToken
    )
    {
        Result<WindowSpec> spec = WindowSpec.Parse(context.Request.Query);
        if (spec.IsFailure)
        {
            return Problem(spec.Error);
        }

        if (
            !int.TryParse(
                context.Request.Query["k"],
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out int k
            )
        )
        {
            return Problem(
                Error.Validation(
                    "k",
                    "k is the number of accepted GPS fixes, a whole number."
                )
            );
        }

        Result<PrefixAnswerDto> answer = await replay.PrefixAsync(
            spec.Value,
            k,
            cancellationToken
        );
        return answer.IsFailure
            ? Problem(answer.Error)
            : TypedResults.Ok(answer.Value);
    }

    private static async Task<IResult> PrefixesAsync(
        HttpContext context,
        SplitterReplay replay,
        CancellationToken cancellationToken
    )
    {
        Result<WindowSpec> spec = WindowSpec.Parse(context.Request.Query);
        if (spec.IsFailure)
        {
            return Problem(spec.Error);
        }

        IQueryCollection query = context.Request.Query;
        bool parsed =
            int.TryParse(
                query["fromK"],
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out int fromK
            )
            & int.TryParse(
                query["toK"],
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out int toK
            )
            & int.TryParse(
                query["step"],
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out int step
            );
        if (!parsed)
        {
            return Problem(
                Error.Validation("k", "fromK, toK and step are whole numbers.")
            );
        }

        Result<PrefixesAnswerDto> answer = await replay.PrefixesAsync(
            spec.Value,
            fromK,
            toK,
            step,
            cancellationToken
        );
        return answer.IsFailure
            ? Problem(answer.Error)
            : TypedResults.Ok(answer.Value);
    }

    // A file of the page, from the folder next to the app; the file provider
    // refuses anything outside it.
    private static IResult PageFile(string relative)
    {
        // The page is built by `pnpm build` in Apps/NashaWeb/Local/ui; before
        // that there is no folder.
        if (!Directory.Exists(_pageFolder))
        {
            return Results.Text(
                "The page is not built. Run `pnpm install` and `pnpm build` in Apps/NashaWeb/Local/ui, then restart NashaWeb.",
                statusCode: StatusCodes.Status404NotFound
            );
        }

        using PhysicalFileProvider provider = new(_pageFolder);
        IFileInfo file = provider.GetFileInfo(relative);
        if (!file.Exists || file.IsDirectory)
        {
            return Results.NotFound();
        }

        _ = _contentTypes.TryGetContentType(file.Name, out string? contentType);
        return Results.File(
            file.CreateReadStream(),
            contentType ?? "application/octet-stream"
        );
    }

    // The same error-to-problem mapping the /api routes use.
    private static IResult Problem(Error error) =>
        TypedResults.Problem(
            ApiProblems.ToProblemDetails(error, signedIn: true)
        );
}
