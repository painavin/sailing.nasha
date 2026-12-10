# Position data: fixes, the telemetry store and the Garmin import

> Status: **DRAFT** (2026-12-10). Owns the position fix contract, the stored `telemetry` document, the id and partition rules, the index and TTL policy, the Garmin KML mapping and the `tracking import-garmin` command. Decision: #82. Requirements: T4, T5, X7 (S2-S6 and S11 govern what is later *shown*, not what is stored). The wider GPS feature is planned in [../plan/gps-tracking.md](../plan/gps-tracking.md).
> The container is declared in [`Infra/modules/cosmos.bicep`](../../Infra/modules/cosmos.bicep) and is **not deployed yet**; nothing here has run against Azure.

## 1. The fix

`NashaLib.Domain.Tracking.PositionFix` ([`Libs/NashaLib/Domain/Tracking/PositionFix.cs`](../../Libs/NashaLib/Domain/Tracking/PositionFix.cs)) is an immutable record, pure, with no I/O.

| Field | Meaning |
|---|---|
| `VesselId` | `nasha` or `sim` (X7). |
| `Source` | A name such as `inreach-1`: lower-case letters, digits, `-`, `_`. Configurable per device. |
| `SourceKind` | `Push` (the boat sent it), `Pull` (we fetched it), `Import` (a one-off load of history). |
| `SourceFixId` | The source's own id for the fix (Garmin's `Id`). 1 to 100 characters, none of `/ \ ? #` or control characters. |
| `Time` | The moment of the fix, a `DateTimeOffset` in UTC (Q3). Never the time we received it. |
| `Latitude`, `Longitude` | WGS 84 degrees, finite, within 90 and 180. |
| `AltitudeM?` | Metres. |
| `SogMps?` | Speed over ground in **metres per second** (the SI unit Signal K uses). |
| `CogDegTrue?` | Course over ground in degrees true, 0 to 360. |
| `Valid` | The source said the fix was good. |

There is deliberately **no receipt time, no device id (IMEI) and no message text** on a fix. Source events (tracking turned on, a quick text) are not fixes and are not stored (decision #82).

`PositionFix.Check()` returns a validation `Error` for a fix that breaks these rules, including a time before 1970 (the stored time is epoch milliseconds). `IsInFuture(now)` is true for a fix later than `now` plus `MaxFutureSkew` (one day); the import leaves those out and counts them.

## 2. The stored document

One Cosmos item per fix ([`Libs/NashaLib/Storage/Fixes/FixDocument.cs`](../../Libs/NashaLib/Storage/Fixes/FixDocument.cs)); the Sqlite store keeps the same JSON as a row body. System.Text.Json, camelCase, enums as names. `time` is written as a `long` by `FixDocument` itself, **not** through `StorageJson`'s date converter, so it stays a JSON integer.

Synthetic example (invented position in the open South Indian Ocean):

```json
{
  "id": "inreach-1:1001",
  "vesselId": "nasha",
  "day": "2025-06-15",
  "type": "fix",
  "source": "inreach-1",
  "sourceKind": "import",
  "sourceFixId": "1001",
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

`rawRef` is always `null` for now; it will point at the raw-payload blob when that store exists.

## 3. Id, partition and the day

- **`id` = `{source}:{sourceFixId}`**, deterministic. It is the dedupe key: writing the same fix again is a conflict that is counted and ignored (a 409 in Cosmos). There is **no unique-key policy**, because the id already is unique within a partition.
- **Partition key: hierarchical `/vesselId` + `/day`** (Bicep `kind: 'MultiHash'`, version 2). `day` is the **UTC date `yyyy-MM-dd` of the fix's own `time`**, never of when it was received.
- **Why the day comes from the fix time.** A retried or late-delivered fix (a Garmin message that arrives hours later, a re-import of 2025 history today) must land in the partition it always did, or the same fix would be stored twice under two days and the id would no longer dedupe it. It also keeps one day's track in one logical partition, which is the unit the history views read.
- **Consequence.** Uniqueness is per vessel, day and id. A source gives one time per fix id, so the same fix always has the same day. The Sqlite primary key is `(vessel_id, day, id)` and the in-memory key the same, so all three stores behave alike.
- A read by vessel and time range goes across that vessel's days (a partition-key prefix in Cosmos) and is ordered by `time`, then by id.

## 4. Index and TTL

- **Index policy:** only `/time/?` and `/source/?` are indexed; `/*` is excluded. Writes stay cheap (the container shares the database's 1000 RU/s with `logbook`) and the only queries are by time range and source. `day` and `vesselId` are partition-key paths. Counting by day is therefore a projection scan done in `CosmosFixStore`, meant for diagnostics, not a hot path.
- **No TTL, item or default, for now.** The archive tier that would make expiry safe does not exist yet, and imported history must never expire. Adding a TTL later is a new decision (it supersedes #82's rule) and must come with the archive.

## 5. Garmin KML mapping

[`Libs/NashaLib/Tracking/Garmin/GarminKmlParser.cs`](../../Libs/NashaLib/Tracking/Garmin/GarminKmlParser.cs) streams the MapShare KML with `XmlReader` (DTDs prohibited) and turns each `Placemark` into a fix or a counted skip. Values in the file are text with units attached.

| KML | Fix field | Rule |
|---|---|---|
| `TimeStamp/when` (ISO UTC `2025-06-15T22:08:45Z`) | `Time` | The only time used. The 12-hour `Time UTC` / `Time` text is ignored. |
| `ExtendedData/Data[@name=Id]` | `SourceFixId` | Required, unique within the file. |
| `Point/coordinates` (`lon,lat,alt`) | `Longitude`, `Latitude` | Finite and in range; the third value is ignored. |
| `Data[@name=Elevation]` (`51.08 m from MSL`) | `AltitudeM` | Metres. |
| `Data[@name=Velocity]` (`0.0 km/h`) | `SogMps` | km/h divided by 3.6. Negative is bad. |
| `Data[@name=Course]` (`0.00 ° True`) | `CogDegTrue` | Degrees, 0 to 360. |
| `Data[@name=Valid GPS Fix]` | `Valid` | Only `True` is kept; anything else is skipped. |
| `Data[@name=Event]` | source event (kind only) | Counted by kind, never stored. |
| `IMEI`, `Text`, `Name`, `Note`, `Latitude`, `Longitude`, `Device ...` | not read | Never copied out of the XML. |

A missing or empty speed, course or elevation is `null`. A present one that is not a number with exactly its unit is a skip (`BadNumber`).

**Every placemark that does not become a fix is counted with a reason** (`GarminSkipReason`): `TrackLine` (the trailing `LineString`), `NoTimestamp`, `BadTimestamp`, `InvalidGpsFix`, `MissingId`, `BadCoordinates`, `CoordinatesOutOfRange`, `BadNumber`, `DuplicateInFile`. Placemarks read always equals fixes plus skips. Event kinds: `TrackingMessage`, `TrackingInterval`, `TrackingTurnedOn`, `TrackingTurnedOff`, `LocationReceived`, `QuickText`, `Other`.

## 6. The stores

`IFixStore` ([`Libs/NashaLib/Storage/Fixes/IFixStore.cs`](../../Libs/NashaLib/Storage/Fixes/IFixStore.cs)): write a batch (returns written and duplicate counts), read a vessel's fixes in a time range (oldest first, optional source), count by source and day, delete a vessel's fixes (the simulator's reset), and check that the store is ready. A bad fix refuses its whole batch with a validation error.

| Store | Where | Notes |
|---|---|---|
| `InMemoryFixStore` | Local with `Provider=Memory`, tests | |
| `SqliteFixStore` | Local with `Provider=Sqlite` | A `fixes` table in the same file as the logbook (`.local/nasha.db` by default); the existing tables are untouched. |
| `CosmosFixStore` | Test and Prod | Container `telemetry` in the `nasha` database (`StorageOptions.TelemetryContainer`). Never creates the container: `CheckReadyAsync` returns NotFound if it is missing. |

They are registered in `NashaStorageServices` and follow `Nasha:Storage:Provider` like the logbook stores.

### How `CosmosFixStore` writes

Writing one document per request was bound by round-trip latency (measured 2026-12-10: 6,120 fixes in about 10 minutes, about 10 a second, with no 429s and 35% of the 1000 RU/s at peak). So a store call is grouped by partition (vessel and the fix's UTC day), and each partition is sent as **Cosmos transactional batches** (`CreateTransactionalBatch` on the partition key, `CreateItemStream` per fix, through the `IFixContainer.CreateBatchAsync` seam).

- **Batch size:** up to 100 operations and 1.5 MB of serialised JSON per batch (the service allows 100 and 2 MB; a fix is about 0.3 KB, so the count is the usual limit). A day of 718 fixes is 8 requests instead of 718. A lone fix goes as a plain create.
- **Parallelism:** up to 8 partitions at once; the batches of one partition run one after another.
- **A batch is atomic.** If any fix in it is a duplicate, Cosmos fails the whole batch (409 on that operation, 424 on the rest) and writes nothing. The store then **redoes that batch one document at a time**, counting each 409 as a duplicate. This is safe because nothing from the failed batch was written, and correct because every fix is either created or answered with a 409. The cost is paid only when duplicates exist.
- **A rerun.** After a batch turns out to be wholly duplicates, the next batches of that partition skip the batch request and go straight to per-document creates, so a rerun costs one failed batch per partition plus one request per fix (the same as before batching), not a failed batch per 100. The import command avoids even that: it already reads what is stored and sends only the fixes not found, so a second `--apply` makes no write requests.
- **Throttling:** a 429 on a batch is waited out for the service's `x-ms-retry-after-ms` and the same batch is sent again. Past the retry limit the call throws and says how many fixes were written first; a rerun carries on from there.
- **Not exercised against Cosmos.** There is no Cosmos emulator here: the batch rules are tested against a fake container that models atomicity (409 on the first duplicate, all-or-nothing, 100-operation limit). The SDK call in `CosmosFixContainer.CreateBatchAsync` is checked only after deployment.

The Sqlite store writes a whole call inside one transaction (and `INSERT OR IGNORE`, so a duplicate is counted and skipped); the in-memory store is unchanged.

Limits (constants on `CosmosFixStore`, `PositionFix` and `ImportGarminCommand`):

| Limit | Value |
|---|---|
| Operations per transactional batch | 100 |
| Serialised size per batch | 1.5 MB |
| Throttle retries per request (then it throws and a rerun carries on) | 6 |
| Wait when the service gives none, and the longest wait | 1 s, 30 s |
| Partitions written in parallel | 8 |
| Fixes per store call in the import | 2000 |
| A fix this far ahead of the clock is "in the future" | 1 day |
| Longest source or fix id | 100 characters |

## 7. `NashaApp tracking import-garmin`

```
NashaApp tracking import-garmin --file <path> [--source inreach-1] [--vessel nasha] [--since 2025-01-01T00:00:00Z] [--apply]
```

- **Dry run by default.** It prints counts only: placemarks read, skipped by reason, valid fixes, before `--since`, in the future, fixes in range, the first and last fix **time**, events by kind (counted, not stored), already in the store, and what would be written. It never prints a position, a distance, the device id or message text.
- `--apply` writes with source kind `Import` and appends one audit entry (X4) with counts only: action `telemetry.import`, target `fixes` / the source name, `written:<n>`.
- **Idempotent.** A second `--apply` writes nothing, because the ids already exist (they are not even sent). The summary ends with the write time and fixes sent per second (counts and timings only).
- **Production.** `--env prod` uses the same guard as the other verbs: your own Azure sign-in, the typed `prod` confirmation, and (for `--apply`) the owner object id check. Because the prod `telemetry` container is not deployed yet, a missing container stops the run with an error and **creates nothing**.
- `--since` must be a UTC time (`...Z`). A file that is not well-formed KML is a validation error that never quotes the file.
- **Run locally** against a copy of the database: `Nasha__Storage__Provider=Sqlite Nasha__Storage__SqlitePath=<copy under .local>` then `dotnet Build/bin/NashaApp/Debug/net11.0/NashaApp.dll tracking import-garmin --file <kml> --since 2025-01-01T00:00:00Z` (dry run), then add `--apply`. The KML holds exact positions and a device id: keep it outside the repo.

## 8. Tests

`Tests/NashaLib.Tests/Tracking/`: `GarminKmlParserFacts` (conversions, skips, events, no device id or text in the result), `PositionFixFacts` (id, UTC day and midnight edges, epoch milliseconds, checks), `FixStoreContract` (run on InMemory and Sqlite), `CosmosFixStoreFacts` (partition key, id, batch sizes and request counts, duplicates at the start, middle and end of a batch, the rerun path, 429 retry and the written count in its error, queries, the Bicep policy; **no Cosmos emulator is available, so nothing runs against a real container**), `ImportGarminFacts` (dry run, apply, rerun, `--since`, the production guard, output without positions). All inputs are synthetic KML built in `GarminKmlFixtures`.
