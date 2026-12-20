/*
 * Module Name
 *
 *      LogbookHttp.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/logbook/logbook.md section 3
 *
 * Abstract
 *
 *      What the logbook triggers share: reading the body and If-Match, and
 *      turning a Result into the same HTTP answer NashaWeb gives, with RFC 9457
 *      problem details from ApiProblems.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaFn.Apis.Http;

internal static class LogbookHttp
{
    private const string ProblemContentType = "application/problem+json";

    private const int ReadChunkBytes = 8 * 1024;

    public static IActionResult ToHttp<T>(
        Result<T> result,
        NashaPrincipal principal
    ) =>
        result.IsSuccess
            ? new OkObjectResult(result.Value)
            : Problem(result.Error, principal);

    public static IActionResult ToHttp(
        Result result,
        NashaPrincipal principal
    ) =>
        result.IsSuccess
            ? new NoContentResult()
            : Problem(result.Error, principal);

    public static IActionResult Problem(Error error, NashaPrincipal principal)
    {
        ProblemDetails problem = ApiProblems.ToProblemDetails(
            error,
            principal.IsAuthenticated
        );
        return ProblemResult(problem);
    }

    // Triggers call this only after LogbookApi.CheckAccess, so an unauthorised
    // caller's body is never read.
    public static async Task<BodyRead<T>> ReadBodyAsync<T>(
        HttpRequest request,
        NashaPrincipal principal,
        CancellationToken cancellationToken,
        int maxBytes = LogbookApi.MaxRequestBytes
    )
        where T : class
    {
        if (!request.HasJsonContentType())
        {
            return new BodyRead<T>(
                null,
                Problem(
                    Error.Validation("The request needs a JSON body."),
                    principal
                )
            );
        }

        byte[]? bytes = await ReadBoundedAsync(
            request.Body,
            maxBytes,
            cancellationToken
        );
        if (bytes is null)
        {
            return new BodyRead<T>(
                null,
                ProblemResult(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status413PayloadTooLarge,
                        Title = ReasonPhrases.GetReasonPhrase(
                            StatusCodes.Status413PayloadTooLarge
                        ),
                        Detail =
                            $"The request body can be at most {maxBytes} bytes.",
                    }
                )
            );
        }

        try
        {
            T? body = JsonSerializer.Deserialize<T>(
                bytes,
                SerializerOptions(request)
            );
            return body is null
                ? new BodyRead<T>(
                    null,
                    Problem(
                        Error.Validation("The request needs a JSON body."),
                        principal
                    )
                )
                : new BodyRead<T>(body, null);
        }
        catch (JsonException)
        {
            return new BodyRead<T>(
                null,
                Problem(
                    Error.Validation(
                        "The request body isn't valid for this call."
                    ),
                    principal
                )
            );
        }
    }

    // More than one value can't be the single ETag the caller read; LogbookApi
    // refuses the empty string.
    public static string IfMatch(HttpRequest request)
    {
        StringValues values = request.Headers[LogbookRoutes.IfMatchHeader];
        return values.Count == 1 ? values[0] ?? string.Empty : string.Empty;
    }

    // Null when the request may go on. Call it first, before the role check.
    public static IActionResult? RefuseCrossSite(
        CrossSiteCheck check,
        HttpRequest request
    ) =>
        check.Check(request).IsFailure
            ? ProblemResult(CrossSiteCheck.Problem())
            : null;

    private static ObjectResult ProblemResult(ProblemDetails problem) =>
        new(problem)
        {
            StatusCode = problem.Status,
            ContentTypes = { ProblemContentType },
        };

    // Null when the body is longer than maxBytes; stops reading as soon as it
    // is.
    private static async Task<byte[]?> ReadBoundedAsync(
        Stream body,
        int maxBytes,
        CancellationToken cancellationToken
    )
    {
        using MemoryStream buffer = new();
        byte[] chunk = new byte[ReadChunkBytes];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    // The same options ReadFromJsonAsync would use: the host's JsonOptions,
    // else ASP.NET Core's web defaults.
    private static JsonSerializerOptions SerializerOptions(
        HttpRequest request
    ) =>
        request
            .HttpContext.RequestServices?.GetService<
                IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>
            >()
            ?.Value.SerializerOptions
        ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
}

// Exactly one of Body and Refusal is set.
internal sealed record BodyRead<T>(T? Body, IActionResult? Refusal)
    where T : class;
