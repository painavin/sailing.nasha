# Position data: GPS fixes, the telemetry store and the Garmin import

> Feature: [GPS fix intake](../../features.md#gps-fix-intake).
> Last updated: 2027-01-01 (the Tests/Scripts helpers are grouped into four scripts with an action argument). Earlier: 2026-12-31 (a GPS fix more than 15 minutes ahead of the clock is rejected). Earlier: 2026-12-30 (docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-19.
> Owns the GPS fix contract, the stored `telemetry` document, the id and partition rules, the index and TTL policy, the Garmin KML mapping and the ingest core (§9) and the `tracking import-garmin` command.
>
> What happens to a GPS fix after it is stored (Legs, Stays, public passages, lifetime stats) is owned by [GPS fix processing](gps-fix-processing.md) (how it is processed), [GPS fix privacy](gps-fix-privacy.md) (what may leave) and [GPS fix serving](gps-fix-serving.md) (how it is served).
> The container is declared in [`Infra/modules/cosmos.bicep`](../../../Infra/modules/cosmos.bicep); the 2025 Garmin history was loaded into it in production on 2026-12-11 ([section 11](#11-imported-history)). What is not built yet is in [section 10](#10-planned-not-built).

## 1. The GPS fix

`NashaLib.Tracking.GpsFix` ([`Libs/NashaLib/Tracking/Domain/GpsFix.cs`](../../../Libs/NashaLib/Tracking/Domain/GpsFix.cs)) is an immutable record, pure, with no I/O.

| Field | Meaning |
|---|---|
| `VesselId` | `nasha` or `sim`. |
| `Source` | A name such as `inreach-1`: lower-case letters, digits, `-`, `_`. Configurable per device. |
| `SourceKind` | `Push` (the boat sent it), `Pull` (we fetched it), `Import` (a one-off load of history). |
| `SourceGpsFixId` | The source's own id for the GPS fix (Garmin's `Id`). 1 to 100 characters, none of `/ \ ? #` or control characters. |
| `Time` | The moment of the GPS fix, a `DateTimeOffset` in UTC. Never the time we received it. |
| `Latitude`, `Longitude` | WGS 84 degrees, finite, within 90 and 180. |
| `AltitudeM?` | Metres. |
| `SogMps?` | Speed over ground in **metres per second** (the SI unit Signal K uses). |
| `CogDegTrue?` | Course over ground in degrees true, 0 to 360. |
| `Valid` | The source said the GPS fix was good. |

There is deliberately **no receipt time, no device id (IMEI) and no message text** on a GPS fix.
Source events (tracking turned on, a quick text) are not GPS fixes and are not stored.

`GpsFix.Check()` returns a validation `Error` for a GPS fix that breaks these rules, including a time before 1970 (the stored time is epoch milliseconds).
`IsInFuture(now)` is true for a GPS fix later than `now` plus `MaxFutureSkew` ([section 6](#6-the-stores)); the import leaves those out and counts them. A GPS fix has no receipt time, so [`Tests/Scripts/prod-checks.ps1 future-gps-fixes`](../../../Tests/Scripts/prod-checks.ps1) (read only) counts the stored ones dated ahead of the Cosmos `_ts` of their last write.

## 2. The stored document

One Cosmos item per GPS fix ([`Libs/NashaLib/Tracking/Storage/GpsFixDocument.cs`](../../../Libs/NashaLib/Tracking/Storage/GpsFixDocument.cs)); the Sqlite store keeps the same JSON as a row body.
System.Text.Json, camelCase, enums as names.
`time` is written as a `long` by `GpsFixDocument` itself, **not** through `StorageJson`'s date converter, so it stays a JSON integer.

Synthetic example (invented position in the open South Indian Ocean):

```json
{
  "id": "inreach-1:1001",
  "vesselId": "nasha",
  "day": "2025-06-15",
  "type": "gpsFix",
  "source": "inreach-1",
  "sourceKind": "import",
  "sourceGpsFixId": "1001",
  "time": 1750025325000,
  "lat": -41.5,
  "lon": 83.25,
  "altM": 12.5,
  "sogMps": 2.0,
  "cogDegTrue": 270.0,
  "valid": true,
  "rawRef": null
}
```

`rawRef` is `{raw payload name}#{sourceGpsFixId}` on GPS fixes written with a raw payload (§9), else `null`.
It is set only on GPS fixes newly written; existing GPS fixes are never rewritten.

**Names and the 2026-12-11 rename (a clean break, no migration):** the noun for a position report is "GPS fix" everywhere, so it is never confused with a bug fix.

The stored and wire names were renamed with it: the document `type` value is `gpsFix`, the stored property is `sourceGpsFixId`, a stored Segment holds `gpsFixes`, the audit target type is `gpsFixes`, a process-run count is `gpsFixesRead`, the Sqlite table is `gps_fixes` with index `gps_fixes_by_time`, the segments answer has `gpsFixCount`, the operation is `GetLatestGpsFix` with schema `LatestGpsFixResponse`, and the setting key is `Nasha:Tracking:Segments:MinLegGpsFixes`.

Nothing reads the old names.

What that means in practice:
- **Stored GPS fixes under the old names are not read any more.** Reimport them with `NashaApp tracking import-garmin --apply` (it writes the new names and is safe to repeat).
  - In Azure, any document already in the `telemetry` container under the old names stays unread until it is deleted; whether the container holds any in production could not be checked from the repository, so Navin decides: delete the old documents and reimport.
- **A stored custom value for the old setting key is ignored**, so `MinLegGpsFixes` is at its default until it is set again.
- **Stored Segments** are reprocessed with `NashaApp tracking process --apply --reprocess` (hidden passages are kept by Leg id and a confirmation is needed when some would be lost); the public passages follow at once because they are computed from the Segments. An applied reprocess removes every stored segment unread, so segments written under the old names go too.
- **Old audit rows keep the old target value** (`fixes`): history, never migrated. Nothing reads the target type back.
- **A local `.nasha-data/localdb/nasha.db` from before the rename** keeps an unused `fixes` table; it still opens, because the new table is created when missing. Delete the file and reimport (see [dev setup](../../guides/dev-setup.md)).

## 3. Id, partition and the day

- **`id` = `{source}:{sourceGpsFixId}`**, deterministic.
  - It is the dedupe key: writing the same GPS fix again is a conflict that is counted and ignored (a 409 in Cosmos).
  - There is **no unique-key policy**, because the id already is unique within a partition.
- **Partition key: hierarchical `/vesselId` + `/day`** (Bicep `kind: 'MultiHash'`, version 2).
  - `day` is the **UTC date `yyyy-MM-dd` of the GPS fix's own `time`**, never of when it was received.
- **Why the day comes from the GPS fix time.**
  - A retried or late-delivered GPS fix (a Garmin message that arrives hours later, a re-import of 2025 history today) must land in the partition it always did, or the same GPS fix would be stored twice under two days and the id would no longer dedupe it.
  - It also keeps one day's track in one logical partition, which is the unit the history views read.
- **Consequence.**
  - Uniqueness is per vessel, day and id.
  - A source gives one time per GPS fix id, so the same GPS fix always has the same day.
  - The Sqlite primary key is `(vessel_id, day, id)` and the in-memory key the same, so all three stores behave alike.
- A read by vessel and time range goes across that vessel's days (a partition-key prefix in Cosmos) and is ordered by `time`, then by id.

## 4. Index and TTL

- **Index policy:** only `/time/?` and `/source/?` are indexed; `/*` is excluded.
  - Writes stay cheap (the container shares the database's 1000 RU/s with `logbook`) and the only queries are by time range and source.
  - `day` and `vesselId` are partition-key paths.
  - Counting by day is therefore a projection scan done in `CosmosGpsFixStore`, meant for diagnostics, not a hot path.
- **No TTL, item or default, for now.**
  - The archive tier that would make expiry safe does not exist yet, and imported history must never expire.
  - Adding a TTL later is a new decision (it supersedes the earlier rule) and must come with the archive.
  - **The planned TTL is 90 days**: live processing must never need GPS fixes older than the TTL, and the TTL must exceed the longest passage (45 days). It is not set; it comes with the archive ([section 10](#10-planned-not-built)).
- **Tiers:** the hot tier is the Cosmos `telemetry` container; a daily blob archive kept for good (not built) will hold every day; derived data (Segments, the lifetime stats record) lives in the `logbook` container and can be reprocessed from the GPS fixes.

## 5. Garmin KML mapping

[`Libs/NashaLib/Tracking/Sources/Garmin/GarminKmlParser.cs`](../../../Libs/NashaLib/Tracking/Sources/Garmin/GarminKmlParser.cs) streams the MapShare KML with `XmlReader` (DTDs prohibited) and turns each `Placemark` into a GPS fix or a counted skip.
Values in the file are text with units attached.

| KML | GPS fix field | Rule |
|---|---|---|
| `TimeStamp/when` (ISO UTC `2025-06-15T22:08:45Z`) | `Time` | The only time used. The 12-hour `Time UTC` / `Time` text is ignored. |
| `ExtendedData/Data[@name=Id]` | `SourceGpsFixId` | Required, unique within the file. |
| `Point/coordinates` (`lon,lat,alt`) | `Longitude`, `Latitude` | Finite and in range; the third value is ignored. |
| `Data[@name=Elevation]` (`51.08 m from MSL`) | `AltitudeM` | Metres. |
| `Data[@name=Velocity]` (`0.0 km/h`) | `SogMps` | km/h divided by 3.6. Negative is bad. |
| `Data[@name=Course]` (`0.00 ° True`) | `CogDegTrue` | Degrees, 0 to 360. |
| `Data[@name=Valid GPS Fix]` | `Valid` | Only `True` is kept; anything else is skipped. |
| `Data[@name=Event]` | source event (kind only) | Counted by kind, never stored. |
| `IMEI`, `Text`, `Name`, `Note`, `Latitude`, `Longitude`, `Device ...` | not read | Never copied out of the XML. |

A missing or empty speed, course or elevation is `null`.
A present one that is not a number with exactly its unit is a skip (`BadNumber`).

**Every placemark that does not become a GPS fix is counted with a reason** (`GarminSkipReason`):

- `TrackLine` (the trailing `LineString`)
- `NoTimestamp`
- `BadTimestamp`
- `InvalidGpsFix`
- `MissingId`
- `BadCoordinates`
- `CoordinatesOutOfRange`
- `BadNumber`
- `DuplicateInFile`

Placemarks read always equals GPS fixes plus skips.

Event kinds: `TrackingMessage`, `TrackingInterval`, `TrackingTurnedOn`, `TrackingTurnedOff`, `LocationReceived`, `QuickText`, `Other`.

## 6. The stores

`IGpsFixStore` ([`Libs/NashaLib/Tracking/Storage/IGpsFixStore.cs`](../../../Libs/NashaLib/Tracking/Storage/IGpsFixStore.cs)) can:

- write a batch (returns written and duplicate counts)
- read a vessel's GPS fixes in a time range (oldest first, optional source)
- count by source and day
- delete a vessel's GPS fixes (the simulator's reset)
- check that the store is ready

A bad GPS fix refuses its whole batch with a validation error.

| Store | Where | Notes |
|---|---|---|
| `InMemoryGpsFixStore` | Local with `Provider=Memory`, tests | |
| `SqliteGpsFixStore` | Local with `Provider=Sqlite` | A `gps_fixes` table in the same file as the logbook (`.nasha-data/localdb/nasha.db` by default); the existing tables are untouched. |
| `CosmosGpsFixStore` | Test and Prod | Container `telemetry` in the `nasha` database (`StorageOptions.TelemetryContainer`). Never creates the container: `CheckReadyAsync` returns NotFound if it is missing. |

They are registered in `NashaStorageServices` and follow `Nasha:Storage:Provider` like the logbook stores.

### How `CosmosGpsFixStore` writes

Writing one document per request was bound by round-trip latency (measured 2026-12-10: 6,120 GPS fixes in about 10 minutes, about 10 a second, with no 429s and 35% of the 1000 RU/s at peak).
So a store call is grouped by partition (vessel and the GPS fix's UTC day), and each partition is sent as **Cosmos transactional batches** (`CreateTransactionalBatch` on the partition key, `CreateItemStream` per GPS fix, through the `IGpsFixContainer.CreateBatchAsync` seam).

- **Batch size:** up to 100 operations and 1.5 MB of serialised JSON per batch (the service allows 100 and 2 MB; a GPS fix is about 0.3 KB, so the count is the usual limit).
  - A day of 718 GPS fixes is 8 requests instead of 718.
  - A lone GPS fix goes as a plain create.
- **Parallelism:** up to 8 partitions at once; the batches of one partition run one after another.
- **A batch is atomic.**
  - If any GPS fix in it is a duplicate, Cosmos fails the whole batch (409 on that operation, 424 on the rest) and writes nothing.
  - The store then **redoes that batch one document at a time**, counting each 409 as a duplicate.
  - This is safe because nothing from the failed batch was written, and correct because every GPS fix is either created or answered with a 409.
  - The cost is paid only when duplicates exist.
- **A rerun.**
  - After a batch turns out to be wholly duplicates, the next batches of that partition skip the batch request and go straight to per-document creates, so a rerun costs one failed batch per partition plus one request per GPS fix (the same as before batching), not a failed batch per 100.
  - The import command avoids even that: it already reads what is stored and sends only the GPS fixes not found, so a second `--apply` makes no write requests.
- **Throttling:**
  - a 429 on a batch is waited out for the service's `x-ms-retry-after-ms` and the same batch is sent again.
  - Past the retry limit the call throws and says how many GPS fixes were written first; a rerun carries on from there.
- **Not exercised against Cosmos.**
  - There is no Cosmos emulator here: the batch rules are tested against a fake container that models atomicity (409 on the first duplicate, all-or-nothing, 100-operation limit).
  - The SDK call in `CosmosGpsFixContainer.CreateBatchAsync` is checked only after deployment.

The Sqlite store writes a whole call inside one transaction (and `INSERT OR IGNORE`, so a duplicate is counted and skipped); the in-memory store is unchanged.

Limits (constants on `CosmosGpsFixStore`, `GpsFix` and `GpsFixIngest`):

| Limit | Value |
|---|---|
| Operations per transactional batch | 100 |
| Serialised size per batch | 1.5 MB |
| Throttle retries per request (then it throws and a rerun carries on) | 6 |
| Wait when the service gives none, and the longest wait | 1 s, 30 s |
| Partitions written in parallel | 8 |
| GPS fixes per store call (`GpsFixIngest.ChunkSize`, §9) | 2000 |
| A GPS fix this far ahead of the clock is "in the future" and is rejected at ingest and at the Garmin import (`GpsFix.MaxFutureSkew`, the only future limit) | 15 minutes |
| Longest source or GPS fix id | 100 characters |

## 7. `NashaApp tracking import-garmin`

```bash
NashaApp tracking import-garmin --file <path> [--source inreach-1] [--vessel nasha] [--since 2025-01-01T00:00:00Z] [--apply]
```

- **Dry run by default.**
  - It prints counts only: placemarks read, skipped by reason, valid GPS fixes, before `--since`, in the future, GPS fixes in range, the first and last GPS fix **time**, events by kind (counted, not stored), already in the store, and what would be written.
  - It never prints a position, a distance, the device id or message text.
- `--apply` writes with source kind `Import`.
  - The command only parses the KML, calls the ingest core once and prints; reading what is stored, skipping it, chunking, the raw file and the audit entry (action `telemetry.import`) are the core's (§9).
  - It prints one extra line, `Raw file kept: <name> (<n> bytes)`, never the contents; a dry run says how many bytes would be kept.
- **Idempotent.**
  - A second `--apply` writes nothing, because the ids already exist (they are not even sent).
  - The summary ends with the write time and GPS fixes sent per second (counts and timings only).
- **Production.**
  - `--env prod` uses the same guard as the other verbs: your own Azure sign-in, the typed `prod` confirmation, and (for `--apply`) the owner object id check.
  - Because the prod `telemetry` container is not deployed yet, a missing container stops the run with an error and **creates nothing**.
- `--since` must be a UTC time (`...Z`).
  - A file that is not well-formed KML is a validation error that never quotes the file.
- **Run locally** against a copy of the database:
  1. Set `Nasha__Storage__Provider=Sqlite Nasha__Storage__SqlitePath=<copy under .nasha-data/localdb>`.
  2. Run `dotnet Build/bin/NashaApp/Debug/net11.0/NashaApp.dll tracking import-garmin --file <kml> --since 2025-01-01T00:00:00Z` (dry run).
  3. Then add `--apply`.

  The KML holds exact positions and a device id: keep it outside the repo.

## 8. Tests

The tests are in `Tests/NashaLib.Tests/Tracking/` (the raw-store contract is in `Storage/`):

- `GarminKmlParserFacts`: conversions, skips, events, no device id or text in the result.
- `GpsFixFacts`: id, UTC day and midnight edges, epoch milliseconds, checks.
- `GpsFixStoreContract`: run on InMemory and Sqlite.
- `CosmosGpsFixStoreFacts`: partition key, id, batch sizes and request counts, duplicates at the start, middle and end of a batch, the rerun path, 429 retry and the written count in its error, queries, the Bicep policy; **no Cosmos emulator is available, so nothing runs against a real container**.
- `ImportGarminFacts`: dry run, apply, rerun, `--since`, the production guard, output without positions.

All inputs are synthetic KML built in `GarminKmlFixtures`.

Ingest:

- `GpsFixIngestFacts`: each step, the audit rules, dry run, repeats, races, raw payloads.
- `PushSourceIngestFacts`: a test-only push door on the same core.
- `RawPayloadStoreContract`: InMemory, Local and Blob over a fake container; **no Azure Storage emulator, so the real SDK upload is checked only after deployment**.

## 9. The ingest core

One class, `NashaLib.Tracking.GpsFixIngest` (`IGpsFixIngest`, [`Libs/NashaLib/Tracking/Ingest/`](../../../Libs/NashaLib/Tracking/Ingest/GpsFixIngest.cs)), is the only code that validates, dedupes, writes and audits GPS fixes.
Every door builds GPS fixes and calls it; doors never touch `IGpsFixStore` or `IAuditLog` for GPS fixes.

**Request.**
`GpsFixIngestRequest(SourceDescriptor source, IReadOnlyList<GpsFix> GPS fixes, string requestedBy)` with optional `RawPayload` (bytes, content type, short file name), `DryRun` (default false) and `NotBefore`.
`SourceDescriptor` is the vessel id, source name and `GpsFixSourceKind` (`Push`, `Pull`, `Import`).
`requestedBy` is a short lower-case label for the audit entry (`cli`, `checkin`, `poller:inreach-1`), never a person.

**Pipeline** (each step is its own method, tested alone):

1. **Validate.**
   - Every GPS fix must pass `GpsFix.Check()` and match the descriptor's vessel, source and kind.
   - One bad GPS fix refuses the whole request before anything is read or written; the error names the rule and how many GPS fixes broke it, never a value.
   - Also checked: the vessel exists, `requestedBy` is a label, a raw payload is 1 byte to 64 MiB (`GpsFixIngest.MaxRawPayloadBytes`).
   - Then the store must be ready (`CheckReadyAsync`; a missing container stops even a dry run and creates nothing).
2. **Classify and read.**
   - GPS fixes before `NotBefore`, more than `GpsFix.MaxFutureSkew` ahead of the clock, or repeating an id already in the request are **counted, not errors** (`GpsFixRejectReason`).
   - The rest are ordered oldest first, and **one** range read covers exactly their own time span, for that vessel and source (a push of 1 to 5 GPS fixes reads a few rows, never a day).
   - Ids found are "already stored".
3. **Write.**
   - Only new GPS fixes, oldest first, in chunks of `GpsFixIngest.ChunkSize` (2000) per `IGpsFixStore.WriteAsync`; the store groups by partition and batches itself (§6).
   - A GPS fix the read missed because another writer got there first comes back from the store as a duplicate and is counted in `WriteDuplicates`, not as an error: the deterministic id (§3) makes two documents impossible.
4. **Keep the raw payload** (§9.1) when one was given and the run is not a dry run.
   - It runs **before** step 3 so a written GPS fix never points at a missing blob; the name is the content hash, so a retry after a failed write reuses it.
   - A request with nothing new still keeps its payload, once.
5. **Audit.**
   - One entry per request that wrote at least one GPS fix, counts only (`written:<n>`): `telemetry.import` for `Import`, `telemetry.ingest` for `Push` and `Pull`, target `GPS fixes` / the source name, actor = `requestedBy`.
   - Not for a dry run or a no-op.
   - A failed append throws.
6. **Result** (`GpsFixIngestResult`): received, rejected by reason, already stored, to write, written, write duplicates, first and last accepted GPS fix time, raw payload name and bytes kept, elapsed and write time. Counts only.

A **dry run** does steps 1 and 2 and writes nothing, not even the raw payload.

**Out of order, late and repeated delivery** is harmless:

- A GPS fix is keyed by source and source GPS fix id and its time is its own, so a GPS fix older than everything stored is accepted with its original time.
- The same request twice writes nothing the second time.
- Two sources with the same source GPS fix id do not collide (the id starts with the source).

**What each door passes.**

| Door | Kind | `requestedBy` | Raw payload |
|---|---|---|---|
| `tracking import-garmin` (built) | `Import` | `import` | the whole KML file; `--since` becomes `NotBefore` |
| Signal K check-in endpoint (planned) | `Push` | `checkin` | the request body |
| inReach poller (planned) | `Pull` | `poller:<source>` | the feed response |
| Simulator (planned) | `Push` on vessel `sim` | `simulator` | none |

### 9.1 Raw payloads

`IRawPayloadStore` (`PutAsync`, `ExistsAsync`, `OpenReadAsync`, all async, returning `Result<T>`) keeps what a door received, **gzip-compressed and never changed**.
The name is `raw/{source}/{yyyy}/{MM}/{sha256-first-16}.{ext}.gz`:

- the hash is of the **uncompressed** content, so the same file is stored once however often it is imported (`PutAsync` finds it and writes nothing);
- the year and month are the **UTC date of the earliest GPS fix handed to the request** (counted before `NotBefore` leaves any out, so `--since` does not rename the file), or of **receipt** when the request has no GPS fixes;
- `{ext}` is the file name's extension when it is 1 to 8 lower-case letters or digits, else from the content type (`json`, `xml`, `txt`, `csv`), else `bin`.

`rawRef` on each newly written GPS fix is `{name}#{sourceGpsFixId}`.

| Store | Where |
|---|---|
| `InMemoryRawPayloadStore` | Local with `Provider=Memory`, tests |
| `LocalRawPayloadStore` | Local with `Provider=Sqlite`: files under `.nasha-data/localdb/raw` (`Nasha:Storage:RawPath`), written through a temporary file, moved in without overwriting, marked read-only |
| `BlobRawPayloadStore` | Test and Prod: the private `raw` container of `svnashastorage` ([storage §2](../common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only)), created with `If-None-Match: *` so nothing is overwritten |

**Immutability and retention are not settled.**
The `raw` container is declared in [`Infra/modules/storage.bicep`](../../../Infra/modules/storage.bicep) (private; created by the infrastructure deploy in [the deploy runbook](../../guides/deploy.md)) with **no immutability policy**: a locked policy cannot be undone, and how long raw payloads are kept is open ([section 10](#10-planned-not-built)).
Until then "never changed" is enforced by the code (write-once, hash name), not by the platform.

### 9.2 Limits

| Limit | Value |
|---|---|
| GPS fixes per `IGpsFixStore.WriteAsync` call (`GpsFixIngest.ChunkSize`) | 2000 |
| Largest raw payload (`GpsFixIngest.MaxRawPayloadBytes`) | 64 MiB |
| Hash characters in a raw payload name (`RawPayloadName.HashLength`) | 16 |

### 9.3 Where later work plugs in

- **Check-in endpoint, inReach poller, simulator:** each builds `GpsFix`es and a `SourceDescriptor` and calls `IGpsFixIngest`; nothing else in the pipeline changes.
- **`latest` record:** updated by the door from `GpsFixIngestResult.LastGpsFix` when `Written > 0`, or by a new step after step 3; the core does not own it yet.
- **Source events and the source registry:** a registry lookup would sit before step 1 (is this source allowed for this vessel); events are a separate store beside the GPS fixes, written by the door from the parsed payload.
- **Archive job:** reads GPS fixes by day or by `RawRef`; the raw container is its input for re-parsing.

## 10. Planned, not built

Each item belongs to the feature [GPS fix intake](../../features.md#gps-fix-intake) unless it names another.
Every door added later goes through the ingest core (§9) and changes nothing else in the pipeline.

- **inReach poller:** a timer function in `svnasha-fn` that polls the MapShare feed from the last GPS fix time (kind `Pull`), with per-source state (last GPS fix, last success, errors) and a loud failure if it stops.
  - The MapShare password goes in Key Vault and the function reads it with its managed identity. The interval is the setting `Nasha:Tracking:PollMinutes` ([settings reference](../../guides/settings-reference.md#nasha-tracking-pollminutes)), not wired yet.
- **Signal K check-in adapter** ([boat check-in](../../features.md#boat-check-in)): batch ids, late and out-of-order data, and merging position, speed and course, which arrive as separate Signal K paths with slightly different timestamps, into one GPS fix.
- **Simulator source** for the `sim` vessel ([vessels and sale](../../features.md#vessels-and-sale)), and a GPX import if a GPX history turns up.
- **Source registry:** each source's id, kind, vessel and preference order when two sources report the same moment; a lookup before step 1 of the ingest.
- **`latest` record** per source and vessel, so "where is the boat now" never scans; today `GET /api/tracking/latest` reads the newest days ([GPS fix serving §4](gps-fix-serving.md#4-the-latest-gps-fix-api)).
- **Source events** (tracking on or off, an SOS flag) stored apart from GPS fixes, permanent and private; today they are counted and dropped. Message text is never stored.
- **Daily archive job and the TTL:** gzipped day files, safe to re-run for late data, and an alert if it lags behind the TTL; then the TTL (§4) is set and the setting `Nasha:Tracking:FastStoreDays` is wired. Late or out-of-order GPS fixes into an already archived day are handled here.
- **Raw payload retention** and the platform immutability policy on the `raw` container. The Garmin feed is about 2.3 KB of XML per GPS fix, so the options are keeping only new placemarks or a short window of whole responses.
- **Size trial:** about 100,000 synthetic GPS fixes in a throwaway vessel to measure the real storage and RU cost per GPS fix; the trimmed index (§4) is expected to roughly halve write cost. It writes to Azure, so it waits for Navin's approval.
- **Operations:** a monitor for poller health, archive lag and ingest errors, and a runbook line for what to do when a source stops ([monitoring](../../features.md#monitoring-and-diagnostics)).

## 11. Imported history

- **The file:** `.nasha-data/inreach/inreach-navinpai-all.kml` in the private working folder (git-ignored, owner-read only, 17.8 MB), with a `README.txt` beside it giving the download date and the sha256. It holds exact positions and the device id: never commit or publish it. The MapShare password is not stored with it.
- **What it holds:** the whole MapShare history downloaded on 2026-12-10: 7,612 timed GPS fixes in the years 2018, 2019, 2020 and 2025. The mapping is §5.
- **What was loaded:** the 2025 part (`--since 2025-01-01T00:00:00Z`), 6,120 GPS fixes over about three weeks in June and July, locally on 2026-12-10 and in production on 2026-12-11. The splitter turns them into 13 Legs and 13 Stays ([GPS fix processing §5.3](gps-fix-processing.md#53-the-splitter-legstaysplitter)). The 1,492 GPS fixes of 2018 to 2020 are not loaded.
- **Sizes:** a GPS fix is about 230 bytes of JSON, about 38 bytes in an hourly document and about 16 bytes gzipped (the basis of the sizing for ten years at one GPS fix every ten seconds).
