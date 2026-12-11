# Public passages

> Status: **DRAFT** (2026-12-11; the delay is in minutes, 0 to 4320, and 0 switches the rules off). The first public projection of the boat's track: a minimal, conservative version (S3, S4, S9). It is not the full projection of [gps-tracking §3.7](../plan/gps-tracking.md); see "Known limits".

What the public sees on [Where we are](where-we-are.md): past passages, from the stored Leg segments of the [passage log](passage-log.md), with the newest ones held back.
Built like [lifetime stats](lifetime-stats.md): computed by a command, stored as one document, served from the stored copy.
The lifetime miles are the miles of the passages published here, so the two never disagree ([lifetime stats §5](lifetime-stats.md#5-miles-sailed-the-one-measured-counter)).

## What this protects and what it does not

The privacy boundary is **best effort**.
The boat's AIS transmits its position publicly all the time (a legal requirement), so this page is not trying to stop a determined person who combines responses over time, or who watches AIS.
What it does, with the delay above 0: the public sees only past passages that are at least the delay old, never the newest leg, never the places inside a privacy zone, and never a position that is not a real recorded fix.
The Owner can switch all of that off with the delay (see "Switching the rules off").
The rules stay simple on purpose, so they are easy to read, test and keep correct.
Where the code does not defend against something, it is listed under "Known limits" below.

## Flow

1. `NashaApp tracking public [--vessel nasha] [--apply] [--allow-no-zones] [--env ...]` runs [`PublicPassagesProcessor`](../../Libs/NashaLib/Tracking/Stats/PublicPassagesProcessor.cs): it
   - reads the **stored Leg segments** from `ISegmentStore` (never a Stay; the open segment goes to the builder, which never publishes it),
   - reads the **cleaned line of each Leg** (the fixes from its start to its end, cleaned as the splitter cleaned them),
   - makes **one more read of the fixes: from the newest day at or before now (or the cutoff, if earlier) up to the newest day the store holds** (`FixReads.ReadNewestAsync`), which is where the newest fix, every fix newer than the cutoff and every fix dated ahead of the clock come from,
   - builds the passages with the pure [`PublicPassagesBuilder`](../../Libs/NashaLib/Tracking/Domain/PublicPassagesBuilder.cs),
   - and with `--apply` stores one `public-passages:<vessel>` document in the `logbook` container (the vessel partition; in-memory and Sqlite locally, Cosmos in Azure, through `IPublicPassagesStore`).

   A dry run writes nothing.
   An apply writes one audit entry (X4) of field names only.
   New fixes also queue a run that applies it ([passage log §9](passage-log.md#9-processing-new-positions-d8)).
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
| a | A leg is public only if its end time is at or before the cutoff: now minus `Nasha:Public:DelayMinutes` (S3). With the delay at 0 this rule, b, c and the zones do not apply ("Switching the rules off"). A leg ending exactly on the cutoff is public. A leg's end is the later of its segment's end and its last fix. |
| b | **The latest leg (the stored Leg that ends last, with a trusted time) is never public, and neither is an open one.** It is the one the boat is on, or has just finished. Its whole line, and the line of any open or untrusted-time leg, is a hold-back reference. |
| c | A leg is withheld if **any point or any straight run of it** is within `Nasha:Public:HoldBackNm` of (inclusive) the latest leg, **any fix newer than the cutoff**, or the newest fix, whichever leg that is in (see the notes below the table). |
| d | The references are the stored fixes, **not the clock and not the segments**: the feed may be stale (it is about 17 months old as this is written). Details in the notes below the table. |
| e | A leg's line is also cut where two fixes imply more than `MaxPlausibleSpeedKnots` (40 kn) or lie either side of the antimeridian (see the notes below the table). Pieces of fewer than two points are dropped. What a Leg is comes from the passage log's splitter; there is no gap setting of the builder's own. |
| f | Each public piece is simplified with `TrackSimplifier` (tolerance from 20 m, doubled until it fits) to at most `MaxPointsPerPassage` = 100 points, keeping each point's time. At most `MaxPassages` = 100 are kept, the newest; the length of any older ones is kept in the stored record (never served) so the lifetime miles still add up. The stored document is then under 1 MB (tested; Cosmos allows 2 MB). |
| g | Nothing about any other fix is in the output: a public passage holds a start, an end, a length and its own points (time, latitude, longitude). No fix id, source, altitude, count of withheld legs or reason. Tests assert the exact fields and that withheld values never appear. Positions are rounded to 4 decimals and times cut to whole seconds **in the builder**, so the stored record never holds finer values; nothing is ever jittered. |
| h | An empty store, no segments, nothing after `Since`, or a cutoff before everything gives an empty list. |
| i | **Privacy zones are always trimmed out**, using real fixes only: no point is invented at a zone's edge. See "Privacy zones" below. A published passage's `distanceNm` is the length of the piece as published, so a piece cut by a zone is shorter than its leg. |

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
  - A fix dated ahead of the clock can be the newest day in the store, so the read also takes the newest day at or before now: the real newest fix is always a reference (`FixReadsFacts`).
- **Rule (e):**
  - The speed cut only guards the geometry, so no line is drawn through a glitch, and filters nothing else.
  - The antimeridian cut means no line is drawn across the whole map; a real crossing of the date line is shown as two passages.

### Privacy zones (S4)

`Nasha:Public:PrivacyZones` is a list of `{ Name, Lat, Lon, RadiusNm }`.
The builder trims them out with real fixes only ([`ZoneTrimmer`](../../Libs/NashaLib/Tracking/Domain/ZoneTrimmer.cs)); it never jitters, blurs, interpolates or invents a point.

**The rule, in plain words** (take a leg's cleaned fixes in order):

1. Drop every fix inside any zone's radius plus the margin.
   A fix exactly on that distance counts as inside.
2. Where fixes were dropped, the public piece **ends at the last real fix outside** and the next piece **starts at the first real fix outside**.
   Nothing is put between them.
3. Also split a piece where the straight run between two consecutive **kept** fixes passes through any zone's radius plus the margin (a point-to-arc distance test on the great circle).
   A run whose two ends are outside but which crosses the zone is therefore split.
4. A piece of fewer than two points is dropped.
   A leg wholly inside a zone vanishes.
   Overlapping zones simply both apply.
5. After simplification (rule f) the same trim runs once more on the simplified line, because a chord between two kept points can pass through a zone that no original run touched.
   There is no loop: the result of that second pass is what is published, still made only of real fixes.

- **The margin is `PublicPassagesBuilder.ZoneSegmentMarginNm` = 0.2 nm** and it is the only extra safety: it also covers rounding positions to 4 decimals (a point moves by under 11 m, against about 370 m of margin; `PublicPassagesSegmentFacts.ARealFixJustOutsideTheMarginStaysOutside...` proves a fix just outside stays outside after rounding), so there is no separate check after rounding.
- The pieces' ends are real fixes, so they do not lie on a circle and point at nothing; the old cut-at-the-edge vertex is gone.
- The hold-back (c) is applied to the whole leg before any of this.
- A silent gap's straight line inside a leg is a run like any other: it is split where it crosses a zone and withheld where it passes the hold-back.
- The output has no field that reveals a zone: no flag, name or gap marker.
  Pieces simply start or end at a real fix.
- Distances are great-circle on a sphere (haversine and `ArcDistance`), within about 0.5% of the ellipsoid.
  Choose a radius with that slack.
- The test files are [`PublicPassagesBuilderFacts`](../../Tests/NashaLib.Tests/Tracking/PublicPassagesBuilderFacts.cs) and [`PublicPassagesReviewFacts`](../../Tests/NashaLib.Tests/Tracking/PublicPassagesReviewFacts.cs): a chord with both ends outside, a leg that starts or ends inside, a zone centred on a fix, overlapping zones, a zone across the antimeridian and one at a pole, radius 0.1 and 500 nm.

**Where to put a zone.**
A piece still ends at the last fix before the zone, and a person who knows the zone's radius can see roughly where it was.
Put the centre a little off the real place and use a radius a bit larger than the place needs: the circle then contains the place without pointing at it.
That is the owner's configuration choice; **positions themselves are never jittered** (S2).

**Zones come from configuration or the settings page, never from a file in the repository.** The committed default is an empty list.
Set them with `Nasha__Public__PrivacyZones__0__Name`, `__Lat`, `__Lon`, `__RadiusNm` in the environment, in `local.settings.json` (gitignored) or in the Functions app settings.
No real coordinate belongs in the repo, a test, a doc or `appsettings`.

## Changing a setting retracts the record (the stamp)

The stored record carries a **stamp**: the delay, the hold-back, a SHA-256 hash of the zone list (latitude, longitude and radius in a fixed order; names and order do not count), **the leg splitter's version, a SHA-256 hash of the segment set it was built from and the builder's rule version** (`PublicPassagesBuilder.RuleVersion`, changed whenever a rule changes what is published).
The segment hash covers the ids and end times of the stored closed Leg segments, nothing else (`SegmentSetFingerprint`); the open segment is left out because its end moves with every fix and the public record never uses it.
The stamp is never in an API response and the hashes are of values, not the values.

At read time the API compares the stamp with the **current** options (read through `IOptionsMonitor`, so a change is seen without a restart, after the three windows under "Cache windows" below), the **current splitter version** and a hash of the **stored** segments (`SegmentSetFingerprint`, which reads ids and end times and gives the API nothing else of the segment store).
When they differ in **any** way it returns an **empty list** and logs a fixed warning (no data) until the record is rebuilt.
A rebuilt log, a changed segment threshold, a new closed Leg or a changed zone, delay (to or from 0 too) or hold-back therefore all retract what was published until `tracking public --apply` runs again (the processing run does it right after the segments).
If the segments cannot be read the API fails the request (a 5 s failure cache); it never serves the old record unchecked.
I chose "any difference empties it" over "only a less-safe difference": raising the delay or hold-back would leave old, shorter-delay legs in the record, and showing they are still safe would need the builder's inputs, which the API does not have.
A record from before the stamp existed, or from before it held the rule version, has none (or an older one) and is never served: **after this change deploys the public page is empty until the first apply, and the lifetime miles count nothing until then too**, because they follow the published record (the processing run does both).

**Runbook (every change to the delay, the hold-back or a zone):**

1. Change the setting (configuration, or the settings page when it exists).
2. Run `NashaApp tracking public --env prod` (a dry run: check the counts) and then `--apply` with Navin's sign-in and confirmation.
3. Until step 2 is done the public page shows "No public passages yet." That is the intended safe state.
4. The same applies after the first deploy of any change to this builder: run the apply again.
5. New fixes queue one run that applies it (with the privacy zone check; with no zone the run skips this step, see [passage log §9](passage-log.md#9-processing-new-positions-d8)).
   A record that is not re-applied only gets stale (older legs, never newer ones), which is safe; but the boat returning near a published leg is not retracted until the next apply (see "Known limits").

## Settings (validated at startup)

These are listed once, here.
Each is in the settings catalog, area "Public and privacy", and is edited on `/admin/` ([settings guide](admin-settings.md)); a stored value replaces the appsettings one, and `tracking public` reloads them at the start of every run.

| Setting | Default | Range | Meaning |
| --- | --- | --- | --- |
| `Nasha:Public:DelayMinutes` | 1440 (24:00) | **0 to 4320** whole minutes (00:00 to 72:00) | Rule (a). **This doc owns the range.** Any whole minute is valid; there is no floor above 0. **0 switches the public privacy rules off.** Any value above 0 keeps every rule on. The Settings page shows it as a slider and an hh:mm field. Also used by the lifetime stats. |
| `Nasha:Public:HoldBackNm` | 25 | 0 to 500 | Rule (c); the Settings page calls it "Keep clear of the boat's current position". **Not an anti-inference control**: a leg's end time and a cruising speed (about 145 nm in 24 h) bound where the boat can be, so 25 nm adds little against that. The delay is the real protection; the hold-back only stops a hop that ends where the boat is now. |
| `Nasha:Public:PrivacyZones` | empty | up to 50 zones | S4. Names unique and not empty; `Lat` -90 to 90; `Lon` -180 to 180; `RadiusNm` 0.1 to 500, default 25. A bad value stops startup, and the message names the zone's index, never its name or position. |

## Switching the rules off

The privacy boundary is best effort (AIS already shows the position), so the Owner may switch the public privacy rules off: **set the delay to 00:00** on the settings page.
There is no other switch, and nothing else changes behind it.

With the delay at 0 (`PublicTrackingOptions.RulesOff`, one early branch in `PublicPassagesBuilder.Build`):

- every stored Leg is public, the newest one and the open one included (the open one up to its last stored fix);
- there is no delay cutoff, no hold-back and no privacy zone cut;
- a fix dated more than 15 minutes ahead of the clock is left out of the line, so a bad clock cannot draw a wild line;
- kept as before: only a time (whole seconds) and a position (4 decimals) per point, the data-hygiene cuts (impossible speed, antimeridian), at most `MaxPointsPerPassage` points and `MaxPassages` passages, and Stays never published;
- the apply is not refused for having no privacy zone;
- the lifetime miles are the miles of the published passages, so they include everything, and their cutoff is "now" with no day rounding ([lifetime stats](lifetime-stats.md)).

Switching to or from 0 changes the stamp, so the answer is empty until the public step has run (the processing run does it, or `tracking public --apply`).
The response then carries `privacyRulesOff: true` for as long as the stored record was built with the delay at 0; the public page uses it to stop saying the passages are delayed.
Saving 0 asks for a confirmation in plain words, and the settings page shows a notice while the value is 0.
Any delay above 0 behaves exactly as before.

## The endpoint

`GET /api/public/passages`, anonymous, no parameters (a query string is ignored), vessel fixed to `nasha`.
The answer is a GeoJSON-like `FeatureCollection` of `LineString`s, oldest first.
Each feature has exactly:

- `type`;
- `id` (`passage-<n>`);
- `geometry` (`type`, `coordinates` as `[lon, lat]` to 4 decimals, about 11 m);
- `properties` (`startedAt`, `endedAt`, `times` (one per coordinate), `distanceNm` to 0.1).

The collection also carries `privacyRulesOff` (true only while the stored record was built with the delay at 0).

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

### Cache windows

"Live" with the rules off is only as fresh as the last processing run plus these windows: new positions are processed a few minutes after they arrive (the delay before a run is in the [passage log](passage-log.md#9-processing-new-positions-d8)), and then the windows below apply.

A change to a setting reaches a visitor after three windows in a row, so allow about seven minutes in the worst case:

1. the settings refresh: 30 s ([settings guide](admin-settings.md));
2. the API's own cache of the stored record: 60 s (`PublicPassagesApi.CacheLifetime`, above);
3. the HTTP cache, below: 300 s in a browser or shared cache.

Cache: `public, max-age=300` on success only, set by the hosts and by the `/api/public/passages` rule in `staticwebapp.config.json`, which comes before the `/api/*` no-store rule (`PublicPassagesApiFacts` checks the order, the exact fields, both hosts and that a failure is not cached).
Code: `PublicPassagesEndpoints.cs` (NashaWeb), `GetPublicPassages.cs` (NashaFn).

## Errors are never cached

Static Web Apps route headers may be applied to any response on the route, including an error, so a 500 or 429 could be cached for 5 minutes at the browser.
**Whether they are is unverified.** To be safe both hosts set `Cache-Control: no-store` on every failure response from this endpoint (tests: a 429 on both hosts, the 500 writer).
Check the live behaviour after the first deploy: request the route while the record is corrupt or rate limited and look at the headers the browser receives.

## Known limits

These are accepted, in plain words, because the boundary is best effort (see "What this protects and what it does not").

- **A short delay shows recent passages.** The delay can be any minute from 1 to 4320, so a short one publishes a passage soon after it ends.
  The newest leg, the open one and the hold-back still apply above 0, so the boat's present place is not shown; only 0 removes them.
- **With the rules off, nothing is held back.** The newest leg and the one in progress are public, and so is every zone; the boundary is best effort because AIS shows the position anyway.
- **No real privacy zones are configured yet.** The mechanism is built and tested, and an apply is refused until a zone is set (or `--allow-no-zones` is given).
  Home marina and other places in S4 are not hidden until a zone is set.
- **S5 (a per-passage override to hide or release a passage) is not applied.**
- A leg is public up to its true start and end, so its start can be a place the boat left days ago and has not returned to.
  The hold-back protects only against the boat's present place (rule c).
- The hold-back does not stop inference from timing and speed; the delay does.
- **A published leg can vanish when the boat comes back near it.** The hold-back is re-checked on every run, so a leg that was shown can disappear from the next answer once the boat is within the hold-back distance of it again.
  Someone who compares answers over time could learn that the boat is back in that area.
  We accept it; making a published leg permanent would break the rule that a leg near the boat is withheld.
- **The hold-back compares points, not straight lines, of the latest leg.** A leg whose end is near a long straight run of the latest leg (a silent gap) is not held back unless a point of the latest leg is also near.
- **Map lines are straight in the map's projection** (Mercator), not great-circle arcs.
  The zone margin covers short runs; over a very long straight run (hundreds of miles with no fix) the drawn line can pass inside a zone's radius even though the great-circle test passed.
  No position inside the zone is published, but the line is drawn across it.
- **Cache and stamp windows.** The stamp holds the delay, the hold-back, the zones, the splitter and the segments, not the stats start date or the newest fixes, so returning near a published leg is not retracted until the next apply.
  After a change the old answer can still be served for up to the three windows under "Cache windows".
  A new closed Leg changes the segment hash, so the answer is empty from the moment the splitter writes it until the public step has run; if that step fails the page stays empty.
- **An end shows the anchorage.** Consecutive passages show where the boat stopped (the end of one) and for how long (the gap to the next start).
  That is inherent in publishing passages with times; the Stays themselves are never published.
- **The caller address rule is unverified live.** The rate limiter takes the last `X-Forwarded-For` entry; if the platform adds its own address there, every visitor shares one limit.
  It is not a privacy control; see [rate limiting](../architecture/rate-limiting.md).
- A passage is a stored Leg of the passage log.
  When Passages (D3, journeys made of Segments) arrive they replace the legs behind the same record.
- A Leg that contains a long pause or a silent gap is one passage with its straight line across the gap; the hold-back and the zones apply to that line like any other.
- The leak review of the stats endpoint applies here too: no per-fix data in the answer, exact field list asserted, no timestamp finer than needed, short success-only cache, query ignored, the store given to the API cannot reach the fixes, and a failed audit append fails the run.
- Cosmos and the processor are tested over fakes and Sqlite; the live Cosmos container was not exercised.

## What a reviewer should check for leaks

1. `PublicPassagesApi` and `PublicPassage`/`PublicPoint`: no field other than time and position per point, and the lengths.
   No `IFixStore` anywhere in `NashaApi`'s public path.
2. `PublicPassagesBuilder.Build`: the latest, open and newer-than-cutoff legs never reach `passages`; the hold-back uses the newest fix read apart from the segments and every run of a leg; `ZoneTrimmer` trims the line before simplification and again after it, and every published point is a real fix.
3. The processor reads only Leg segments, passes the newest day (and the newest day at or before now) and everything newer than the cutoff as references, and its audit entry and the command output carry counts and field names only.
4. The anonymous route is the only public one; its cache rule is success only; the page calls no tracking, latest or logbook route when signed out (`e2e/where-we-are.spec.ts`).
5. Rounding: positions 4 decimals, times whole seconds, distance 0.1 nm.
