/*
 * Module Name
 *
 *      ApiTimingMiddleware.cs
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 3
 *
 * Abstract
 *
 *      Times every HTTP function: sets the Server-Timing header, logs slow and
 *      cold-start calls. Runs outermost so the time includes the failure
 *      middleware and its fixed 500.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using NashaApi.Helpers;

namespace NashaFn;

// The listener is injected only so it exists (and stays alive) from the first
// call.
public sealed class ApiTimingMiddleware(
    ApiTiming timing,
    DependencyTimingListener dependencies
) : IFunctionsWorkerMiddleware
{
    private readonly DependencyTimingListener _dependencies = dependencies;

    public async Task Invoke(
        FunctionContext context,
        FunctionExecutionDelegate next
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (context.GetHttpContext() is not { } http)
        {
            await next(context);
            return;
        }

        RequestTimer timer = timing.Begin(context.FunctionDefinition.Name);
        using IDisposable current = timer.MakeCurrent();
        TraceReference.Expose(http);

        // Written as the response starts, so it carries the time to the first
        // byte.
        http.Response.OnStarting(() =>
        {
            http.Response.Headers["Server-Timing"] = timer.ToServerTiming();
            return Task.CompletedTask;
        });

        try
        {
            await next(context);
        }
        finally
        {
            timing.Finish(timer, http.Response.StatusCode);
        }
    }
}
