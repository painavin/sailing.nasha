/*
 * Module Name
 *
 *      BoatTimeZoneDeriver.cs
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/common/time-and-dates.md section 3
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      Sets the boat time zone from the last valid GPS fix a process run
 *      handled: one lookup per run, and a write only when the zone differs from
 *      the stored one. The value is system-written in the settings store, never
 *      edited by a person, and crew-only: the public answers carry UTC. The
 *      audit entry names the field only, never the zone or a position.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;

namespace NashaLib.Tracking;

public sealed class BoatTimeZoneDeriver(
    ISettingsStore store,
    ISettingsReader reader,
    IPositionZones zones,
    IAuditLog auditLog,
    TimeProvider timeProvider
)
{
    public const string SystemActor = "system";

    private const string OpenSeaPrefix = "Etc/";

    public const string Key = LogbookOptions.SectionName + ":BoatTimeZone";

    // True when the stored zone was replaced. No GPS fix, a position the lookup
    // cannot place, or the same zone changes nothing.
    public async Task<Result<bool>> DeriveAsync(
        string vesselId,
        GpsFix? lastGpsFix,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(vesselId);

        // Only the real boat sets it: the simulated vessel's positions say
        // nothing about where she is.
        if (vesselId != Vessels.Nasha || lastGpsFix is not { Valid: true })
        {
            return false;
        }

        // Open sea answers a fixed-offset Etc/ zone, which is no place to show
        // crew's dates in: that counts as "cannot answer" and keeps the stored
        // zone.
        string? derived = zones.ZoneIdAt(
            lastGpsFix.Latitude,
            lastGpsFix.Longitude
        );
        if (
            derived is null
            || derived.StartsWith(OpenSeaPrefix, StringComparison.Ordinal)
        )
        {
            return false;
        }

        SettingDefinition definition = SettingsCatalog.TryGet(
            Key,
            out SettingDefinition? found
        )
            ? found
            : throw new InvalidOperationException(
                $"The catalog has no setting '{Key}'."
            );
        string document = SettingDocuments.IdOf(definition.Area);
        Result<JsonObject?> read = await store.ReadAsync(
            Vessels.Nasha,
            document,
            cancellationToken
        );
        if (read.IsFailure)
        {
            return read.Error;
        }

        JsonNode? stored =
            read.Value?["values"] is JsonObject values
            && values.TryGetPropertyValue(Key, out JsonNode? node)
                ? SettingsCodec.Accept(definition, node)
                : null;
        if (
            stored is JsonValue text
            && text.TryGetValue(out string? current)
            && current == derived
        )
        {
            return false;
        }

        // Audited before the write, like every settings change; a failed write
        // is audited as aborted.
        DateTimeOffset now = timeProvider.GetUtcNow();
        await auditLog.AppendAsync(
            Entry(
                now,
                AuditActions.SettingIntent,
                "intent: derived from the GPS fix"
            ),
            cancellationToken
        );
        Result written = await store.UpdateAsync(
            Vessels.Nasha,
            document,
            body =>
            {
                JsonObject values =
                    body["values"] as JsonObject ?? new JsonObject();
                values[Key] = JsonValue.Create(derived);
                body["values"] = values;
                body["updatedAt"] = StoredInstant.ToEpochMilliseconds(now);
                return Result.Success();
            },
            cancellationToken
        );
        if (written.IsFailure)
        {
            await auditLog.AppendAsync(
                Entry(
                    now,
                    AuditActions.SettingAborted,
                    "aborted: derived from the GPS fix"
                ),
                cancellationToken
            );
            return written.Error;
        }

        await auditLog.AppendAsync(
            Entry(
                now,
                AuditActions.SettingUpdate,
                "applied: derived from the GPS fix"
            ),
            cancellationToken
        );
        await reader.RefreshAsync(cancellationToken);
        return true;
    }

    private static AuditEntry Entry(
        DateTimeOffset now,
        string action,
        string how
    ) =>
        new(
            now,
            SystemActor,
            Vessels.Nasha,
            action,
            SettingDocuments.DocumentType,
            Key,
            [Key, how]
        );
}
