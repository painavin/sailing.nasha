/*
 * Module Name
 *
 *      IAuditLog.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/common/storage.md section 2
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/people/people.md section 3
 *      docs/architecture/tracking/position-data.md section 3
 *      docs/architecture/tracking/position-data.md section 9
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/settings/settings.md section 4
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *      docs/architecture/notify/alarm-delivery.md section 6
 *      docs/architecture/common/audit-search.md section 2
 *
 * Abstract
 *
 *      The audit log: append only. In Azure it is the write-once `audit` blob
 *      container; locally, a list. Callers append after a successful write, and
 *      a failed append fails the request. Reading it back is IAuditSearch.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Settings;

namespace NashaLib.Common;

// Names of what changed, never the values: an entry must not copy notes, money
// or anything personal.
public sealed record AuditEntry(
    DateTimeOffset At,
    string Actor,
    string VesselId,
    string Action,
    string TargetType,
    string TargetId,
    IReadOnlyList<string> ChangedFields
)
{
    // The project a note, task or attachment belongs to, so a search for the
    // project finds its children. Null for everything else, and for entries
    // written before this field existed.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentId { get; init; }

    // Throws: an entry outside these is a bug in its caller, and the request
    // must fail with it.
    public void EnsureValid()
    {
        if (!Vessels.IsKnown(VesselId))
        {
            throw new ArgumentException(
                $"Audit entry for unknown vessel '{VesselId}'."
            );
        }

        ArgumentNullException.ThrowIfNull(ChangedFields);
        if (
            (TargetId?.Length ?? 0) > AuditLimits.MaxTargetIdLength
            || (ParentId?.Length ?? 0) > AuditLimits.MaxTargetIdLength
            || ChangedFields.Count > AuditLimits.MaxChangedFields
            || ChangedFields.Any(field =>
                string.IsNullOrEmpty(field)
                || field.Length > AuditLimits.MaxFieldNameLength
            )
        )
        {
            throw new ArgumentException(
                $"Audit entry for {TargetType} {TargetId} is over the limits in {nameof(AuditLimits)} (docs/architecture/common/storage.md section 2)."
            );
        }
    }
}

// Values in storage section 2; they keep one entry well inside an append block.
public static class AuditLimits
{
    [FixedLimit(
        FixedLimitArea.Audit,
        "Longest target id in an audit entry",
        "characters"
    )]
    public const int MaxTargetIdLength = 200;

    [FixedLimit(
        FixedLimitArea.Audit,
        "Most changed fields in one audit entry",
        "fields"
    )]
    public const int MaxChangedFields = 50;

    [FixedLimit(
        FixedLimitArea.Audit,
        "Longest changed field name in an audit entry",
        "characters"
    )]
    public const int MaxFieldNameLength = 100;

    [FixedLimit(
        FixedLimitArea.Audit,
        "Entries in one page of an audit search when no size is asked for",
        "entries"
    )]
    public const int DefaultSearchPageSize = 50;

    [FixedLimit(
        FixedLimitArea.Audit,
        "Most entries one page of an audit search may hold",
        "entries"
    )]
    public const int MaxSearchPageSize = 200;

    [FixedLimit(
        FixedLimitArea.Audit,
        "Longest paging cursor an audit search accepts",
        "characters"
    )]
    public const int MaxCursorLength = 200;
}

public static class AuditActions
{
    // A whole-archive or one-part export or import run from the CLI.
    public const string ExportRun = "export.run";

    public const string ImportRun = "import.run";

    public const string ProjectCreate = "project.create";

    public const string ProjectUpdate = "project.update";

    public const string ProjectDelete = "project.delete";

    public const string TaskCreate = "task.create";

    public const string TaskUpdate = "task.update";

    public const string TaskDelete = "task.delete";

    public const string NoteCreate = "note.create";

    public const string NoteUpdate = "note.update";

    public const string NoteDelete = "note.delete";

    // Attachments: a file's slot is issued or renewed, the file is checked and
    // marked Ready, a link is added, a caption or title changes, one is removed.
    public const string NoteAttachmentAdd = "note.attachment.add";

    public const string NoteAttachmentUpdate = "note.attachment.update";

    public const string NoteAttachmentRenew = "note.attachment.renew";

    public const string NoteAttachmentReady = "note.attachment.ready";

    public const string NoteAttachmentRemove = "note.attachment.remove";

    // Posts: a PUT that makes or keeps a post Published, a take-down, and a
    // delete. Saves of a Draft are not audited.
    public const string PostPublish = "post.publish";

    public const string PostUnpublish = "post.unpublish";

    public const string PostDelete = "post.delete";

    // Spares: the fields changed; the count's change (use); a delete.
    public const string InventoryCreate = "inventory.create";

    public const string InventoryUpdate = "inventory.update";

    public const string InventoryDelete = "inventory.delete";

    public const string InventoryUse = "inventory.use";

    // An item's attachments, as a note's.
    public const string InventoryAttachmentAdd = "inventory.attachment.add";

    public const string InventoryAttachmentUpdate =
        "inventory.attachment.update";

    public const string InventoryAttachmentRenew = "inventory.attachment.renew";

    public const string InventoryAttachmentReady = "inventory.attachment.ready";

    public const string InventoryAttachmentRemove =
        "inventory.attachment.remove";

    // A person document deleted by logbook reassign-person --retire-from.
    public const string PersonRetire = "person.retire";

    // A person document deleted by logbook reassign-person --merge: the same
    // human's two sign-ins joined.
    public const string PersonMerge = "person.merge";

    // A person document marked disabled or enabled to mirror the Entra
    // account, by users disable and users enable.
    public const string PersonDisable = "person.disable";

    public const string PersonEnable = "person.enable";

    // People moved to their new ids by logbook reassign-people; one entry per
    // run, counts only.
    public const string PersonReassign = "person.reassign";

    // Media blobs with no note or no attachment, deleted by logbook
    // clean-orphans; one entry per run, counts only.
    public const string MediaOrphansRemove = "media.orphans.remove";

    // GPS fixes written by tracking import-garmin; one entry per run, counts
    // only.
    public const string TelemetryImport = "telemetry.import";

    // GPS fixes written by a push or a poll through the ingest core; one entry
    // per request that wrote, counts only.
    public const string TelemetryIngest = "telemetry.ingest";

    // The derived lifetime-stats record rewritten by tracking stats; counts
    // only, never a position.
    public const string StatsLifetimeCompute = "stats.lifetime.compute";

    // One entry per processing run (the queue or the Process button), a
    // stronger one for a reprocess, one for a lease takeover, and one when a
    // processing request couldn't be queued (D8); field names only, never a
    // position.
    public const string TrackingProcessRun = "tracking.process.run";

    // The Owner hid a passage from the public or showed it again; one entry per
    // real change, the field name says which, no id or time.
    public const string TrackingPassageVisibility =
        "tracking.passage.visibility";

    // The Owner set the kind of a Stay; the field name says
    // which, no id, time or value.
    public const string TrackingStayKind = "tracking.stay.kind";

    // The Owner ended the newest Leg by hand or reopened it; the field name
    // says which, no id or time.
    public const string TrackingLegEnd = "tracking.leg.end";

    public const string TrackingProcessReprocess = "tracking.process.reprocess";

    public const string TrackingProcessTakeover = "tracking.process.takeover";

    // A run's lock was taken from it and the run stopped.
    public const string TrackingProcessLeaseLost =
        "tracking.process.lease-lost";

    public const string TrackingProcessRequestFailed =
        "tracking.process.request.failed";

    // The derived segments (legs and stays) rewritten by tracking process (D0);
    // field names only, never a position.
    public const string TrackingSegmentsCompute = "tracking.segments.compute";

    // Readings: a manual reading added, the latest corrected, a series saved
    // or removed (with its readings), and a boat reading below the latest
    // (flagged, never refused). Field names only.
    public const string ReadingAdd = "reading.add";

    public const string ReadingCorrect = "reading.correct";

    public const string SeriesSave = "series.save";

    public const string SeriesRemove = "series.remove";

    public const string ReadingFromBoatLower = "reading.boat.lower";

    // An owner setting saved or reset on the settings page; the entry names the
    // setting, never the value.
    public const string SettingUpdate = "setting.update";

    public const string SettingReset = "setting.reset";

    // Alarm thresholds and recipients: the stronger entry, written only for an
    // edit that carried confirm (CLAUDE.md).
    public const string SettingAlarmUpdate = "setting.alarm.update";

    public const string SettingAlarmReset = "setting.alarm.reset";

    // Privacy zones: the fields name "zone added", "zone removed" or "zone
    // changed" with the zone's name, never a coordinate.
    public const string SettingZoneUpdate = "setting.zone.update";

    // Written BEFORE a settings change is stored: if it can't be written the
    // change isn't made. "setting.aborted" says an intent was recorded and the
    // write lost a race, so the trail never shows a change that didn't happen.
    public const string SettingIntent = "setting.intent";

    public const string SettingAborted = "setting.aborted";

    // Alarm channels: who subscribed to or left Pushover alarms, whose stored
    // key was cleared, an alert email set or cleared, and the application token
    // replaced. The entry carries the person's name only, never a key, a token
    // or an email.
    public const string AlertPushoverSubscribed = "alerts.pushover.subscribed";

    public const string AlertPushoverUnsubscribed =
        "alerts.pushover.unsubscribed";

    public const string AlertPushoverKeyCleared = "alerts.pushover.key.cleared";

    public const string AlertEmailSet = "alerts.email.set";

    public const string AlertEmailCleared = "alerts.email.cleared";

    public const string AlertPushoverTokenChanged =
        "alerts.pushover.token.changed";

    public const string AlertPushoverTokenChangeFailed =
        "alerts.pushover.token.change-failed";

    // A connector tool call, allowed or refused: the actor is the token's
    // object id; the fields name the role, the scope and the outcome.
    public const string McpToolCall = "mcp.tool-call";
}

public interface IAuditLog
{
    // Throws on failure, never swallows it: an edit that can't be audited must
    // not look successful.
    Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken);
}
