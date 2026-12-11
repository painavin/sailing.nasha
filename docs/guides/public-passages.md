# Public passages

> Status: **DRAFT** (2026-12-11). The first public projection of the boat's track: a minimal, conservative version (S3, S4, S9). It is not the full projection of [gps-tracking §3.7](../plan/gps-tracking.md); see "Known limits".

What the public sees on [Where we are](where-we-are.md): past passages, from the stored Leg segments of the [passage log](passage-log.md), with the newest ones held back.
Built like [lifetime stats](lifetime-stats.md): computed by a command, stored as one document, served from the stored copy.

## Flow

1. `NashaApp tracking public [--vessel nasha] [--apply] [--allow-no-zones] [--env ...]` runs [`PublicPassagesProcessor`](../../Libs/NashaLib/Tracking/Stats/PublicPassagesProcessor.cs): it
   - reads the **stored Leg segments** from `ISegmentStore` (never a Stay; the open segment goes to the builder, which never publishes it),
   - reads the **cleaned line of each Leg** (the fixes from its start to its end, cleaned as the splitter cleaned them),
   - makes **one more read of the fixes: the newest day the store holds and everything newer than the cutoff** (`FixReads.ReadNewestAsync`), which is where the newest fix, every fix newer than the cutoff and every fix dated ahead of the clock come from,
   - builds the passages with the pure [`PublicPassagesBuilder`](../../Libs/NashaLib/Tracking/Domain/PublicPassagesBuilder.cs),
   - and with `--apply` stores one `public-passages:<vessel>` document in the `logbook` container (the vessel partition; in-memory and Sqlite locally, Cosmos in Azure, through `IPublicPassagesStore`).

   A dry run writes nothing.
   An apply writes one audit entry (X4) of field names only.
   New fixes also queue a run that applies it, with no timer ([passage log §9](passage-log.md#9-processing-new-positions-d8)).
   **It never rebuilds the segments**: it prints `Segments last built through <time>` (the end of the newest stored segment) and a plain warning when the newest fix is later.
   The processing run builds the segments before this step.
   With no segments the record is empty.
   Segments of another splitter version stored beside the current ones stop the run with a message to rebuild.
2. `GET /api/public/passages` ([`PublicPassagesApi`](../../Libs/NashaApi/Tracking/PublicPassagesApi.cs)) reads only that stored document.
   It is given `IPublicPassagesStore` and never `IFixStore` (a test asserts the constructor), so it cannot reach a fix that was held back.

**An apply is refused when `Nasha:Public:PrivacyZones` is empty**, with an error saying why (the home berth would be published), unless `--allow-no-zones` is passed; the queued run skips this step when no zone is saved.
A dry run still works and prints a count-only warning that no zones are configured.

The command prints counts only:

- fixes read;
- stored legs found;
- public passages;
- how many legs were withheld and why;
- how many legs were dropped;
- and how many fixes and pieces the privacy zones removed.

It prints no position, no fix time and no zone name.

## The rules

All are in the builder, pure and tested ([`PublicPassagesBuilderFacts`](../../Tests/NashaLib.Tests/Tracking/PublicPassagesBuilderFacts.cs)).

| | Rule |
| --- | --- |
| a | A leg is public only if its end time is at or before the cutoff: now minus `Nasha:Public:DelayHours` (S3). A leg ending exactly on the cutoff is public. A leg's end is the later of its segment's end and its last fix. |
| b | **The latest leg (the stored Leg that ends last, with a trusted time) is never public, and neither is an open one.** It is the one the boat is on, or has just finished. Its whole line, and the line of any open or untrusted-time leg, is a hold-back reference. |
| c | A leg is withheld if **any point or any straight run of it** is within `Nasha:Public:HoldBackNm` of (inclusive) the latest leg, **any fix newer than the cutoff**, or the newest fix, whichever leg that is in (see the notes below the table). |
| d | The references are the stored fixes, **not the clock and not the segments**: the feed may be stale (it is about 17 months old as this is written). Details in the notes below the table. |
| e | A leg's line is also cut where two fixes imply more than `MaxPlausibleSpeedKnots` (40 kn) or lie either side of the antimeridian (see the notes below the table). Pieces of fewer than two points are dropped. What a Leg is comes from the passage log's splitter; there is no gap setting of the builder's own. |
| f | Each public piece is simplified with `TrackSimplifier` (tolerance from 20 m, doubled until it fits) to at most `MaxPointsPerPassage` = 100 points, keeping each point's time. At most `MaxPassages` = 100 are kept, the newest. The stored document is then under 1 MB (tested; Cosmos allows 2 MB). |
| g | Nothing about any other fix is in the output: a public passage holds a start, an end, a length and its own points (time, latitude, longitude). No fix id, source, altitude, count of withheld legs or reason. Tests assert the exact fields and that withheld values never appear. Positions are rounded to 4 decimals and times cut to whole seconds **in the builder**, so the stored record never holds finer values; nothing is ever jittered. |
| h | An empty store, no segments, nothing after `Since`, or a cutoff before everything gives an empty list. |

Notes on the rules, in the same order:

- **Rule (c):**
  - "Any point or any straight run" covers its start, its whole path, its end, and each line between two fixes, so a 60 nm run across a silent gap past the boat's present spot is held back even if both ends are far.
  - A pause (a stop with no midnight) is part of its leg's line, so it is tested like any other point.
  - A hop that starts or ends where the boat is now would give the position away.
- **Rule (d):**
  - The feed may be stale and so may the segments.
  - The newest fix is read apart from the segments, so a leg that ended near where the boat is now is withheld even when no segment says the boat came back (`PublicPassagesProcessorFacts.StaleSegmentsAreSafe...`).
  - A fix or leg dated more than `PublicPassagesBuilder.FutureTolerance` (15 minutes) ahead of the clock has an untrusted **time**: it is never the newest fix, never the latest leg and never moves the cutoff, and it is counted.
  - Its **position** still holds legs back (a tracker clock running fast must not hide where the boat is).
  - A lone glitch as the newest fix cannot move the reference away from the real latest leg.
- **Rule (e):**
  - The speed cut only guards the geometry, so no line is drawn through a glitch, and filters nothing else.
  - The antimeridian cut means no line is drawn across the whole map; a real crossing of the date line is shown as two passages.

### Privacy zones (S4)

`Nasha:Public:PrivacyZones` is a list of `{ Name, Lat, Lon, RadiusNm }`.
The builder trims them out by geometry (`ZoneClipper`); it never jitters or blurs.

- **The circle that is cut is the zone's radius plus `ZoneSegmentMarginNm` = 0.2 nm.**
  The margin covers how the map draws a straight lon/lat line instead of the great-circle arc (about 0.05 nm over 50 nm at 27 N and 0.16 nm at 60 N), and positions rounded to about 11 m.
- A vertex inside the circle is dropped.
  A straight run that crosses it, with both ends outside or one inside, is **cut at the circle's edge**.
  The crossing is the great-circle intersection, and a synthetic vertex is placed on the edge (within 1 m of it; tested) with its time interpolated linearly between the two fixes.
  The piece starts or ends there and carries no other data of the fixes (no altitude, speed, course or raw reference).
- A leg is split into separate pieces wherever it passes through a zone.
  Pieces are never joined, because a straight line would draw the boat through the zone.
  A piece of fewer than two points is dropped.
  A leg wholly inside a zone vanishes.
  Overlapping zones are clipped one after the other, which gives their union.
- The hold-back (c) is applied to the whole leg before any of this.
- After simplification the line is **clipped again** (Douglas-Peucker can draw a chord across the edge of a track that hugs it).
  Then every piece is **rounded and checked a last time**: no point and no straight run may be within `ZoneClipper.VerifyMarginNm` = 0.1 nm of the zone's own radius.
  The verify is looser than the cut, so the edge vertices and the rounding pass and anything that really came inside does not.
  A piece that fails is dropped and counted, never published.
- A silent gap's straight line inside a leg is a run like any other: it is cut where it crosses a zone and withheld where it passes the hold-back.
- The output has no field that reveals a zone: no flag, name or gap marker.
  Pieces simply start or end.
  **The geometry still can**: see "What the pieces reveal" below.
- The distance is measured by haversine on a sphere, within about 0.5% of the ellipsoid.
  Choose a radius with that slack.

### What the pieces reveal, and how to place a zone

Trimmed pieces now end (or start) **exactly on** a circle (the zone's radius plus 0.2 nm), which makes the circle easier to fit than before.
Several of them lie on it, and a circle fit on three or more endpoints gives the **centre**, and the radius adds no uncertainty.
So "no field reveals a zone" is true of the fields, not of the geometry.

- **The zone's centre does not have to be the real place.** Put the centre somewhere offset from the real place, so the circle merely contains it, and use a larger radius than the place needs.
  An offset centre with a larger radius hides the place equally well and does not point at it.
- Offsetting a zone's centre is the owner's configuration choice.
  It is not noise on fixes: **positions are never jittered** (S2), and no random offset is ever added to any fix.
- Keep the radius well above the distance the boat moves between fixes, so the cut is not close to the circle.

**Zones come from configuration (or the future admin setting), never from a file in the repository.** The committed default is an empty list.
Set them with `Nasha__Public__PrivacyZones__0__Name`, `__Lat`, `__Lon`, `__RadiusNm` in the environment, in `local.settings.json` (gitignored) or in the Functions app settings.
No real coordinate belongs in the repo, a test, a doc or `appsettings`.

## Changing a setting retracts the record (the stamp)

The stored record carries a **stamp**: the delay, the hold-back, a SHA-256 hash of the zone list (latitude, longitude and radius in a fixed order; names and order do not count), **the leg splitter's version and a SHA-256 hash of the segment set it was built from**.
The segment hash covers the ids and end times of the stored closed Leg segments, nothing else (`SegmentSetFingerprint`); the open segment is left out because its end moves with every fix and the public record never uses it.
The stamp is never in an API response and the hashes are of values, not the values.

At read time the API compares the stamp with the **current** options (read through `IOptionsMonitor`, so a change is seen without a restart, within the 60 s cache), the **current splitter version** and a hash of the **stored** segments (`SegmentSetFingerprint`, which reads ids and end times and gives the API nothing else of the segment store).
When they differ in **any** way it returns an **empty list** and logs a fixed warning (no data) until the record is rebuilt.
A rebuilt log, a changed segment threshold, a new closed Leg or a changed zone, delay or hold-back therefore all retract what was published until `tracking public --apply` runs again (the processing run does it right after the segments).
If the segments cannot be read the API fails the request (a 5 s failure cache); it never serves the old record unchecked.
I chose "any difference empties it" over "only a less-safe difference": raising the delay or hold-back would leave old, shorter-delay legs in the record, and showing they are still safe would need the builder's inputs, which the API does not have.
A record from before the stamp existed, or from before it held the splitter version and segment hash, has none and is never served: **after this change deploys the public page is empty until the first apply.**

**Runbook (every change to the delay, the hold-back or a zone):**

1. Change the setting (configuration, or the settings page when it exists).
2. Run `NashaApp tracking public --env prod` (a dry run: check the counts) and then `--apply` with Navin's sign-in and confirmation.
3. Until step 2 is done the public page shows "No public passages yet." That is the intended safe state.
4. The same applies after the first deploy of any change to this builder: run the apply again.
5. There is no timer: new fixes queue one run that applies it (with the privacy zone check; with no zone the run skips this step, see [passage log §9](passage-log.md#9-processing-new-positions-d8)).
   A record that is not re-applied only gets stale (older legs, never newer ones), which is safe; but the boat returning near a published leg is not retracted until the next apply.

## Settings (validated at startup)

These are listed once, here.
Each is in the settings catalog, area "Public and privacy", and is edited on `/admin/` ([settings guide](settings.md)); a stored value replaces the appsettings one, and `tracking public` reloads them at the start of every run.

| Setting | Default | Range | Meaning |
| --- | --- | --- | --- |
| `Nasha:Public:DelayHours` | 24 | **24** to 720 | Rule (a). The floor is 24 hours; a mistaken 0 would publish every leg but the latest. Also used by the lifetime stats. |
| `Nasha:Public:HoldBackNm` | 25 | 0 to 500 | Rule (c). **Not an anti-inference control**: a leg's end time and a cruising speed (about 145 nm in 24 h) bound where the boat can be, so 25 nm adds little against that. The delay is the real protection; the hold-back only stops a hop that ends where the boat is now. |
| `Nasha:Public:PrivacyZones` | empty | up to 50 zones | S4. Names unique and not empty; `Lat` -90 to 90; `Lon` -180 to 180; `RadiusNm` 0.1 to 500, default 25. A bad value stops startup, and the message names the zone's index, never its name or position. |

## The endpoint

`GET /api/public/passages`, anonymous, no parameters (a query string is ignored), vessel fixed to `nasha`.
The answer is a GeoJSON-like `FeatureCollection` of `LineString`s, oldest first.
Each feature has exactly:

- `type`;
- `id` (`passage-<n>`);
- `geometry` (`type`, `coordinates` as `[lon, lat]` to 4 decimals, about 11 m);
- `properties` (`startedAt`, `endedAt`, `times` (one per coordinate), `distanceNm` to 0.1).

Times are UTC to the whole second.
Nothing says where the boat is now, how many legs were held back or why.
No record yet is an empty list, never an error, but it logs a fixed warning (no data) so a missing run or a wrong store is visible.
A **corrupt** record throws; the host answers its fixed 500 with a trace id and no detail (Functions: `UnhandledFailureMiddleware`; tested through `UnhandledFailure`).

Cost protection (the endpoint is anonymous and the subscription has a spending limit):

- The query string is ignored entirely and is never part of any key, so a random one cannot cause another read.
- The stored record is cached in the API for **60 seconds** (`PublicPassagesApi.CacheLifetime`), so at most one Cosmos read a minute per host instance.
- Each caller address is limited by the shared limiter (policy `public-passages`, limit `Nasha:Site:PublicRateLimitPerMinute`), over which it gets a 429 that costs no read.
- The window, the table bound and how the caller's address is read (the last `X-Forwarded-For` entry, **to be checked after the next deploy**) are in [rate limiting](../architecture/rate-limiting.md).
- A failed or corrupt read is remembered for 5 seconds (`FailureCacheLifetime`) so a failing store is not read on every request; the cached answer is one immutable object read through a volatile reference.
- Response compression is not added in code: Functions has none to switch on without extra code, and whether Static Web Apps compresses `/api` answers is **not verified**.

Cache: `public, max-age=300` on success only, set by the hosts and by the `/api/public/passages` rule in `staticwebapp.config.json`, which comes before the `/api/*` no-store rule (`PublicPassagesApiFacts` checks the order, the exact fields, both hosts and that a failure is not cached).
Code: `PublicPassagesEndpoints.cs` (NashaWeb), `GetPublicPassages.cs` (NashaFn).

## Errors are never cached

Static Web Apps route headers may be applied to any response on the route, including an error, so a 500 or 429 could be cached for 5 minutes at the browser.
**Whether they are is unverified.** To be safe both hosts set `Cache-Control: no-store` on every failure response from this endpoint (tests: a 429 on both hosts, the 500 writer).
Check the live behaviour after the first deploy: request the route while the record is corrupt or rate limited and look at the headers the browser receives.

## Known limits

- **No real privacy zones are configured yet.** The mechanism is built and tested, and an apply is refused until a zone is set (or `--allow-no-zones` is given).
  Home marina and other places in S4 are not hidden until a zone is set.
- **S5 (a per-passage override to hide or release a passage) is not applied.**
- A leg is public up to its true start and end, so its start can be a place the boat left days ago and has not returned to.
  The hold-back protects only against the boat's present place (rule c).
- The hold-back does not stop inference from timing and speed; the delay does.
- Segments are tested on great-circle arcs; the map draws straight lines in its projection.
  Over the short segments a track has, the difference is a few metres; choose a radius with slack.
- The leak review of the stats endpoint (findings F1 to F8) applies here too: no per-fix data in the answer, exact field list asserted, no timestamp finer than needed, short success-only cache, query ignored, the store given to the API cannot reach the fixes, and a failed audit append fails the run.
  Check each against this patch.
- A passage is a stored Leg of the passage log.
  When Passages (D3, journeys made of Segments) arrive they replace the legs behind the same record.
- A Leg that contains a long pause or a silent gap is one passage with its straight line across the gap; the hold-back and the zones apply to that line like any other.
- Cosmos and the processor are tested over fakes and Sqlite; the live Cosmos container was not exercised.

## What a reviewer should check for leaks

1. `PublicPassagesApi` and `PublicPassage`/`PublicPoint`: no field other than time and position per point, and the lengths.
   No `IFixStore` anywhere in `NashaApi`'s public path.
2. `PublicPassagesBuilder.Build`: the latest, open and newer-than-cutoff legs never reach `passages`; the hold-back uses the newest fix read apart from the segments and every run of a leg; `ZoneClipper` cuts the line before simplification and again after it, and `StaysClear` checks the rounded output last.
3. The processor reads only Leg segments, passes the newest day and everything newer than the cutoff as references, and its audit entry and the command output carry counts and field names only.
4. The anonymous route is the only public one; its cache rule is success only; the page calls no tracking, latest or logbook route when signed out (`e2e/where-we-are.spec.ts`).
5. Rounding: positions 4 decimals, times whole seconds, distance 0.1 nm.
