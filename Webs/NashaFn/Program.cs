/*
 * Module Name
 *
 *      Program.cs
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 3
 *
 * Abstract
 *
 *      Azure Functions isolated worker with ASP.NET Core integration. Triggers
 *      stay thin.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NashaApi;
using NashaApi.Mcp;
using NashaLib.Common;

namespace NashaFn;

internal static class Program
{
    private static void Main(string[] args)
    {
        FunctionsApplicationBuilder builder =
            FunctionsApplication.CreateBuilder(args);
        builder.ConfigureFunctionsWebApplication();
        builder.UseMiddleware<ApiTimingMiddleware>();
        builder.UseMiddleware<UnhandledFailureMiddleware>();

        // Worker-side Application Insights sends Cosmos and Blob dependencies
        // (host.json's sampling doesn't reach it).
        AppContext.SetSwitch("Azure.Experimental.EnableActivitySource", true);
        builder.Services.AddApplicationInsightsTelemetryWorkerService(options =>
            options.EnableAdaptiveSampling = false
        );
        builder.Services.ConfigureFunctionsApplicationInsights();
        // Pushover's receipt call carries the application token in its query;
        // no dependency leaves with one (open item 40).
        builder.Services.AddApplicationInsightsTelemetryProcessor<QueryRedactingTelemetryProcessor>();
        // The SDK adds a default Warning-and-above filter that would hide our
        // Information lines (HostStart, ApiColdStart).
        builder.Services.Configure<LoggerFilterOptions>(options =>
        {
            LoggerFilterRule? defaultRule = options.Rules.FirstOrDefault(rule =>
                rule.ProviderName
                == "Microsoft.Extensions.Logging.ApplicationInsights.ApplicationInsightsLoggerProvider"
            );
            if (defaultRule is not null)
            {
                options.Rules.Remove(defaultRule);
            }
        });

        builder.Services.AddNashaApi(
            builder.Configuration,
            ServiceIdentity.FromAssembly(typeof(Program).Assembly)
        );

        builder.Services.AddNashaMcp(builder.Configuration);

        builder.Build().Run();
    }
}
