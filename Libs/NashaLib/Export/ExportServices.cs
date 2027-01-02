/*
 * Module Name
 *
 *      ExportServices.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      DI registration of the export and import: one call per stream, each in its own file.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.Extensions.DependencyInjection;

namespace NashaLib.Export;

public static class ExportServices
{
    // Called from AddNashaCommands. The three calls are in three files owned
    // by three streams, so they merge without conflict.
    public static IServiceCollection AddNashaExport(
        this IServiceCollection services
    )
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IArchiveFiles, ArchiveFileStore>();
        services.AddSingleton<ArchiveVerifier>();

        return services.AddExportCore().AddImportCore().AddExportExtras();
    }
}
