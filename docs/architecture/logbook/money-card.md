# The Money card: one card on Projects, Maintenance and Inventory

> Feature: [Logbook](../../features.md) (Money), [Inventory](../../features.md).
> Last updated: 2027-01-02 (design for Navin's review; nothing here is built)

## 1. The design in short

- **One Money card, the same controls on every tab.** Projects, Maintenance and Inventory each show it; only the figures differ. Editor and Owner see it; everyone else gets no card (and a 404 from the route).
- **Everything is USD** (Navin, 2027-01-02): a cost in another currency is converted by the Owner and entered in USD. The card has **no currency blocks**, and the **currency field is removed** from projects (section 8). Dropped means erased: the field, the per-currency totals and every mention go in the same change.
- **Period:** All time (the default), one calendar year (a dropdown of the years that have spending), This year, Last 12 months. The year is the calendar year, in the boat's time zone.
- **Group by:** Total (the default), Year, Month, Category; and **Series** on Maintenance (what the port engine oil costs, year by year); **Kind** on Inventory (Tools, Equipment).
- **Budget versus spent** stays on Projects (budget, spent, left, the bar), for All time only: a budget has no date.
- **Top items:** the five biggest in the period (projects, jobs, or tools), each a link. Built in the first version because it costs one sort.
- **One read route replaces three sources**: the dashboard's `money`, and the inventory answer's `toolsSpent` and `equipmentSpent` go away (section 5).
- **The site draws and the server adds up**: the server sums per group and period (it alone sees every item, not only the loaded part of the list); the site only draws.

## 2. Words

| Word | Meaning |
|---|---|
| Spent (Projects, Maintenance) | The sum of `cost` over the notes of the projects or jobs counted, dated by the **note's date** |
| Spent (Inventory) | The sum of `paid` over Tools and Equipment, dated by `purchasedAt` |
| Counted | A project that is not Cancelled, a job that is not Skipped or Cancelled; every Tool and Equipment item |
| Period | `all`, `year:2026`, `this-year` or `last-12-months` |
| Group | What the rows are: `total`, `year`, `month`, `category`, `series` (Maintenance), `kind` (Inventory) |
| Area | The tab: `Projects`, `Maintenance`, `Inventory` |

Spares carry **no money** (the inventory design, [section 8](../inventory/inventory.md#8-privacy-and-safety)) and are in no figure. If spending on spares is wanted later, it needs a price on the spare first; that is not built.

## 3. The answer

`GET vessels/{vesselId}/money?area=&period=&group=` returns one answer for the card:

```json
{
  "area": "Maintenance",
  "period": "year:2026",
  "group": "series",
  "years": [2025, 2026],
  "spent": 1840.5,
  "rows": [
    { "key": "series:port-engine-oil", "label": "Port engine oil",
      "spent": 420, "count": 3 },
    { "key": "series:none", "label": "Not in a series",
      "spent": 1420.5, "count": 11 }
  ],
  "budget": null,
  "top": [
    { "id": "project:…", "title": "Replace alternator", "spent": 610,
      "href": "/logbook/project/?id=…" }
  ]
}
```

- `years` lists the calendar years with spending in that area, oldest first, for the dropdown.
- `rows` are in the group's natural order (years and months ascending, categories and series by spent, largest first, at most 50; the rest are one "Other" row).
- `budget` is present only for `area=Projects`, `period=all`: `{ "budget": 0, "spent": 0, "left": 0, "projectCount": 0 }`, counting **budgeted open** projects only, as today ([logbook section 5](logbook.md#5-project-notes-what-a-project-spent-note-authors)). The card's open and completed sections of today are kept for All time. With any other period the budget part is not shown (a budget has no date).
- An item with no date (a Tool without `purchasedAt`) is in **All time** only, in a row "No date"; every dated period leaves it out.
- The answer never carries a title or text the caller may not read (a job the caller cannot see is not in `top`); the route is Money-area only.

## 4. Who may do what

| Caller | Read the card |
|---|---|
| Public, Crew, Lookout | no: **404**, never 403 |
| Editor, Owner | yes |

Every route checks the Money area on the server for every request (CLAUDE.md). The role test names each role outside the list.

## 5. What goes away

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
    A-->>S: years, rows, spent, budget (Projects, All time), top
    S-->>U: draws the card
```

Failure branches: a bad `area`, `period` or `group` is a 400 naming the parameter; a `group` that does not fit the area (`series` on Projects, `kind` on Maintenance) is a 400; a store failure is a 503 with the card showing the usual failure note and a Reload.

## 7. Limits (this document owns the numbers)

- At most 50 rows per answer, the rest in one "Other" row; 5 in `top`.
- Years shown: every calendar year with spending (no cap needed: a boat has a handful).

## 8. The currency field is removed

Projects carry a `currency` today (default USD) and a budget; totals are per currency. Because everything is USD, the field, its editing on the project form and in the assistant's project tools, the per-currency entries and every doc mention are removed in the same change. **Old stored documents** keep a `currency` value that is ignored on read and dropped the next time the project is written, as `actualCost` was. Notes' `cost` is already a plain amount.

## 9. Not built

- Spares' spending (no price on a spare); a boat season as the year; currencies; exports (CSV) and charts; forecasts.

## 10. Code layout and tests

- **Server:** `Libs/NashaLib/Logbook/Domain/MoneyRules.cs` (a plain rule: items, period, group in, rows out; no I/O, a clock only for `this-year` and `last-12-months`), `Libs/NashaApi/Logbook/MoneyApi.cs`, the route in the NashaWeb and NashaFn hosts. Inventory's read goes through the same rules with its own item list.
- **Site:** one `MoneyCard` component (period and group controls, the rows, the budget block, top items) used by `LogbookHome.tsx` (both kinds) and `InventoryPage.tsx`; the old per-currency card and the two Inventory spent figures are deleted.
- **Tests:** `Tests/NashaLib.Tests/Logbook/MoneyRulesFacts.cs` (period edges: the first and last instant of a year in the boat's time zone, a note dated on New Year's Day, Last 12 months on a leap day, an undated Tool, a Cancelled project, a job in no series, more than 50 categories), `MoneyApiRoleFacts.cs` (every role outside Editor and Owner gets 404), a host test through NashaWeb, `Tests/NashaSite.Tests/unit` for the card and `e2e` specs for the three tabs (stubbed `/api/*`, axe in light and dark, keyboard use).

## 11. Decisions for Navin

| # | Proposal | Why it needs a yes | Navin: comments |
|---|---|---|---|
| 1 | Remove the `currency` field from projects now, in the same change, rather than only hiding it on the card | It touches the project form, the assistant's project tools and stored documents (ignored on read) | |
| 2 | Spares stay out of the card (no price on a spare) | Spares' spending is then not tracked at all | |
| 3 | A job is counted unless Skipped or Cancelled; a project unless Cancelled | Today a job is in no figure; completed-but-unbudgeted work is counted in the new period views | |
| 4 | Budget versus spent only for All time on Projects | A budget has no date, so a year view cannot say "left" | |
| 5 | One new route replaces `dashboard.money` and the inventory spent fields | Fewer sources; the three tabs cannot drift | |
| 6 | "Top items" is in the first version | Small, but it is an extra panel | |
