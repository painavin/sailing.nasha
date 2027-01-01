# GPS fix privacy: what may leave and what never does

> Feature: [Public passages and location privacy](../../features.md#public-passages-and-location-privacy).
> Last updated: 2026-12-31 (a Stay follows the same rules as a Leg: with the rules off the newest and open Stay are public too; the Owner may end the newest Leg by hand). Earlier: 2026-12-31 (the open and newest Leg are public with the rules off). Earlier: 2026-12-30 (docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-20 (the leak tests: the Timelapse answers are pinned and the name ban ignores letter case; a Reprocess deletes a stored document with no readable start and end, and judges one with a single readable time by that time; the hide and the Stay kind take the run lock instead of checking it; a Reprocess deletes nothing outside the range it covers (except a document with no readable start and end), so a hide on an older segment stays; a Reprocess is a Process from the oldest GPS fix and never overwrites the Owner's hide, Stay kind or place; a hide during a run is refused; a Reprocess removes the stale segments once, at the end). Earlier: 2026-12-15. The privacy rules for recorded GPS fixes in one place, in the order they apply, so that an independent reviewer can read this page alone. Moved out of [GPS fix processing](gps-fix-processing.md) (its old sections 6, 8 and 11); built from the code on `main` (the code is the truth).
> Siblings: [GPS fix processing](gps-fix-processing.md) (how GPS fixes become Segments), [GPS fix serving](gps-fix-serving.md) (the routes, caches and rate limits that carry the answers).

**Where the numbers live.**
A tunable setting (the delay, the hold-back distance, the privacy zones) has its default, range and unit in the generated [settings reference](../../guides/settings-reference.md), and only there; section 14 says what each does.
The constants of the rules (the zone margin, the jump speed, the rounding, the future tolerance, the caps) are in [section 15](#15-constants-of-privacy), and only there.
Cache lifetimes, the cache header and the rate limit are in [GPS fix serving §11](gps-fix-serving.md#11-constants-of-serving).

## 1. What this protects and what it does not

**The standard is best effort**.
The boat's AIS transmits her position publicly all the time, so these rules do not try to stop a determined person who watches AIS or who combines responses over time.
What they do:

- The public sees **past passages only**, as lines of real recorded GPS fixes, **after the delay**, never the current position. With the rules on (a delay above 0) never the newest Leg or an open Leg either; with the rules off (delay 0) both are public.
- **No jitter, ever**: a published position is a real GPS fix, rounded to about 11 m, because averaging jittered positions reveals the true one.
- A Leg that comes near where the boat is or may be is held back (the hold-back).
- **Privacy zones** are trimmed out of every public line and Stay while the rules are on; with no zone saved and the rules on, the public sees nothing.
- The Owner can **hide** one passage or Stay (the eye). The text-override half is not built.
- Crew and the Lookout see exact positions, inside a zone too: zones apply to the public only. That is the [serving](gps-fix-serving.md) side.
- **A delay of 00:00 switches the public rules off.** That is the owner's deliberate, confirmed choice, never a default and never changed as a side effect ([section 8](#8-the-rules-off-mode-delay-0)).
- Public camera, journal and photo features must not get around any of this; photos have their own rule (Public photos are stripped of GPS and EXIF; [photos and attachments, section 5](../logbook/photos-and-attachments.md#5-where-the-photo-location-lives-privacy)).

The rules stay simple so that they are easy to read, test and keep correct.
Limits, in plain words: [section 13](#13-known-limits).

```mermaid
flowchart LR
    subgraph PRIV["Private side: exact, never anonymous"]
        a1["GPS fixes (the position log)"]
        a2["Segments: Legs and Stays"]
        a3["Latest GPS fix"]
        a4["Run record, audit log"]
    end
    subgraph GATE["The one door"]
        g1["PublicPassageSource: reads, then the pure builder applies the rules"]
    end
    subgraph PUB["Public side: only the builder's output types"]
        p1["PublicPassage, PublicStay, privacyRulesOff"]
        p2["lifetime-stats record: counters only"]
    end
    subgraph KEY["Key"]
        k1["a part or a store"] -->|"data"| k2["a part or a store"]
        k3["a part"] -.->|"control or a limit"| k4["another part"]
    end
    a1 --> g1
    a2 --> g1
    g1 --> p1
    a2 --> p2
    a3 -. "never reaches the public" .-> PUB
    a4 -. "never reaches the public" .-> PUB
```

## 2. Terms

| Term | Meaning |
|---|---|
| Private side | GPS fixes, Segments, the latest GPS fix, the run record, the audit log. Exact, never anonymous. |
| Public side | The live source (nothing is stored for passages), the one stored `lifetime-stats` record and the anonymous endpoints. |
| Live source | `IPublicPassageSource` (`PublicPassageSource`): the one door the anonymous passages endpoint uses. At request time it reads the stored Leg and Stay segments, their cleaned lines, the newest GPS fixes and the settings, runs the pure builder and returns only its output type ([section 4](#4-the-public-source-one-door-and-its-inputs)). |
| Public delay | The age a Leg must reach before it can be published (`Nasha:Public:DelayMinutes`, any whole minute). **Delay 0 switches the public privacy rules off** ([section 8](#8-the-rules-off-mode-delay-0)). |
| Hold-back | The distance a published Leg must keep from where the boat is or may be (`Nasha:Public:HoldBackNm`). |
| Privacy zone | A circle (centre, radius) trimmed out of every public line and Stay ([section 6](#6-zone-trimming-zonetrimmer)). |
| Public flag | `Segment.PublicVisible` on a Leg or a Stay, default true: the Owner's choice to hide that one passage or Stay from the public, each with its own eye. It means "not hidden by the Owner", never "the public can see it". |
| Passage (public) | One published piece of a Leg, simplified, with times. Not the same as the future journey-sized "Passage" of a later plan step. |
| Public Stay | A Stay that passed the same rules as a Leg ([section 7](#7-stays-in-the-public-answer)): a start, an end, one rounded position, the kind and its place name. Nothing else leaves. |
| Reference | A point that says where the boat is or may be: the latest Leg's line, an open or untrusted Leg's line, every GPS fix newer than the cutoff, the newest trusted GPS fix and the end of the newest stored segment ([section 5](#5-the-rules-in-the-order-the-builder-applies-them)). A Leg near one is held back. |
| Trusted time | A time not more than `FutureTolerance` ahead of the clock. A GPS fix or Leg with an untrusted time never counts as the newest, but its position still holds Legs back. |

## 3. What may leave, and what never does

**What leaves** (the allow-list; the types are `PublicPassage`, `PublicPoint` and `PublicStay` in [`PublicPassages.cs`](../../../Libs/NashaLib/Tracking/Domain/PublicPassages.cs), and the anonymous answer is built only from them):

| Record | Fields that leave | Rules that gate it |
|---|---|---|
| Public passage | start, end, length, and the points (time to whole seconds, latitude and longitude to 4 decimals); a `title` (the journey, "X to Y") built only from the places of public Stays | [section 5](#5-the-rules-in-the-order-the-builder-applies-them) |
| Public Stay | start, end, one rounded position, the kind (Anchor, Mooring, Marina or Laid up) and the place name | [section 7](#7-stays-in-the-public-answer) |
| The collection | `privacyRulesOff` (true only while the delay is 0) | [section 8](#8-the-rules-off-mode-delay-0) |
| The lifetime counters | eight counts, `since` and `sources`; no position, GPS fix time or current Stay | [GPS fix serving §6](gps-fix-serving.md#6-the-lifetime-stats-endpoint) |
| The region text | the state or country name at the last public GPS fix, taken from the public passages, never from a stored position | [public site values](../site/public-site-values.md) |

**What never leaves**, in any mode and any role below Crew:

- the current position, the latest GPS fix, the open Leg and the newest Leg (with the rules on), the newest and the open Stay (with the rules on);
- a Stay's centre as such (only one rounded position), its radius, GPS fix counts, speeds and ids;
- the privacy zones, their names and any flag, gap marker or name that would reveal one;
- the stored time zones, the country and `PlaceSource` of a Stay, the checkpoint, and the **boat time zone** (a zone id is coarse location);
- the Owner's flags: no `publicVisible`, no count, id or time of a hidden Leg or Stay;
- any count or reason of what was withheld, delayed, held back or trimmed, and any GPS fix id, source or altitude;
- the raw payloads, the run record and the audit log;
- an exact position: nothing is ever jittered, blurred or invented, and every published point is a real GPS fix.

**Why the public never sees the current position.** With the rules on, a Leg is public only when it ended at or before the cutoff (now minus the delay), is not the latest Leg and not open, and is clear of every reference.

The references include the newest GPS fixes and where the newest segment ends, so a Leg that ended near where the boat is now is held back even if no segment says the boat came back.

With the rules on the newest and the open Stay are never published either, exactly as for a Leg, so the place the boat is at is not a public Stay. With the rules off (delay 0) they are published, as the newest and the open Leg are: the Owner's deliberate choice (Navin, 2026-12-31). No anonymous route reads the latest GPS fix or the Segments ([GPS fix serving §2](gps-fix-serving.md#2-who-may-call-what)).

**Why exact places are public only after departure.**
A Stay is public only once it has ended, the delay has passed, and it is clear of every reference; a Leg likewise.
An anchorage's exact place therefore becomes public after the boat has left it, with the delay. With the rules off (delay 0) this protection is switched off on purpose, for a Stay as for a Leg ([section 7](#7-stays-in-the-public-answer)); the Owner's own hide still holds.

## 4. The public source: one door and its inputs

### 4.1 One door

[`PublicPassageSource`](../../../Libs/NashaLib/Tracking/Stats/PublicPassageSource.cs) (behind `IPublicPassageSource`) gathers inputs on every uncached request; the pure [`PublicPassagesBuilder.Build`](../../../Libs/NashaLib/Tracking/Domain/PublicPassagesBuilder.cs) applies the rules.
The design replaced the stored `public-passages` record, its stamp and the processing step with this. The source returns **only** a `PublicPassageSet` (the allow-listed `PublicPassage`, `PublicPoint` and `PublicStay` records, `StayKind` and the rules-off flag), so no segment, GPS fix or position outside the builder's output reaches the anonymous path; `PublicPassageSourceFacts` and `PublicPassagesApiFacts` assert the types.
It never reprocesses the segments.

The anonymous passages endpoint is given only `IPublicPassageSource`, and the stats endpoint only its own store.
`PublicPassagesApi` has no segment store and no `IGpsFixStore` (tests assert the constructor and the source's output type), so no segment or GPS fix can reach it.
The season timelapse and the public region text call the same source.

### 4.2 Inputs

1. Read the owner's settings through `ISettingsReader.GetAsync` (cached for `SettingsReader.CacheLifetime`); if they never loaded or cannot be read, throw (no publishing on catalog defaults).
2. `since` = [`Nasha:Stats:Since`](../../guides/settings-reference.md#nasha-stats-since); `cutoff` = now (to the millisecond) minus [`Nasha:Public:DelayMinutes`](../../guides/settings-reference.md#nasha-public-delayminutes) (with the delay at 0 the cutoff is now and the rules-off mode applies, [section 8](#8-the-rules-off-mode-delay-0)).
3. **With the rules on and no privacy zone saved the answer is empty** (the home berth would be published) and a fixed warning is logged; with the rules off (delay 0) no zone is needed.
4. List the stored segments. The **Legs** go through the rules below with their public flag.
   - The **Stays** go through the same rules ([section 7](#7-stays-in-the-public-answer)). A segment that cannot be read (including a `publicVisible` that is not a boolean, or a Stay kind that is not allowed, or a Stay with no centre) throws, so the answer is an error, never an unchecked list.
5. For each Leg that ends at or after `since`, read **the cleaned GPS fixes from its start to its end** (one range read across all Legs, cleaned like the splitter, then sliced per Leg).
6. If there are any Legs or Stays, one more read of the GPS fixes: from the newest UTC day strictly before today (or the cutoff, if earlier) up to the newest day the store holds (`GpsFixReads.ReadNewestAsync`).
   - These are the **reference GPS fixes**: the newest GPS fix, every GPS fix newer than the cutoff, and any GPS fix dated ahead of the clock.
7. The end position of the newest stored segment of any kind (from the list in step 4, before the Leg filter), as one more reference point ([section 5](#5-the-rules-in-the-order-the-builder-applies-them)).

## 5. The rules, in the order the builder applies them

```mermaid
flowchart TD
    leg["A stored Leg and its cleaned line"] --> few{"Fewer than two valid GPS fixes since Since?"}
    few -- yes --> dropped["Dropped and counted"]
    few -- no --> off{"Rules off (delay 0)?"}
    off -- yes --> jump
    off -- no --> latest{"Latest Leg or open Leg?"}
    latest -- yes --> withheld["Withheld: not published"]
    latest -- no --> cut{"Ends after the delay cutoff?"}
    cut -- yes --> withheld
    cut -- no --> hold{"Any point or run within the hold-back distance of a reference?"}
    hold -- yes --> withheld
    hold -- no --> jump["Jump cut: split at impossible jumps and the antimeridian"]
    jump --> trim["Zone trim: drop GPS fixes inside zone plus margin, split, end at the last real GPS fix outside"]
    trim --> simp["Simplify, then zone trim again"]
    simp --> round["Round positions and times, keep the newest passages (cap)"]
    round --> write["Return the passages"]
```

In words:

- A Leg with fewer than two valid GPS fixes since `Since` is dropped and counted.
- With the delay at 0 (rules off), the Leg skips the three withholding rules and goes straight to the jump cut. There are no zones, so the zone trims do nothing.
- Otherwise the Leg is withheld if it is the latest Leg or an open Leg, then if it ends after the delay cutoff, then if any point or straight run of it is within the hold-back distance of a reference (the latest Leg's line, an open or untrusted Leg's line, every GPS fix newer than the cutoff, the newest trusted GPS fix, and where the newest stored segment of any kind ends).
- A Leg that passes is cut at impossible jumps, then trimmed against every privacy zone (GPS fixes inside the zone plus margin are dropped, the line is split, and each piece ends at the last real GPS fix outside the zone).
- Each piece is simplified and trimmed again, rounded, and capped to the newest passages. The passages are returned.

| # | Rule |
|---|---|
| 1 | GPS fixes that are not `Valid` are ignored; a Leg's line is its GPS fixes at or after `Since`, in time order. |
| 2 | A Leg with fewer than two points is dropped and counted. |
| 3 | A Leg's end is the later of its segment's end and its last GPS fix. |
| 4 | (Delay above 0 only.) **The latest Leg is never public:** the Leg (with a trusted time) that ends last. **An open Leg is never public.** Their whole lines become hold-back references. |
| 5 | A GPS fix or Leg dated more than `FutureTolerance` ahead of the clock has an **untrusted time**: it is never the newest GPS fix, never the latest Leg, never moves the cutoff, and is counted. Its **position** still holds Legs back. A Leg with an untrusted end is a reference line. |
| 6 | (Delay above 0 only.) **Delay:** a Leg is public only if its end is at or before the cutoff. A Leg ending exactly on the cutoff is public. Otherwise it is withheld as too recent. |
| 7 | (Delay above 0 only.) **Hold-back:** a Leg is withheld if **any point, or any straight run between two consecutive points, of it** is within the hold-back distance (inclusive) of any reference: the latest Leg's line, an open or untrusted Leg's line, every GPS fix newer than the cutoff, the newest trusted GPS fix, and the end of the newest stored segment (any kind, open or closed). Pauses are part of the line and are tested like any other point. |
| 8 | **Jump cut:** a Leg is cut where two consecutive GPS fixes imply more than `MaxPlausibleSpeedKnots`, or sit either side of the antimeridian; a step under `MinStepMetres` at the same time is not a jump. Pieces under two points are dropped. This guards the geometry only. |
| 9 | (Delay above 0 only.) **Zone trim** ([section 6](#6-zone-trimming-zonetrimmer)) on each piece. |
| 10 | **Simplification:** each piece goes through `TrackSimplifier` (tolerance from `StartToleranceM`, doubled until every part has at most `MaxPointsPerPassage` points); the zone trim runs **again** on the simplified line, because a chord between two kept points can pass through a zone. The second pass's result is published, still made only of real GPS fixes. |
| 11 | **Rounding:** positions to `OutputDecimals` places, times to whole seconds, done in the builder so the stored record never holds finer values. A passage's `DistanceM` is the length of the piece as published. |
| 12 | **Caps:** at most `MaxPassages` are kept, the newest. The older ones are dropped; the lifetime miles do not use this record, so they are unaffected ([GPS fix processing §7.1](gps-fix-processing.md#71-what-is-counted)). |
| 13 | **Allow-list:** a public passage holds a start, an end, a length and its points (time, latitude, longitude). No GPS fix id, source, altitude, withheld counts or reasons. Nothing is ever jittered. |
| 14 | No Legs, nothing after `Since` or a cutoff before everything gives an empty list. |
| 15 | **The Owner's flag, applied last** ([section 9](#9-hiding-a-passage)): a Leg that passed every rule above is removed if its `PublicVisible` is false. It applies **also with the rules off**. The Leg's line was already used as a reference by rules 4 and 7, so hiding a Leg never makes a nearby Leg public. |

The builder output also carries counts for tests (too recent, latest, near the newest GPS fix, dropped short, dropped oldest, zone GPS fixes removed, zone pieces dropped, zone splits, ignored future GPS fixes, jump cuts, Legs removed because the Owner hid them); none is stored, served or logged.

Notes:

- **A bad coordinate fails closed.** A non-finite or out-of-range latitude or longitude (NaN, Infinity, latitude beyond 90, longitude beyond 180) in a reference GPS fix or the newest segment end means the builder cannot say where the boat is, so it publishes nothing; a Leg whose own line holds one is withheld whole, never drawn without the point.
  - Ingest already refuses such values, so this guards hand-edited data.
- Hold-back, rule 7, uses the stored GPS fixes, **not the clock and not the segments**: the feed or the segments may be stale. The newest GPS fix is read apart so a Leg that ended near where the boat is now is withheld even when no segment says the boat came back.
- A lone glitch as the newest GPS fix cannot move the reference away from the real latest Leg, because the newest **trusted** GPS fix is also a reference, and so is where the newest stored segment (a Stay included, open or closed) ends: the passage log built it from cleaned GPS fixes, so a glitch in the raw reference read cannot fake it.
  - It is a point only (`PublicPassagesRequest.NewestSegmentEnd`), never stored, served or logged; with no segment stored nothing is added.
- A GPS fix dated ahead of the clock can be the newest day in the store, so the read starts at the newest day strictly before today: a glitch dated later the same UTC day cannot hide the real newest GPS fix either (`GpsFixReadsFacts`, `PublicPassageSourceFacts`).
  - The raw reference reads are not cleaned, so a glitch with a plausible present time can still become the newest trusted GPS fix and push the real one out of the set; the newest segment's end is the backstop (see limit 7).
- The speed cut (rule 8) filters nothing else; the antimeridian cut means a real date-line crossing is two passages.

**The title.** After the Stay rules of [section 7](#7-stays-in-the-public-answer), a public passage's `title` is built by `PublicPassagesBuilder` from the places of the Stays right before and right after the Leg, and **only from Stays that passed every Stay rule** (the same list that gives the public Stays, so a hidden, zoned, delayed or held-back Stay, and with the rules on an open or newest one, never gives a name).

"X to Y"; "From X" when the Stay after is not public or does not exist yet (an open Leg); "To Y" when the one before is not; "Round trip from X" when both names are the same; null when neither end may be named, and the site then says "Leg N".

A neighbour that is another Leg or a withheld Stay gives no name, and the search never steps over it to a Stay further away. Every piece of a Leg that was cut at a zone or an impossible jump carries the same title.

## 6. Zone trimming (`ZoneTrimmer`)

`Nasha:Public:PrivacyZones` is a list of `{ Name, Lat, Lon, RadiusNm }` ([`Nasha:Public:PrivacyZones`](../../guides/settings-reference.md#nasha-public-privacyzones); Owner only; its limits and validation are in the reference). The rule uses real GPS fixes only; it never jitters, blurs, interpolates or invents a point.

1. Drop every GPS fix inside any zone's radius **plus `ZoneSegmentMarginNm`**. A GPS fix exactly on that distance counts as inside.
2. Where GPS fixes were dropped, the piece **ends at the last real GPS fix outside** and the next piece **starts at the first real GPS fix outside**. Nothing is put between them.
3. Also split where the straight run between two consecutive **kept** GPS fixes passes through any zone's radius plus the margin (a great-circle point-to-arc distance test, `ArcDistance`).
4. A piece of fewer than two points is dropped; a Leg wholly inside a zone vanishes; overlapping zones both apply.
5. The same trim runs once more after simplification (rule 10).

- The margin is a **constant** ([section 15](#15-constants-of-privacy)), not a setting. It also covers rounding to 4 decimals (a point moves by under 11 m) and the gap between a great-circle run and the line the map draws over short runs, so there is no separate check after rounding.
- The output has no field that reveals a zone: no flag, name or gap marker.
- The Add zone map asks the browser where it is once, only to centre the map, and never stores or sends it (the security header allows the site's own pages to ask).
- Zones come from the settings page or configuration, never from a file in the repository. No real coordinate belongs in the repo, a test, a doc or `appsettings`.
- Distances are great-circle on a sphere, within about 0.5% of the ellipsoid; choose a radius with that slack.
- **Where to put a zone:** a piece still ends at the last GPS fix before the zone, so a person who knows the radius can see roughly where it was. Put the centre a little off the real place and use a radius a bit larger than the place needs. That is the owner's configuration choice.

## 7. Stays in the public answer

The public answer has a second list, `stays`, beside the passages.

**A Stay goes through the same rules as a Leg, in the same order, with the same functions** (`PublicPassagesBuilder.BuildStays` reuses the reference list, `NearAny`, the zone limit and the rounding of the Leg code; no rule, number or order of the Leg path changed, and `PublicPassagesNoChangeFacts` pins the Leg output by SHA-256 fingerprints recorded before the change, with and without Stays present).

| Order | Rule for a Stay | Same as the Leg rule |
|---|---|---|
| 0 | A Stay whose centre or radius is not a real number, or that starts before `Since`, is withheld whole (fail closed; a Stay stored without a centre or radius throws in the source) | rule 2 and the bad-coordinate note; a Leg is cut at `Since`, a Stay is a place, so it must start at or after it |
| 1 | (Rules on.) The newest Stay (the one that ends last, with a trusted time) and an open Stay are withheld; with the rules off both are public | rule 4 (the same, mode for mode; changed 2026-12-31, see below) |
| 2 | A Stay that ends further ahead of the clock than `FutureTolerance` has an untrusted time and is withheld, also with the rules off | rule 5 (a Leg's untrusted GPS fixes are dropped from its line in both modes, and with the rules on its end is past the cutoff; a Stay's one end time cannot be trimmed, so the Stay is withheld whole in both modes) |
| 3 | (Rules on.) Public only if its end is at or before the cutoff; exactly on it is public | rule 6 |
| 4 | (Rules on.) Withheld if its **centre** is within the hold-back distance (inclusive) of any reference: the same list the Legs use, including the lines of the latest, open and untrusted Legs | rule 7 |
| 5 | Withheld if the Owner hid it (its own `PublicVisible`), also with the rules off | rule 15 |
| 6 | (Rules on.) Withheld if its circle touches a zone: the centre is within the zone's radius plus `ZoneSegmentMarginNm` plus **the Stay's own radius** (edge counts as inside) | rule 9 (a Leg is trimmed, a Stay is dropped whole) |
| 7 | Rounded like a Leg's points (`OutputDecimals`), times to whole seconds; at most `MaxPassages` kept, the newest, oldest first | rules 11 and 12 |

**Where a Stay is stricter than a Leg** (it can only publish less, never more): rows 0 (a Stay starting before `Since` is withheld whole), 2 (an untrusted time is withheld whole in both modes, where a Leg only loses the untrusted GPS fixes), 6 (a Stay is dropped whole at a zone, with its own radius added, where a Leg is trimmed) and 7 (the same cap), plus a Stay whose centre or radius is not a real number being withheld whole. Row 1 is no longer one of them.

**A Stay follows the Leg rules (Navin, 2026-12-31).** An open Stay is no exception: with the rules on the newest and the open Stay are withheld like the newest and the open Leg, and with the rules off (delay 0) they are published like them; the delay cutoff, the hold-back from the newest GPS fix, the zones and the Owner's hide are unchanged. **What an open Stay's end means:** its end is its stored `End` (the time of the newest GPS fix processed into it, or its leaving time). With the rules on an open Stay is withheld outright, before the delay test (rule 3), so an old stored end never lets it through, and where it sits near the boat (its centre is also the end of the newest segment, a hold-back reference) the hold-back (rule 4) would withhold it as well; with the rules off none of those tests runs and it is published with that end. Was: the newest and open Stay were withheld also with the rules off.

Row 4 differs in the other direction only in form: the hold-back is measured from the centre because the centre is all that is published.

- **What leaves:** `PublicStay`: start, end, one position, the kind (Anchor, Mooring, Marina or Laid up) and the Stay's place name (`Place`, null when none).
  - The name rides the same record, so rows 0 to 7 act on it as on the position: a Stay withheld, hidden, delayed, held back or inside a zone carries no name, and a Leg never does.
  - No radius, no counts, no speeds, no flag, no stored id, no country and no source (`PlaceSource` stays internal). The API names them `stay-0`, `stay-1`... by their place in the answer. The kind is public on purpose.
- **Never from a Stay:** it adds nothing to a Leg's references, so no Leg's output changes whatever Stays exist.
- **Not built, by design:** the season timelapse stays Legs only.
- **Fails closed like a Leg:** a Stay that cannot be read (a malformed `publicVisible`, a kind or source that is not allowed, one without a centre) makes the whole call an error; settings that never loaded throw before anything is read. Same cache, same rate limit, same `Cache-Control` as the passages.
- **A hidden Leg does not hide the Stay at its ends**, and a hidden Stay does not hide a Leg: each has its own eye.
- **The kind route:** `PUT /api/tracking/stays/{segmentId}/kind`, body `{ "kind": "Anchor" | "Mooring" | "Marina" }` (a body without a valid `kind` is refused), Owner only and checked before the body is read on both hosts, `no-store`, body at most `StayKindRoutes.MaxRequestBytes`.
  - It refuses an id that is a Leg or unknown (NotFound). It writes one audit entry first (`tracking.stay.kind`, field name `kind`, no id, time or value), sets the kind and the source Owner on the stored Stay (ETag-checked), clears the public answer on this host, and, only when something changed, asks for a processing run through `IProcessRequests` (the process-request queue, the same one new positions use) so step 2 recounts the nights.
  - Idempotent: a repeat changes nothing and asks for nothing.
- Tests: `PublicStaysFacts` (each rule above, the Leg fingerprints), `PublicPassageSourceFacts`, `PublicPassagesApiFacts`, `PublicPassagesBuilderFacts` (the allow-lists), `StayKindFacts`, `StayNightFacts`, `ProcessHostFacts` (both hosts).

## 8. The rules-off mode (delay 0)

The privacy boundary is best effort (AIS already shows the position), so the Owner may switch the public privacy rules off by **setting the delay to 00:00** on the settings page. There is no other switch (`PublicTrackingOptions.RulesOff`, one early branch in `PublicPassagesBuilder.Build`).

With the delay at 0:
- every stored Leg is public, **the newest and the open one included** (the open one up to its last stored GPS fix); so is every stored Stay, **the newest and the open one included** (a Stay the Owner hid, one with an untrusted time and one that cannot be placed excepted);
- there is no delay cutoff, no hold-back and no zone cut (the builder is given no zones);
- a GPS fix dated more than `FutureTolerance` ahead of the clock is left out of the line, so a bad clock cannot draw a wild line;
- kept as before: only a time and a position per point, the data-hygiene cuts (rule 8), simplification, rounding and the caps (rules 10 to 13), and the Stays through the same mode (the newest and the open Stay included, as for a Leg); a Leg or Stay the Owner hid stays out;
- no privacy zone is needed for the answer to be non-empty;
- the lifetime miles are never affected by the mode ([GPS fix processing §7.2](gps-fix-processing.md#72-live-no-delay)); they never read the public passages.

Switching to or from 0 takes effect on the next uncached request. While the delay is 0 the response carries `privacyRulesOff: true`.

On the settings page the delay is a slider and an hh:mm field; saving 0 asks for a confirmation in plain words and the page shows a notice while the value is 0 (`DelayCtl.tsx`, `delay-clock.ts`). "Live" with the rules off is only as fresh as the cache windows ([GPS fix serving §5](gps-fix-serving.md#5-the-anonymous-passages-endpoint)).

Tests: `PublicPassagesBuilderFacts`, `PublicPassagesApiFacts` and the settings page tests (`DelayCtl.test.tsx`).

## 9. Hiding a passage

The Owner can hide any one passage (a Leg) from the public and show it again, with one click on the eye in the corner of its card ([where we are](../site/where-we-are.md)). **Default is visible**: nothing changes for a passage until the Owner hides it.

**A Stay has its own eye** ([section 7](#7-stays-in-the-public-answer)): it is the same field, route and rules, and **hiding a Leg never hides the Stays at its ends** (nor hiding a Stay the Legs); the rest of this section is written about Legs, and the Stay differences are listed at its end.

- **The flag is a field on the Leg.** `Segment.PublicVisible` (default true) is stored in the Leg's own `segment` document ([GPS fix processing §4](gps-fix-processing.md#4-stored-records)); there is no other store, no time span and no id list. The live source reads it with the Leg, so there is no stamp or hash to keep in step.
- **Same id, same flag.** `ISegmentStore.UpsertAsync` never changes the stored flag, so a normal run keeps it when a Leg grows or is rewritten under the same id. Only `SetPublicVisibleAsync` (the toggle) changes it.
- **A Leg that overlaps a hidden Leg is hidden too (the overlap rule).** On every run, normal or reprocess, a Leg in the new output whose time range overlaps (more than a touching instant) a Leg that was hidden before the run is written hidden: a hidden Leg that splits is hidden in every part, a replacement whose start moved is hidden, and a merge of a hidden Leg with a visible neighbour is **hidden** (hidden wins).
  - A stored Leg that is visible but now overlaps is set hidden after the upsert. It over-hides on purpose; the Owner shows a Leg again with the eye, and a Leg that does not overlap stays as it was.
  - A hidden Leg removed altogether leaves nothing new. The run reports the count (`HiddenByOverlap`) and the audit entry names the field `hidden`. `PassageVisibilityOverlapFacts` covers each case on a normal run and a reprocess, over memory and the Cosmos store.
- **A reprocess keeps the flag where it is.** It writes with `SegmentUpsertOptions.RefreshDerived`: a stored segment of the same id keeps its `PublicVisible`, an Owner Stay kind and an Owner place whatever the run derives, so a hide that arrives at any moment of the run survives it (`AHideAndAStayKindMadeAtAnyStoreCallOfAReprocessSurviveIt`). It reads each stored segment's id, flag and span tolerantly once at its start (`ListVisibilityAsync`) for the overlap rule, the count below and the stale ids, and holds no copy of the flags to write back. It deletes stale ids only inside the range it covered (the oldest GPS fix to the pinned end): an older segment and one straddling the oldest GPS fix keep their hide, kind and place, and are not counted in the loss warning. A document with **no readable start and end** (an old shape) has no place in time and is deleted with the stale ids (Navin, 2026-12-20); a document with only one readable time is judged by it (inside the range deleted, outside kept). If it carries an Owner choice (hidden, an Owner or unreadable kind or place, on any id shape) it is counted in the loss warning, and the replacement of a hidden one is **not** hidden unless it overlaps a hidden Leg whose span can be read, so the warning says that and the Owner checks the passages afterwards. While such a document is stored, the reads fail and show nothing.
  - A hidden Leg whose id is **not** among the new ones (the splitter now starts the Leg at another time) is gone; the report and the confirmation below are about those ids.
  - **The dry run and the apply both warn** with that count (`NashaApp tracking process --reprocess`: "N hidden passage(s) have no matching leg ... a leg over the same time is hidden in its place; a hidden passage whose time cannot be read is removed, and its replacement is NOT hidden unless it overlaps a hidden leg whose time can be read. Check the passages afterwards and hide again any that you want hidden").
  - **An apply with a count above zero is refused unless confirmed**, before anything is written: the CLI dry run prints the count and `--apply` accepts it (the CLI sets `ConfirmHiddenLoss`), `ProcessRunRequest.ConfirmHiddenLoss` in the runner (the first step fails with the same words), and on the button a **second confirmation** that quotes the count (`confirmHidden` in the request; `ProcessApi` runs a dry-run preview first, so nothing is changed before it is confirmed).
    - The hand-run and runner paths call the same `PassageLogProcessor` rule.
  - After a confirmed reprocess the Process answer says how many hidden passages had no matching Leg, that a Leg over the same time is hidden in its place, and to check them. The report and the confirmation by id stay exactly as built even though the overlap rule now hides the replacement.
- **A flag that is not a boolean fails closed.** A segment document whose `publicVisible` is a string, null or a number is refused by the segment read (`InvalidDataException`, which the public path turns into a failure, never an answer), and reads as hidden when only ids and flags are listed for a reprocess.
- **Applies with the rules off** (delay 0): hiding is the Owner's explicit choice. It is applied last, so a hidden Leg still counts as a reference for the hold-back and the newest-GPS-fix rules (`PassageVisibilityBuilderFacts` pins it, for the latest Leg and for an open one).
- **The open Leg** can be hidden. It keeps its id while it grows, so the flag stays with it; with the rules on it is never public while it is open (with the rules off it is public unless hidden).
- **The toggle:** `PUT /api/tracking/passages/{segmentId}/visibility`, body `{ "visible": bool }` (a body without `visible` is refused, never read as hide), Owner only and checked before the body is read on both hosts, `no-store`, body at most `PassageVisibilityRoutes.MaxRequestBytes`.
  - Idempotent. An id that is not a stored Leg or Stay is NotFound.
  - It writes one audit entry first (`tracking.passage.visibility`, field name `hidden` or `shown`, no id or time), sets the flag on the stored Leg document (ETag-checked, `CosmosSegmentStore.MaxWriteAttempts` tries), then clears the public answer kept in memory on this host.
  - It starts no processing run: the public answer reads the flag live.
- **Hiding hides that passage only.** The places where a hidden Leg starts and ends can still show where the neighbouring public Legs end and start. Neighbouring Legs are **not** trimmed; the eye says so and the Owner can hide those Legs too. The eye's words are in `passage-visibility.ts` (`VISIBILITY_ENDS_NOTE`).
- **A hide during a run is refused, not lost.** The hide route takes the run lock itself for its audit entry and its write (a 60 second lease, `RunLock.EditAsync`, holder kind Edit) and releases it. While a Process, a Reprocess or another edit holds the lock (a live lease) it answers Busy (409) "Processing is running, try again in a few minutes." (review R-009); the role is checked first, so a role outside the list gets Forbidden, not Busy; and if one ever got through, no run overwrites a stored flag (review C-001); the Stay kind route and the settings a run reads are refused the same way ([GPS fix processing, While a run is going](gps-fix-processing.md#while-a-run-is-going-design-rule-navin-2026-12-18)). The privacy zones, the delay and the hold-back are not refused: a run does not read them, and they trim the public answer at request time. The stored zones of a segment are time zones, not privacy zones.
- **The segments answer** carries `publicVisible` on each Leg and Stay for the **Owner only**. It means "not hidden by the Owner", **not** "the public can see it": the delay, the hold-back and the zones still apply. The eye's words say so.
- **When it shows.** The next uncached request sees the flag. On the host that took the toggle the memory cache is cleared at once.
  - elsewhere, and for a visitor's browser or the edge, the cache windows apply ([GPS fix serving §5](gps-fix-serving.md#5-the-anonymous-passages-endpoint)): `PublicPassagesApi.CacheLifetime` in each host instance and `PublicPassagesApi.CacheControl` for browsers and the edge, so a passage hidden a moment ago can stay visible for up to the sum of those two windows to a visitor whose browser or the edge already holds the older answer.
  - nothing can recall a response already delivered.
  - **The list is never blank while it waits** (the old stamp is replaced by this).
- **The lifetime stats are not affected** (they read only the Segments' distances).
- **Stays:** `StayChoices` gives a new Stay the flag and Owner-set kind or place of an overlapping stored one, as the Leg arithmetic above does, on the Stays' own spans: by id (the store keeps the stored one), then by overlap (a new Stay overlapping a hidden Stay is hidden; a new Stay overlapping an Owner-kind Stay takes its kind and source Owner, the largest overlap winning when two differ).
  - The run counts them apart from the Legs (`HiddenStaysKept`, `HiddenStaysLost`, `HiddenStaysByOverlap`, `StayKindsKept`, `StayKindsLost`, `StayKindsByOverlap`); an unmatched hidden Stay or Owner kind adds to the same dry-run and apply warning, with its count (`PassageLogProcessor.LossMessage`), and an apply needs the same confirmation.
  - A stored kind that cannot be read counts as lost, so the reprocess asks first. Every other Stay (source Default or Detected) gets the detector's current guess.
- Tests: `PassageVisibilityFacts` (builder, processor and reprocess, runner, button API, toggle API, segments flag), `SegmentStoreContract` and `SegmentDocumentFacts` (the flag in every store, tolerant reads, malformed flags), `PublicPassageSourceFacts`, `PublicPassagesApiFacts`, `ProcessHostFacts` (both hosts); site: `where.test.tsx`, `ProcessPositionsCtl.test.tsx`, `e2e/where-we-are.spec.ts`, `e2e/admin-settings.spec.ts`.

## 10. What changes the answer, and when

Because it is computed from the stored Legs and the current settings, **every input takes effect on the next uncached request, with no run and no reprocess** (this replaced the stamp, which blanked the whole list after any change):

- a new closed Leg (it shows once it is past the delay and clear of the boat);
- the Owner hiding or showing a Leg or a Stay ([section 9](#9-hiding-a-passage)); each has its own eye;
- the Owner changing a Stay's kind (the kind is public; the route clears the answer on its host, [GPS fix processing §3.2](gps-fix-processing.md#32-the-run-service));
- a changed delay, hold-back or zone (the settings reader refreshes within `SettingsReader.CacheLifetime`);
- the newest GPS fix moving the hold-back reference (read at request time);
- a reprocessed log (empty until the reprocess, with a fixed warning).
- an empty public page therefore has one of these causes (no zone saved with the rules on, a log not reprocessed after a rule change, or the delay and the newest Leg holding everything back); there is nothing stored to refresh. If a run is stuck instead: [GPS fix processing, when processing is stuck](gps-fix-processing.md#when-processing-is-stuck).

What can lag is only the cache windows of [GPS fix serving §5](gps-fix-serving.md#5-the-anonymous-passages-endpoint). A visitor can see a just-hidden passage or Stay, or a Stay's old kind, until the memory cache (`PublicPassagesApi.CacheLifetime`) and the browser or edge cache (`PublicPassagesApi.CacheControl`) have expired.

**What keeps a hide immediate, and what cannot.**

- The toggle and **any change to a stored setting** (the delay, the hold-back, a zone: `ISettingsReader.GetChangeToken`) clear the passages answer kept in memory on **their own host** (`IPublicAnswerCache`). A computation that began before the clear never puts its older answer back (a generation counter), so a hide cannot be undone by a slow read.
- Another host instance, and a browser or edge copy, catch up within the cache windows (three in a row: the settings reader, the API's memory copy and the HTTP cache; the lifetimes are in [GPS fix serving §5.4](gps-fix-serving.md#54-caches) and the values in [§11](gps-fix-serving.md#11-constants-of-serving)).
  - **A hide therefore shows up for visitors within the cache windows, not at once**, and nothing can recall a response already delivered.
- The list is never blank while it waits: there is no stored public record or stamp to reprocess.
- **While the rules are off** the answer is served `no-store`, so switching them back on is not held back by a browser or edge copy.
- A failed or corrupt computation is remembered only briefly, and an error is never cached ([GPS fix serving §5.6](gps-fix-serving.md#56-errors-are-never-cached)).
- **Runbook, a change to the delay, the hold-back or a zone:** change the setting on the settings page; there is nothing to run, and after a deploy that changes a rule the answer follows it at once.

## 11. Fail closed

- An unreadable Leg or Stay, a `publicVisible` that is not a boolean, a Stay kind that is not allowed, a Stay with no centre or radius, a store failure or a settings store that cannot be read gives an **error** (the endpoint answers its fixed 500 with a trace id) or an **empty** answer, never an unchecked list; the logs say it in fixed words with no data.
- If the owner's settings never loaded, the public source throws instead of computing on catalog defaults, which would drop every zone ([GPS fix processing §3.4](gps-fix-processing.md#34-failure-and-staleness-behaviour)).
- With the rules on and no privacy zone saved, the answer is empty and a fixed warning is logged.
- A non-finite or out-of-range coordinate in a reference or in a Leg's own line withholds the Leg (or everything, for a reference); see the notes of [section 5](#5-the-rules-in-the-order-the-builder-applies-them).
- A flag that cannot be read as a boolean reads as hidden when only ids and flags are listed for a reprocess, and fails the segment read otherwise ([section 9](#9-hiding-a-passage)).
- The audit entries of the hide and kind routes carry field names only, and are written before the change.

## 12. Reviewing for leaks

**Reviewer checklist for leaks.**

1. `PublicPassagesApi`, `IPublicPassageSource` and `PublicPassage`/`PublicPoint`/`PublicStay`: no field other than the allow-list of [section 3](#3-what-may-leave-and-what-never-does); no segment store and no `IGpsFixStore` in the public API.
2. `PublicPassagesBuilder.Build`: the latest, open and newer-than-cutoff Legs never reach the output; the hold-back uses the newest GPS fix read apart; `ZoneTrimmer` runs before and after simplification and every published point is a real GPS fix.
3. `PublicPassageSource` reads only the Leg and Stay segments, the newest GPS fixes and the settings; its logs carry fixed text only, and the toggle's audit entry carries field names only.
4. The anonymous route is the only public one for positions; its cache rule is success only; the page calls no tracking, latest or logbook route when signed out (`e2e/where-we-are.spec.ts`).
5. Rounding: 4 decimals, whole seconds, 0.1 nm.
6. Hidden passages: the public answer, its logs and the stats carry no flag, count, id or time of a hidden passage; `PublicLeg.PublicVisible` has no default, so a caller cannot forget it; the flag in the segments answer goes to the Owner only; a flag that cannot be read as a boolean fails the read (never reads as visible).
7. Stays: a public Stay has only a start, an end, one rounded position, the kind and the place name; no radius, count, speed, flag, id, country or source ([section 7](#7-stays-in-the-public-answer)); the kind route and the eye are Owner only on both hosts and in the Static Web Apps rules.
8. One door: `PublicPassagesApi` takes only `IPublicPassageSource`, whose return type holds only the allow-listed public records (`PublicPassageSourceFacts` walks the type graph).
9. The stored zones, the country, `PlaceSource`, the checkpoint and the boat time zone are in no public type and no public response.
10. The region text and the Leg titles are derived from the public passages and public Stays only ([section 5](#5-the-rules-in-the-order-the-builder-applies-them), [public site values](../site/public-site-values.md)).

**The leak tests that pin the public types** (run them when a rule or a public type changes):

| Test | What it pins |
|---|---|
| `PublicPassageSourceFacts` | The source's output type graph holds only the allow-listed records; stale segments never leak a Leg that ended near the boat (`StaleSegmentsAreSafe...`). |
| `PublicPassagesApiFacts` | The constructor (source, clock, limiter, site options only), the exact serialised fields, no field about hidden passages, both hosts, errors not cached. |
| `PublicPassagesBuilderFacts`, `PublicPassagesReviewFacts`, `PublicPassagesSegmentFacts` | Each rule, the allow-lists, a chord with both ends outside a zone, a Leg that starts or ends inside, a zone centred on a GPS fix, overlapping zones, a zone across the antimeridian and at a pole, a GPS fix just outside the margin staying outside after rounding. |
| `PublicStaysFacts`, `PublicPassagesNoChangeFacts` | Each Stay rule; the Leg output pinned by SHA-256 fingerprints, with and without Stays. |
| `PassageVisibilityBuilderFacts`, `PassageVisibilityFacts`, `PassageVisibilityOverlapFacts` | The Owner's flag and the overlap rule, in the builder, processor, reprocess, runner and both hosts. |
| `GpsFixReadsFacts` | The reference reads (newest day strictly before today). |
| `LifetimeStatsProcessorFacts` | The processor and calculator take nothing from the public passages (a public-passages type in them fails the test). |
| `TimelapseApiFacts` | The anonymous Timelapse answers (year, Leg, geometry) have exactly their fields, and the year says `UTC`, never the boat zone. |
| `PublicPassageSourceFacts`, `BoatTimeZoneFacts` | No public answer type has a property whose name contains `TimeZone`, `Tz`, `Zone`, `Region`, `Iana`, `Country` or `PlaceSource`, in any letter case (`PublicAnswerNames`); only the site answer's cruising region is allowed. |
| `PublicSiteApiFacts` | The public site record is a fixed record; the region is computed from the public passages. |

## 13. Known limits

Limits, in plain words (limits 1 to 7 are named so other docs can point at them; they are not the labels of any earlier review). Limits that belong to processing or to serving are in [GPS fix processing §11](gps-fix-processing.md#11-known-limits-and-what-this-protects) and [GPS fix serving §12](gps-fix-serving.md#12-known-limits-of-serving).

- **Limit 1, the boat's clock (no received-at stamp):** GPS fixes carry the boat's own clock, so a boat with a wrong clock can bypass the delay. A server received-at stamp on each GPS fix, and a delay measured from it, is not built.
- **Limit 2, no real privacy zones yet (the home berth and other places):** **no real privacy zones are configured yet.**
  - The mechanism is built and tested, and with the rules on and no zone saved the public answer is empty (a fixed warning is logged), so nothing is published until a zone is set.
  - Places inside a zone are not hidden until a zone is set.
- **Limit 3, a published Leg can vanish when the boat comes back near it.**
  - The hold-back is re-checked on every uncached request, so a Leg that was shown can disappear from the next answer once the boat is within the hold-back distance again.
  - Someone who compares answers over time could learn the boat is back in that area. Accepted: making a published Leg permanent would break the rule that a Leg near the boat is withheld.
- **Limit 4, the hold-back compares points, not straight lines, of the latest Leg.** A Leg whose end is near a long straight run of the latest Leg (a silent gap) is not held back unless a point of the latest Leg is also near. (The reverse is covered: a Leg's own runs are tested against every reference point.)
- **Limit 5, map lines are straight in the map's projection** (Mercator), not great-circle arcs. Over a very long straight run (hundreds of miles with no GPS fix) the drawn line can pass inside a zone's radius even though the great-circle test passed. No position inside the zone is published, but the line is drawn across it.
- **Limit 6, cache windows.** After a change (a zone, the delay, the hold-back, a hide, a new Leg) the old answer can still be served for up to the cache windows ([section 10](#10-what-changes-the-answer-and-when)). The hold-back reads the newest GPS fix at request time, so a boat coming back near a published Leg is withheld on the next uncached request.
- **Limit 7, the glitch backstop is only as fresh as the segments.** A glitch with a plausible time can still be the raw newest GPS fix.
  - The end of the newest stored segment covers it only while the segments reach the boat's real place; if the boat has moved since step 1 last ran (or the tracker is off after a short last hop that made no segment), the real newest GPS fix may be missing from the references.
  - Best effort; the raw read is not cleaned and no threshold was added.
- **An end shows the anchorage.** Consecutive passages show where the boat stopped (the end of one) and for how long (the gap to the next start). Inherent in publishing passages with times. **Public Stays make it explicit**: after the delay and the same rules, the place, the dates and the kind of a stay are published on purpose.
- **The kind is public and unverified.** Every Stay reads Marina until the Owner says otherwise, so a public "Marina" may only mean "not set yet".
- **A kind change is not instant for visitors:** the queue's pickup, the run and the stats cache add up to about two minutes ([GPS fix processing §3.2](gps-fix-processing.md#32-the-run-service)), longer while a run from new GPS fixes is still waiting out its process delay; the public answer's own caches are the limit 6 windows.
- A Leg is public up to its true start and end, so its start can be a place the boat left days ago and has not returned to. The hold-back protects only against the boat's present place.
- The hold-back does not stop inference from timing and speed; the delay does.
- A Leg with a long pause or a silent gap is one passage with its straight line across the gap; the hold-back and the zones apply to that line like any other.
- **Hiding or overriding the public location:** the hide half is built ([section 9](#9-hiding-a-passage)); the **override text** ("Somewhere in the Gulf Islands") is **not built** and its two settings are dropped from the catalog (no setting hides the public location or overrides its text).
  - A passage hidden a moment ago can stay visible for a visitor whose cache holds the older answer.

- **With the rules off nothing is held back** (the newest and the open Leg and every zone are public); a short delay above 0 publishes a passage soon after it ends, while the newest Leg, the open one and the hold-back still apply.
- **Stats versus published** (best effort): the lifetime miles are the true live miles of the stored Legs, so they include distance inside a zone and on Legs the public page holds back. They show the total, never where. A change to the delay, zones or hold-back never changes the counters ([GPS fix processing §7](gps-fix-processing.md#7-step-2-the-lifetime-stats)).

## 14. Settings of privacy

Defaults, ranges and units are in the [settings reference](../../guides/settings-reference.md); this table says what each does and where it is read.
The label is the text the settings page shows. A stored value replaces the appsettings one; the public source reloads the settings (the settings reader's cache) on every uncached request ([settings guide](../settings/settings.md)).

| Setting key | Label on the page | What it does | Read in code |
|---|---|---|---|
| [`Nasha:Public:DelayMinutes`](../../guides/settings-reference.md#nasha-public-delayminutes) | Public delay after departure | Rule 6 of [section 5](#5-the-rules-in-the-order-the-builder-applies-them); **0 switches the public privacy rules off** ([section 8](#8-the-rules-off-mode-delay-0)); saving 0 asks for a confirmation and the page shows a notice while it is 0. The page has a slider and an hh:mm field. | `PublicPassageSource` (`PublicTrackingOptions.Delay`, `RulesOff`), `DelayCtl.tsx` |
| [`Nasha:Public:HoldBackNm`](../../guides/settings-reference.md#nasha-public-holdbacknm) | Keep clear of the boat's current position | Rule 7; not an anti-inference control (a Leg's end time and a cruising speed already bound where the boat can be); it stops a hop that ends where the boat is now | `PublicPassagesBuilder.NearAny` |
| [`Nasha:Public:PrivacyZones`](../../guides/settings-reference.md#nasha-public-privacyzones) | Privacy zones | The circles trimmed out ([section 6](#6-zone-trimming-zonetrimmer)); with none and the rules on the answer is empty | `PublicTrackingOptions.ZoneAreas`, `ZoneTrimmer` |
| [`Nasha:Stats:Since`](../../guides/settings-reference.md#nasha-stats-since) | Count lifetime stats from | Start of "lifetime"; also the public builder's earliest GPS fix (rule 1 of [section 5](#5-the-rules-in-the-order-the-builder-applies-them)). Owned by [GPS fix processing §9](gps-fix-processing.md#9-settings). | `LifetimeStatsOptions` |
| [`Nasha:Site:PublicRateLimitPerMinute`](../../guides/settings-reference.md#nasha-site-publicratelimitperminute) | Rate limit on public pages | Not a privacy control; owned by [GPS fix serving §10](gps-fix-serving.md#10-settings-of-serving). | `PublicPassagesApi`, `StatsApi` |

Zones come from the settings page or configuration, never from a file in the repository; no real coordinate belongs in the repo, a test, a doc or `appsettings`.
The settings page edits them on `/admin/` ([admin settings](../settings/settings.md)); the delay has a slider and an hh:mm field.

## 15. Constants of privacy

These are **not** catalog settings; their values live here and nowhere else. Changing one needs a code change.

| Constant | Value | Where | Why |
|---|---|---|---|
| `PublicPassagesBuilder.ZoneSegmentMarginNm` | 0.2 nm | `PublicPassagesBuilder.cs` | The zone's only extra safety margin; covers rounding and map-line straightness |
| `PublicPassagesBuilder.MaxPlausibleSpeedKnots` | 40 kn | same | Jump cut: no line through a glitch (geometry only) |
| `PublicPassagesBuilder.MinStepMetres` (private) | 25 m | same | GPS fixes this close at the same time are not an impossible speed |
| `PublicPassagesBuilder.MaxPointsPerPassage` | 100 | same | Size of a published piece |
| `PublicPassagesBuilder.MaxPassages` | 100 | same | Keeps the answer small; the newest Stays are capped at the same number |
| `StayKindRoutes.MaxRequestBytes`, `MaxSegmentIdLength` | listed in the [settings reference](../../guides/settings-reference.md#constants-not-settings) | `StayKindApi.cs` | Bounds of the kind route; their values are stated there only |
| `PublicPassagesBuilder.StartToleranceM` | 20 m (doubled until it fits; stops past 1,000,000 m) | same | Simplification start |
| `PublicPassagesBuilder.FutureTolerance` | 15 minutes | same | A GPS fix dated further ahead has no trusted time |
| `PublicPassagesBuilder.OutputDecimals` (private) | 4 decimals (about 11 m) | same | Rounding of published positions |
| `PublicPassagesApi.CacheControlRulesOff` | see [GPS fix serving §11](gps-fix-serving.md#11-constants-of-serving) | `PublicPassagesApi.cs` | Named here because the rules-off mode sets it; the value is owned there |
| Earth radius | see [GPS fix processing §10](gps-fix-processing.md#10-constants-in-code) | `TrackSimplifier`, `ArcDistance` | One constant for every distance (haversine) |
| Delay slider step on the settings page | 5 minutes (`DELAY_STEP_MINUTES` in `delay-clock.ts`; any whole minute is valid in the field and the API) | `Webs/NashaSite/src/components/admin/settings/delay-clock.ts` | Convenience only; not a rule |

## 16. Where the features disagree with the code

Navin decides the features; this lists where they differ from what is built:

- **Public passages**: the feature was updated on 2026-12-11 to match the code (past passages as lines of real GPS fixes after the delay; no regions). With the rules off the newest passage, which ends where the boat is, is public.
- **The delay**: the feature was updated on 2026-12-11 (a delay in minutes, 0 switches the rules off). The code publishes by Leg age and distance from the boat; with the delay at 0 the newest and the open Leg are public.
- **Privacy zones**: the feature was updated on 2026-12-11 (trimmed at radius plus a margin, not applied at delay 0).
- **Hide or override at any time**: the hide half is built ([section 9](#9-hiding-a-passage)); the override text ("Somewhere in the Gulf Islands") is not built, and its two settings are dropped from the catalog.
- **Crew and Lookout see exact, live, inside zones**: matches; there is no live feed, only the last known GPS fix.
- **Lifetime stats**: nights by kind are measured from the stored Stays since 2026-12-12; countries are counted from the stored segments since 2026-12-12.
- **AIS reminder**: nothing here; the reminder setting is not read by the privacy rules.

## 17. Simplification candidates

**These are observations for Navin to discuss, not decisions.**

| Candidate | Where | Cost today | What would go | What must stay |
|---|---|---|---|---|
| One more special case in the builder: `RulesOff` | `PublicPassagesBuilder.Build`, `PublicPassageSource` (no zone needed), `PublicPassagesApi` (`privacyRulesOff`) | The mode touches three places | Drop the mode if it is not used | The Owner's one switch and its confirmation |
| Many small rules in the builder | `PublicPassagesBuilder.Build` (15 rules, 2 trims, untrusted-time handling) | Each rule is tested but the interactions (future-dated GPS fixes, two trims, caps) are the hardest part to review | Drop untrusted-time handling if the trusted-clock assumption is acceptable; one trim if simplification is done first or never | Delay, latest Leg never, open Leg never, hold-back, zones |

Ruled out by Navin (2026-12-11): a stored cleaned line on each Leg. The public source reads and cleans the GPS fixes of each Leg itself, and that cost is accepted.

Things that must stay whatever is simplified:

- the one narrow source as the only thing the anonymous passages endpoint reads, returning only the builder's output type;
- the hold-back and the latest and open Leg exclusions, the delay, and zone trimming with real GPS fixes.

## 18. Code map

All paths under `Libs/NashaLib/Tracking/` unless noted; tests under `Tests/NashaLib.Tests/Tracking/` unless noted.

| Class | File | Responsibility | Tests |
|---|---|---|---|
| `StayKindApi` (`Libs/NashaApi/Tracking/`) | `StayKindApi.cs` | The Owner's kind route: audit, store, clear the cache, request a run at once | `StayKindFacts`, `StayKindRecountFacts`, `Hosts/ProcessHostFacts` |
| `PublicStay`, `PublicStaySegment` | `Domain/PublicPassages.cs`, `Domain/PublicPassagesBuilder.cs` | The public Stay and what the rules need of a stored one | `PublicStaysFacts`, `PublicPassagesNoChangeFacts` |
| `PassageVisibilityApi` (`Libs/NashaApi/Tracking/`) | `PassageVisibilityApi.cs` | The Owner's toggle | `PassageVisibilityFacts`, `Hosts/ProcessHostFacts` |
| `PublicPassagesBuilder` | `Domain/PublicPassagesBuilder.cs` | Every public rule (pure) | `PublicPassagesBuilderFacts`, `PublicPassagesReviewFacts`, `PublicPassagesSegmentFacts` |
| `ZoneTrimmer`, `ArcDistance` | `Domain/` | Zone trimming | `PublicPassagesBuilderFacts` |
| `PublicPassageSource`, `IPublicPassageSource` | `Stats/PublicPassageSource.cs` | The live source: inputs, builder, fail closed | `PublicPassageSourceFacts`, `PublicPassagesSettingsFacts` |
