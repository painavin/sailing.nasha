/*
 * Module Name
 *
 *      NashaCommandServices.cs
 *
 * Abstract
 *
 *      DI registration for NashaApp's verbs, the console and the production guard.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;

using Azure.Identity;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using NashaLib.Logbook;
using NashaLib.People;
using NashaLib.People.Sources.AzureEmail;
using NashaLib.People.Sources.Entra;
using NashaLib.Settings;
using NashaLib.Tracking;


namespace NashaLib.Common;

public static class NashaCommandServices
{
    public static IServiceCollection AddNashaCommands(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<INashaConsole, SystemConsole>();
        services.AddOptions<ProductionGuardOptions>();
        // The host registers the TokenCredential (NashaApp: AzureCliCredential), the one the guard and the stores share.
        services.AddSingleton<ProductionGuard>();

        // Each verb's action resolves its verb class by type (NashaCli.SetVerbAction).
        services.AddTransient<VersionCommand>();
        services.AddTransient<ImportProjectsCommand>();
        services.AddTransient<CarryOverCostsCommand>();
        services.AddTransient<CleanPendingCommand>();
        services.AddTransient<OrphanScanner>();
        services.AddTransient<CleanOrphansCommand>();
        services.AddTransient<MigrateDatesCommand>();
        services.AddTransient<MigrateStatusesCommand>();
        services.AddTransient<ReassignPersonCommand>();
        services.AddTransient<VerifyCommand>();
        services.AddTransient<LogbookPeopleCommand>();
        services.AddTransient<RetirePersonCommand>();
        services.AddTransient<ImportGarminCommand>();
        services.AddTransient<LifetimeStatsProcessor>();
        services.AddTransient<StatsCommand>();
        services.AddSingleton<SegmentSetFingerprint>();
        services.AddTransient<PublicPassagesProcessor>();
        services.AddTransient<PublicCommand>();
        services.AddSingleton<ILegStaySplitter, LegStaySplitter>();
        services.AddTransient<PassageLogProcessor>();
        services.AddTransient<ProcessCommand>();
        services.AddTransient<SettingsCommand>();
        services.AddTransient<SettingsDocsCommand>();
        services.AddTransient<SettingsTransfer>();
        services.AddTransient<SettingsExportCommand>();
        services.AddTransient<SettingsImportCommand>();

        // The users verbs (decision #55): the seams are replaced by fakes in tests.
        services.AddOptions<EntraOptions>();
        services.TryAddSingleton<IPause, TimeProviderPause>();
        services.TryAddSingleton<IGuidSource, GuidSource>();
        services.TryAddSingleton<IEntraConnector, EntraConnector>();
        services.TryAddSingleton<IInviteMailer>(provider => new AcsInviteMailer(
            provider.GetRequiredService<IOptions<EntraOptions>>(),
            new ProfileCredential(null, new AzureCliCredential())));
        services.AddTransient<UsersSession>();
        services.AddTransient<UsersStatusCommand>();
        services.AddTransient<UsersListCommand>();
        services.AddTransient<UsersRolesCommand>();
        services.AddTransient<UsersOpenWindowCommand>();
        services.AddTransient<UsersCloseWindowCommand>();
        services.AddTransient<UsersInviteCommand>();
        services.AddTransient<UsersFinishCommand>();
        services.AddTransient<UsersAssignCommand>();
        services.AddTransient<UsersUnassignCommand>();
        services.AddTransient<UsersSetRoleCommand>();
        services.AddTransient<UsersRemoveCommand>();
        services.AddTransient<UsersCreateCommand>();


        return services;
    }
}
