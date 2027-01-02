/*
 * Module Name
 *
 *      CosmosInventoryStore.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 3
 *      docs/architecture/inventory/inventory.md section 6
 *
 * Abstract
 *
 *      Spares as `spare` documents in the logbook container (Cosmos in Azure,
 *      the same code over SQLite in Local). Writes carry the document's ETag.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaLib.Inventory;

internal sealed class CosmosInventoryStore(ILogbookDocuments documents)
    : IInventoryStore
{
    internal const string DocumentType = "spare";

    internal const string IdPrefix = "spare:";

    // Reads, applies the change, writes: this many rounds, then Busy.
    internal const int MaxUpdateAttempts = 3;

    // Dates are stored as UTC epoch milliseconds (time-and-dates section 1).
    private static readonly JsonSerializerOptions _json = new(
        JsonSerializerDefaults.Web
    )
    {
        Converters = { new EpochMillisecondsConverter() },
    };

    public async Task<IReadOnlyList<Spare>> ListAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<StoredDocument> stored = await documents.QueryAsync(
            vesselId,
            new LogbookQuery(LogbookQueryKind.Spares),
            cancellationToken
        );
        return SpareOrder.Sorted(stored.Select(Read));
    }

    public async Task<Result<Spare>> CreateAsync(
        Spare spare,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(spare);

        // A create racing this one may overshoot the limit by one: a list.
        IReadOnlyList<StoredDocument> existing = await documents.QueryAsync(
            spare.VesselId,
            new LogbookQuery(LogbookQueryKind.Spares),
            cancellationToken
        );
        if (existing.Count >= SpareLimits.MaxSpares)
        {
            return InventoryStoreErrors.TooMany();
        }

        DocumentWrite written = await documents.CreateAsync(
            spare.VesselId,
            ToDocument(spare),
            cancellationToken
        );
        return written.Status == DocumentStatus.AlreadyExists
            ? InventoryStoreErrors.AlreadyExists(spare.Id)
            : spare;
    }

    public async Task<Result<Spare>> UpdateAsync(
        string vesselId,
        string spareId,
        Func<Spare, Result<Spare>> change,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(change);

        for (int attemptIdx = 0; attemptIdx < MaxUpdateAttempts; attemptIdx++)
        {
            StoredDocument? stored = await documents.ReadAsync(
                vesselId,
                IdPrefix + spareId,
                cancellationToken
            );
            if (stored is null)
            {
                return InventoryStoreErrors.NotFound(spareId);
            }

            Result<Spare> changed = change(Read(stored));
            if (changed.IsFailure)
            {
                return changed;
            }

            DocumentWrite written = await documents.ReplaceAsync(
                vesselId,
                ToDocument(changed.Value),
                stored.ETag,
                cancellationToken
            );
            switch (written.Status)
            {
                case DocumentStatus.NotFound:
                    return InventoryStoreErrors.NotFound(spareId);
                case DocumentStatus.PreconditionFailed:
                    continue;
                default:
                    return changed;
            }
        }

        return InventoryStoreErrors.Busy();
    }

    public async Task<Result> DeleteAsync(
        string vesselId,
        string spareId,
        CancellationToken cancellationToken
    )
    {
        DocumentWrite deleted = await documents.DeleteAsync(
            vesselId,
            IdPrefix + spareId,
            null,
            cancellationToken
        );
        return deleted.Status == DocumentStatus.NotFound
            ? InventoryStoreErrors.NotFound(spareId)
            : Result.Success();
    }

    internal static JsonObject ToDocument(Spare spare)
    {
        JsonObject document =
            JsonSerializer.SerializeToNode(spare, _json) as JsonObject
            ?? throw new InvalidOperationException("A spare is an object.");
        document[CosmosDocumentMapping.IdProperty] = IdPrefix + spare.Id;

        // Stored for every kind but Spare: an absent kind is a Spare.
        if (spare.Kind == SpareKind.Spare)
        {
            document.Remove("kind");
        }

        document[CosmosDocumentMapping.TypeProperty] = DocumentType;
        document[CosmosDocumentMapping.VesselIdProperty] = spare.VesselId;
        return document;
    }

    internal static Spare Read(StoredDocument stored)
    {
        JsonObject body = (JsonObject)stored.Body.DeepClone();
        string documentId = (string?)body[CosmosDocumentMapping.IdProperty]
            ?? string.Empty;
        body[CosmosDocumentMapping.IdProperty] = documentId.StartsWith(
            IdPrefix,
            StringComparison.Ordinal
        )
            ? documentId[IdPrefix.Length..]
            : documentId;
        return body.Deserialize<Spare>(_json)
            ?? throw new System.IO.InvalidDataException(
                $"Spare {documentId} could not be read."
            );
    }
}

internal sealed class EpochMillisecondsConverter
    : System.Text.Json.Serialization.JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    ) =>
        StoredInstant.TryFromMilliseconds(
            reader.GetInt64(),
            out DateTimeOffset value
        )
            ? value
            : throw new System.IO.InvalidDataException(
                "A spare holds a date that is not epoch milliseconds."
            );

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset value,
        JsonSerializerOptions options
    ) => writer.WriteNumberValue(StoredInstant.ToEpochMilliseconds(value));
}

internal static class SpareOrder
{
    // Name A to Z (ignoring case), then id: the same in every store.
    public static IReadOnlyList<Spare> Sorted(IEnumerable<Spare> spares) =>
        [
            .. spares
                .OrderBy(spare => spare.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(spare => spare.Id, StringComparer.Ordinal),
        ];
}
