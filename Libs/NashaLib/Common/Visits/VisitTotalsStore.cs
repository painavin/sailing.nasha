/*
 * Module Name
 *
 *      VisitTotalsStore.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *
 * Abstract
 *
 *      Reads and adds to the lifetime visit totals, one `stats:visits`
 *      record in the settings store. A day is added inside the store's own
 *      read-change-write step, which retries on a concurrent write and runs
 *      the roll-up rule each time, so two hosts adding a day add it once.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Settings;

namespace NashaLib.Common.Visits;

public sealed class VisitTotalsStore(ISettingsStore store)
{
    public const string DocumentId = "stats:visits";

    public async Task<Result<VisitTotals>> GetAsync(
        CancellationToken cancellationToken
    )
    {
        Result<JsonObject?> read = await store.ReadAsync(
            Vessels.Nasha,
            DocumentId,
            cancellationToken
        );
        return read.IsFailure ? read.Error : FromBody(read.Value);
    }

    // True when the day was added, false when it had been added already.
    public async Task<Result<bool>> AddDayAsync(
        DateTimeOffset day,
        IReadOnlyList<VisitTotalRow> rows,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(rows);

        bool added = false;
        Result written = await store.UpdateAsync(
            Vessels.Nasha,
            DocumentId,
            body =>
            {
                VisitTotals? next = VisitRollupRule.Add(
                    FromBody(body),
                    day,
                    rows
                );
                added = next is not null;
                if (next is not null)
                {
                    ToBody(next, body);
                }

                return Result.Success();
            },
            cancellationToken
        );
        return written.IsFailure ? written.Error : added;
    }

    internal static VisitTotals FromBody(JsonObject? body)
    {
        if (body is null || body.Count == 0)
        {
            return VisitTotals.Empty;
        }

        try
        {
            return body.Deserialize<VisitTotals>(StorageJson.Options)
                ?? VisitTotals.Empty;
        }
        catch (JsonException refused)
        {
            // Never reset a record we cannot read: the next roll-up would
            // start the lifetime from zero.
            throw new InvalidOperationException(
                $"The {DocumentId} record is not readable at {refused.Path}: "
                    + refused.Message,
                refused
            );
        }
    }

    private static void ToBody(VisitTotals totals, JsonObject body)
    {
        JsonObject written = JsonSerializer
            .SerializeToNode(totals, StorageJson.Options)
            ?.AsObject()
            ?? throw new InvalidOperationException(
                "The visit totals serialised to nothing."
            );
        body.Clear();
        foreach ((string name, JsonNode? value) in written)
        {
            body[name] = value?.DeepClone();
        }
    }
}
