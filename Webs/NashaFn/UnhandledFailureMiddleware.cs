/*
 * Module Name
 *
 *      UnhandledFailureMiddleware.cs
 *
 * Abstract
 *
 *      Wraps every HTTP function so an unhandled exception becomes
 *      UnhandledFailure's fixed 500, never the host's own error page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading.Tasks;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Logging;
using NashaApi.Helpers;

namespace NashaFn;

public sealed class UnhandledFailureMiddleware(
    ILogger<UnhandledFailureMiddleware> logger
) : IFunctionsWorkerMiddleware
{
    public async Task Invoke(
        FunctionContext context,
        FunctionExecutionDelegate next
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        try
        {
            await next(context);
        }
        catch (Exception exception) when (context.GetHttpContext() is not null)
        {
            // Rethrown if there is no HTTP request (timers, orchestrations):
            // those fail loudly through the host.
            await UnhandledFailure.WriteAsync(
                context.GetHttpContext()!,
                exception,
                logger
            );
        }
    }
}
