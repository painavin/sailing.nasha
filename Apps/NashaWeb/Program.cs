/*
 * Module Name
 *
 *      Program.cs
 *
 * Abstract
 *
 *      Local host: the built site and /api in one process on port 7180. No
 *      timers (tech-stack §2).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaApi;
using NashaApi.Helpers;
using NashaApi.Mcp;
using NashaLib.Common;
using NashaLib.Mapping.Basemap;
using NashaWeb.Apis;
using NashaWeb.Helpers;
using NashaWeb.Local;

namespace NashaWeb;

internal static class Program
{
    internal const string DefaultUrl = "http://localhost:7180";

    internal const int ExitCodeRefused = 1;

    private static async Task<int> Main(string[] args)
    {
        Result<WebApplication> built = TryBuild(args);
        if (built.IsFailure)
        {
            await Console.Error.WriteLineAsync(
                $"NashaWeb refuses to start: {built.Error.Message}"
            );
            return ExitCodeRefused;
        }

        WebApplication app = built.Value;
        app.Logger.LogInformation(
            "NashaWeb environment: {Environment}",
            app.Services.GetRequiredService<
                IOptions<NashaOptions>
            >().Value.Environment
        );
        await app.RunAsync();
        return 0;
    }

    // Split from Main so tests can prove the guard runs before anything is
    // built (design rule 2). configure lets tests swap in a test server before
    // the app is built.
    internal static Result<WebApplication> TryBuild(
        string[] args,
        Action<WebApplicationBuilder>? configure = null
    )
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(
            new WebApplicationOptions
            {
                Args = args,

                // appsettings.json is read from the output folder, so dotnet run
                // works from any directory.
                ContentRootPath = AppContext.BaseDirectory,
            }
        );

        Result<NashaEnvironment> guard = EnvironmentGuard.CheckLocalHost(
            builder.Configuration[NashaOptions.EnvironmentKey]
        );
        if (guard.IsFailure)
        {
            return guard.Error;
        }

        // ASPNETCORE_URLS or --urls win; otherwise 7180 (7080 is held by Claude
        // Code; 7071 is func start).
        if (
            string.IsNullOrWhiteSpace(
                builder.Configuration[WebHostDefaults.ServerUrlsKey]
            )
        )
        {
            builder.WebHost.UseUrls(DefaultUrl);
        }

        // Design rule 2: the development sign-in and its sample users exist
        // only for Local data.
        bool isLocal = guard.Value == NashaEnvironment.Local;

        builder.Services.AddNashaApi(
            builder.Configuration,
            ServiceIdentity.FromAssembly(typeof(Program).Assembly)
        );
        if (isLocal)
        {
            // No queue trigger locally: the worker runs the same handler after
            // the same delay.
            builder.Services.AddHostedService<NashaApi.Apis.LocalProcessWorker>();
        }

        // The connector's tools, the same ones NashaFn serves.
        builder
            .Services.AddNashaMcp(builder.Configuration)
            .WithHttpTransport(options => options.Stateless = true);

        builder.Services.AddNashaOpenApi();
        builder.Services.AddNashaBasemap(builder.Configuration);

        // The splitter analyzer exists only in Development on Local data
        // (docs/guides/splitter-analyzer.md).
        bool splitterAnalyzer = LocalSplitterEndpoints.IsEnabled(
            builder.Environment,
            isLocal
        );
        if (splitterAnalyzer)
        {
            builder.Services.AddLocalSplitter();
        }

        configure?.Invoke(builder);

        WebApplication app = builder.Build();
        NashaOptions options = app
            .Services.GetRequiredService<IOptions<NashaOptions>>()
            .Value;

        // Only Static Web Apps may set the principal, so a header sent by the
        // browser never counts.
        app.Use(
            async (context, next) =>
            {
                context.Request.Headers.Remove(ClientPrincipalHeader.Name);
                await next(context);
            }
        );

        if (isLocal)
        {
            app.UseDevSignIn();
        }

        // After the dev sign-in has set the principal, and before any endpoint
        // binds its request.
        app.UseApiNoStore();
        app.UseLogbookAccess();
        app.UseInventoryAccess();
        app.UseNashaMcp();
        app.UseSite(SiteFiles.ResolveSiteRoot(options.SiteRoot));
        app.MapNashaApis(isLocal);
        app.MapNashaMcp();
        app.MapBasemap();
        app.MapSiteFiles();
        if (splitterAnalyzer)
        {
            app.MapLocalSplitter();
        }

        // /openapi/v1.json, Local only: the committed snapshot in
        // Webs/NashaSite/src/api is what the site builds from.
        if (isLocal)
        {
            app.MapOpenApi();
        }
        return app;
    }
}
