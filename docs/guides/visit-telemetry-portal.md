# Reading the visit data in the Azure portal

> Last updated: 2026-12-17. For the design see [visit telemetry](../architecture/common/visit-telemetry.md); this page is the Owner's runbook for looking at the raw events when the Stats card is not enough.

Every page view is two custom events in Application Insights `svnasha-appi` (workspace `svnasha-log`), kept 90 days. There is no IP address, visitor id, session id or browser string in them; the place comes from Azure's own lookup of the address, which is then masked.

The event names and property names below follow the design ([section 2](../architecture/common/visit-telemetry.md#2-what-is-recorded), [section 4](../architecture/common/visit-telemetry.md#4-flow-from-a-beacon-to-a-number)). If the server code names a property differently, the code wins: check `Libs/NashaApi/Visits/VisitsApi.cs` and correct this page in the same change.

## 1. Open the logs

1. Azure portal, subscription `sub-free`, resource group `svnasha-rg`, **`svnasha-appi`**, then **Monitoring, Logs**. Close the query-picker dialog.
2. Set the time range to the period you want (the detail is kept 90 days). The queries below use the table names of the Application Insights **Logs** blade (`customEvents`). In the workspace `svnasha-log` the same data is in `AppEvents` (`Name`, `Properties`, `ClientCity`, `ClientStateOrProvince`, `ClientCountryOrRegion`).
3. Reading needs Reader or higher on the resource group. Nobody else is granted it.

## 2. Events and fields

| Event (`name`) | Sent | Fields in `customDimensions` | In `customMeasurements` |
|---|---|---|---|
| `Visit` | when a page opens | `visitId` (random, from the page's memory), `path`, `isBot` | none |
| `VisitLeave` | when the page is hidden or left | `visitId`, `isBot` | `visibleMs` (a number, not a property) |

The place is in the event's own columns: `client_CountryOrRegion`, `client_StateOrProvince`, `client_City`. `client_IP` is `0.0.0.0` (masked); if a real address ever shows there, stop and tell Navin: it is a privacy fault.

## 3. Queries

Latest 50 visits, with the time on the page:

```kusto
let leaves = customEvents
    | where name == "VisitLeave"
    | extend visitId = tostring(customDimensions.visitId), visibleMs = todouble(customMeasurements.visibleMs)
    | project visitId, visibleMs;
customEvents
| where name == "Visit"
| extend visitId = tostring(customDimensions.visitId), path = tostring(customDimensions.path), isBot = tobool(customDimensions.isBot)
| join kind=leftouter leaves on visitId
| project timestamp, client_City, client_StateOrProvince, client_CountryOrRegion, path, seconds = visibleMs / 1000.0, isBot
| order by timestamp desc
| take 50
```

Visits per day for 30 days, people and bots apart:

```kusto
customEvents
| where name == "Visit" and timestamp > ago(30d)
| extend isBot = tobool(customDimensions.isBot)
| summarize visits = count() by day = bin(timestamp, 1d), isBot
| order by day asc
```

Busiest pages this week (people only):

```kusto
customEvents
| where name == "Visit" and timestamp > ago(7d)
| where tobool(customDimensions.isBot) == false
| summarize visits = count() by path = tostring(customDimensions.path)
| top 10 by visits desc
```

Busiest places this week:

```kusto
customEvents
| where name == "Visit" and timestamp > ago(7d) and tobool(customDimensions.isBot) == false
| summarize visits = count() by client_CountryOrRegion, client_StateOrProvince, client_City
| top 10 by visits desc
```

Average time on a page, by page (the open and leave events joined on the page view's id):

```kusto
customEvents
| where name == "VisitLeave" and timestamp > ago(30d)
| extend visitId = tostring(customDimensions.visitId), visibleMs = todouble(customMeasurements.visibleMs)
| join kind=inner (
    customEvents
    | where name == "Visit"
    | project visitId = tostring(customDimensions.visitId), path = tostring(customDimensions.path)
  ) on visitId
| summarize averageSeconds = avg(visibleMs) / 1000.0, visits = count() by path
| order by visits desc
```

## 4. Check the privacy promises

Run these now and then. Each must return nothing, or 0.0.0.0 only.

```kusto
customEvents
| where name in ("Visit", "VisitLeave") and timestamp > ago(7d)
| where client_IP != "0.0.0.0"
| take 5
```

```kusto
customEvents
| where name in ("Visit", "VisitLeave") and timestamp > ago(7d)
| mv-expand key = bag_keys(customDimensions)
| summarize count() by tostring(key)
```

The second one must list only `visitId`, `path` and `isBot` (`visibleMs` is a measurement, in `customMeasurements`, not a property). Anything else is a fault.

## 5. If there is no data

- The Stats card says "No visit data in Local" on a local run: expected, there is no Application Insights.
- In Azure, nothing for a long time: the beacon route answers 204 and rate-limits quietly. Check `requests | where name has "visits"` for the route's own calls, then `exceptions`. Ad blockers do not remove a first-party route, but a browser that blocks `sendBeacon` falls back to a `fetch` that may fail silently.
- Rows older than 90 days are gone by design; only the lifetime totals (by country, region and page) remain, in the settings store.
