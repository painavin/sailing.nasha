/*
 * Module Name
 *
 *      ExportExtrasServices.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      Registers the settings part and the people formats.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using Microsoft.Extensions.DependencyInjection;
using NashaLib.Settings;

namespace NashaLib.Export;

internal static class ExportExtrasServices
{
    public static IServiceCollection AddExportExtras(
        this IServiceCollection services
    )
    {
        services.AddTransient<SettingsTransfer>();
        services.AddTransient<IArchiveExporter, SettingsExporter>();
        services.AddTransient<IArchiveImporter, SettingsImporter>();
        services.AddTransient<IArchiveExporter, PeopleExporter>();
        return services;
    }
}
