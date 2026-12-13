# SV Nasha: GPS tracking, working plan

> Status: **DRAFT** (2026-12-11).
> **A working document: tick a box the moment the work it names is done and verified, add the date and the commit, and add new items as they turn up.**
> Nothing here is built yet unless it is ticked.
> Covers the boat's position from every source to the maps.
> Requirements: S1–S11, P5, T2–T5, T8, T10, N4–N7, X1, X7, L8, L9, LP12 ([requirements](../product/requirements.md)).
> Phases: this pulls parts of [plan](plan.md) Phase 4a and 4b forward; the order change still needs its own decision (see §2).
> Anchor watch: decision #80.

## 1. How the pieces fit

```mermaid
flowchart LR
    subgraph SRC["Sources"]
        s1["Boat gateway (push)"]
        s2["Garmin inReach (pull)"]
        s3["Imports (KML, GPX)"]
    end
    subgraph ING["Ingest"]
        i1["Normalise to one GpsFix, dedupe by source:gpsFixId"]
    end
    subgraph STO["Store"]
        t1[("Cosmos telemetry (no TTL for now)")]
        t2[("Immutable raw payloads in blob")]
        t3[("Daily blob archive (not built)")]
    end
    subgraph DET["Detect"]
        d1["Passages, stays (anchor, mooring, marina), places"]
        d2["Anchor check (server)"]
    end
    subgraph DER["Derived"]
        r1[("logbook: passages, stays, simplified tracks, lifetime stats")]
        r2["Public projection"]
    end
    subgraph DIS["Display"]
        p1["Private: exact live position, full tracks, anchor state"]
        p2["Public: region only, after departure plus delay, timelapse"]
    end
    s1 --> i1
    s2 --> i1
    s3 --> i1
    i1 --> t1
    i1 --> t2
    t1 -.-> t3
    t1 --> d1
    t1 --> d2
    d1 --> r1
    r1 --> r2
    r1 --> p1
    d2 --> p1
    r2 --> p2
```

In words:

- Sources are the boat gateway (push), Garmin inReach (pull) and imports (KML, GPX).
- Ingest normalises every source to one `GpsFix` and dedupes by `source:gpsFixId`.
- The store holds the GPS fixes in the Cosmos `telemetry` container (no TTL for now, [position data §4](../architecture/position-data.md#4-index-and-ttl)) and the immutable raw payloads in blob. A daily blob archive is planned, not built.
- Detection finds passages, stays (anchor, mooring, marina) and places, and runs the anchor check on the server.
- Derived data lives in `logbook`: passages, stays, simplified tracks and lifetime stats, plus the public projection.
- The private display shows the exact live position, full tracks and anchor state. The public display shows the region only, after departure plus the delay, and the timelapse.

- **One record for every source:** `GpsFix` (SI units, UTC). Sources differ only in their adapter; push, pull and import all end in the same ingest path.
- **Dedupe:** the document `id` is `{source}:{sourceGpsFixId}` inside the partition `/vesselId` + `/day` (the UTC day **of the GPS fix, never of receipt**), so a repeated GPS fix is a conflict that is ignored.
- **Dates in the database are UTC epoch milliseconds** (a rule being built, see §3.0); the API stays ISO.
- **Raw payloads are always kept** (immutable blob), so any parser can be re-run.
- **Derived data is rebuildable** from the archive and carries the detector's version.
- **Public and private are two outputs**, never one filter over the other; public records live in their own place (see §2).
- **The GPS fix store sits behind an interface**, so Cosmos could be replaced by a time-series database for many boats without touching ingest, the detector or the privacy layer.

## 2. Decisions

| Topic | State | Notes |
|---|---|---|
| Storage tiers: hot Cosmos with a TTL, a daily blob archive kept for good, derived data in `logbook` | **Proposed** | The planned TTL is 90 days ([position data §4](../architecture/position-data.md#4-index-and-ttl), decision #118); not set, it comes with the archive. The archive must run, and alert if it lags, before the TTL fires. |
| Partition key `/vesselId` + `/day` (UTC day of the GPS fix) | **Proposed** | Alternatives weighed: `/vesselId` only, vessel + month. Check that one call can delete a whole `sim` vessel's partitions. |
| Deterministic document `id` for dedupe (no unique-key policy) | **Proposed** | Unique-key policies can't change after creation, so we avoid them. |
| Trimmed index on `telemetry` (time and source only) | **Proposed** | Roughly halves storage and write cost; measure first. |
| Public tracks stored separately from private data | **Proposed** | The main leak guard. |
| Dates stored as UTC epoch milliseconds, API unchanged | **Decided** (Navin, 2026-12-10), **in progress** | Decision #81 comes with the change. Telemetry follows the same rule. |
| Anchor watch on the boat, server shows state and runs an independent check that also alerts phones | **Decided**, details open | Decision #80 (written, not yet committed). Open: what the boat sends, the check's rules, whether it alerts at all. |
| Order change: parts of Phase 4 before Phase 4a/4b proper | **To record** | Needs a decision entry (supersedes part of decision #23). |
| Map provider (Q-9): **MapLibre GL JS** with the basemap as **PMTiles** (OpenStreetMap data, Protomaps build) in a **private** blob container, read with short-lived read-only tokens from NashaApi (user-delegation SAS, rate-limited) | **Decided** (Navin, 2026-12-10); decision #86 | First region: Florida and the Bahamas. Public read was rejected: anyone could hotlink the file and we would pay the egress. |
| Maps sit behind one narrow `TrackMap` interface (GeoJSON and our own types in, no MapLibre types out); MapLibre is the only implementation for now, Azure Maps or Google can be added later | **Decided** (2026-12-10) | Only one provider is live in production; privacy trimming stays on the server. |
| Where we are page layout: **Prototype C** (2026-12-10): the real site header and tabs, the **Season card** and **Privacy card** kept from today's page, the **Live card** and **Passage cards** from prototype B, the **Map card** and **Play the voyage card** from prototype A. Crew view: Live card on top, then the Map and Play cards beside the Passage cards, the Season and Privacy cards with less emphasis. Public view: Season card first, then the Privacy card and the Map card (region and delayed passages only), with the Passage and Play cards. Phones are one column. | **Decided** (Navin, recommended options) | Settled: the public view keeps the Passage and Play cards over delayed, trimmed passages; the Season card stays in the crew view; "Follow on map" stays on the Live card and the demo button does not; the page heading stays the same for crew and public. Prototype code is throwaway and is deleted once the real build merges. |
| A small public basemap for the public view, with the full file for crew only | **Rejected** (Navin, 2026-12-10) | One basemap file for everyone. Egress is covered by the alert and the monthly budget (§3.9 notes the hosting). Revisit only if abuse shows up. |
| **Lifetime stats on Home and Stats (L9, S8):** computed on the server and stored (one derived record), served by a public endpoint, fetched by the browser (not built into the page), counting live data with no delay (decision #98); "lifetime" starts at the first real Nasha data (the start date is a setting, no backfill); all six counters show at once, and those without a detector yet show 0 until it is built | **Decided** (Navin, 2026-12-10) | Definitions: **a night is a local midnight** (boat time zone) spent in a stay; **a passage is a journey between two places with no night in between**, so a lunch stop at anchor is a stay but does not split a passage. Manual correction of stays and kinds belongs to the later editing work. Countries: not decided (see §3.4). |
| Public delay after departure (Q-2, S3) | **Decided**: **configurable** (the default is in the [settings reference](../guides/settings-reference.md)) | Named cruising areas, grid squares elsewhere, still open. The value is a setting, not a constant (§3.9). |
| Public passages: every past passage is public by default (after the delay, privacy zones trimmed); the Owner can set each passage's visibility from the admin page, which comes later | **Decided** (Navin, 2026-12-10) | The newest Leg and any open Leg are never public, and a Leg near the boat is held back, so a published end never shows where we are (S2, S3); with the delay at 0 they show too (decision #98). |
| Retention of raw payloads | **Open** | Garmin's feed is about 2.3 KB of XML per GPS fix, so keep only new placemarks, or a short window of whole responses. |
| Merging Signal K position, speed and course into one GPS fix | **Open** | They arrive as separate paths with slightly different timestamps. |
| Which container holds source events and message texts | **Open** | Permanent, private; message text is never public. |
| Vocabulary: a **Passage** is a whole journey (for example BVI to Fort Lauderdale); it is made of **Segments**; a Segment is a **Leg** (underway) or a **Stay** (anchor, mooring, marina or other) | **Proposed** (2026-12-10) | Raw GPS fixes in, Segments out of the detector, Passages grouped from Segments. |
| Derived data is **versioned and rebuildable** from the GPS fixes; everything a person edits (names, grouping, stay kind, people aboard, photos) is kept apart and survives a rebuild | **Proposed** | A new detector version never destroys an edit. |
| Where derived data lives: Segments and Passages as records in the `logbook` container (`type` segment, passage); simplified tracks as blobs in a new private container | **Proposed** | The blob container name and the public-track location are still to choose. |
| Libraries: NetTopologySuite (geometry, simplification, spatial index), NetTopologySuite.IO.GPX, GeoTimeZone; our own small stay-point detector; Open-Meteo for wind and waves first | **Proposed** | Details and checks in §3.3a. |
| First iteration: run the real pipeline with an **empty detector** (D0) and show the track on a map | **Proposed** | The structure comes first, the clever parts are added on top. |

## 3. Build checklist

Tick order is a guide, not a rule. A layer can start before the one before it is finished, as long as its contract is written down.

### 3.0 Foundations
- [x] Garmin MapShare feed reachable, full history downloaded and kept **outside the repo** (`~/.nasha-data/inreach/`, 7,612 timed GPS fixes, 2018 to 2025, a README beside it; the MapShare password is not stored) (2026-12-10)
- [x] Formats surveyed; the Garmin KML fields understood (2026-12-10)
- [x] Storage sizing for 10 years at 10-second GPS fixes (2026-12-10; the estimate for Cosmos's per-GPS-fix overhead still needs measuring)
- [x] Epoch-millisecond date rule built, migration command, docs (decision #81; production and local data migrated 2026-12-10; the audit log was reset; dual-read removal is in progress, decision #83)
- [ ] Decisions in §2 confirmed or changed, then recorded
- [x] `GpsFix` record and the GPS fix store interface
  - Files: `Libs/NashaLib/Tracking/Domain/GpsFix.cs`, `Libs/NashaLib/Tracking/Storage/IGpsFixStore.cs`; InMemory, Sqlite and Cosmos stores.
  - Contract in [position-data](../architecture/position-data.md), decision #82) (2026-12-10)
- [ ] `telemetry` container in Bicep
  - **Written** in `Infra/modules/cosmos.bicep` (hierarchical key, index on time and source only, no TTL), **not deployed**.
  - Deploying needs Navin's approval, and the production import is blocked until then
- [ ] Size trial: about 100,000 synthetic GPS fixes in a throwaway vessel; real storage per GPS fix and RU cost (plan trial 4)
- [ ] Key Vault secret for the MapShare password; the function reads it with its managed identity

### 3.1 Sources
- [x] **Garmin KML parser** (`Libs/NashaLib/Tracking/Sources/Garmin/GarminKmlParser.cs`)
  - Units to SI, `Id`, events counted and not stored, message text and IMEI never kept (2026-12-10).
  - Four events fall under "Other" and still need a look.
- [x] **Garmin import command** `NashaApp tracking import-garmin` (dry run by default, counts only, idempotent)
  - Run locally on 2026-12-10, **6,120 GPS fixes** from 2025-06-15 to 2025-07-06 over 20 days, a repeat writes nothing.
  - Prod import waits for the container.
  - The 2018 to 2020 GPS fixes (1,492) are left out for now (`--since 2025-01-01`).
  - It writes into the hot tier; the plan of going straight to the archive waits for the archive job.
- [ ] **inReach poller**: a timer function in `svnasha-fn` polling the MapShare feed from the last GPS fix time; per-source state (last GPS fix, last success, errors); loud failure if it stops
- [ ] **Signal K check-in adapter** (the T2 endpoint): batch ids, late and out-of-order data, merge of position with speed and course
- [ ] GPX import
- [ ] Simulator source for the `sim` vessel (Q12)
- [ ] PredictWind (LP12), later
- [ ] Source registry: each source's id, kind (push, pull, import), vessel and preference order when two sources report the same moment

### 3.2 Ingest and storage
- [x] **One ingest core for every door** (`IGpsFixIngest`, `Libs/NashaLib/Tracking/Ingest/`, decision #84)
  - It does these steps: validate, skip what is stored, write in chunks, keep the raw payload, audit once per writing request.
  - The Garmin import command now only parses and prints, and a test-only push source proves a second door works through the same code (2026-12-10).
  - Plugs in: check-in endpoint, poller, simulator; `latest`, events and the source registry are separate items below
- [x] Normalise, validate and write GPS fixes with the deterministic id `{source}:{sourceGpsFixId}`; a repeat is ignored, a bad GPS fix is counted with its reason (local stores tested; the Cosmos store ran only against fakes, no emulator)
- [ ] Raw payloads written to immutable blob storage with a `rawRef` on each GPS fix
  - Built 2026-12-10: content-addressed (sha256), written once, gzipped, `rawRef` set on newly written GPS fixes, in-memory, local and blob stores.
  - Still to do: confirm the private `raw` container (declared in `Infra/modules/storage.bicep`) is deployed, decide the platform immutability policy and retention
- [ ] `latest` document per source and per vessel (so "where is the boat now" never scans)
- [ ] Source events (tracking on or off, SOS flag, texts) stored apart from GPS fixes, permanent and private
- [ ] Daily archive job: gzipped day files, safe to re-run for late data; alert if it lags behind the TTL
- [ ] Late data and gateway catch-up after an outage
  - Done so far: the Cosmos store writes in transactional batches of up to 100 per partition with back-off on throttling (2026-12-10, tested only against a fake container; a live run into the `sim` vessel is still to do).
  - Still to do: out-of-order and late GPS fixes into an already archived day, once the archive exists
- [ ] Retention rules for raw payloads
- [ ] Deleting a whole simulated vessel in one go

### 3.3 Detection and derived data (state machines in `NashaLib/Domain`, injected clock, xUnit tests)

**What is built is described, rule by rule, in [GPS fix processing](../architecture/gps-fix-processing.md); this plan keeps the ladder and what is not built.**

**The idea.** Raw GPS fixes go through a fixed pipeline, and every later feature is a new stage or a new detector version added on top, never a rewrite.

```mermaid
flowchart LR
    a["Raw GPS fixes"] --> b["Clean (outliers)"]
    b --> c["Motion: moving or stopped (hysteresis)"]
    c --> d["Segments: Leg, Stay (stay points)"]
    d --> e["Classify stays (places)"]
    e --> f["Passages (grouping)"]
    f --> g["Enrich (weather, people, photos)"]
    g --> h["Derived store"]
    h --> i["API"]
    i --> j["Map"]
```

In words: raw GPS fixes are cleaned of outliers, labelled moving or stopped (with hysteresis), split into Legs and Stays (stay points), the stays are classified into places, grouped into passages, enriched with weather, people and photos, written to the derived store, and served through the API to the map.

**Metrics we keep** (a Segment first, rolled up into a Passage, then lifetime stats):
- Now:
  - Start and end time and place, duration, moving time and stopped time.
  - Distance along the track (geodesic, nautical miles), straight-line distance, average and maximum speed over ground, average course.
  - Number of GPS fixes, gaps and tracking-off intervals.
- Passage roll-ups: totals, days and nights by kind (anchor, mooring, marina), countries, number of Segments.
- Later: wind (speed minimum, average and maximum, direction, true wind angle), waves (height, period, direction), engine hours, solar, battery; people aboard; photos.

**Derived records** are small:
- A Segment record (kind, optional stay kind, times, places, the metrics above, the detector version, a reference to its simplified track).
- A Passage record (its Segments in order, the roll-ups, name, people, notes).
- A conditions record per Segment (source and version, so a measured value and a reanalysis value can sit side by side).

**The ladder** (each rung is a separate piece of work, started small):
- [x] **D0 Structure** (built 2026-12-10, [passage log guide](../guides/passage-log.md)).
  - `Segment` record and metrics (Domain); the leg and stay splitter (`ILegStaySplitter`).
  - `ISegmentStore` (Cosmos in `logbook`, Sqlite, InMemory).
  - A processor (`PassageLogProcessor`) that reads the position log through `IGpsFixStore`, splits it and writes Segments, safe to run twice.
  - `NashaApp tracking process` (dry run by default, `--apply`, `--rebuild`).
  - `GET /api/tracking/segments` (private roles only) with each Leg's track as GeoJSON.
  - **Not built from the original wording:** the simplified track blob, and the site showing Segments on a map.
  - Tests: the same GPS fixes give the same Segments, a rerun changes nothing, a new splitter version replaces the old output cleanly.
- [x] **D1 Motion and stays** (built 2026-12-10).
  - Moving versus stopped from speed with hysteresis.
  - An outlier gate for GPS jumps (a gate, not a filter).
  - Gap handling when tracking is off (a silent gap with the boat slower than the moving speed across it is a stop; a Stay needs a local midnight).
  - The stay-point algorithm (Li et al.) to produce Legs and Stays; every threshold a setting.
  - Tested on synthetic GPS fixes shaped like the 2025 trip (13 legs and 13 stays, exact).
  - Real history: counts compared by Navin (pending).
  - **Not built:** simulator scenarios for passages and stays.
- [ ] **D2 Classify stays and name places.**
  - **Built first (open item #75, 2026-12-12):** every Stay has a kind (Anchor, Mooring, Marina; Marina by default, from `StayKindDetector`, the one place the guess is made) and the Owner can set it; the public answer carries the Stays that pass the Leg rules; the three night counters count the stored Stays by kind ([GPS fix processing §6.10](../architecture/gps-fix-processing.md#610-stays-in-the-public-answer), decisions #107 and #108). The detector that replaces the default guess is still to build.
  - A small `places` registry (marinas, anchorages, mooring fields, the home berth; the same registry feeds the privacy zones of S4).
  - A Stay becomes Anchor, Mooring, Marina or Other from the place it is in and how the boat sat.
  - Nights counted by local midnight with the boat's time zone (Q3); nearest place name and country.
  - Later the boat's own `navigation.state` (anchored, moored) overrides.
- [ ] **D3 Passages.**
  - Group Segments into Passages (rules proposed to Navin, and an editor can merge, split, rename and regroup).
  - Roll-ups: days and nights by stay kind, distance, duration, Segment count.
  - The edits are stored apart so a rebuild keeps them.
- [ ] **D4 Conditions.** `IConditionsSource`:
  - Wind and waves sampled along each Segment's track, stored with their source and version.
  - Open-Meteo first (reanalysis for the past, forecast ahead).
  - The boat's own sensors (Signal K environment.wind) when they exist and preferred over reanalysis.
- [ ] **D5 People and photos.**
  - People aboard per Passage (set by an editor first; later from float plans N9 and the crew records).
  - Photos matched to Segments by their capture time and position (the logbook already stores a photo's capture time and position as separate data, decision #58), shown on the map as an optional layer for private roles.
  - Photos on public maps follow S7 and S2.
- [ ] **D6 Roll-ups and exports.** Lifetime stats and the season track (L9, S8); GPX export (X1); the trip summary on arrival (P5).
- [ ] **D7 Public projection.** See §3.7: a separately computed, delayed, region-only output; never a filter over the private data.
- [ ] **D8 Incremental processing.**
  - The **trigger is built (2026-12-10, [passage log §9](../guides/passage-log.md#9-processing-new-positions-d8))**: no timer; new GPS fixes request one queued run per vessel after a delay setting, which runs the passage log and the lifetime stats in order (the public passages are computed when asked, decision #103).
  - **Built since (open item #86, decision #111):** a run from new GPS fixes restarts at a stored segment and reads only from there; the button, the CLI and `--rebuild` still read everything. **Not built:** splitter state per vessel with an etag.

### 3.3a Libraries investigated (2026-12-10)

| Need | Option found | Verdict |
|---|---|---|
| Geometry, simplification, bounding boxes, spatial index for nearest-place lookups | **NetTopologySuite** 2.6.0 (278 million downloads, verified, NTS team): `DouglasPeuckerSimplifier`, `TopologyPreservingSimplifier`, `STRtree`, `Envelope` | Use. Its lengths are planar, so not for nautical miles. |
| GPX read and write (X1) | **NetTopologySuite.IO.GPX** 1.1.1 (259 thousand, verified) | Use. |
| GeoJSON for the map | **NetTopologySuite.IO.GeoJSON** 4.0.0 (23 million, verified), or plain `System.Text.Json` for a LineString | Decide at D0; the plain form is enough for tracks. |
| Distance and bearing on the earth | **Geodesy** 4.1.0 (562 thousand, one maintainer, licence still to check), or a short haversine/Vincenty function in `Domain` checked against published values. The NuGet `GeographicLib` 2.5.0 is the C++ build, not a .NET API (1.5 thousand downloads), so it is not suitable. | Decide at D0; either is small. State the accuracy we accept. |
| Time zone from a position (nights by the boat's local midnight, Q3) | **GeoTimeZone** 7.0.0 (16 million, MIT, netstandard2.0 and net8 to net10, offline data) | Use. |
| Stay-point detection and clustering | No maintained .NET library found; the known tools are Python (MovingPandas, scikit-mobility). The algorithm is classic (Li et al., 2008) | Write it ourselves in `Domain` with tests (about 100 lines). |
| Smoothing and outliers | A speed gate first; **Math.NET Numerics** 6.0.0-beta2 (85 million, verified) if a filter is ever needed | Start with the gate. |
| Places and country data | Datasets, not libraries: NGA World Port Index (public domain), OpenStreetMap marinas and anchorages (ODbL), Natural Earth countries (public domain), Marine Regions exclusive economic zones (CC-BY) | Seed a small `places` set; no live geocoder (Nominatim forbids bulk use). |
| Wind and waves | **Open-Meteo** Marine and Archive (ERA5) JSON APIs, free for non-commercial use with attribution; NOAA WaveWatch III and GFS (GRIB2, no good .NET reader); Copernicus ERA5 (account, queued downloads) | Open-Meteo first behind `IConditionsSource`. **Not tested**: the sandbox blocks `open-meteo.com` (403 from its proxy). Navin can allow `marine-api.open-meteo.com`, `archive-api.open-meteo.com` and `api.open-meteo.com` if he wants a prototype checked. |
| Maps | **MapLibre GL JS** (BSD) with **PMTiles** on our own blob storage; alternatives MapTiler and Azure Maps; overlays OpenSeaMap (ODbL) and NOAA charts (public domain) | Q-9 is still open; this is the leaning. |
| Photo position and time | `exifr` already in the site; the capture time and position are stored apart (decision #58, `AttachmentCapture`) | Use what exists; the server does not read EXIF. |

Not yet checked: the licence of Geodesy, and the target frameworks of NetTopologySuite and its IO packages against net11 (they are netstandard-based); both are for D0 to confirm in a build.

### 3.4 Derived data details
- [ ] Segment and Passage records and the processor are D0 and D3 above; this section keeps the parts that are not tied to a rung:
- [ ] Simplified tracks per Segment, Passage, season and lifetime, in private blob storage (the public ones are separate, §3.7)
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
- [x] Map provider chosen (Q-9): MapLibre with PMTiles, private container with tokens, Florida and the Bahamas first
- [ ] `TrackMap` interface and the MapLibre implementation (first iteration: the BVI to Fort Lauderdale passage on a basic map, local data only; a Crew-only view)
- [ ] Basemap data: extract Florida and the Bahamas with the `pmtiles` CLI (`brew install pmtiles`) into `.nasha-data/basemap/`, glyphs and sprites beside it, served by NashaWeb with range requests
- [ ] Basemap hosting: private `basemap` container (Bicep, Navin approves the deploy), token endpoint in NashaApi, upload from the dev box
- [ ] Where we are page built to Prototype C (card names: Season, Privacy, Live, Passage, Map, Play)
  - The crew view now reads the stored segments (Legs as lines, every Stay as a marker with its radius, found-across-a-gap Stays dashed and approximate, no stay rows in the list).
  - Stored passages come later
- [x] Live position page for Crew, the Lookout (A8: the exact position in real time, always, as Crew), Editors and the Owner
- [ ] Passage list and passage detail with the track
- [ ] Stays and the lifetime map (S8)
- [ ] Timelapse (S9)

### 3.7 Public display and privacy (safety-critical: separate agent review, tests that prove nothing leaks)

The minimal projection that is built (delay, hold-back, zones, computed at request time) is in [GPS fix processing §6](../architecture/gps-fix-processing.md#6-the-public-passages-computed-at-request-time); the boxes below are the full projection.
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

### 3.9 Admin page settings (later)
- [ ] Settings screen for values that are tunable at run time, starting with the public delay after departure (S3; the default is in the [settings reference](../guides/settings-reference.md))
- [ ] Per-passage public visibility, set by the Owner (every past passage is public until changed)
- [ ] Basemap refresh from the admin page (the server downloads and extracts a region and replaces the file)
  - In addition to the Cloud Shell copy in [basemap-refresh.md](../runbooks/basemap-refresh.md) (and uploading a file from the dev box)
- [ ] Privacy zones (S4) and the public location override (S5) live here too

## 4. Data we hold

- The Garmin history: `~/.nasha-data/inreach/inreach-navinpai-all.kml` (outside the repo, owner-read only, exact positions, never published). Years covered: 2018, 2019, 2020 and 2025; the 2025 part is 6,120 GPS fixes in about three weeks, which the detector should split into about 13 legs and 13 stays.
- Formats and sizes are in the discussion that led to this plan; the numbers that matter: a GPS fix document is about 230 bytes of JSON, about 38 bytes in an hourly document and about 16 bytes gzipped.

## 5. Log

| Date | What |
|---|---|
| 2026-12-11 | D8 Process positions button built: Settings, Map and tracking, Owner only; `POST /api/tracking/process` (rebuild needs a confirm, 409 while a run is live) and `GET /api/tracking/process/last`; replaces the "Recalculate stats" placeholder. [Passage log guide §9](../guides/passage-log.md#9-processing-new-positions-d8). |
| 2026-12-10 | D8 trigger built: a queue message after new GPS fixes (delay setting, run lock with a lease, time budget), the run service `ProcessRunner`, a queue-triggered function, an in-process worker locally, Bicep for the queue and a poison alert (written, not deployed). [Passage log guide §9](../guides/passage-log.md#9-processing-new-positions-d8). |
| 2026-12-10 | Stay rule changed (Navin): a Stay needs a local midnight in the boat time zone (otherwise the stop is a pause inside the Leg); a silent gap is a Stay only when the boat was slower than the moving speed across it, else a Leg that was not tracked; the stay limit is a diameter between any two GPS fixes (was a radius from the first GPS fix). All remaining behaviour thresholds are settings. [Passage log guide](../guides/passage-log.md). |
| 2026-12-10 | D0 and D1 built (leg and stay splitter, store, `tracking process`, private segments API, six thresholds as settings, values in the [settings reference](../guides/settings-reference.md)). [Passage log guide](../guides/passage-log.md). |
| 2026-12-10 | Telemetry store, Garmin parser and import built and tried locally (6,120 GPS fixes). Dates as epoch milliseconds live, data migrated. |
| 2026-12-10 | Detection and derived data discussed: vocabulary (Passage, Segment, Leg, Stay), the D0 to D8 ladder, metrics, libraries investigated (§3.3a). |
| 2026-12-10 | Lifetime stats design agreed: stored derived record, public endpoint, browser fetch, public delay, from 2025, definitions of night and passage. |
| 2026-12-10 | Prototypes A, B and C built (throwaway); Prototype C layout chosen. Live feed deferred: the Live card shows the last known GPS fix until a feed exists. |
| 2026-12-10 | Map decisions made: MapLibre with PMTiles in a private container with tokens, Florida and the Bahamas first, a configurable delay, every past passage public by default, admin page for settings, visibility and basemap refresh to come (§3.9). First iteration: a basic map of the BVI to Fort Lauderdale passage. |
| 2026-12-10 | Document created. Feed reached, history saved, formats and sizing worked out, storage rule for dates decided, anchor watch decided in outline. |
