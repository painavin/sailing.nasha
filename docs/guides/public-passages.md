# Public passages

> Status: **DRAFT** (2026-12-11; the delay is in minutes and 0 switches the rules off). The first public projection of the boat's track: a minimal, conservative version (S3, S4, S9). It is not the full projection of [gps-tracking §3.7](../plan/gps-tracking.md).
> **Every rule, setting, constant and known limit is owned by [GPS fix processing](../architecture/gps-fix-processing.md); this page keeps how to run it, the answer's shape and the review checklist.**

What the public sees on [Where we are](where-we-are.md): past passages, from the stored Leg segments of the [passage log](passage-log.md), with the newest ones held back, and the places the boat stayed (the Stays, see "Stays" below).
**Computed when asked** (decision [#103](../decisions/README.md#decision-103)): nothing is stored for the public passages. Each uncached request reads the stored Legs and the settings and runs the builder.
The lifetime miles do not use the passages published here: they come from the stored segments alone ([GPS fix processing §7](../architecture/gps-fix-processing.md#7-step-2-the-lifetime-stats)).

## What this protects and what it does not

The privacy boundary is **best effort**: the boat's AIS is public, so the rules stay simple and do not defend against someone who combines responses over time.
The Owner can switch all of the rules off with the delay (see "Switching the rules off").
The standard and the full list of limits are in [GPS fix processing §11](../architecture/gps-fix-processing.md#11-known-limits-and-what-this-protects).

## Flow

1. `GET /api/public/passages` ([`PublicPassagesApi`](../../Libs/NashaApi/Tracking/PublicPassagesApi.cs)) asks `IPublicPassageSource` ([`PublicPassageSource`](../../Libs/NashaLib/Tracking/Stats/PublicPassageSource.cs)), its only way in, and keeps the answer in memory for `PublicPassagesApi.CacheLifetime` ([GPS fix processing §6.6](../architecture/gps-fix-processing.md#66-the-anonymous-endpoint)).
2. The source reads the stored Leg and Stay segments (with the Owner's public flags), each Leg's cleaned line, the newest GPS fixes, where the newest segment ends (the hold-back references) and the settings, and builds the passages with the pure [`PublicPassagesBuilder`](../../Libs/NashaLib/Tracking/Domain/PublicPassagesBuilder.cs) ([GPS fix processing §6.1](../architecture/gps-fix-processing.md#61-inputs)).
3. The source returns only the builder's output type, so no segment or GPS fix can reach the anonymous path.

**With the rules on and no privacy zone saved the answer is empty** (the home berth would be published). An unreadable Leg, a flag that is not a boolean or a store that fails gives an error, never an unchecked list.
There is no command and no processing step for this: to see what the public sees, call the endpoint (locally through NashaWeb).

## The rules

All are in the builder, pure and tested ([`PublicPassagesBuilderFacts`](../../Tests/NashaLib.Tests/Tracking/PublicPassagesBuilderFacts.cs), [`PublicPassagesReviewFacts`](../../Tests/NashaLib.Tests/Tracking/PublicPassagesReviewFacts.cs), [`PublicPassagesSegmentFacts`](../../Tests/NashaLib.Tests/Tracking/PublicPassagesSegmentFacts.cs)).
They are listed once, in [GPS fix processing §6.2](../architecture/gps-fix-processing.md#62-the-rules-in-the-order-the-builder-applies-them), and the zone rule in [§6.3](../architecture/gps-fix-processing.md#63-zone-trimming-zonetrimmer).

What the tests cover that is worth knowing when changing a rule: a chord with both ends outside a zone, a leg that starts or ends inside, a zone centred on a GPS fix, overlapping zones, a zone across the antimeridian and one at a pole, a GPS fix just outside the margin staying outside after rounding, and a stale segment set never leaking a leg that ended near the boat (`PublicPassageSourceFacts.StaleSegmentsAreSafe...`).

## Changing a setting or a Leg takes effect without a rebuild

What changes the answer and when is in [GPS fix processing §6.5](../architecture/gps-fix-processing.md#65-what-changes-the-answer-and-when): a new closed Leg, a hide, a changed delay, hold-back or zone, and the newest GPS fix all show on the next uncached request. Only the cache windows lag, and **a hide shows up for visitors within those windows** (the host that took the toggle drops its memory copy at once).

**Runbook (a change to the delay, the hold-back or a zone):** change the setting on the settings page; there is nothing to run. After a deploy that changes a rule the answer follows the new rule at once.
The page is never blank while it waits (this replaced the stamp, open item #48).

## Switching the rules off

The privacy boundary is best effort (AIS already shows the position), so the Owner may switch the public privacy rules off by **setting the delay to 00:00** on the settings page; there is no other switch.
What it does to each rule and the stats is in [GPS fix processing §6.8](../architecture/gps-fix-processing.md#68-the-rules-off-mode-delay-0).
On the page: saving 0 asks for a confirmation in plain words, the settings page shows a notice while the value is 0, and the public page's card heading and map description stop saying the passages are past and delayed because the answer carries `privacyRulesOff: true` ([where we are](where-we-are.md)). No badge or other on-page message announces it (Navin, 2026-12-12).
Switching to or from 0 takes effect on the next uncached request.
With the rules off, "live" is only as fresh as the cache windows ([GPS fix processing §6.6](../architecture/gps-fix-processing.md#66-the-anonymous-endpoint)).

## Stays (open item #75, decisions #107 and #108)

A public Stay also carries the **place name** found at its centre in the GeoNames file (`Place`, null when none; decision #133). It is a field of the same record, so every rule below acts on it as on the position, and a Leg carries no place of its own. A public passage also carries a **title** (`Title`, null when no end may be named; decision #134): the journey, built by `PublicPassagesBuilder` from the places of the Stays right before and right after the Leg, and only from Stays that passed every rule below (the same list that gives the public Stays, so a hidden, zoned, delayed, held-back, open or newest Stay never gives a name). "X to Y"; "From X" when the Stay after is not public or does not exist yet (an open Leg); "To Y" when the one before is not; "Round trip from X" when both names are the same; null when neither end may be named, and the site says "Leg N". A neighbour that is another Leg or a withheld Stay gives no name, and the search never steps over it to a Stay further away. Every piece of a Leg that was cut at a zone or an impossible jump carries the same title. Each stored Stay has a **kind**: Anchor, Mooring or Marina (Marina until the Owner says otherwise; `StayKindDetector` is where a better guess will live, and the Owner's choice always beats a guess).
The public answer's `stays` list holds the Stays that pass **the same rules as the passages, in the same order** ([GPS fix processing §6.10](../architecture/gps-fix-processing.md#610-stays-in-the-public-answer)): the delay, the newest and open Stay never, the hold-back from the Stay's centre, the Owner's eye, privacy zones (with the margin and the Stay's own radius) and the rules-off mode.
Nothing about those rules changed. A public Stay is a start, an end, one rounded position and the kind; nothing else.
**A Stay has its own eye: hiding a Leg does not hide the Stay at either end of it**, and hiding a Stay does not hide a Leg.
The three night counters count every stored Stay by its kind and are live, like the miles ([lifetime stats](lifetime-stats.md)); the Owner sets the kind with `PUT /api/tracking/stays/{segmentId}/kind`.

## Hiding one passage (S5)

The Owner can hide any single passage from the public, and show it again, with the eye in the corner of its card on the crew page ([where we are](where-we-are.md)); only the Owner sees it.
The choice is a field on the Leg or Stay (`PublicVisible`, default true), so there is no separate list. A normal run keeps it, and a rebuild carries it over to the Leg with the same id; a Leg that overlaps a hidden one (a split, a moved start, a merge) is hidden too, and a rebuild warns with the count of hidden passages whose Leg id no longer exists and needs a confirmation.
**Hiding a passage hides that passage only:** the places where it starts and ends can still show where the passages next to it end and start, and you can hide those too; neighbours are not trimmed.
**After a click the next uncached request leaves the passage out; a visitor's browser, the edge or another host's memory copy can keep the older answer for the cache windows ([GPS fix processing §6.6](../architecture/gps-fix-processing.md#66-the-anonymous-endpoint)).**
It applies with the rules off too. Everything else (the stored flag, the endpoint, the cache windows, the tests) is in [GPS fix processing §6.9](../architecture/gps-fix-processing.md#69-hiding-a-passage-s5).
The public answer never says how many Legs were hidden.
The override text half of S5 is not built.

## Settings (validated at startup)

The settings are owned by [GPS fix processing §9](../architecture/gps-fix-processing.md#9-settings) (what each does and where it is read) and the [settings reference](settings-reference.md) (default and range): the public delay, the hold-back, the privacy zones, the stats start date and the public rate limit.
They are edited on `/admin/` ([admin settings](admin-settings.md)); the delay has a slider and an hh:mm field; a stored value replaces the appsettings one, and the live source reads them through the settings reader's cache.
Zones come from the settings page or configuration, never from a file in the repository; no real coordinate belongs in the repo, a test, a doc or `appsettings`.

## The endpoint

`GET /api/public/passages`, anonymous, no parameters (a query string is ignored), vessel fixed to `nasha`.
The answer is a GeoJSON-like `FeatureCollection` of `LineString`s, oldest first.
Each feature has exactly:

- `type`;
- `id` (`passage-<n>`);
- `geometry` (`type`, `coordinates` as `[lon, lat]`);
- `properties` (`startedAt`, `endedAt`, `times` (one per coordinate), `distanceNm`).

The collection also carries `privacyRulesOff`, true only while the delay is 0, and `stays`, a list of exactly `id` (`stay-<n>`), `kind` (`Anchor`, `Mooring` or `Marina`), `startedAt`, `endedAt`, `latitude` and `longitude` (4 decimals); empty when there are none.

Times are UTC to the whole second.
Nothing says where the boat is now, how many legs were held back or why.
The rounding, the caches, the rate limit and the failure behaviour are in [GPS fix processing §6.6](../architecture/gps-fix-processing.md#66-the-anonymous-endpoint) and [§10](../architecture/gps-fix-processing.md#10-constants-in-code).
`PublicPassagesApiFacts` checks the cache rule order, the exact fields, both hosts, that a failure is not cached and that the API holds only the source; `PublicPassageSourceFacts` checks the request-time rules.
Code: `PublicPassagesEndpoints.cs` (NashaWeb), `GetPublicPassages.cs` (NashaFn).

## Cache header of the answer

The hosts set `Cache-Control` on each answer (values: [GPS fix processing §10](../architecture/gps-fix-processing.md#10-constants-in-code)); the static web app rule sets none. That the header passes through is **unverified until after a deploy**: run `curl -sI` on `/api/public/passages` (rules on: `PublicPassagesApi.CacheControl`; rules off: `no-store`).

## Errors are never cached

Both hosts set `Cache-Control: no-store` on every failure response from this endpoint (tests: a 429 on both hosts, the 500 writer).
Whether Static Web Apps would cache an error on the route itself is unverified: check the live headers after the first deploy, requesting the route while a segment is corrupt or rate limited.

## Known limits

All of them, in plain words, are in [GPS fix processing §11](../architecture/gps-fix-processing.md#11-known-limits-and-what-this-protects).
When Passages (D3, journeys made of Segments) arrive they replace the legs behind the same source.
Cosmos and the source are tested over fakes and Sqlite; the live Cosmos container was not exercised. Every uncached request reads the Legs and the GPS fixes they span, bounded by the cache and the rate limit.

## What a reviewer should check for leaks

The checklist is in [GPS fix processing §11](../architecture/gps-fix-processing.md#11-known-limits-and-what-this-protects) (the paragraph "Reviewer checklist for leaks").
