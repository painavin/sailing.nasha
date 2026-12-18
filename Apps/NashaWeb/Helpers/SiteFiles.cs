/*
 * Module Name
 *
 *      SiteFiles.cs
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 8
 *
 * Abstract
 *
 *      Serves the built Astro site (Webs/NashaSite/dist) as real pages, with no
 *      SPA fallback.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace NashaWeb.Helpers;

public static class SiteFiles
{
    public const string DefaultSiteRoot = "../../Webs/NashaSite/dist";

    public static string ResolveSiteRoot(string? configuredSiteRoot)
    {
        string siteRoot = string.IsNullOrWhiteSpace(configuredSiteRoot)
            ? DefaultSiteRoot
            : configuredSiteRoot;
        if (Path.IsPathRooted(siteRoot))
        {
            return Path.GetFullPath(siteRoot);
        }

        string projectDirectory = typeof(SiteFiles)
            .Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute =>
                attribute.Key == "NashaWebProjectDirectory"
            )
            ?.Value
            ?? throw new InvalidOperationException(
                "NashaWeb was built without its project directory metadata."
            );

        return Path.GetFullPath(Path.Combine(projectDirectory, siteRoot));
    }

    public const string LogbookCacheControl = "private, no-cache";

    public static bool IsLogbookPath(PathString path) =>
        path.StartsWithSegments("/logbook", StringComparison.OrdinalIgnoreCase);

    public static void UseSite(this WebApplication app, string siteRoot)
    {
        if (!Directory.Exists(siteRoot))
        {
            app.Logger.LogWarning(
                "Site not built: {SiteRoot} does not exist",
                siteRoot
            );
            app.MapGet("/", () =>
                TypedResults.Text(
                    $"The site hasn't been built. Run `pnpm build` in Webs/NashaSite, then restart NashaWeb.\nLooked in: {siteRoot}\n"
                )
            );
            return;
        }

        PhysicalFileProvider fileProvider = new(siteRoot);
        app.UseDefaultFiles(
            new DefaultFilesOptions { FileProvider = fileProvider }
        );
        app.UseStaticFiles(
            new StaticFileOptions
            {
                FileProvider = fileProvider,

                // Local editing host: always revalidate so a rebuild shows up on
                // refresh. The logbook shell gets the same header as
                // staticwebapp.config.json, so local matches what the browser sees
                // online.
                OnPrepareResponse = context =>
                    context.Context.Response.Headers.CacheControl =
                        IsLogbookPath(context.Context.Request.Path)
                            ? LogbookCacheControl
                            : "no-cache",
            }
        );
        app.Logger.LogInformation("Serving site from {SiteRoot}", siteRoot);
    }
}
