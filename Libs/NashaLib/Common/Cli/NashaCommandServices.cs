/*
 * Module Name
 *
 *      NashaCommandServices.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 2
 *
 * Abstract
 *
 *      DI registration for NashaApp's verbs, the console and the production
 *      guard.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NashaLib.Export;
using NashaLib.Logbook;
using NashaLib.People;
using NashaLib.People.Sources.Entra;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaLib.Common;

public static class NashaCommandServices
{
    public static IServiceCollection AddNashaCommands(
        this IServiceCollection services
    )
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<INashaConsole, SystemConsole>();
        services.AddOptions<ProductionGuardOptions>();
        // The host registers the TokenCredential (NashaApp:
        // AzureCliCredential), the one the guard and the stores share.
        services.AddSingleton<ProductionGuard>();

        // Each verb's action resolves its verb class by type
        // (NashaCli.SetVerbAction).
        services.AddTransient<VersionCommand>();
        services.AddTransient<CarryOverCostsCommand>();
        services.AddTransient<CleanPendingCommand>();
        services.AddTransient<OrphanScanner>();
        services.AddTransient<CleanOrphansCommand>();
        services.AddTransient<AuditReindexCommand>();
        services.AddTransient<MigrateStatusesCommand>();
        services.AddTransient<ReassignPeopleCommand>();
        services.AddTransient<ReassignPersonCommand>();
        services.AddTransient<VerifyCommand>();
        services.AddTransient<LogbookPeopleCommand>();
        services.AddTransient<SetPersonDisabledCommand>();
        services.AddTransient<ImportGarminCommand>();
        services.AddTransient<LifetimeStatsProcessor>();
        services.AddTransient<StatsCommand>();
        services.AddSingleton<IPositionZones>(GeoPositionZones.Instance);
        services.AddSingleton<ILegStaySplitter, LegStaySplitter>();
        services.AddTransient<PassageLogProcessor>();
        services.AddTransient<ProcessCommand>();
        services.AddTransient<SettingsCommand>();
        services.AddTransient<SettingsDocsCommand>();
        services.AddNashaExport();

        // The users verbs: the seams are replaced by fakes in tests.
        services.AddOptions<EntraOptions>();
        services.TryAddSingleton<IPause, TimeProviderPause>();
        services.TryAddSingleton<IGuidSource, GuidSource>();
        services.TryAddSingleton<IEntraConnector, EntraConnector>();
        services.AddTransient<UsersSession>();
        services.TryAddTransient<IImportAccounts, EntraImportAccounts>();
        services.AddTransient<UsersStatusCommand>();
        services.AddTransient<UsersListCommand>();
        services.AddTransient<UsersRolesCommand>();
        services.AddTransient<UsersOpenWindowCommand>();
        services.AddTransient<UsersCloseWindowCommand>();
        services.AddTransient<UsersAssignCommand>();
        services.AddTransient<UsersUnassignCommand>();
        services.AddTransient<UsersSetRoleCommand>();
        services.AddTransient<UsersDisableCommand>();
        services.AddTransient<UsersCreateCommand>();

        return services;
    }
}
