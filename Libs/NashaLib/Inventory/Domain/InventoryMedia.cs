/*
 * Module Name
 *
 *      InventoryMedia.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 3
 *
 * Abstract
 *
 *      The names of an inventory item's files in the media container:
 *      <vessel>/inventory/<item>/<attachment>, chosen by the server.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Common;

namespace NashaLib.Inventory;

public static class InventoryMedia
{
    public static string BlobName(
        string vesselId,
        string spareId,
        string attachmentId
    ) => $"{SparePrefix(vesselId, spareId)}{attachmentId}";

    // Ends in "/", so it never matches another item's folder.
    public static string SparePrefix(string vesselId, string spareId) =>
        $"{InventoryPrefix(vesselId)}{spareId}/";

    // Everything an item owns on a vessel.
    public static string InventoryPrefix(string vesselId) =>
        $"{vesselId}/{MediaBlobNames.InventoryFolder}/";

    // The ids of a name BlobName made, or false for any other shape.
    public static bool TryParseBlobName(
        string? name,
        out string spareId,
        out string attachmentId
    )
    {
        spareId = attachmentId = string.Empty;
        string[]? parts = name?.Split('/');
        if (
            parts
                is not [
                    string vessel,
                    MediaBlobNames.InventoryFolder,
                    string spare,
                    string attachment,
                ]
            || !Vessels.IsKnown(vessel)
            || !IsId(spare)
            || !IsId(attachment)
        )
        {
            return false;
        }

        (spareId, attachmentId) = (spare, attachment);
        return true;
    }

    // Ids are LogbookIds.NewId(): anything else can't name an item or a file.
    public static bool IsId(string? id) =>
        id is { Length: 32 } && Guid.TryParseExact(id, "N", out _);
}
