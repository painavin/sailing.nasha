/*
 * Module Name
 *
 *      ApiProblems.cs
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      Expected failures as RFC 9457 problem details, the same in NashaWeb and
 *      NashaFn, so the site handles one error shape.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using NashaLib.Common;

namespace NashaApi.Helpers;

public static class ApiProblems
{
    // Forbidden for someone not signed in is 401, so the site knows to send
    // them to sign in.
    public static int StatusCodeFor(Error error, bool signedIn)
    {
        ArgumentNullException.ThrowIfNull(error);

        return error.Kind switch
        {
            ErrorKind.Validation => StatusCodes.Status400BadRequest,
            ErrorKind.NotFound => StatusCodes.Status404NotFound,
            ErrorKind.Forbidden => signedIn
                ? StatusCodes.Status403Forbidden
                : StatusCodes.Status401Unauthorized,
            ErrorKind.Conflict => StatusCodes.Status412PreconditionFailed,
            ErrorKind.BoatOffline => StatusCodes.Status503ServiceUnavailable,
            ErrorKind.RateLimited => StatusCodes.Status429TooManyRequests,
            ErrorKind.Busy => StatusCodes.Status409Conflict,
            _ => throw new ArgumentOutOfRangeException(
                nameof(error),
                error.Kind,
                "Unknown error kind."
            ),
        };
    }

    // A 400 is always ASP.NET Core's HttpValidationProblemDetails, so the site
    // reads one "errors" map (empty if no field applies).
    public static ProblemDetails ToProblemDetails(Error error, bool signedIn)
    {
        int status = StatusCodeFor(error, signedIn);
        // The one place both hosts turn a refusal into a response: remember
        // why, for the ApiOutcome log line.
        RequestTimer.Current?.NoteRefusal(error);
        ProblemDetails problem =
            error.Kind == ErrorKind.Validation
                ? new HttpValidationProblemDetails(
                    error.FieldErrors?.ToDictionary(
                        field => field.Key,
                        field => field.Value,
                        StringComparer.Ordinal
                    )
                        ?? new Dictionary<string, string[]>(
                            StringComparer.Ordinal
                        )
                )
                : new ProblemDetails();
        problem.Status = status;
        problem.Title = ReasonPhrases.GetReasonPhrase(status);
        problem.Detail = error.Message;
        if (error.Details is not null)
        {
            problem.Extensions["current"] = error.Details;
        }

        return problem;
    }
}
