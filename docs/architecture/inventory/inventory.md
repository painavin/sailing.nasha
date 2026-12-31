# Spares and inventory: what is aboard, what is low, what to buy

> Feature: [Spares and inventory](../../features.md#spares-and-inventory).
> Last updated: 2026-12-30 (design reviewed; the contract, the stores, the API, the endpoints, triggers and the site are built and merged on the demo branch). A list of the spare parts and supplies aboard, kept next to the logbook. Private (Crew read; Editor and Owner edit); nothing is public and nothing sends a notification.

## 1. The design in short

- **A spare is one record** (a part or a supply: "Impeller", "Fuel filter"): where it is, how many are aboard, the least that should be aboard, its part number and what it fits. It is a new document type in the existing `logbook` Cosmos container, so no container and no Bicep change.
- **Four views of one list:** All items, **Low stock** (on hand is below the minimum), **To buy** (low stock, plus anything flagged by hand) and **Recently used** (the count went down in the last 30 days). They are worked out by the server, never stored.
- **The count changes by an amount, never by a new total.** The − and + buttons and "Bought" send "change by −1". Two phones pressing − at once both count: the store re-applies the change when a write lands in between (last write wins, the posts design).
- **"Bought" is a change with a flag:** it asks how many, adds them and clears the To buy flag.
- **The history is the last 10 changes on the record** (who, when, by how much), plus the audit log, which keeps every one.
- **Crew, Lookout, Editor and Owner read** the list; **only Editor and Owner write**: add, edit and delete items, change a count (− / +), Bought and flag To buy (Navin, 2026-12-30: the hierarchy of the Logbook area, no exceptions). Everything else is 404.
- **One page, five routes,** the Inventory tab beside Logbook, Projects and Maintenance.
- Kept out on purpose ([section 10](#10-not-built)): units, supplier, a managed location list, photos, barcodes, alerts, and the link from a job to the parts it needs.

## 2. Words

| Word | Meaning |
|---|---|
| Spare | One inventory record: a part or supply with a count. |
| On hand | How many are aboard now. A whole number, 0 or more. |
| Minimum | The least that should be aboard; 0 means no minimum. |
| Low stock | `onHand < minimum` (with a minimum above 0). Exactly at the minimum is not low. |
| To buy | Low stock, or flagged with `toBuy`. |
| Recently used | A spare whose count went down within the last 30 days (`lastUsedAt`). |
| Critical | A yes/no marker on a spare that must never run out; it is shown with a mark and sorts first in Low stock. |
| Change | One entry in a spare's history: when, who, by how much. |

## 3. The schema

The `logbook` container, partition `/vesselId`, document `type` = `spare` (the logbook's own queries filter on `type`, so spares do not appear in project lists). The id is `spare:` plus a short random id.

```json
{
  "id": "spare:s-4k9x2m",
  "vesselId": "nasha",
  "type": "spare",
  "name": "Impeller",
  "category": "Engines",
  "location": "Port engine bay",
  "onHand": 1,
  "minimum": 2,
  "partNumber": "PN-0000",
  "fits": "Engines",
  "notes": "Spare for the port engine; ask for the larger kit.",
  "critical": true,
  "toBuy": false,
  "lastUsedAt": "2026-12-28T15:10:00Z",
  "changes": [
    { "at": "2026-12-28T15:10:00Z", "by": "navin", "delta": -1 }
  ],
  "stamp": { "createdBy": "navin", "createdAt": "2026-11-02T12:00:00Z",
             "updatedBy": "navin", "updatedAt": "2026-12-28T15:10:00Z" }
}
```

- `category` is one of the Logbook's categories ([logbook](../logbook/logbook.md), the same list projects use).
- `location` is free text. The page offers the locations already used as suggestions (the answer carries them).
- `changes` keeps the 10 newest, newest first; older entries are only in the audit log. A change made by Create is not an entry (the count starts at `onHand`).
- Dates are `DateTimeOffset` in UTC, **stored as epoch milliseconds** like every stored date ([time-and-dates](../common/time-and-dates.md) section 1); the example above shows them as text only for reading, and `logbook verify` refuses ISO text. No state diagram: a spare has no states; Low stock and To buy are worked out.

## 4. Who may do what

Roles are the Entra app roles, each including the ones before it: Public, Crew, Lookout, Editor, Owner. The area is the Logbook's.

| Action | Crew | Lookout | Editor | Owner |
|---|---|---|---|---|
| Read the list and the counts | yes | yes | yes | yes |
| Change the count (− / +), Bought, flag or clear To buy | no | no | yes | yes |
| Add, edit or delete a spare | no | no | yes | yes |

- A caller below Crew (Public or signed out) gets **404** on every route. A Crew or Lookout calling any write (Add, edit, delete or `/use`) gets 404 too, never 403, as the logbook does since 2026-12-31. One difference: the inventory also answers 404 to a caller who is not signed in, where the logbook answers 401.
- The simulated vessel needs an Editor, as for maintenance.
- Nothing here is cost or money data, so there is no Money-reader rule.

## 5. The API

Five routes under `/api`, all `Cache-Control: no-store` (the site's rule for `/api/*`; nothing here is cacheable).

| Method | Route | Who | What |
|---|---|---|---|
| GET | `vessels/{v}/inventory?view=&q=` | Crew and above | One answer for the page: `{ counts, items, toBuy, locations }`. `view` is `All` (default), `LowStock`, `ToBuy` or `RecentlyUsed`; `q` searches name, part number, fits and location. `counts` has all four views' counts (not narrowed by `q`), `toBuy` is the To buy panel (up to 50 items), `locations` the distinct locations in use. Each item carries `low` (worked out), its last 10 changes with the person's display name (null for someone who has left), and `lastUsedAt`. Items are sorted by name. |
| POST | `vessels/{v}/inventory` | Editor, Owner | Create a spare (`name`, `category`, `onHand`, `minimum` and the optional fields, with `toBuy` for "Add by hand"). |
| PUT | `vessels/{v}/inventory/{id}` | Editor, Owner | Change a spare's fields. It never changes `onHand`, `changes`, `lastUsedAt` or `toBuy`. |
| DELETE | `vessels/{v}/inventory/{id}` | Editor, Owner | Delete a spare. |
| POST | `vessels/{v}/inventory/{id}/use` | Editor, Owner | Body `{ delta?, toBuy? }`: change the count by `delta` (a non-zero whole number) and/or set the To buy flag. "Bought" is `{ delta: +n, toBuy: false }`. |

- **Validation** (a 400 on the field): a `delta` that would take `onHand` below 0 is refused on `delta` ("Only 1 on hand"); limits in [section 9](#9-limits); an unknown category is refused on `category`.
- One list answer carries everything a page needs; there is no follow-up call and no paging (a boat holds a few hundred spares, and the limit is 500).
- A spare that is not in the vessel is 404.

```mermaid
flowchart TD
    A["GET inventory"] --> B{"Caller is Crew or above?"}
    B -- no --> N["404"]
    B -- yes --> C["Read every spare of the vessel"]
    C --> D["Work out low stock, to buy, recently used"]
    D --> E["Counts for the four views, then filter by view and q"]
    E --> F["items, the To buy panel, locations"]
```

```mermaid
sequenceDiagram
    participant U as Editor in the browser
    participant A as NashaApi
    participant S as Inventory store
    participant L as Audit log
    U->>A: POST inventory/{id}/use { delta: -1 }
    A->>A: Role check (Editor or Owner), else 404
    A->>S: UpdateAsync(id, apply delta)
    Note over S: re-reads and re-applies if a write lands in between (3 tries, then 409)
    S-->>A: new spare, or 404, or 400 "Only n on hand"
    A->>L: write the change (once, after the update succeeds)
    A-->>U: the spare, with its history
```

## 6. Concurrency

A retried `/use` applies twice: it carries no idempotency key, by design (a count is a list, not a command to the boat; the history shows both). Editing a spare whose category has since been removed from the Logbook settings needs a current category in the request.

Last write wins, the posts design: no ETag, no `If-Match`. The store's `UpdateAsync(change)` re-reads and re-applies the change when a concurrent write lands (at most three tries, then 409). The function passed to it does no I/O: the audit entry is written once, after the update succeeds. Because `/use` applies an amount and not a total, a − on one phone and a + on another never undo each other. The Edit route changes only the descriptive fields, so an edit never overwrites a count changed meanwhile.

## 7. The site

- **The tab:** Inventory is a link in the Logbook switch (Projects and Maintenance are the in-page switch of `LogbookHome.tsx`) to its own page, `/logbook/inventory/`, where the same switch is drawn with Inventory current and the header sits where it does on the other two. Crew and above see it; others are sent to sign in, as for the logbook.
- **Cards:** All items, Low stock, To buy, Recently used, with the counts from the server; a card is pressed to filter, as on Maintenance.
- **The list:** a sortable table with Item, Location, On hand (with "low" when low, and a mark for critical), Minimum, Fits and Updated, and, for an Editor or Owner, a **− / +** pair on each row (tap targets sized for a phone). Search covers name, part number, fits and location. An Editor or Owner sees **Add item** and the row's **Edit**; Crew and Lookout see the count only and a **Details** button that opens a read-only view (category, location, part number, fits, notes and the last 10 changes).
- **The To buy panel** (right of the table; under it on a phone): up to 50 items, each with the quantity short and, for an Editor or Owner, a **Bought** button that asks "How many?" (pre-filled with what is short) and adds them. **Add by hand** (Editor, Owner) flags an existing item or opens Add item with the flag set.
- **Add and edit item** is a short dialog in the declutter pattern of the job form: Name, Category, Location (with suggestions), On hand (add only), Minimum; under **More details**: Part number, Fits, Notes, Critical spare. No unit and no supplier field: write them in Notes.
- Each item shows its last 10 changes (who, when, by how much) in its edit dialog.
- WCAG 2.2 AA, keyboard use, light and dark; the − / + buttons have names ("Take one Impeller", "Add one Impeller").
- **How the page works** (`Webs/NashaSite/src/components/inventory/`): `InventoryPage.tsx` asks `GET inventory` with the view and the search (sent after 300 ms), draws the cards, the table and the panel, and after every − / + or Bought replaces the row from the answer and asks again, so the cards stay true. Two quick presses both count, because each sends an amount. A − is disabled at 0; a refusal from the server is shown in words. Clicking a column heading sorts (Item by default); Low stock lists critical spares first. `ToBuyPanel.tsx` holds Bought and Add by hand (both for Editor and Owner): for an existing item it flags it (`use { toBuy: true }`, from a list of every item, not only those the view shows); "A new item…" (Editor and Owner) opens Add item with the flag set. `SpareForm.tsx` is the Add and Edit dialog; Delete is in the edit dialog behind a confirm. `inventory-api.ts` makes the five calls; `inventory-types.ts` gives the generated API types (`schema.d.ts`) their numbers as numbers. Who may edit comes from the logbook settings (`canEdit`), as on the Projects page.
- **Phone:** under 760 px a row is a card: name, the count with its − / + buttons, then location, minimum and fits as a muted line; the To buy panel sits under the list.

## 8. Privacy and safety

- Private area: no spare is in a static page, an answer to a caller below Crew, or a cacheable answer. Nothing here is a location or a photo.
- Names, notes and locations are text, rendered as text (never as HTML).
- The audit log records `inventory.create`, `inventory.update`, `inventory.delete` and `inventory.use` with the caller, once, after the write succeeds, as other logbook writes do. Like every audit entry it names the fields that changed (`onHand`, `toBuy`, `name` and so on), never the values; the amounts and counts are kept in the spare's last 10 changes. A failed audit write fails the request.
- Not safety-critical logic: the count is a list, not an alarm, so there is no watchdog or escalation. The rules (low stock, the refusal below 0, applying an amount) are plain functions in `Domain` with an injected clock and xUnit tests for the edges.

## 9. Limits

This document owns the numbers (each is a fixed limit in code, listed in the generated settings reference).

| What | Limit |
|---|---|
| Spares per vessel | 500 |
| Name | 100 characters |
| Location | 80 |
| Part number | 60 |
| Fits | 100 |
| Notes | 2000 |
| On hand and minimum | 0 to 100000, whole numbers |
| One change (`delta`) | −100000 to 100000, not 0 |
| Changes kept on a spare | 10 |
| Recently used window | 30 days |
| To buy panel | 50 items |

## 10. Not built

- **A job's parts and the deduction when it is completed** (the spec's last Behaviour line). It touches job completion; a later item.
- Unit and supplier fields (use Notes), a managed list of locations (suggestions only), photos and PDFs, barcode scanning, offline editing, email or push alerts, paging, undo of a − / +, and a link to the Equipment register (planned, not built; "fits" is free text until it exists).

## 11. Code layout and tests

Code (a new area, `Inventory`):

- `Libs/NashaLib/Inventory/Domain/` : `Spare.cs` (the record and `SpareChange`), `SpareRules.cs` (low stock, to buy, recently used, apply a change, validation).
- `Libs/NashaLib/Inventory/Storage/` : `IInventoryStore.cs`; `Cosmos/CosmosInventoryStore.cs` (one `spare` document per spare, id `spare:` + the spare's id, dates as UTC epoch milliseconds, over the `ILogbookDocuments` seam with `LogbookQueryKind.Spares`; each write carries the document's ETag; `UpdateAsync` reads, applies and writes up to 3 times, then `Busy`; the same class runs over SQLite locally, so there is no separate `Sqlite/` file); `InMemory/InMemoryInventoryStore.cs` (a lock makes read and write one step). Registered next to `ISettingsStore` in `NashaStorageServices.cs`. Create counts the vessel's spares first, so two creates at the same instant may pass the 500 limit by one.
- `Libs/NashaApi/Inventory/` : `InventoryContracts.cs` (routes, requests, responses), `InventoryApi.cs`. No Functions SDK references. `InventoryApi` checks the vessel and the Logbook area itself (`CheckAccess`, the same two checks as `LogbookApi`) and answers every refusal as 404, so the triggers can check the role before reading a body. An empty `/use` body (no `delta`, no `toBuy`) is a 400 on `delta`; an unknown `view` is a 400 on `view`; `q` is a case-insensitive "contains" over name, part number, fits and location; a `toBuy`-only `/use` adds no history entry; only a negative `delta` sets `lastUsedAt`.
- `Apps/NashaWeb/Apis/Inventory/InventoryEndpoints.cs` and `Webs/NashaFn/Apis/Http/Inventory/` (one thin trigger per route).
- Site: `Webs/NashaSite/src/pages/logbook/inventory.astro` and `src/components/inventory/` (`InventoryPage`, `ToBuyPanel`, `SpareForm`, `inventory-api`, `inventory-rules`, `inventory.css`); `LogbookHome.tsx` gains the tab link.

Tools that scan the whole `logbook` container: export and import carry spares with no change (a round-trip test at integration confirms it); `logbook verify` lists `spare` as a known type; the people retire and reassign counts leave spares out on purpose (they are history, shown with a name or null); orphan cleaning walks notes only; there is no Reset or vessel delete today, and one added later must delete the whole partition.

Tests:

- `Tests/NashaLib.Tests/Inventory/`: the rules (exactly at the minimum is not low, minimum 0, a change below 0 refused, 29 and 31 days for recently used, the history keeps 10), the store contract on the in-memory and SQLite stores, a role matrix over the five routes with literal expectations (Public and signed out 404 everywhere, Crew 404 on Add, edit and delete but allowed on `/use`), and a trigger test per route.
- `Tests/NashaSite.Tests/unit/components/inventory/` for the rules, the dialog, the To buy panel and the API client; `e2e/inventory.spec.ts` with every `/api/*` call stubbed and an axe check in both themes (desktop and phone); the dist-tests cover the built page (its path is also listed in `VisitPaths.Pages`).
- Test headers cite this document, never a test name.
