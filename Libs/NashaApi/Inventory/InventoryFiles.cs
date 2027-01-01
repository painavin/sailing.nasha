/*
 * Module Name
 *
 *      InventoryFiles.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      Deletes an item's files with the item. Apart from InventoryMediaApi so
 *      that InventoryApi can call it without a circular dependency.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NashaLib.Common;
using NashaLib.Inventory;

namespace NashaApi.Apis;

public sealed partial class InventoryFiles(
    IMediaStore media,
    ILogger<InventoryFiles> logger
)
{
    // The data is already gone, so a failure is logged for
    // `logbook clean-orphans`, not turned into an error.
    public async Task DeleteAsync(
        string vesselId,
        string spareId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await media.DeletePrefixAsync(
                InventoryMedia.SparePrefix(vesselId, spareId),
                cancellationToken
            );
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            LogFilesNotDeleted(logger, exception, vesselId, spareId);
        }
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Inventory: the files of item {SpareId} on {VesselId} were not deleted with it"
    )]
    private static partial void LogFilesNotDeleted(
        ILogger logger,
        Exception exception,
        string vesselId,
        string spareId
    );
}
