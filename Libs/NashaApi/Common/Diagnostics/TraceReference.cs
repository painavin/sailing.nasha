/*
 * Module Name
 *
 *      TraceReference.cs
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      The request's trace id as a response header, so a person can quote it
 *      and we can find the call in Application Insights
 *      (AppRequests.OperationId, observability section 1). The id carries no
 *      user data.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace NashaApi.Helpers;

public static class TraceReference
{
    public const string HeaderName = "X-Trace-Id";

    // The W3C trace id is the host's operation id; the ASP.NET identifier is
    // the fallback outside a traced request.
    public static string Of(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
    }

    // Set as the response starts, so it is on every answer, including the fixed
    // 500.
    public static void Expose(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = Of(context);
            return Task.CompletedTask;
        });
    }
}
