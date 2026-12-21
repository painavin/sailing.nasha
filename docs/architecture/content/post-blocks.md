# Post blocks: the layout blocks of an information post

> Feature: [Captain's Locker](../../features.md#captains-locker).
> Last updated: 2026-12-21 (the seventh block, file). A trial: six TipTap extensions that let a post look like a printed reference sheet.
>
> **Status:** the six blocks and the `file` block are built; the six are merged on branch `agent/post-blocks-integration` (not on `main`), registered in `post-extensions.ts` and in the editor's Add menu (`editor/block-menu-items.ts`). A temporary sample page (`/trial/blocks/`, with `/trial/blocks-editor/`) draws three sample posts through the real reader; it and its samples (`pages/trial/`, `components/trial/`) are deleted before merge.

## 1. The design in short

- A post is already a TipTap document ([posts](posts.md)). The six blocks below are added to the **one extension list the editor and the reader share** (`Webs/NashaSite/src/lib/post-extensions.ts`), so a post can hold a coloured **callout**, a row of **cards**, a **section heading** with a small label, an inline **blank** to fill in, an inline **label** tag and a **page break**.
- Each block is a plain TipTap `Node` or `Mark` (`Node.create`), **no React node view**: it writes its own HTML (`renderHTML`) with a class and `data-` attributes, and **the site's CSS draws it**. The editor, the reader (the static renderer) and the print view then agree because they use the same HTML and the same CSS.
- Every attribute is **one of a fixed list** (a variant, a tone, a width). A value outside the list is read as the default, so a hand-edited or old post can never break the page and no attribute is ever used as markup or as an address.
- **No server change.** The post body is opaque to the server ([posts, section 3](posts.md)); a new block is only a new `type` in the saved JSON.
- **A block is never removed once posts use it** (a saved node whose extension is gone is dropped when the post is loaded).
- **The page around the body** (the dark title banner, the cream paper, the footer line and the print page) is the page template's job and is not part of these blocks: it is the [sheet template](../site/locker.md) of the Captain's Locker.

## 2. The six blocks (the file block of section 7 is the seventh)

| # | Name (JSON `type`) | Kind | Attributes (default first) | Content |
|---|---|---|---|---|
| 1 | `callout` | block node | `variant`: `boxed`, `dark`, `red`, `gold`, `dashed`, `question` | one or more blocks |
| 2 | `columns` and `card` | two block nodes | `columns`: none (2 to 4 cards; the layout follows the count). `card`: `tone`: `plain`, `red`, `green`, `gold`; `number`: text up to 3 characters or null | `columns`: 2 to 4 `card`. `card`: one or more blocks |
| 3 | `heading` (extended) | the existing heading with one more attribute | `eyebrow`: text up to 60 characters or null | inline text, as a heading |
| 4 | `blank` | inline node (an atom, no content) | `width`: `medium`, `short`, `long`, `full`; `hint`: text up to 60 characters or null; `hintPosition`: `below`, `above` | none |
| 5 | `label` | mark | `tone`: `gold`, `owner`, `crew`, `plain` | the marked text |
| 6 | `pageBreak` | block node (an atom) | none | none |

The saved JSON of each (the shape every test uses):

```json
{ "type": "callout", "attrs": { "variant": "red" }, "content": [ { "type": "paragraph", "content": [ { "type": "text", "text": "DSC radio? Lift the red cover." } ] } ] }
{ "type": "columns", "content": [ { "type": "card", "attrs": { "number": "1", "tone": "plain" }, "content": [ { "type": "paragraph", "content": [ { "type": "text", "text": "Power on" } ] } ] }, { "type": "card", "content": [ ] } ] }
{ "type": "heading", "attrs": { "level": 2, "eyebrow": "Getting to the boat" }, "content": [ { "type": "text", "text": "Logistics" } ] }
{ "type": "paragraph", "content": [ { "type": "text", "text": "This is " }, { "type": "blank", "attrs": { "width": "medium", "hint": "vessel name" } } ] }
{ "type": "text", "text": "OWNER", "marks": [ { "type": "label", "attrs": { "tone": "owner" } } ] }
{ "type": "pageBreak" }
```

## 3. The HTML each block writes

| Block | HTML (the class and `data-` names are the contract with the CSS) |
|---|---|
| callout | `<div class="post-callout" data-variant="red">…</div>` |
| columns | `<div class="post-columns" data-count="3">…</div>` (`data-count` is the number of cards) |
| card | `<div class="post-card" data-tone="plain" data-number="1">…</div>` |
| heading | `<h2 data-eyebrow="Logistics label">…</h2>`: the existing heading tag, plus `data-eyebrow` when set |
| blank | `<span class="post-blank" data-width="medium" data-hint="vessel name" data-hint-position="below"></span>` |
| label | `<span class="post-label" data-tone="owner">…</span>` |
| pageBreak | `<hr class="post-page-break" data-page-break>` |

- **The CSS draws the extras from the attributes**: the eyebrow above a heading (`::before` with `attr(data-eyebrow)`), the hint under or over a blank (`::after` or `::before` with `attr(data-hint)`), the number in a card (`::before` with `attr(data-number)`). So no extra text node is in the saved document or the HTML.
- **A new class is only ever written by these blocks.** The post body's own HTML is never trusted: the reader draws the TipTap JSON through the extension list, so only these classes and attributes can appear.

## 4. The look and the rules

- **Light and dark themes**: every block uses the site's colour tokens, and keeps WCAG 2.2 AA contrast in both themes. The gold, red and green are **one set of site tokens** in `styles/global.css`, each with a dark-theme value: `--nasha-gold` (text and borders), `--nasha-gold-tint` (a panel), `--nasha-red` (text and borders), `--nasha-red-fill` (a panel with white text), `--nasha-green`, and the palette colour `--color-nasha-gold-light` (gold text on a dark panel). `--color-gold`, `--color-gold-tint`, `--color-red`, `--color-red-fill` and `--color-green` map to them for utilities. No block stylesheet defines its own gold, red or green.
- **Phones**: `columns` stack to one column under 640 px; a `blank` of width `full` becomes a full-width line; nothing scrolls sideways.
- **Print** (`@media print`): the site's header, footer and menus are hidden by the page template; each block keeps its colour (`print-color-adjust: exact`), a `callout` and a `card` do not split across pages (`break-inside: avoid`), a `blank` prints as a line, and a `pageBreak` is invisible and ends the page (`break-after: page`).
- **Screen**: a `pageBreak` shows as a faint dashed rule with the words "page break" (so the editor can find it); a `blank` shows as a line with its hint.
- **Keyboard and screen readers**: a callout and a card are plain containers (no role); a `blank` is `aria-hidden` on its drawn line and its hint is part of the sentence read out only through `data-hint`, so each blank needs real words around it. A `pageBreak` is `role="separator"` with no name on screen only.

## 5. The editor

- Each block has **commands** the toolbar calls: `setCallout({ variant })` and `unsetCallout`, `insertColumns(count)` (2 to 4 cards), `setCardTone`, `setHeadingEyebrow(text)`, `insertBlank({ width, hint, hintPosition })`, `toggleLabel({ tone })` and `insertPageBreak()`. The Add menu (`editor/AddMenu.tsx`, the layout entries in `editor/block-menu-items.ts`) has four labelled sections: **Insert** (photos, YouTube video, page break), **Table** (a table, and the row and column actions in a "Table actions" sub-menu), **Layout** (callout with six variants and remove, columns 2 to 4, card tone, section label above a heading) and **Fill-in** (blank in four widths and with a hint above or below, label tags in four tones). The section label and the hints are typed in a small popover form (Enter adds, Escape cancels). On a screen under 640 px a sub-menu shows its items inline under its title.
- **Registration**: `SectionHeading` replaces StarterKit's heading (`heading: false`); `PostCard` is configured with `blocks: [...DEFAULT_CARD_BLOCKS, 'callout']` so a card may hold a callout.
- **Nesting**: a callout may hold lists, tables, headings, task lists and quotes but not another callout; `columns` hold only `card`; a `card` holds blocks but not `columns`. The first node of a post is still a heading (the title); a callout or columns may not be first.

## 6. Where the code and the tests go

```text
Webs/NashaSite/src/lib/post-blocks/callout.ts          the extension (one file per block)
Webs/NashaSite/src/lib/post-blocks/columns.ts          columns and card
Webs/NashaSite/src/lib/post-blocks/section-heading.ts  heading with eyebrow
Webs/NashaSite/src/lib/post-blocks/blank.ts
Webs/NashaSite/src/lib/post-blocks/label.ts
Webs/NashaSite/src/lib/post-blocks/page-break.ts
Webs/NashaSite/src/components/journal/blocks/<name>.css  the look of each block (imported by journal.css at integration)
Tests/NashaSite.Tests/unit/lib/post-blocks/<name>.test.ts  one file per block
```

- **Each test file proves:** the node or mark is in the schema; its JSON becomes the HTML of section 3 and back to the same JSON (`generateHTML`, `generateJSON`); an unknown attribute value falls back to the default; the nesting rules of section 5; and the commands do what section 5 says on an editor with `POST_EXTENSIONS`.
- **The integration step adds** `Tests/NashaSite.Tests/unit/lib/post-blocks/integration.test.ts` (all six in one post: JSON, reader HTML, a body that holds all six renders with no error) and a dist-test that the built journal pages carry no `post-blocks` sample.
- **Tests are written last**, after the code builds. The agents' sandbox cannot run Playwright; the integration agent builds a **temporary sample page** of the radio card, the safety briefing and an excerpt of a longer guide, and Navin looks at it from a local server (the page and its samples are deleted when the real build merges).

## 7. Not in this trial

The radio card's lettered prefill. (The page template, the `guide` kind, the Locker page, the Boat page card and the `file` block are built: see [locker](../site/locker.md).)
