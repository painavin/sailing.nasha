# Spares, tools and inventory: what is aboard, what is low, what to buy

> Feature: [Spares and inventory](../../features.md#spares-and-inventory).
> Last updated: 2027-01-02 (the box is the shared `ScrollBox`; earlier: the table scrolls inside a box of limited height so the page does not grow as parts load; earlier: the item's view is cards: Details, Money, Files, Recent changes; earlier: the item's view has an Edit control on each file and link, for Editor and Owner, and `update_attachment` changes the same text; earlier: a link is added, read, retitled and removed through the item's attachment routes like a file; the `links` field is gone). Earlier: 2027-01-02 (a third kind, Equipment; earlier: 2027-01-01, the table pages by a cursor and loads on scroll; the Money card sits in the right-hand column; earlier that day: clicking an item opens its view; Edit is inside it; earlier that day: tools built: a kind, a price, links and files; earlier: 2026-12-30, design reviewed, and the spares part built). A list of the spare parts, supplies and tools aboard, kept next to the logbook. Private (Crew read; Editor and Owner edit); nothing is public and nothing sends a notification.
>


## 1. The design in short

- **A spare is one record** (a part or a supply: "Impeller", "Fuel filter"): where it is, how many are aboard, the least that should be aboard, its part number and what it fits. It is a new document type in the existing `logbook` Cosmos container, so no container and no Bicep change.
- **Four views of one list:** All items, **Low stock** (on hand is below the minimum), **To buy** (low stock, plus anything flagged by hand) and **Recently used** (the count went down in the last 30 days). They are worked out by the server, never stored.
- **The count changes by an amount, never by a new total.** The − and + buttons and "Bought" send "change by −1". Two phones pressing − at once both count: the store re-applies the change when a write lands in between (last write wins, the posts design).
- **"Bought" is a change with a flag:** it asks how many, adds them and clears the To buy flag.
- **The history is the last 10 changes on the record** (who, when, by how much), plus the audit log, which keeps every one.
- **Crew, Lookout, Editor and Owner read** the list; **only Editor and Owner write**: add, edit and delete items, change a count (− / +), Bought and flag To buy (Navin, 2026-12-30: the hierarchy of the Logbook area, no exceptions). Everything else is 404.
- **One page, five routes** (and six for an item's attachments), the Inventory tab beside Logbook, Projects and Maintenance.
- **An item has a kind, Spare, Tool or Equipment**: the same record and the same page. A Tool (a saw, a drill) and Equipment (binoculars, a handheld VHF, a life jacket, a watermaker) are owned, not consumed: no minimum, never Low stock or Recently used, To buy only when flagged by hand. Items that exist are Spares. Equipment has no fields of its own: its serial number, install date, warranty and insured value are written in the item's `notes` (the form says so), and the search does not look in notes.
- **A Tool has one price** (`paid`, the whole amount paid for the item, not multiplied by the count) and a purchase date. Both are Money-area data: Editor and Owner only, `null` for everyone else. Equipment has the same price and date. Inventory shows a **Tools spent** and an **Equipment** total to those who can read Money; neither feeds a project's "spent".
- **Every item can carry links, photos and PDFs** (manuals, receipts, a photo of the tool). Each item owns its attachments, with the note pipeline's rules: a file gets a write-only upload address, then `complete`, then a short-lived read address; a link is added through the same route and is Ready at once; `isMoney` puts a receipt in the Money area.
- Kept out on purpose ([section 10](#10-not-built)): units, supplier, a managed location list, barcodes, alerts, and the link from a job to the parts it needs.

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
| Kind | `Spare` (default), `Tool` or `Equipment`. A record with no stored kind is a Spare. |
| Tool | An item that is owned, not consumed (a saw, a drill): a count, a location, a price, no minimum. |
| Paid | The whole amount paid for the item, in USD (as a note's cost is), with `purchasedAt`. Money-area data. |
| Tools spent | The sum of `paid` over the Tools, shown to Money readers. |
| Equipment | An item that is owned, not consumed, and not a tool (binoculars, a VHF): the Tool rules, its own kind. |
| Equipment spent | The sum of `paid` over the Equipment, shown to Money readers. |
| Attachment | A photo, a PDF or a link on an item, with the rules and the record of a note's attachment ([photos and attachments](../logbook/photos-and-attachments.md)). |

## 3. The schema

The `logbook` container, partition `/vesselId`, document `type` = `spare` (the logbook's own queries filter on `type`, so spares do not appear in project lists). The id is `spare:` plus a random id (a version 7 GUID as 32 hex digits).

```json
{
  "id": "spare:0190f3a2b4c57d8e9f0a1b2c3d4e5f60",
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

- **A Tool** is the same document with `kind` `Tool` (the document `type` stays `spare`, so no stored record changes and no migration). It adds the fields below; a Spare has no `paid` or `purchasedAt` and a request that sends them is refused (400 on the field).

```json
{
  "id": "spare:s-9t2b7q",
  "vesselId": "nasha",
  "type": "spare",
  "kind": "Tool",
  "name": "Cordless drill",
  "category": "Tools",
  "location": "Workshop locker",
  "onHand": 1,
  "minimum": 0,
  "critical": false,
  "toBuy": false,
  "paid": 129.99,
  "purchasedAt": "2027-01-01T17:00:00Z",
  "attachments": [
    { "id": "a-3k8d1z", "kind": "Document", "fileName": "receipt.pdf",
      "contentType": "application/pdf", "sizeBytes": 91234,
      "status": "Ready", "isMoney": true },
    { "id": "a-7m2q9x", "kind": "Link", "fileName": "", "contentType": "",
      "sizeBytes": 0, "status": "Ready", "isMoney": false,
      "url": "https://example.com/drill-manual", "title": "Manual" }
  ],
  "changes": [],
  "stamp": { "createdBy": "navin", "createdAt": "2027-01-01T17:00:00Z",
             "updatedBy": "navin", "updatedAt": "2027-01-01T17:00:00Z" }
}
```

- `kind` is stored for every kind but Spare (absent means Spare). For a Tool or Equipment `minimum` is 0 and `critical` is false: a request that sends otherwise for a Tool is refused (400 on `minimum` or `critical`), never silently changed. `paid` is a decimal, 0 or more, in USD; `purchasedAt` is a `DateTimeOffset` (UTC, stored as epoch milliseconds like the other dates). Both are `null` in every response to a caller who cannot read the Money area, whatever is stored.
- `attachments` is one list of photos, PDFs and links, with the record and the rules of a note's ([photos and attachments, section 3](../logbook/photos-and-attachments.md#3-the-rules-for-attachments)): kinds (`Photo`, `Document`, `Link`, `YouTube`), statuses, `isMoney`, `caption` and `capture`, the https-only links with YouTube recognised, the content types and the magic-number check. A link is added through the attachment route like a file, as on a note. The list is on every item, Spare or Tool. The blob is `<vessel>/inventory/<item>/<attachment>`, chosen by the server, in the same private `media` container.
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
| Read a Tool's or Equipment's `paid`, `purchasedAt` and the two spent totals | no | no | yes | yes |
| Set `paid` or `purchasedAt` | no | no | yes | yes |
| Add, read, retitle and delete an item's files, photos and links | add and delete: no; read: yes | add and delete: no; read: yes | yes | yes |
| Read a receipt (an attachment with `isMoney`) | no | no | yes | yes |

- A caller below Crew (Public or signed out) gets **404** on every route. A Crew or Lookout calling any write (Add, edit, delete or `/use`) gets 404 too, never 403, as the logbook does since 2026-12-31. One difference: the inventory also answers 404 to a caller who is not signed in, where the logbook answers 401.
- The simulated vessel needs an Editor, as for maintenance.
- Spares carry no cost or money data. A Tool's price and purchase date, a receipt (`isMoney`) and the Tools spent total are the Money area's: Editor and Owner. A request carrying money from someone who cannot edit the Money area is refused (400), as for a note ([photos and attachments, section 3](../logbook/photos-and-attachments.md#3-the-rules-for-attachments)); money is `null`, and a receipt is left out of every answer, for anyone who cannot read it. `capture` is accepted from and sent to Owner and Editors only, as for a note.

## 5. The API

Five routes under `/api` (and six more for an item's attachments), all `Cache-Control: no-store` (the site's rule for `/api/*`; nothing here is cacheable).

| Method | Route | Who | What |
|---|---|---|---|
| GET | `vessels/{v}/inventory?view=&q=&kind=&cursor=&limit=` | Crew and above | One answer for the page: `{ counts, items, total, nextCursor, toBuy, locations }` (and `toolsSpent` and `equipmentSpent`, each a number for Editor and Owner and `null` for everyone else, `null` when no item of that kind has a price). `view` is `All` (default), `LowStock`, `ToBuy` or `RecentlyUsed`; `q` searches name, part number, fits and location. `kind` is `All` (default), `Spare`, `Tool` or `Equipment`, and narrows the list, the four counts and the To buy panel alike, so the cards agree with the list; `toolsSpent` and `equipmentSpent` are over every item of the kind whatever `kind` says. `counts` has all four views' counts (not narrowed by `q`), `toBuy` is the To buy panel (up to 50 items), `locations` the distinct locations in use (every item's, not narrowed by `kind`). Each item carries `low` (worked out), its last 10 changes with the person's display name (null for someone who has left), and `lastUsedAt`. Items are sorted by name. **`items` is one page** of that order (`limit` rows, 50 by default, at most 100; a larger `limit` is cut, a missing or non-number one is a 400 on `limit`); `total` counts every row of the view, search and kind, and `nextCursor` is null on the last page. `cursor` is opaque (base64url JSON, like the projects' [cursor](../logbook/logbook.md)): the vessel, the view, the kind, a hash of the trimmed lower-case search and the place reached (name and id, never an offset), so an item changed, added or deleted between pages cannot repeat or skip a row. A cursor from another vessel, view, kind or search, or one that is not ours, is a 400 on `cursor`; the vessel and the role are checked first, so a refused caller gets a 404 whatever the cursor. `counts`, `toBuy`, `locations`, `toolsSpent` and `equipmentSpent` are whole on every page and never narrowed by it. |
| POST | `vessels/{v}/inventory` | Editor, Owner | Create a spare (`name`, `category`, `onHand`, `minimum` and the optional fields, with `toBuy` for "Add by hand"). The optional `kind`, and for a Tool or Equipment `paid` and `purchasedAt`. It carries no attachments: they are added afterwards. A Spare sent a price is refused (400 on `paid`: "Only a tool or equipment has a price."). |
| PUT | `vessels/{v}/inventory/{id}` | Editor, Owner | Change a spare's fields. It never changes `onHand`, `changes`, `lastUsedAt` or `toBuy`. It may change `kind` `paid` and `purchasedAt`, and never touches the item's attachments; a request that keeps a Tool's or Equipment's `minimum` above 0 is refused. An omitted `kind` keeps the item's kind; a caller who cannot edit Money keeps the stored `paid` and `purchasedAt`. |
| DELETE | `vessels/{v}/inventory/{id}` | Editor, Owner | Delete a spare. Its files are deleted too, data first and then the blobs. |
| POST | `vessels/{v}/inventory/{id}/use` | Editor, Owner | Body `{ delta?, toBuy? }`: change the count by `delta` (a non-zero whole number) and/or set the To buy flag. "Bought" is `{ delta: +n, toBuy: false }`. |
| POST | `vessels/{v}/inventory/{id}/attachments` | Editor, Owner | Adds one attachment, as a note's. A file asks for an upload slot: the new `Pending` attachment and a write-only upload address (`upload`: `url`, `method`, `headers`, `expiresAt`); body: kind, file name, content type, size, `isMoney`, optional `caption` and `capture`. A link (`kind` Link, `url`, optional `title`, no file field) is `Ready` at once and `upload` is null. |
| POST | `vessels/{v}/inventory/{id}/attachments/{attachmentId}/upload` | Editor, Owner | A fresh upload address for a file still `Pending` (409 once `Ready`). |
| POST | `vessels/{v}/inventory/{id}/attachments/{attachmentId}/complete` | Editor, Owner | Checks the uploaded file's size and first bytes; `Ready` on success, else the blob and the attachment are removed (400). |
| GET | `vessels/{v}/inventory/{id}/attachments/{attachmentId}` | Crew and above (a receipt: Money readers) | `{ url, expiresAt }`, a short-lived read-only address to one `Ready` file, or a link's own address with a null `expiresAt`; 404 for a `Pending` file or a receipt the caller may not read. |
| PUT | `vessels/{v}/inventory/{id}/attachments/{attachmentId}` | Editor, Owner | Changes a file's `caption` or a link's `title` (null leaves it, empty clears it); the audit action is `inventory.attachment.update`. A link's address is never edited: remove it and add it again. |
| DELETE | `vessels/{v}/inventory/{id}/attachments/{attachmentId}` | Editor, Owner | The item without that file or link; a file's blob is deleted after (a link has none). |

- **Validation** (a 400 on the field): a `delta` that would take `onHand` below 0 is refused on `delta` ("Only 1 on hand"); limits in [section 9](#9-limits); an unknown category is refused on `category`.
- One list answer carries everything a page needs except the rest of the table: `items` is one page, and the page asks for the next with `nextCursor` as the reader scrolls (every long list loads on scroll, [features](../../features.md)). A file or a link is the same: the list answer carries each item's attachments (the receipt only for Money readers) and the read address is asked for when a file is opened.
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

A file goes through the same flow as a note's. The browser shrinks and re-encodes a photo first, and the server never touches the image.

```mermaid
sequenceDiagram
    participant U as Editor in the browser
    participant A as NashaApi
    participant S as Inventory store
    participant B as Blob storage
    U->>A: POST inventory/{id}/attachments { kind, size, isMoney }
    A->>A: Role check (Editor or Owner), Money check, limits
    A->>S: add the Pending attachment
    A-->>U: the attachment and a write-only upload address
    U->>B: PUT the file
    U->>A: POST .../complete
    A->>B: size and first bytes match?
    alt they match
        A->>S: mark Ready
        A-->>U: the item
    else they do not
        A->>B: delete the blob
        A->>S: remove the attachment
        A-->>U: 400
    end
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

Last write wins, the posts design: no ETag, no `If-Match`. The store's `UpdateAsync(change)` re-reads and re-applies the change when a concurrent write lands (at most three tries, then 409). The function passed to it does no I/O: the audit entry is written once, after the update succeeds. The attachment routes rewrite the same document, so they use `UpdateAsync` too and a file upload and a count change never undo each other; the site sends one upload request at a time. Because `/use` applies an amount and not a total, a − on one phone and a + on another never undo each other. The Edit route changes only the descriptive fields, so an edit never overwrites a count changed meanwhile.

## 7. The site

- **The tab:** Inventory is a link in the Logbook switch (Projects and Maintenance are the in-page switch of `LogbookHome.tsx`) to its own page, `/logbook/inventory/`, where the same switch is drawn with Inventory current and the header sits where it does on the other two. Crew and above see it; others are sent to sign in, as for the logbook.
- **Cards:** All items, Low stock, To buy, Recently used, with the counts from the server; a card is pressed to filter, as on Maintenance. Beside the search, a four-way switch **All / Spares / Tools / Equipment** (the Tasks-for style of the Logbook's own switches) sets `kind`; the cards and the list follow it. For Editor and Owner a **Money** card (the Logbook landing page's card) shows a **Tools spent** line and an **Equipment** line, each only when the server sent its value (the card only when at least one is sent). It sits in the right-hand column above To buy, as Projects and Maintenance place theirs; on a phone the column follows the list.
- A Tool's or Equipment's row carries a small kind tag; its Minimum and Fits show "-" and it has the same − / + pair. The dialogs and the read-only view show the kind.
- **The list:** a sortable table with Item, Location, On hand (with "low" when low, and a mark for critical), Minimum, Fits and Updated, and, for an Editor or Owner, a **− / +** pair on each row (tap targets sized for a phone). Search covers name, part number, fits and location. An Editor or Owner sees **Add item**. Rows have no Edit button: the **item's name** is a button that opens the item's **view** for everyone who can read (category, location, part number, fits, notes, the price and date when sent, the files as a note shows them, and the last 10 changes). The view is laid out as cards: the kind and category as tags under the name, then **Details** (On hand, Minimum, Location, Part number, Fits, Notes; only those with a value, in two columns, one on a phone), a **Money** card (Paid and Purchased, with a lock; only when the server sent them), **Files** (with a count, one row each so a long file name wraps at its hyphens) and **Recent changes** (time, then the change and who). An Editor or Owner also gets an **Edit** button inside the view, which switches the dialog to the form; Crew and Lookout get no Edit button.
- **The To buy panel** (right of the table; under it on a phone): up to 50 items, each with the quantity short and, for an Editor or Owner, a **Bought** button that asks "How many?" (pre-filled with what is short) and adds them. **Add by hand** (Editor, Owner) flags an existing item or opens Add item with the flag set.
- **Add and edit item** is a short dialog in the declutter pattern of the job form: Name, Category, Location (with suggestions), On hand (add only), Minimum; under **More details**: Part number, Fits, Notes, Critical spare. No unit and no supplier field: write them in Notes. The dialog starts with a **Spare / Tool / Equipment** choice. For a Tool or Equipment, Minimum and Critical spare are hidden, and Editor and Owner get **Paid (USD)** and **Purchase date** under More details. For Equipment the Notes field says to write the serial number, install date, warranty and insured value there. Below the fields is the **Files** area of a note's Attach control (Photo or camera, PDF or document, Link) and the item's attachments, as bordered cards two to a row; everyone who can read sees the files in the view, without controls, and without receipts unless they may read Money.
- Each item shows its last 10 changes (who, when, by how much) in its edit dialog.
- **Changing a caption or a title** (Editor and Owner; Navin, 2027-01-02): the item's view shows an **Edit caption** button on a PDF and an **Edit title** button on a link (on a photo, in its larger view), as a note does ([site design](../site/site-design.md#8-logbook-pages)). Each opens a small dialog with one field and sends `PUT .../attachments/{attachmentId}`; the view then shows the item the route returned. The assistant does the same with `update_attachment` ([mcp-tools, section 9](../common/mcp-tools.md#9-the-write-tools-built)). Crew get neither.
- The Files area reuses `Webs/NashaSite/src/components/logbook/attach/` (the Attach control, `photo.ts`, `photo-exif.ts`) with an item as the owner; the limits come from the logbook settings' `media` values.
- WCAG 2.2 AA, keyboard use, light and dark; the − / + buttons have names ("Take one Impeller", "Add one Impeller").
- **How the page works** (`Webs/NashaSite/src/components/inventory/`): `InventoryPage.tsx` asks `GET inventory` with the view and the search (sent after 300 ms), draws the cards, the table and the panel. The table sits in a labelled, keyboard-focusable box (the shared `logbook/project/ScrollBox.tsx`, class `.lb-scroll` in `logbook.css`, also used by the logbook home list; at most 70% of the screen height and 40 rem, the column headings stay at the top on wide screens), so the list grows but the page does not. The table loads the next part when the end of that box scrolls into view (`MoreControl` takes the box as its `root`), with a visible **Load more** button for the keyboard and "n of total shown" (the shared `logbook/project/MoreControl.tsx`, as the logbook's lists); a new card, kind or search starts again from the first part. After every − / + or Bought the page replaces the row from the answer and asks again for as many rows as were loaded (as the logbook's `loadUpTo`), so the cards stay true and the place is kept. The server's order is name, ascending; choosing another column, or the Low stock card (critical first), loads every remaining part first, so the order is true. Two quick presses both count, because each sends an amount. A − is disabled at 0; a refusal from the server is shown in words. Clicking a column heading sorts (Item by default); Low stock lists critical spares first. `ToBuyPanel.tsx` holds Bought and Add by hand (both for Editor and Owner): for an existing item it flags it (`use { toBuy: true }`, from a list of every item, not only those the view shows); "A new item…" (Editor and Owner) opens Add item with the flag set. `SpareForm.tsx` holds the view (`SpareDetailsDialog`) and the Add and Edit dialog; Delete is in the edit dialog behind a confirm. `inventory-api.ts` makes the five calls; `inventory-types.ts` gives the generated API types (`schema.d.ts`) their numbers as numbers. Who may edit comes from the logbook settings (`canEdit`), as on the Projects page.
- **Phone:** under 760 px a row is a card: name, the count with its − / + buttons, then location, minimum and fits as a muted line; the To buy panel sits under the list.

## 8. Privacy and safety

- Private area: no spare is in a static page, an answer to a caller below Crew, or a cacheable answer. Spares carry no location. An item's photos are not public and are never in a built page; a photo keeps its EXIF as a note's does, `capture` is kept and shown to Owner and Editors only, and a read address is short-lived and `no-store`. A receipt, a Tool's price and purchase date and Tools spent are left out for anyone who cannot read Money.
- Names, notes and locations are text, rendered as text (never as HTML).
- The audit log records `inventory.create`, `inventory.update`, `inventory.delete` and `inventory.use` with the caller, once, after the write succeeds, as other logbook writes do. Like every audit entry it names the fields that changed (`onHand`, `toBuy`, `name` and so on), never the values; the amounts and counts are kept in the spare's last 10 changes. A failed audit write fails the request. The new fields are named, never valued (`kind`, `paid`, `purchasedAt`); the attachment routes audit as a note's do, with `inventory.attachment.add`, `.renew`, `.ready` and `.remove` on the item, and `capture` is named only.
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
| Table rows in a first page, and the most one request may ask for (`limit`) | 50 and 100 |
| Paid | 0 to 1,000,000 USD, two decimals |
| Attachments, links, file size, photo size and caption | the note's ([logbook, limits](../logbook/logbook.md#9-limits)), counted per item |

## 10. Not built

- **A job's parts and the deduction when it is completed** (the spec's last Behaviour line). It touches job completion; a later item.
- A price on a Spare, a price per unit, a list of purchases (date, quantity, price), an amount in the Bought dialog, a file shared between two items (it is uploaded once per item), and a link from a tool to the note or project it was bought for.
- Equipment-only fields (serial number, install date, warranty, insured value: write them in Notes) and a search of the notes.
- Unit and supplier fields (use Notes), a managed list of locations (suggestions only), barcode scanning, offline editing, email or push alerts, undo of a − / +, and a link to the Equipment register (planned, not built; "fits" is free text until it exists).

## 11. Code layout and tests

Code (a new area, `Inventory`):

- `Libs/NashaLib/Inventory/Domain/` : `Spare.cs` (the record and `SpareChange`), `SpareRules.cs` (low stock, to buy, recently used, apply a change, validation).
- `Libs/NashaLib/Inventory/Storage/` : `IInventoryStore.cs`; `Cosmos/CosmosInventoryStore.cs` (one `spare` document per spare, id `spare:` + the spare's id, dates as UTC epoch milliseconds, over the `ILogbookDocuments` seam with `LogbookQueryKind.Spares`; each write carries the document's ETag; `UpdateAsync` reads, applies and writes up to 3 times, then `Busy`; the same class runs over SQLite locally, so there is no separate `Sqlite/` file); `InMemory/InMemoryInventoryStore.cs` (a lock makes read and write one step). Registered next to `ISettingsStore` in `NashaStorageServices.cs`. Create counts the vessel's spares first, so two creates at the same instant may pass the 500 limit by one.
- `Libs/NashaApi/Inventory/` : `InventoryContracts.cs` (routes, requests, responses), `InventoryApi.cs`. No Functions SDK references. `InventoryApi` checks the vessel and the Logbook area itself (`CheckAccess`, the same two checks as `LogbookApi`) and answers every refusal as 404, so the triggers can check the role before reading a body. An empty `/use` body (no `delta`, no `toBuy`) is a 400 on `delta`; an unknown `view` is a 400 on `view`; `q` is a case-insensitive "contains" over name, part number, fits and location; a `toBuy`-only `/use` adds no history entry; only a negative `delta` sets `lastUsedAt`.
- `Apps/NashaWeb/Apis/Inventory/InventoryEndpoints.cs` and `Webs/NashaFn/Apis/Http/Inventory/` (one thin trigger per route).
- Site: `Webs/NashaSite/src/pages/logbook/inventory.astro` and `src/components/inventory/` (`InventoryPage`, `ToBuyPanel`, `SpareForm`, `inventory-api`, `inventory-rules`, `inventory.css`); `LogbookHome.tsx` gains the tab link.

What the build adds: `kind`, `paid`, `purchasedAt` and `attachments` on `Spare`; the Tool rules in `SpareRules` (no minimum, never Low stock or Recently used, price only for a Tool); the six attachment routes in `Libs/NashaApi/Inventory/InventoryMediaApi.cs`, which reuse the note's rules (`NoteMedia`, `NoteLinks`, `LogbookRules.ValidateAttachments` (the note's count and size budget, moved out of `ValidateNote`), the magic-number check and the upload grant in `LogbookApi`) with an item as the owner and rewrite the item through `IInventoryStore.UpdateAsync` (no etag in the answers; the audit entry and the blob work happen once, after the update succeeds; an item's stamp is left alone, so a photo does not make it read "edited"); `InventoryFiles` (deletes an item's blobs after its data, called by `InventoryApi.DeleteAsync`; a failure is logged and `logbook clean-orphans` finds the rest); the blob name `<vessel>/inventory/<item>/<attachment>` (`Libs/NashaLib/Inventory/Domain/InventoryMedia.cs`, and `MediaBlobNames` accepts that shape, so the Local, InMemory and Blob stores and the `/api/local-media` stand-in serve item files like note files); the audit actions `inventory.attachment.add`, `.renew`, `.ready`, `.update` and `.remove`; `kind` and `toolsSpent` on the list answer; the site's form, filter, "Tool" tag, Tools spent figure and Files area. The assistant tools `create_spare`, `update_spare` and `list_spares` take and return the kind, the price and the date, and `create_attachment` (a file, a photo or a link), `complete_attachment_upload` and `get_attachment_download` take an item in place of a note ([the tools](../common/mcp-tools.md)); `update_spare` and `create_attachment` pass the API's whole request, as every write tool does.

Tools that scan the whole `logbook` container: export and import carry spares with no change (a round-trip test at integration confirms it); `logbook verify` lists `spare` as a known type; the people retire and reassign counts leave spares out on purpose (they are history, shown with a name or null); orphan cleaning walks notes (and the `inventory/` prefix of `media`: a file no item lists is an orphan, found and removed as a note's is, and `logbook clean-pending` also removes an item's stale `Pending` uploads: [maintenance guide](../../guides/logbook-maintenance.md)); there is no Reset or vessel delete today, and one added later must delete the whole partition.

Tests:

- `Tests/NashaLib.Tests/Inventory/`: the rules (exactly at the minimum is not low, minimum 0, a change below 0 refused, 29 and 31 days for recently used, the history keeps 10), the store contract on the in-memory and SQLite stores, a role matrix over the five routes with literal expectations (Public and signed out 404 everywhere, Crew 404 on Add, edit and delete but allowed on `/use`), and a trigger test per route.
- `Tests/NashaSite.Tests/unit/components/inventory/` for the rules, the dialog, the To buy panel and the API client; `e2e/inventory.spec.ts` with every `/api/*` call stubbed (it also changes a PDF's caption and a link's title from the view, and Crew get no Edit control) and an axe check in both themes, the Edit caption form open included (desktop and phone); the dist-tests cover the built page (its path is also listed in `VisitPaths.Pages`).
- More tests: the Tool and Equipment rules (no minimum, never Low stock or Recently used, To buy only when flagged, `kind` filter on the list and the counts), a Spare refused a price, a Tool refused a minimum, Money (`paid`, `purchasedAt`, a receipt and `toolsSpent` are `null` or left out for Crew and Lookout and refused on write from them), the attachment routes' role matrix and limits (as the note's), the delete of an item's files, the orphan cleaner over the new prefix, an export that carries an item's file (`InventoryMediaCleanupFacts`; the import of a whole `media` container is the same code as for note files), and the assistant tools' forwarding. Site unit and e2e specs for the form, the switch, the tag, the Tools spent and Equipment figures and the Files area (axe in both themes, desktop and phone), with every `/api/*` call stubbed.
- Test headers cite this document, never a test name.
