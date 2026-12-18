/*
 * Module Name
 *
 *      IStorageWarmUp.cs
 *
 * Abstract
 *
 *      Does a storage client's slow first use (managed-identity token, Cosmos
 *      account and partition metadata, connections) at host start, so the first
 *      page load doesn't pay it. A no-op for Local.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Common;

public interface IStorageWarmUp
{
    Task RunAsync(CancellationToken cancellationToken);
}

internal sealed class NoStorageWarmUp : IStorageWarmUp
{
    public Task RunAsync(CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
