/*
 * Module Name
 *
 *      UnhandledFailure.cs
 *
 * Abstract
 *
 *      The one answer to an exception nobody handled: the full exception goes
 *      to the log (an error, so it alarms), and the client gets a fixed 500
 *      with a trace id and nothing else, never a message or stack.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace NashaApi.Helpers;

public static class UnhandledFailure
{
    public const string Detail =
        "Something went wrong on our side. Quote the trace id if you report it.";

    public static async Task WriteAsync(
        HttpContext context,
        Exception exception,
        ILogger logger
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(logger);

        // The caller hung up (or the host timed out): not a server fault, and
        // nobody is left to answer.
        if (
            exception is OperationCanceledException
            && context.RequestAborted.IsCancellationRequested
        )
        {
            logger.LogWarning(
                "Request {Path} was cancelled before it finished.",
                context.Request.Path
            );
            context.Response.StatusCode = 499;
            return;
        }

        string traceId = TraceReference.Of(context);
        logger.LogError(
            exception,
            "Unhandled failure on {Method} {Path} (trace {TraceId}).",
            context.Request.Method,
            context.Request.Path,
            traceId
        );
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.Clear();
        PerUserResponse.MarkNoStore(context.Response);
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/problem+json";
        ProblemDetails problem = new()
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "Internal Server Error",
            Detail = Detail,
        };
        problem.Extensions["traceId"] = traceId;
        await context.Response.WriteAsJsonAsync(
            problem,
            context.RequestAborted
        );
    }
}
