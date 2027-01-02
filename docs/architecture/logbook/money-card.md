# The Money card: one card on Projects, Maintenance and Inventory

> Feature: [Logbook](../../features.md) (Money), [Inventory](../../features.md).
> Last updated: 2027-01-02 (a note's cost counts on its optional spent-on date, else its recorded date; earlier: 2027-01-02 (built on three streams and integrated: the server (`INoteCostSource`, `MoneyRules`, `MoneyApi`, the routes), the removals (currency, the dashboard's `money`, Inventory's spent totals) and the site (`MoneyCard` on the three tabs); earlier: Navin's answers applied: default Last 12 months, currency field removed, Cancelled (and so skipped) not counted, top items dropped; the budget block dropped from the card)

## 1. The design in short

- **One Money card, the same controls on every tab.** Projects, Maintenance and Inventory each show it; only the figures differ. Editor and Owner see it; everyone else gets no card (and a 404 from the route).
- **Everything is USD** (Navin, 2027-01-02): a cost in another currency is converted by the Owner and entered in USD. The card has **no currency blocks**, and the **currency field is removed** from projects (section 8). Dropped means erased: the field, the per-currency totals and every mention go in the same change.
- **Period:** **Last 12 months (the default)**, This year, one calendar year (a dropdown of the years that have spending), All time. The year is the calendar year, in the boat's time zone.
- **Group by:** Total (the default), Year, Month, Category; and **Series** on Maintenance (what the port engine oil costs, year by year); **Kind** on Inventory (Tools, Equipment).
- **No budget block on the card** (Navin, 2027-01-02): a budget belongs to one project and has no date, so it does not fit a period. A project's budget stays on the project: its page (budget, spent, left, the bar) and the list's "Spent of budget" column are unchanged.
- **One read route replaces three sources**: the dashboard's `money`, and the inventory answer's `toolsSpent` and `equipmentSpent` go away (section 5).
- **The site draws and the server adds up**: the server sums per group and period (it alone sees every item, not only the loaded part of the list); the site only draws.

## 2. Words

| Word | Meaning |
|---|---|
| Spent (Projects, Maintenance) | The sum of `cost` over the notes of the projects or jobs counted, dated by the note's **spent-on date** when it has one, else its recorded date ([logbook section 5](logbook.md#5-projects-tasks-and-notes)) |
| Spent (Inventory) | The sum of `paid` over Tools and Equipment, dated by `purchasedAt` |
| Counted | A project or job whose status is not Cancelled (a skipped job is stored as Cancelled; Navin, 2027-01-02); every Tool and Equipment item |
| Period | `last-12-months` (the default), `this-year`, `year:2026` or `all` |
| Group | What the rows are: `total`, `year`, `month`, `category`, `series` (Maintenance), `kind` (Inventory) |
| Area | The tab: `Projects`, `Maintenance`, `Inventory` |

Spares carry **no money** (the inventory design, [section 8](../inventory/inventory.md#8-privacy-and-safety)) and are in no figure, until a way to price them is found (Navin, 2027-01-02); a price on a spare is not built.

## 3. The answer

`GET vessels/{vesselId}/money?area=&period=&group=` returns one answer for the card:

```json
{
  "area": "Maintenance",
  "period": "last-12-months",
  "group": "series",
  "years": [2025, 2026],
  "spent": 1840.5,
  "rows": [
    { "key": "series:port-engine-oil", "label": "Port engine oil",
      "spent": 420, "count": 3 },
    { "key": "series:none", "label": "Not in a series",
      "spent": 1420.5, "count": 11 }
  ]
}
```

- `years` lists the calendar years with spending in that area, oldest first, for the dropdown.
- `rows` are in the group's natural order (years and months ascending, categories and series by spent, largest first, at most 50; the rest are one "Other" row).
- An item with no date (a Tool without `purchasedAt`) is in **All time** only, in a row "No date"; every dated period leaves it out.
- The answer carries totals and group labels only; the route is Money-area only.

## 4. Who may do what

| Caller | Read the card |
|---|---|
| Public, Crew, Lookout | no: **404**, never 403 |
| Editor, Owner | yes |

Every route checks the Money area on the server for every request (CLAUDE.md). The role test names each role outside the list.

## 5. What goes away

Done (2027-01-02): everything listed here and in section 8 is removed from the server, the site, the generated API files, the tests and the docs.

- `dashboard.money` (the per-currency entries) and the per-currency Money card of the Projects home.
- The inventory answer's `toolsSpent` and `equipmentSpent`, and the "Tools spent" and "Equipment spent" figures of the Inventory page; the card's Kind grouping shows the same two numbers.
- The assistant's tools and the OpenAPI snapshot follow; the generated client is regenerated once.

## 6. The flow

```mermaid
sequenceDiagram
    participant U as Editor or Owner
    participant S as Site (Money card)
    participant A as API
    participant P as Projects and notes store
    participant I as Inventory store
    U->>S: picks period and group
    S->>A: GET money?area=&period=&group=
    A->>A: check the Money area (404 if not)
    alt area is Projects or Maintenance
        A->>P: read projects of the kind with their notes' costs
    else area is Inventory
        A->>I: read Tools and Equipment with paid and purchasedAt
    end
    A->>A: keep the counted items, cut to the period, group, sum
    A-->>S: years, rows, spent
    S-->>U: draws the card
```

Failure branches: a bad `area`, `period` or `group` is a 400 naming the parameter; a `group` that does not fit the area (`series` on Projects, `kind` on Maintenance) is a 400; a store failure is a 503 with the card showing the usual failure note and a Reload.

## 7. Limits (this document owns the numbers)

- At most 50 rows per answer, the rest in one "Other" row.
- Years shown: every calendar year with spending (no cap needed: a boat has a handful).

## 8. The currency field is removed

Decided by Navin (2027-01-02): nothing stores a currency; USD is the default everywhere. Projects carry a `currency` today (default USD) and a budget; totals are per currency. Because everything is USD, the field, its editing on the project form and in the assistant's project tools, the per-currency entries and every doc mention are removed in the same change. **Old stored documents** keep a `currency` value that is ignored on read and dropped the next time the project is written, as `actualCost` was. Notes' `cost` is already a plain amount.

## 9. Not built

- Spares' spending (no price on a spare); a boat season as the year; currencies; top items; exports (CSV) and charts; forecasts.

## 10. Code layout and tests

- **Server, as built:** `INoteCostSource` (`Libs/NashaLib/Logbook/Storage/INoteCostSource.cs`) is read by `MoneyApi` with one `NoteCosts` projection of the vessel's partition (`projectId`, `recordedAt`, `spentOn`, `cost` of notes that have a cost) next to the projects read of the kind (`MoneyApi` dates each item `SpentOn ?? RecordedAt`, so the period, the Year and Month groups and `Years` follow the day the money was spent), on the Cosmos, SQLite and in-memory stores. The year is a calendar year in the boat's time zone; Last 12 months is the current month and the eleven before it. `Years` are the years of every counted dated item. When more than 50 rows exist the rest are folded into `other`: the smallest for Category and Series, the oldest for Year and Month (placed first); the `No date` row is always kept. Routes: `MoneyEndpoints.cs` (NashaWeb) and `GetMoney.cs` (NashaFn); a caller outside Editor and Owner, a signed-out one included, gets 404.

- **Server:** `Libs/NashaLib/Logbook/Domain/MoneyRules.cs` (a plain rule: items, period, group in, rows out; no I/O, a clock only for `this-year` and `last-12-months`), `Libs/NashaApi/Logbook/MoneyApi.cs`, the route in the NashaWeb and NashaFn hosts. Inventory's read goes through the same rules with its own item list.
- **Site:** one `MoneyCard` component (period and group controls, the rows) used by `LogbookHome.tsx` (both kinds) and `InventoryPage.tsx`; the old per-currency card and the two Inventory spent figures are deleted. The card's types are the generated `MoneyResponse` (`money-types.ts` aliases them). The card asks again when its `refresh` prop changes: Inventory passes its list's reload counter, the Logbook home a counter bumped by each later answer of the list (a page restored from the cache), tested by an e2e spec.
- **Tests:** `Tests/NashaLib.Tests/Logbook/MoneyRulesFacts.cs` (period edges: the first and last instant of a year in the boat's time zone, a note dated on New Year's Day, a note entered in June and spent last March, Last 12 months on a leap day, an undated Tool, a Cancelled project or job, a job in no series, more than 50 categories), `MoneyApiRoleFacts.cs` (every role outside Editor and Owner gets 404), a host test through NashaWeb, `Tests/NashaSite.Tests/unit` for the card and `e2e` specs for the three tabs (stubbed `/api/*`, axe in light and dark, keyboard use).
