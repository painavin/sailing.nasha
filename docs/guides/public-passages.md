# Public passages

> Status: **DRAFT** (2026-12-11; the delay is in minutes and 0 switches the rules off). The first public projection of the boat's track: a minimal, conservative version (S3, S4, S9). It is not the full projection of [gps-tracking §3.7](../plan/gps-tracking.md).
> **Every rule, setting, constant, stamp and known limit is owned by [GPS fix processing](../architecture/gps-fix-processing.md); this page keeps how to run it, the answer's shape and the review checklist.**

What the public sees on [Where we are](where-we-are.md): past passages, from the stored Leg segments of the [passage log](passage-log.md), with the newest ones held back.
Built like [lifetime stats](lifetime-stats.md): computed by a command, stored as one document, served from the stored copy.
The lifetime miles do not use the passages published here: they come from the stored segments alone ([GPS fix processing §7](../architecture/gps-fix-processing.md#7-step-3-the-lifetime-stats)).

## What this protects and what it does not

The privacy boundary is **best effort**: the boat's AIS is public, so the rules stay simple and do not defend against someone who combines responses over time.
The Owner can switch all of the rules off with the delay (see "Switching the rules off").
The standard and the full list of limits are in [GPS fix processing §11](../architecture/gps-fix-processing.md#11-known-limits-and-what-this-protects).

## Flow

1. `NashaApp tracking public [--vessel nasha] [--apply] [--allow-no-zones] [--env ...]` runs [`PublicPassagesProcessor`](../../Libs/NashaLib/Tracking/Stats/PublicPassagesProcessor.cs).
   It reads the stored Leg segments, each Leg's cleaned line, the newest GPS fixes and where the newest segment ends (the hold-back references), builds the passages with the pure [`PublicPassagesBuilder`](../../Libs/NashaLib/Tracking/Domain/PublicPassagesBuilder.cs), and with `--apply` stores one `public-passages:<vessel>` document ([GPS fix processing §6.1 to §6.4](../architecture/gps-fix-processing.md#61-inputs)).
   A dry run writes nothing; an apply writes one audit entry (X4) of field names only.
   New GPS fixes also queue a run that applies it ([passage log §9](passage-log.md#9-processing-new-positions-d8)).
2. `GET /api/public/passages` ([`PublicPassagesApi`](../../Libs/NashaApi/Tracking/PublicPassagesApi.cs)) reads only that stored document, after a stamp check ([GPS fix processing §6.5 and §6.6](../architecture/gps-fix-processing.md#65-the-stamp-and-what-empties-the-record)).

**An apply is refused when no privacy zone is saved** (the home berth would be published) unless `--allow-no-zones` is passed; a dry run prints a count-only warning.
The queued run skips the step when no zone is saved.
An apply runs step 2 only, under the run lock (source Cli); a live run gives a Busy refusal and nothing is written. A dry run takes no lock.
The command prints counts only (GPS fixes read, stored legs found, public passages, legs withheld and why, legs dropped, GPS fixes and pieces the zones removed) and no position, GPS fix time or zone name.

## The rules

All are in the builder, pure and tested ([`PublicPassagesBuilderFacts`](../../Tests/NashaLib.Tests/Tracking/PublicPassagesBuilderFacts.cs), [`PublicPassagesReviewFacts`](../../Tests/NashaLib.Tests/Tracking/PublicPassagesReviewFacts.cs), [`PublicPassagesSegmentFacts`](../../Tests/NashaLib.Tests/Tracking/PublicPassagesSegmentFacts.cs)).
They are listed once, in [GPS fix processing §6.2](../architecture/gps-fix-processing.md#62-the-rules-in-the-order-the-builder-applies-them), and the zone rule in [§6.3](../architecture/gps-fix-processing.md#63-zone-trimming-zonetrimmer).

What the tests cover that is worth knowing when changing a rule: a chord with both ends outside a zone, a leg that starts or ends inside, a zone centred on a GPS fix, overlapping zones, a zone across the antimeridian and one at a pole, a GPS fix just outside the margin staying outside after rounding, and a stale segment set never leaking a leg that ended near the boat (`PublicPassagesProcessorFacts.StaleSegmentsAreSafe...`).

## Changing a setting retracts the record (the stamp)

What the stamp holds and what empties the record is in [GPS fix processing §6.5](../architecture/gps-fix-processing.md#65-the-stamp-and-what-empties-the-record).

**Runbook (every change to the delay, the hold-back or a zone):**

1. Change the setting (the settings page).
2. Run `NashaApp tracking public --env prod` (a dry run: check the counts) and then `--apply` with Navin's sign-in and confirmation.
3. Until step 2 is done the public page shows "No public passages yet." That is the intended safe state.
4. The same applies after the first deploy of any change to the builder: run the apply again.
5. New GPS fixes queue one run that applies it (with the privacy zone check; with no zone the run skips the step).
   A record that is not re-applied only gets stale (older legs, never newer ones), which is safe; but the boat returning near a published leg is not retracted until the next apply.

## Switching the rules off

The privacy boundary is best effort (AIS already shows the position), so the Owner may switch the public privacy rules off by **setting the delay to 00:00** on the settings page; there is no other switch.
What it does to each rule, the stamp and the stats is in [GPS fix processing §6.8](../architecture/gps-fix-processing.md#68-the-rules-off-mode-delay-0).
On the page: saving 0 asks for a confirmation in plain words, the settings page shows a notice while the value is 0, and the public page stops saying the passages are delayed because the answer carries `privacyRulesOff: true` ([where we are](where-we-are.md)).
Switching to or from 0 changes the stamp, so the answer is empty until the public step has run (the processing run does it, or `tracking public --apply`).
With the rules off, "live" is only as fresh as the last processing run plus the cache windows ([GPS fix processing §6.6](../architecture/gps-fix-processing.md#66-the-anonymous-endpoint)).

## Hiding one passage (S5)

The Owner can hide any single passage from the public, and show it again, with the eye in the corner of its card on the crew page ([where we are](where-we-are.md)); only the Owner sees it.
The choice is a field on the Leg (`PublicVisible`, default true), so there is no separate list. A normal run keeps it, and a rebuild carries it over to the Leg with the same id; when a hidden Leg's id no longer exists after a rebuild, its replacement is visible by default, so the rebuild warns with the count and needs a confirmation.
**After a click the public list is empty until the next processing run has rebuilt the record (about the process delay), and a visitor's browser or the edge can keep the older answer for a few more minutes.**
It applies with the rules off too. Everything else (the stored document, the stamp, the endpoint, the cache windows, the tests) is in [GPS fix processing §6.9](../architecture/gps-fix-processing.md#69-hiding-a-passage-s5).
`NashaApp tracking public` prints how many Legs were removed because the Owner hid them; the public answer never mentions it.
The override text half of S5 is not built.

## Settings (validated at startup)

The settings are owned by [GPS fix processing §9](../architecture/gps-fix-processing.md#9-settings) (what each does and where it is read) and the [settings reference](settings-reference.md) (default and range): the public delay, the hold-back, the privacy zones, the stats start date and the public rate limit.
They are edited on `/admin/` ([admin settings](admin-settings.md)); the delay has a slider and an hh:mm field; a stored value replaces the appsettings one, and `tracking public` reloads them at the start of every run.
Zones come from the settings page or configuration, never from a file in the repository; no real coordinate belongs in the repo, a test, a doc or `appsettings`.

## The endpoint

`GET /api/public/passages`, anonymous, no parameters (a query string is ignored), vessel fixed to `nasha`.
The answer is a GeoJSON-like `FeatureCollection` of `LineString`s, oldest first.
Each feature has exactly:

- `type`;
- `id` (`passage-<n>`);
- `geometry` (`type`, `coordinates` as `[lon, lat]`);
- `properties` (`startedAt`, `endedAt`, `times` (one per coordinate), `distanceNm`).

The collection also carries `privacyRulesOff`, true only while the stored record was built with the delay at 0.

Times are UTC to the whole second.
Nothing says where the boat is now, how many legs were held back or why.
The rounding, the caches, the rate limit and the failure behaviour are in [GPS fix processing §6.6](../architecture/gps-fix-processing.md#66-the-anonymous-endpoint) and [§10](../architecture/gps-fix-processing.md#10-constants-in-code).
`PublicPassagesApiFacts` checks the cache rule order, the exact fields, both hosts and that a failure is not cached.
Code: `PublicPassagesEndpoints.cs` (NashaWeb), `GetPublicPassages.cs` (NashaFn).

## Errors are never cached

Both hosts set `Cache-Control: no-store` on every failure response from this endpoint (tests: a 429 on both hosts, the 500 writer).
Whether Static Web Apps would cache an error on the route itself is unverified: check the live headers after the first deploy, requesting the route while the record is corrupt or rate limited.

## Known limits

All of them, in plain words, are in [GPS fix processing §11](../architecture/gps-fix-processing.md#11-known-limits-and-what-this-protects).
When Passages (D3, journeys made of Segments) arrive they replace the legs behind the same record.
Cosmos and the processor are tested over fakes and Sqlite; the live Cosmos container was not exercised.

## What a reviewer should check for leaks

The checklist is in [GPS fix processing §11](../architecture/gps-fix-processing.md#11-known-limits-and-what-this-protects) (the paragraph "Reviewer checklist for leaks").
