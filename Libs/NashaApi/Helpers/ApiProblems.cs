/*
 * Module Name
 *
 *      ApiProblems.cs
 *
 * Abstract
 *
 *      Expected failures as RFC 9457 problem details, the same in NashaWeb and NashaFn, so the site
 *      handles one error shape.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

using NashaLib;

namespace NashaApi.Helpers;

public static class ApiProblems
{
    // Forbidden for someone not signed in is 401, so the site knows to send them to sign in.
    public static int StatusCodeFor(Error error, bool signedIn)
    {
        ArgumentNullException.ThrowIfNull(error);

        return error.Kind switch
        {
            ErrorKind.Validation => StatusCodes.Status400BadRequest,
            ErrorKind.NotFound => StatusCodes.Status404NotFound,
            ErrorKind.Forbidden => signedIn ? StatusCodes.Status403Forbidden : StatusCodes.Status401Unauthorized,
            ErrorKind.Conflict => StatusCodes.Status412PreconditionFailed,
            ErrorKind.BoatOffline => StatusCodes.Status503ServiceUnavailable,
            _ => throw new ArgumentOutOfRangeException(nameof(error), error.Kind, "Unknown error kind."),
        };
    }

    public static ProblemDetails ToProblemDetails(Error error, bool signedIn)
    {
        var status = StatusCodeFor(error, signedIn);
        return new ProblemDetails
        {
            Status = status,
            Title = ReasonPhrases.GetReasonPhrase(status),
            Detail = error.Message,
        };
    }
}
