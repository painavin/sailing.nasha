/*
 * Module Name
 *
 *      ImportCoreServices.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      Stream B: registers the documents and files importers, the classifier and the import verb.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Azure.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaLib.Common;

namespace NashaLib.Export;

internal static class ImportCoreServices
{
    public static IServiceCollection AddImportCore(
        this IServiceCollection services
    )
    {
        foreach (string container in ImportTargetFactory.Containers)
        {
            services.AddSingleton(provider =>
                ImportTargetFactory.Create(provider, container)
            );
        }

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IArchiveImporter, DocumentsImporter>()
        );
        // The blob store is resolved on first use, so a settings-only import
        // reaches no storage account.
        services.AddSingleton<IBlobPermissionReader>(provider =>
            provider
                .GetRequiredService<IOptions<NashaOptions>>()
                .Value.Environment == NashaEnvironment.Local
                ? new NoBlobPermissionReader()
                : new AzureBlobPermissionReader(
                    provider.GetRequiredService<TokenCredential>(),
                    provider.GetRequiredService<IOptions<StorageOptions>>()
                )
        );
        services.AddSingleton<IArchiveImporter>(provider => new FilesImporter(
            new LazyExportBlobs(provider),
            provider.GetRequiredService<IBlobPermissionReader>()
        ));
        services.AddSingleton<IArchiveImporter>(
            provider => new AuditPartImporter(
                new Lazy<IAuditImportTarget>(() =>
                    provider.GetRequiredService<IAuditImportTarget>()
                ),
                provider.GetRequiredService<RequestUnitPacer>(),
                provider.GetRequiredService<IBlobPermissionReader>(),
                provider.GetService<ILogger<AuditPartImporter>>()
            )
        );
        services.AddTransient<ArchiveImportRunner>();
        services.AddTransient<ImportCommand>();
        services.AddTransient<PeopleMapCommand>();
        return services;
    }
}
