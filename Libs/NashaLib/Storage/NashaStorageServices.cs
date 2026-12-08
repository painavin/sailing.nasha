/*
 * Module Name
 *
 *      NashaStorageServices.cs
 *
 * Abstract
 *
 *      Which stores each environment gets: Local is in memory (design rule 2: never production data),
 *      Test and Prod use Cosmos and the write-once audit container (stream B of decision #37).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using NashaLib.Domain.Logbook;

namespace NashaLib.Storage;

public static class NashaStorageServices
{
    // TryAdd, so a host or stream B's Cosmos registration added first wins over these.
    public static IServiceCollection AddNashaStorage(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var isLocal = Enum.TryParse<NashaEnvironment>(configuration[NashaOptions.EnvironmentKey], ignoreCase: false, out var environment)
            && Enum.IsDefined(environment)
            && environment == NashaEnvironment.Local;

        if (isLocal)
        {
            services.TryAddSingleton<ILogbookStore, InMemoryLogbookStore>();
            services.TryAddSingleton<InMemoryAuditLog>();
            services.TryAddSingleton<IAuditLog>(provider => provider.GetRequiredService<InMemoryAuditLog>());
        }
        else
        {
            // Not a silent fallback: until stream B, every logbook call outside Local throws and shows as a 500.
            services.TryAddSingleton<ILogbookStore, UnavailableLogbookStore>();
            services.TryAddSingleton<IAuditLog, UnavailableAuditLog>();
        }

        return services;
    }
}

internal sealed class UnavailableLogbookStore : ILogbookStore
{
    private static InvalidOperationException NotBuilt() =>
        new("The Cosmos logbook store isn't built yet (decision #37, stream B); only Local has a logbook store.");

    public Task<IReadOnlyList<Versioned<Project>>> ListProjectsAsync(string vesselId, CancellationToken cancellationToken) =>
        throw NotBuilt();

    public Task<Result<Versioned<Project>>> GetProjectAsync(string vesselId, string projectId, CancellationToken cancellationToken) =>
        throw NotBuilt();

    public Task<Result<Versioned<Project>>> CreateProjectAsync(Project project, CancellationToken cancellationToken) =>
        throw NotBuilt();

    public Task<Result<Versioned<Project>>> ReplaceProjectAsync(Project project, string ifMatch, CancellationToken cancellationToken) =>
        throw NotBuilt();

    public Task<Result> DeleteProjectAsync(string vesselId, string projectId, string ifMatch, CancellationToken cancellationToken) =>
        throw NotBuilt();

    public Task<Result<IReadOnlyList<Versioned<ProjectTask>>>> ListTasksAsync(
        string vesselId, string projectId, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<Versioned<ProjectTask>>> GetTaskAsync(
        string vesselId, string projectId, string taskId, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<Versioned<ProjectTask>>> CreateTaskAsync(ProjectTask task, CancellationToken cancellationToken) =>
        throw NotBuilt();

    public Task<Result<Versioned<ProjectTask>>> ReplaceTaskAsync(ProjectTask task, string ifMatch, CancellationToken cancellationToken) =>
        throw NotBuilt();

    public Task<Result> DeleteTaskAsync(
        string vesselId, string projectId, string taskId, string ifMatch, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<IReadOnlyList<Versioned<ProjectNote>>>> ListNotesAsync(
        string vesselId, string projectId, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<Versioned<ProjectNote>>> GetNoteAsync(
        string vesselId, string projectId, string noteId, CancellationToken cancellationToken) => throw NotBuilt();

    public Task<Result<Versioned<ProjectNote>>> CreateNoteAsync(ProjectNote note, CancellationToken cancellationToken) =>
        throw NotBuilt();

    public Task<Result<Versioned<ProjectNote>>> ReplaceNoteAsync(ProjectNote note, string ifMatch, CancellationToken cancellationToken) =>
        throw NotBuilt();

    public Task<Result> DeleteNoteAsync(
        string vesselId, string projectId, string noteId, string ifMatch, CancellationToken cancellationToken) => throw NotBuilt();
}

internal sealed class UnavailableAuditLog : IAuditLog
{
    public Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("The write-once audit log isn't built yet (decision #38, stream B).");
}
