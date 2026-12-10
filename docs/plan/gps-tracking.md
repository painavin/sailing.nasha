# SV Nasha: GPS tracking, working plan

> Status: **DRAFT** (2026-12-10). **A working document: tick a box the moment the work it names is done and verified, add the date and the commit, and add new items as they turn up.** Nothing here is built yet unless it is ticked.
> Covers the boat's position from every source to the maps. Requirements: S1–S11, P5, T2–T5, T8, T10, N4–N7, X1, X7, L8, L9, LP12 ([requirements](../product/requirements.md)). Phases: this pulls parts of [plan](plan.md) Phase 4a and 4b forward; the order change still needs its own decision (see §2). Anchor watch: decision #80.

## 1. How the pieces fit

```
SOURCES               INGEST                STORE                    DETECT                 DERIVED                 DISPLAY
Boat gateway (push)   normalise to one      Cosmos `telemetry`       passages, stays        `logbook`: passages,    PRIVATE: exact live position,
Garmin inReach (pull) PositionFix, dedupe   (hot, TTL) + immutable   (anchor, mooring,      stays, simplified       full tracks, anchor state
Imports (KML/GPX)     by source:fixId       raw payloads in blob     marina), places        tracks, lifetime stats  PUBLIC: region only, after
                                            + daily blob archive     anchor check (server)  public projection      departure + delay, timelapse
```

- **One record for every source:** `PositionFix` (SI units, UTC). Sources differ only in their adapter; push, pull and import all end in the same ingest path.
- **Dedupe:** the document `id` is `{source}:{sourceFixId}` inside the partition `/vesselId` + `/day` (the UTC day **of the fix, never of receipt**), so a repeated fix is a conflict that is ignored.
- **Dates in the database are UTC epoch milliseconds** (a rule being built, see §3.0); the API stays ISO.
- **Raw payloads are always kept** (immutable blob), so any parser can be re-run.
- **Derived data is rebuildable** from the archive and carries the detector's version.
- **Public and private are two outputs**, never one filter over the other; public records live in their own place (see §2).
- **The fix store sits behind an interface**, so Cosmos could be replaced by a time-series database for many boats without touching ingest, the detector or the privacy layer.

## 2. Decisions

| Topic | State | Notes |
|---|---|---|
| Storage tiers: hot Cosmos with a TTL, a daily blob archive kept for good, derived data in `logbook` | **Proposed** | TTL between 30 and 90 days, to be set after the size trial (§3.0). The archive must run, and alert if it lags, before the TTL fires. |
| Partition key `/vesselId` + `/day` (UTC day of the fix) | **Proposed** | Alternatives weighed: `/vesselId` only, vessel + month. Check that one call can delete a whole `sim` vessel's partitions. |
| Deterministic document `id` for dedupe (no unique-key policy) | **Proposed** | Unique-key policies can't change after creation, so we avoid them. |
| Trimmed index on `telemetry` (time and source only) | **Proposed** | Roughly halves storage and write cost; measure first. |
| Public tracks stored separately from private data | **Proposed** | The main leak guard. |
| Dates stored as UTC epoch milliseconds, API unchanged | **Decided** (Navin, 2026-12-10), **in progress** | Decision #81 comes with the change. Telemetry follows the same rule. |
| Anchor watch on the boat, server shows state and runs an independent check that also alerts phones | **Decided**, details open | Decision #80 (written, not yet committed). Open: what the boat sends, the check's rules, whether it alerts at all. |
| Order change: parts of Phase 4 before Phase 4a/4b proper | **To record** | Needs a decision entry (supersedes part of decision #23). |
| Map provider (Q-9) | **Open** | Leaning MapLibre with PMTiles on our own blob storage. |
| Public region size and the delay after departure (Q-2) | **Open** | Defaults: 24 h; named cruising areas, grid squares elsewhere. |
| Retention of raw payloads | **Open** | Garmin's feed is about 2.3 KB of XML per fix, so keep only new placemarks, or a short window of whole responses. |
| Merging Signal K position, speed and course into one fix | **Open** | They arrive as separate paths with slightly different timestamps. |
| Which container holds source events and message texts | **Open** | Permanent, private; message text is never public. |

## 3. Build checklist

Tick order is a guide, not a rule. A layer can start before the one before it is finished, as long as its contract is written down.

### 3.0 Foundations
- [x] Garmin MapShare feed reachable, full history downloaded and kept **outside the repo** (`~/.nasha-data/inreach/`, 7,612 timed fixes, 2018 to 2025, a README beside it; the MapShare password is not stored) (2026-12-10)
- [x] Formats surveyed; the Garmin KML fields understood (2026-12-10)
- [x] Storage sizing for 10 years at 10-second fixes (2026-12-10; the estimate for Cosmos's per-fix overhead still needs measuring)
- [x] Epoch-millisecond date rule built, migration command, docs (decision #81; production and local data migrated 2026-12-10; the audit log was reset; dual-read removal is in progress, decision #83)
- [ ] Decisions in §2 confirmed or changed, then recorded
- [x] `PositionFix` record and the fix-store interface (`Libs/NashaLib/Domain/Tracking/PositionFix.cs`, `Libs/NashaLib/Storage/Fixes/IFixStore.cs`; InMemory, Sqlite and Cosmos stores; contract in [position-data](../architecture/position-data.md), decision #82) (2026-12-10)
- [ ] `telemetry` container in Bicep: **written** in `Infra/modules/cosmos.bicep` (hierarchical key, index on time and source only, no TTL), **not deployed**; deploying needs Navin's approval, and the production import is blocked until then
- [ ] Size trial: about 100,000 synthetic fixes in a throwaway vessel; real storage per fix and RU cost (plan trial 4)
- [ ] Key Vault secret for the MapShare password; the function reads it with its managed identity

### 3.1 Sources
- [x] **Garmin KML parser** (`Libs/NashaLib/Tracking/Garmin/GarminKmlParser.cs`): units to SI, `Id`, events counted and not stored, message text and IMEI never kept (2026-12-10). Four events fall under "Other" and still need a look.
- [x] **Garmin import command** `NashaApp tracking import-garmin` (dry run by default, counts only, idempotent): run locally on 2026-12-10, **6,120 fixes** from 2025-06-15 to 2025-07-06 over 20 days, a repeat writes nothing. Prod import waits for the container. The 2018 to 2020 fixes (1,492) are left out for now (`--since 2025-01-01`). It writes into the hot tier; the plan of going straight to the archive waits for the archive job.
- [ ] **inReach poller**: a timer function in `svnasha-fn` polling the MapShare feed from the last fix time; per-source state (last fix, last success, errors); loud failure if it stops
- [ ] **Signal K check-in adapter** (the T2 endpoint): batch ids, late and out-of-order data, merge of position with speed and course
- [ ] GPX import
- [ ] Simulator source for the `sim` vessel (Q12)
- [ ] PredictWind (LP12), later
- [ ] Source registry: each source's id, kind (push, pull, import), vessel and preference order when two sources report the same moment

### 3.2 Ingest and storage
- [x] **One ingest core for every door** (`IFixIngest`, `Libs/NashaLib/Tracking/Ingest/`, decision #84): validate, skip what is stored, write in chunks, keep the raw payload, audit once per writing request; the Garmin import command now only parses and prints, and a test-only push source proves a second door works through the same code (2026-12-10). Plugs in: check-in endpoint, poller, simulator; `latest`, events and the source registry are separate items below
- [x] Normalise, validate and write fixes with the deterministic id `{source}:{sourceFixId}`; a repeat is ignored, a bad fix is counted with its reason (local stores tested; the Cosmos store ran only against fakes, no emulator)
- [ ] Raw payloads written to immutable blob storage with a `rawRef` on each fix. Built 2026-12-10: content-addressed (sha256), written once, gzipped, `rawRef` set on newly written fixes, in-memory, local and blob stores. Still to do: deploy the private `raw` container (declared in `Infra/modules/storage.bicep`, not deployed), decide the platform immutability policy and retention
- [ ] `latest` document per source and per vessel (so "where is the boat now" never scans)
- [ ] Source events (tracking on or off, SOS flag, texts) stored apart from fixes, permanent and private
- [ ] Daily archive job: gzipped day files, safe to re-run for late data; alert if it lags behind the TTL
- [ ] Late data and gateway catch-up after an outage. Done so far: the Cosmos store writes in transactional batches of up to 100 per partition with back-off on throttling (2026-12-10, tested only against a fake container; a live run into the `sim` vessel is still to do). Still to do: out-of-order and late fixes into an already archived day, once the archive exists
- [ ] Retention rules for raw payloads
- [ ] Deleting a whole simulated vessel in one go

### 3.3 Detection (state machines in `NashaLib/Domain`, injected clock, xUnit tests)
- [ ] Passage detector (departure, arrival, gaps, tracking turned off and on; tested on the 2025 data)
- [ ] Stay detector: anchor, mooring, marina
- [ ] Place naming from the nearest known place; address lookup (source to be chosen)
- [ ] Detector state per vessel with an etag; restart safely; version tag on every derived record
- [ ] Rebuild command: re-run the detector over the archive when its rules change
- [ ] Simulator scenarios for passages and stays

### 3.4 Derived data (`logbook`)
- [ ] Passage and stay records (P5, S8)
- [ ] Simplified tracks per passage, season and lifetime, in blob storage
- [ ] Lifetime stats: miles, nights at anchor, on moorings, in marinas, countries (L9, S8)
- [ ] GPX export of tracks (X1)
- [ ] Trip summary on arrival (P5)

### 3.5 Anchor watch (decision #80)
- [ ] Settle what the boat sends (the Signal K `navigation.anchor.*`, `navigation.state` and `notifications.navigation.anchor` paths are only a proposal)
- [ ] Always record the anchor paths and the alarm history, never filtered by T10
- [ ] Show the anchor state: armed, position, radius, the boat's alarm state (T7)
- [ ] Forward the boat's alarms (N6) and keep their history
- [ ] Server's independent check (rules and thresholds tuned on real tracks, plain state machine with tests, separate agent review), and whether it alerts phones
- [ ] Simulator scenario: anchor drag

### 3.6 Private display
- [ ] Map provider chosen (Q-9) and the base map hosted
- [ ] Live position page for Crew, the Lookout during passages (A8), Editors and the Owner
- [ ] Passage list and passage detail with the track
- [ ] Stays and the lifetime map (S8)
- [ ] Timelapse (S9)

### 3.7 Public display and privacy (safety-critical: separate agent review, tests that prove nothing leaks)
- [ ] Region model and the public delay decided (Q-2)
- [ ] Public projection, computed separately from private data, region only (S2), hysteresis at borders
- [ ] Release after departure plus the delay (S3)
- [ ] Privacy zones with admin screens, tracks trimmed before they enter one (S4)
- [ ] Owner override of the public location (S5)
- [ ] Tests: the exact position never leaks while at anchor, inside a privacy zone, or through any public endpoint, record or file
- [ ] Share links with expiry, password, revoke and a use log (S10)
- [ ] AIS reminder (S11)
- [ ] Public timelapse and the landing-page season track (L8, S9)

### 3.8 Operations
- [ ] Backups of the archive and the off-Azure export with GPX tracks (X3, X5); restore tested
- [ ] Monitoring: poller health, archive lag, ingest errors, "boat gone silent" (N7)
- [ ] Runbook: how to import, rebuild, and what to do when a source stops

## 4. Data we hold

- The Garmin history: `~/.nasha-data/inreach/inreach-navinpai-all.kml` (outside the repo, owner-read only, exact positions, never published). Years covered: 2018, 2019, 2020 and 2025; the 2025 part is 6,120 fixes in about three weeks, which the detector should split into about 13 legs and 13 stays.
- Formats and sizes are in the discussion that led to this plan; the numbers that matter: a fix document is about 230 bytes of JSON, about 38 bytes in an hourly document and about 16 bytes gzipped.

## 5. Log

| Date | What |
|---|---|
| 2026-12-10 | Telemetry store, Garmin parser and import built and tried locally (6,120 fixes). Dates as epoch milliseconds live, data migrated. |
| 2026-12-10 | Document created. Feed reached, history saved, formats and sizing worked out, storage rule for dates decided, anchor watch decided in outline. |
