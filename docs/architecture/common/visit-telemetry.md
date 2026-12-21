# Visit telemetry: pages, time spent and where visitors are from, with no personal data stored

> Feature: [Visit telemetry](../../features.md#visit-telemetry).
> Last updated: 2026-12-21 (the Captain's Locker pages are on the allow-list).

## 1. The design in short

- **What the Owner wants to know (Navin, 2026-12-17):** which pages are visited, for how long, from which place (city, state or region, country), the lifetime total of visits per region, and the lifetime total of visits per page from each region.
- **Every page view is recorded** as: the page, the place it came from (city, region, country), how long the page was visible, the time, and whether it looks like a bot. **Nothing else.** No IP address, no visitor id, no session id, no cookie, nothing kept in the browser, no browser string, no referrer ([privacy, section 6](#6-privacy-and-the-law)).
- **A tiny first-party script** on every page sends two beacons to our own API: one when the page opens, one when it is left (with the time the page was visible). First-party means ad blockers do not remove it and no third-party address is called. The two beacons are matched by a random id that lives only in the page's memory and is gone when the page closes.
- **The API forwards each beacon to Application Insights** (`svnasha-appi`, workspace `svnasha-log`) as a custom event with **no address and no place of its own**. The place comes from the Functions host's own request telemetry for the beacon request (the function `PostVisit`): Application Insights looks up the country, region and city from the visitor's address and **masks the address: the stored address is `0.0.0.0`** (its own default). The statistics join each `Visit` event to its request by the operation id. No GeoIP file to keep, no new database. (First tried: setting the address as the event's location from our code; on 2026-12-17 the events came back with no place at all while the host's request telemetry had the right one, so the join replaced it, and our code no longer passes the address on.)
- **The Owner reads the numbers on a card on the Stats page**: today, the last 7 days and the last 30 days (visits, average time on a page), the busiest pages, the busiest places, the latest visits, and the **lifetime totals per region and per page from each region**. The card and its route are **Owner only**, checked on the server.
- **Detail is kept 90 days** (the workspace's retention). **Lifetime totals are kept for good** in the settings store, as plain counts per place and page, added up once a day by a timer in NashaFn from Application Insights.
- **Bots are recorded and flagged.** The card shows people by default, with the bots counted on their own line.
- **Everyone is counted**, including the Owner's own visits and signed-in crew.
- **Not built:** unique visitors (no id exists to count), returning visitors, per-visitor profiles or a click path, the IP address, a consent banner, exports, alerts on traffic, heat maps, A/B tests, counting API calls.

## 2. What is recorded

| Field | Source | Notes |
|---|---|---|
| `visitId` | the page: a random id made when the page loads, held in memory only | joins the open beacon to the leave beacon; never stored on the device and never kept in the lifetime totals |
| `path` | the page: the path only, no query or fragment, at most 200 characters; **the API keeps it only if it is a known page, else `(other)`** (section 5) | |
| `country`, `region`, `city` | Azure: the location of the request's address, added by Application Insights to the host's request telemetry for the beacon and joined to the event by the operation id | not the browser's own location; approximate (a phone on a mobile network can show the carrier's city) |
| `isBot` | the API: a match of the browser string against a short list (`bot`, `crawler`, `spider`, `slurp`, `headless`, `lighthouse`, `curl`, `wget`, `python-requests`, `scrapy`, `monitor` and similar) | flagged, never dropped; **the browser string itself is not kept** |
| `visibleMs` | the page, on leave: the time the page was visible (Page Visibility), capped at 4 hours | **time spent on a page** |
| time | Application Insights, the event's own timestamp | |

**The address is never a field.** The API reads it only for the rate limit (`ClientAddress.From`: the last public forwarded entry), in memory, and never gives it to the sink: it does not log it, store it or put it in any record or event of ours. The host's request telemetry, which Application Insights masks after the place lookup, is where the place comes from.

## 3. The two beacons and the route

One anonymous route, `POST /api/visits`, `no-store`, answer `204`:

```json
{ "kind": "open", "visitId": "...", "path": "/our-story/" }
{ "kind": "leave", "visitId": "...", "visibleMs": 41230 }
```

- **The size of a body is at most 2 KB**; anything else is a 400 with no recording. The route accepts only these two shapes, validates every field (the id is 8 to 40 characters of letters, digits and hyphen; the path is cut to its limit and loses control characters, a query and a fragment), and never echoes a field back.
- **Cross-site:** a beacon the browser labels cross-site is refused with a 403 before the rate limit is read ([security section 6](security.md#6-the-cross-site-check)).
- **Rate limit:** 120 beacons per address per minute (best effort per instance, like the other anonymous routes; the address is held in memory only for this), so one address cannot flood the workspace.
- **The script** (`Webs/NashaSite/src/lib/visit-beacon.ts`, loaded from `BaseLayout`) sends `open` when the page is shown and `leave` with `navigator.sendBeacon` when the page is hidden or left (`visibilitychange` to hidden, `pagehide`). **It reads and writes nothing in the browser's storage**: no cookie, no `localStorage`, no `sessionStorage`. It fails silently: a page never breaks or waits for a beacon.
- **Single page navigation** does not exist on this site (every page is a full page load), so one page load is one visit.
- **Local (NashaWeb):** the route accepts the beacon and writes a log line of the path only; there is no Application Insights. The Stats card says "no visit data in Local".

## 4. Flow: from a beacon to a number

```mermaid
sequenceDiagram
    participant Page as Page script
    participant Api as API (NashaFn)
    participant Insights as Application Insights (svnasha-log)
    participant Timer as Nightly timer
    participant Settings as Settings store
    participant Card as Stats card (Owner)
    Page->>Api: POST /api/visits open (visitId, path)
    Api->>Api: validate, rate limit, bot flag from the browser string
    Api->>Insights: event Visit (path, isBot), no address and no place
    Insights->>Insights: the beacon request's own telemetry: look up country, region, city, then mask the address
    Api-->>Page: 204
    Page->>Api: POST /api/visits leave (visitId, visibleMs) when the page is left
    Api->>Insights: event VisitLeave (visitId, visibleMs)
    Card->>Api: GET /api/stats/visits (Owner)
    Api->>Insights: queries over the last 30 days (cached 60 seconds)
    Insights-->>Api: counts, places, pages, latest visits
    Api->>Settings: read the lifetime totals
    Api-->>Card: the numbers
    Timer->>Insights: yesterday's visits and time per place and page
    Timer->>Settings: add them to the lifetime totals (once per day)
```

## 5. Reading the numbers

- **Route:** `GET /api/stats/visits`, **Owner only** (a 404 for anyone else, like an unreadable record; the Stats page itself is public, so the card draws only for the Owner and fetches after sign-in), `private, no-store`. The answer is built by a few queries (Kusto) over Application Insights through the Log Analytics query client (`Azure.Monitor.Query`) with the Function's managed identity, cached for 60 seconds per instance.
- **The answer:** for today, 7 days and 30 days: visits, average and total time on a page, bot visits on their own line; the top 10 pages and the top 10 places (city, region, country); the latest visits, 20 at a time (the card loads 20 older ones as the Owner scrolls or presses a button, back to the 90 days kept; time, city, region, country, path, time spent, bot flag); and the lifetime totals.
- **Lifetime totals** (the settings store, one record `stats:visits`): a table of rows, one per **country, region and path**, each holding the number of visits and the total visible time. A daily timer in NashaFn (`VisitRollup`, 00:10 UTC) queries yesterday's visits grouped by country, region and path and **adds** them, once: the record holds `lastRolledDate`, so a re-run or a late run changes nothing. Everything adds exactly, because there is no unique count to merge. From the rows the card shows **lifetime visits per region** (rows added across paths) and **lifetime visits per page from each region**. The city is **not** kept in the lifetime table: it stays coarse (Navin: region and page).
- **Bounds (Navin, 2026-12-20: both the allow-list and the cap, because an unauthenticated caller could fill the permanent record):**
  - **Allow-list:** `VisitPaths.Pages` (`Libs/NashaLib/Common/Visits/VisitPaths.cs`) names every built page, with its end slash (a path without one gets it). Every other path, including a 404 address, a wrong case, a dot segment, an encoded slash, a non-ASCII or very long path, is `(other)`. Views that carry an id (journal post, locker guide, logbook project, edit) use a query string, which is stripped, so no pattern is needed and no private id can reach a row. **A new page is added to `VisitPaths.Pages`**; the dist-test `Tests/NashaSite.Tests/dist-tests/visit-paths.test.ts` fails, naming the page, until it is (and when a listed page is no longer built).
  - **Where it is applied:** in the beacon (`VisitsApi`), so the 90-day detail and the latest-visits list never hold free text from a caller (the beacon still answers as before; the Owner no longer sees which missing addresses were asked for), and again in the roll-up (`VisitRollupRule.Add`), which also folds rows stored earlier and cuts a place name to `MaxPlaceLength`.
  - **Row cap:** `VisitRollupRule.MaxRows`. When the record would pass it, the lowest-count rows (ties by country, region and path, in that order) are added to one row with no country or region and the path `(other)`, which is never dropped. Visits and time stay exact; only the place of the folded tail is lost.
  - **Row budget:** the cap is chosen from the measured size of a row, not the 80 bytes of the first estimate: a row is at most about 260 bytes with the longest place names, so a full record is about 1 MB, half of Cosmos's 2 MB item limit (`VisitBoundsFacts` serialises a full record and measures it). Typical rows are about 100 bytes.
- **The Stats card** (`Webs/NashaSite/src/components/stats/VisitsCard.tsx`): the numbers, the tables (pages, places, lifetime regions and, under a region, its pages) and the latest-visits list, light and dark, loading, error and empty states, and "no visit data in Local".

## 6. Privacy and the law

- **Navin's decision (2026-12-17): store no IP address and nothing on the visitor's device.** The place (city, region, country) comes from the address on its way in, and the address is masked straight after by Application Insights. Without an address, a visitor id or a session id, no record can be tied to a person, and the totals are counts.
- **Was (same day, replaced):** "no privacy in this path": the full IP address, a visitor id in `localStorage`, a session id, the browser string, the referrer and a role were recorded, with no consent step, and the legal risk of that was accepted. Navin replaced it after the risk was explained, because the numbers he wants (pages, time, place, lifetime totals per place and page) need none of it. Unique visitors and the lifetime unique count went with it.
- **Why this is expected to need no consent banner (not legal advice):** nothing is stored on or read from the device, so the EU and UK rule on cookies and similar storage is not triggered; the address is used for a moment to find the place and not kept; the data is aggregate counts and one record per page view with a coarse place. This is the same shape as the cookie-free analytics tools that run without a banner, and as the audience measurement some regulators exempt (for example the French CNIL). A city is a coarse place, though a very small town with a count of one is more telling than a region: the lifetime table stays at region level for that reason, and the 90-day detail is seen only by the Owner.
- **The privacy page must tell the truth.** It said that the site had no visitor analytics (`privacy.astro`: "visitor analytics at all"). It is rewritten in the same change: what is recorded (the page, the time spent, and the visitor's city, region and country worked out from the address, which is then discarded), that nothing is stored in the browser, why, who sees it (the Owner only), and how long (detail 90 days; lifetime totals per region and page afterwards).
- **Who can read the data:** the Owner (the Stats card, the Azure portal). Nobody else; the route is Owner only and nothing about a visit is in a public answer, a built page, the repository or a CI artifact.
- **Deletion on request:** there is no address, id or name to search for, so there is nothing to delete for one person; the privacy page says so.

## 7. Limits

| Value | Limit |
|---|---|
| Body of a beacon | 2 KB |
| Beacons per address | 120 a minute |
| Path | 200 characters, then only a known page (`VisitPaths.Pages`) |
| `visibleMs` | at most 4 hours |
| Detail kept | 90 days (the workspace retention; changing it is a Bicep setting) |
| Latest visits per page | 20 (`VisitsRoutes.LatestPageSize`), older pages on request, back 90 days |
| Height of the latest-visits and lifetime lists on the card | 24 rem (`max-h-96`, `SCROLL_BOX` in `VisitsCard.tsx`); each list scrolls inside the card, and scrolling the latest visits to their end loads the next 20 |
| Query cache | 60 seconds |
| Lifetime totals | one row per country, region and known page; at most `VisitRollupRule.MaxRows` rows, the tail folded into `(other)` (section 5) |

**Cost:** Application Insights ingestion on the workspace is free up to 5 GB a month and about $2.30 a GB after that (to be checked against the price list before the build). A visit is two events of about 1 KB, so 100,000 visits a month is roughly 0.2 GB. The queries from the Stats card and the timer are free at this volume.

## 8. Code layout

```text
Libs/NashaApi/Visits/VisitsApi.cs                 the beacon route (validate, bot flag, forward)
Libs/NashaApi/Visits/VisitStatsApi.cs             GET /api/stats/visits (Owner), the queries, the cache
Libs/NashaApi/Visits/VisitsContracts.cs           routes, the beacon and answer records
Libs/NashaLib/Common/Visits/                      the lifetime totals record and its store (settings store), the roll-up rule
Webs/NashaFn/Apis/Http/Visits/, Webs/NashaFn/Timers/VisitRollup.cs   the host mapping and the nightly timer
Apps/NashaWeb/Apis/Visits/                        the Local mapping (log line only)
Infra/modules/                                    Log Analytics Reader for the Function on `svnasha-log` (edit only; Navin deploys)
Webs/NashaSite/src/lib/visit-beacon.ts            the script, loaded by BaseLayout
Webs/NashaSite/src/components/stats/VisitsCard.tsx   the Owner card on the Stats page
Webs/NashaSite/src/pages/privacy.astro            rewritten
docs/guides/                                      the runbook entry: reading the data in the portal
```

## 9. Where the tests go

- `Tests/NashaLib.Tests/Visits/`: the beacon route (shapes, limits, bot flag, the address never given to the sink, a malformed body records nothing, no address or browser string in the forwarded event), the query that joins the place from the request telemetry, the Owner role rule on the stats route (a 404 for everyone else), the roll-up rule (idempotent for a date, a missed day, rows added per country, region and path), the query builders.
- `Tests/NashaSite.Tests/unit/lib/visit-beacon.test.ts`: the open and leave beacons, **no cookie and no storage is read or written**, failure is silent; `unit/components/stats/`: the card states.
- `Tests/NashaSite.Tests/e2e/visits.spec.ts` (every `/api/*` call stubbed): the beacon is sent on a page, the card draws for the Owner and not otherwise, and the dist-tests that the built pages hold no visit data.
- Test headers cite this document and its section; test names never do.

## 10. Streams and order of work

| Stream | Owns | Needs |
|---|---|---|
| Server | `Libs/NashaApi/Visits/**`, the lifetime record and roll-up in `Libs/NashaLib/Common/Visits/`, the timer and host mapping, the settings entry, Bicep (edit only), OpenAPI and the generated types (the only stream that regenerates them) | the contract |
| Site | `visit-beacon.ts`, the Stats card, the privacy page, the e2e and unit tests | the contract and the generated types at integration |

Order: this document, Navin's review, **a trial first** ([trials](../../instructions/trials.md)): send a beacon to the deployed route and read the request and the event back in the workspace to prove that the country, region and city arrive on the request and that the stored address is masked (done 2026-12-17: the events had no place, the host's requests did, hence the join). If either fails, the design changes before anything is built. Then **the shared contract (main session)**, two agents each writing a short document and pausing, the build with tests last, an integration agent, a review agent (the Owner-only route, the input validation and that no address or browser string reaches a record), the full checks, and the Bicep deploy by Navin after `what-if`.

## 11. Navin: comments

| # | Choice | My proposal | Navin: comments |
|---|---|---|---|
| 1 | Record the page, the time spent, the place (city, region, country) and the bot flag; nothing else (no address, no ids, no browser string, no referrer) | Yes, as you said | |
| 2 | The script stores nothing in the browser, so unique and returning visitors do not exist | Yes: it is what keeps the site free of a consent banner | |
| 3 | Lifetime totals are kept per country, region and page (visits and time), not per city | Yes: your list says region; the city stays in the 90-day detail | |
| 4 | The card shows people by default and bots on their own line | Yes | |
| 5 | The detail is 90 days; the card shows today, 7 and 30 days; the latest visits, 20 at a time as the Owner scrolls | Yes | |
| 6 | The privacy page is rewritten to say what is recorded and that nothing is stored in the browser | Required: the page says the opposite today | |
| 7 | A trial before the build: prove the city arrives and the address is masked in Application Insights | Yes: the whole design rests on it | |

## 12. Server implementation notes (where the design was silent)

- **Query client:** `Azure.Monitor.Query.Logs` (`LogsQueryClient`), the current package that replaced `Azure.Monitor.Query`; same Log Analytics queries, the host's `TokenCredential`. The workspace id is `Nasha__Visits__WorkspaceId` (`VisitsOptions`, a GUID, set by Bicep from `svnasha-log`'s id); outside Local a missing id fails the first query loudly rather than the host start, so alarms never depend on it. The queries are in `VisitQueries` (table `AppEvents`; events `Visit` and `VisitLeave`).
- **Events:** `Visit` has properties `path`, `isBot`, `visitId`; `VisitLeave` has `visitId`, `isBot` and the metric `visibleMs`. Neither carries an address or a place; the place is joined from the request telemetry of the beacon.
- **Beacon answers:** 204; 400 for a body over 2 KB, not JSON, an unknown field, a wrong shape or a bad field (nothing recorded, nothing echoed); 429 over 120 a minute per address. Any content type is read (a `sendBeacon` text body works). A time over 4 hours is cut to 4 hours; a negative time is a 400. A request with no browser string is flagged as a bot.
- **Stats route:** 404 for every caller who is not the Owner, signed in or not, checked before anything is read; do not add a Static Web Apps role rule for it (that would answer 401 or 403). "Today" is since 00:00 UTC; 7 and 30 days are rolling. The average time is over visits that reported a time. The people lists leave bots out; the latest list shows bots flagged.
- **Lifetime totals:** the record `stats:visits` is a document in the settings store (`VisitTotalsStore`); rows are people only (bots are left out) and hold visits and total milliseconds. The first run adds yesterday only; a missed day is caught up in order, at most 90 days back.
- **Retention:** the workspace retention default in `Infra/modules/monitoring.bicep` is now 90 days (it was 30), to match section 7. The role `Log Analytics Reader` on `svnasha-log` is assigned to the Function app in `functionAppRoles.bicep`. Navin deploys after `what-if`, and the role must exist before the first Stats read or roll-up.
- **Bots and `Visits` (decided at integration, 2026-12-17):** `VisitPeriod.Visits`, the average and total time, the top pages, the top places and the lifetime totals count **people only**; bots are counted separately in `BotVisits` and appear, flagged, in the latest-visits list. The card says "N bots not counted" under each total. Code: `Libs/NashaLib/Common/Visits/VisitQueries.cs` (`isBot == false`).
- **The latest visits, lazily (Navin, 2026-12-17):** `GET /api/stats/visits` carries the first 20 lines in `Latest` and `LatestNext`, the time of the oldest line when older visits exist. `GET /api/stats/visits/latest?before=<ISO time>` (`VisitsRoutes.Latest`) answers a `VisitLatestPage` of the next 20 older than `before`, exclusive. Owner only (404 for everyone else, checked first), private and no-store, no cache and no rate limit (as the stats route has none). The query asks for 21 rows and shows 20; the 21st only says that `Next` is set. A missing or unreadable `before` is a 400 and not the first page. Local answers an empty page. The window is 90 days back (`VisitStatsApi.LatestDays`), so the end note says "every visit in the last 90 days". Two visits in the very same instant at a page boundary could be skipped; the times have 100 ns resolution, so this is accepted. The card (`LatestVisits` in `VisitsCard.tsx`) loads when a marker near the list's end scrolls into view (an IntersectionObserver) or when "Load older visits" is pressed, never while a load is on its way; a failure shows a message and "Try again".
