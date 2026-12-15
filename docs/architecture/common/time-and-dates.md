# Time and dates

> Feature: [Time and dates](../../features.md#time-and-dates).
> Last updated: 2026-12-15. How an instant is stored, sent and shown, and where "local" comes from.

Code: `Libs/NashaLib/Common/Storage/StoredInstant.cs`, `Libs/NashaLib/Tracking/BoatTimeZoneDeriver.cs`, `Webs/NashaSite/src/lib/` (boat-time formatting).

## 1. Stored: UTC epoch milliseconds

Every stored date (Cosmos documents, the audit log, the local SQLite database) is a UTC epoch-millisecond integer (int64). Readers accept nothing else: a reader that also accepted ISO text would need two branches in every reader and two parameters in the Cosmos due-date query, and a store could silently work half-migrated.

A document still holding ISO text fails loudly, naming the document and field; `logbook verify` check 7 reports such documents, which must be rewritten or re-imported. GPS fix times are epoch milliseconds in the telemetry container ([position-data, the stored document](../tracking/position-data.md#2-the-stored-document)).

## 2. Sent: ISO, and `DateTimeOffset` in code

The API sends and receives ISO 8601 (OpenAPI `format: date-time`). Code uses `DateTimeOffset` everywhere (never `DateOnly`, `DateTime` or date strings), except where a standard library's API requires `DateTime` (for example IdentityModel's token lifetimes). Clocks are injected (`TimeProvider`) so state machines are testable.

## 3. Shown: the boat's local time

The site shows dates in the **boat's** time zone, which changes as the boat cruises. Public answers carry UTC; the crew views convert.

The boat time zone is not typed in: `BoatTimeZoneDeriver` sets it from the last valid GPS fix a process run handled (one lookup per run, written only when the zone differs, system-written and read-only on the Settings page, crew-only). An open-sea answer (a fixed-offset `Etc/` zone) counts as "cannot answer" and keeps the stored zone.

Only the real boat sets it; the simulated vessel never does.

## 4. Local midnights (nights)

A night is a local midnight in the zone where the boat is. The zone of a Leg or Stay comes from its position, is stored on it, and is never judged again by a later run, so a boat that crosses zones keeps each past night where it was counted ([gps-fix-processing, the splitter](../tracking/gps-fix-processing.md#53-the-splitter-legstaysplitter)). A season (a calendar year) is cut in the boat's zone for crew and in UTC for the public ([timelapse](../tracking/timelapse.md)).
