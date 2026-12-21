# Post editor: one page, like TipTap's Simple Editor

> Feature: [Blog and journal](../../features.md#blog-and-journal).
> Last updated: 2026-12-21 (a new guide has an optional address name; Add menu: A PDF; Kind: Guide; recipe wording) (the unused demo handleImageUpload is deleted; earlier: 2026-12-16. The design of the editor page: one page-like writing surface that is TipTap's own Simple Editor template, copied by its CLI and adapted. The editor parts of [journal pages](journal-design.md) (sections 2.3, 5.3, 6 and 7) point here.)

## 1. The design in short

- **One surface.** The writer sees one page. Its first block is a large heading with the placeholder "Title"; the text follows. There are no Title or Summary inputs and no preview pane.
- **The post has no title, summary or address field.** The browser works the title out of the first heading and the summary out of the first paragraph, wherever one is needed ([section 2](#2-how-the-browser-works-out-the-title-and-the-summary)); the server never parses the body ([posts, section 5](../content/posts.md)); a post's page is `/journal/post/?id=<postId>`.
- **The editor is TipTap's own Simple Editor template**, copied into the project by TipTap's CLI (section 5.1), kept in its own folder and adapted only where section 5.3 says: our photo upload, our tokens, the site's own theme switch, one shared extension list. All of the template's toolbar and menu features are kept (including task lists, horizontal rule, typography, search and replace, multicolour highlight); only its theme toggle and demo content go.
- **Add** is the one menu for what we add to the template: the template's in-place photo upload (a placeholder with progress, then the photo; through our pipeline), a photo already uploaded to this post, and a YouTube address.
- **A count under the page**: "N of 200,000 characters" (the limit is `LIMITS.body` in `editor-model.ts`, owned by [posts, section 9](../content/posts.md#9-limits-this-document-owns-them)). N is the length of the JSON that would be saved (`bodyOf(...).length`), the same thing the server's limit counts, so a page full of formatting is counted as it will be checked. It turns red from 90 percent with a note to split the post; a save over the limit is refused with a message under the page.
- **Tables** are TipTap's `TableKit` (`@tiptap/extension-table`) in the one shared list, so the reader knows them. The Add menu has "A table" (`insertTable`, 3 by 3 with a header row) and, while the caret is in a table, the standard commands add a row below, add a column after, delete the row, delete the column and delete the table. The reader draws `table`, `th` and `td` with the `post-prose` table styles (token colours, light and dark), and a wide table scrolls sideways on a phone (`display: block; overflow-x: auto`).
- **No injected style element.** The editor is made with `injectCSS: false`: TipTap core's own `<style>` element is blocked by the site's content security policy, so its ProseMirror base rules (white-space, gap cursor, hidden selection) are copied into `simple-editor.scss`. The address is read once by `EditorApp.tsx`: the first save of a new post rewrites it to `?post=`, and reading it again would unmount the editor and close an open menu.
- **The chrome above the page is small:** Kind, "Who can read it" and the cover choice. They are settings of the post, not text.
- **The reader draws the page without repeating the title** and renders every mark and node the editor can produce, including task lists, horizontal rules, highlight colours and every alignment (section 8).

## 2. How the browser works out the title and the summary

The server has **no title, summary or address field**: a post is its text, audience, kind, cover and media. Everything that needs a title or a summary (the Journal card, the article, the editor's list, the browser tab) works it out in the browser from the text with one pure function, `deriveFields(body)` in `src/components/journal/post-fields.ts`, which returns `{ title, summary }` and is the only place either is computed.

### 2.1 The rules

| Value | Rule |
|---|---|
| Title | The plain text of the document's first block, which is always a heading (section 3): marks dropped, white space collapsed, trimmed. An empty heading is "no title"; the card then shows "Untitled journal note" or "Untitled post". There is no length limit on the heading; a card shows a long one cut with an ellipsis by CSS. |
| Summary | The plain text of the first top-level paragraph that has text; a paragraph inside a list, quote or code block does not count, and photos and videos are skipped. White space collapsed; longer than 400 characters it is cut at the last word that fits and ends with "…" (400 at most). No such paragraph gives an empty summary. |
| What is sent | `PUT` carries the kind, the body (`JSON.stringify(editor.getJSON())`, `""` when the document is empty), the audience, the cover and the state ([posts, section 5.1.1](../content/posts.md#511-the-put)). Nothing derived is stored or sent. |

### 2.2 The save and publish flow

```mermaid
flowchart TD
    T["Writer types in the editor"] --> U["onUpdate: getJSON"]
    U --> F["Form holds body, kind, audience, cover"]
    F --> A{"State is Draft, Unpublished or not yet made?"}
    A -- "yes" --> Q["Autosave after 2 seconds of quiet: PUT with the body, kind, audience, cover, state"]
    A -- "Published" --> W["Nothing is sent until the writer presses Publish"]
    P["Writer presses Publish"] --> C{"Publish check in the browser"}
    C -- "blog or recipe and the heading is empty" --> E1["Message: The post needs a heading at the top."]
    C -- "text empty" --> E3["Message: Write some text before publishing."]
    C -- "all good" --> S["PUT with state Published"]
    S --> R{"Server answer"}
    R -- "200" --> OK["Saved, the post is live; the confirmation under the buttons says so"]
    R -- "400 with a field name" --> E4["The same plain-words message under the page"]
    Q --> R2{"Server answer"}
    R2 -- "200" --> OK2["Saved HH:MM"]
    R2 -- "failure" --> RT["Save line says it failed, Retry button"]
```

**Confirmation.** A successful Publish, Publish changes or Unpublish shows a bordered, polite `role="status"` message under the buttons (`done` in the editor's snapshot, words from `doneText` in `editor-model.ts`, worded by the audience), with an "Open the post" link after a publish. The next edit or action clears it; a failed publish shows no confirmation, only the red error and Try again in the save line.

The heading rule depends on the kind (a journal note may have no heading text, a blog post or a recipe may not) and is the editor's alone: the server checks only what it can see (the text is not empty, the audience, the cover). Messages appear in a block under the page, linked to the editor with `aria-describedby`, and the page border turns red, so a message is not colour alone.

### 2.3 What reads them

- **Journal cards** (`PostCard.tsx`) draw the derived title and summary from each post's body (a page already holds complete posts, so there is no extra call).
- **The editor's list** (`EditorList.tsx`) draws the derived title, or "Untitled ...".
- **The article** (`PostArticle.tsx`) draws the derived title in its header and the body below it; the summary line is not drawn (it would repeat the first paragraph). `PostBody` skips the body's first node when it is a level 1 heading, so the title is not drawn twice.
- **The browser tab and the share description** use the same derived values.
- **A post is addressed by its id:** `/journal/post/?id=<postId>`, read with route 1's `postId` parameter (a post the caller may not read is a 404, [posts, section 5.2](../content/posts.md#52-reading-any-caller-the-answer-depends-on-who-asks)). There is no slug.

### 2.3.1 The address name of a new guide

- **When `Kind` is Guide and the post is not yet made,** the page shows one field above the text: "Address name (optional)", with a hint of the rule (lower-case letters, digits and single hyphens, 3 to 40 characters, fixed once saved). Empty means a ULID, as for every other post. The rule is [posts, section 3.6](../content/posts.md#36-the-post-id-a-ulid-or-for-a-guide-a-name); the browser checks it in `editor-model.ts` (`checkAddressName`) and the server checks it again.
- **The first save sends the name as the id** (`PUT .../posts/<name>` with `create: true`). A wrong name is shown in plain words and not sent; a 409 shows "That address name is already taken. Choose another." under the page, and changing the field tries again.
- **After the first save the field is gone** and the name is shown as text; the Kind list is disabled for a named guide (the server refuses another kind). An existing named guide opens and saves like any post.

### 2.4 Things to know

1. **The first line is both the title and a heading in the page.** That is the template's shape and what readers expect, but the card's title can never differ from the post's first line, and the card's summary is the first paragraph, which is sometimes awkward ("Hello everyone,"). With no summary field the writer's only remedy is to reorder the text.
2. **The first block is the title,** so the heading menu is disabled there.
3. **Several H1s are allowed** (the heading menu offers H1 to H4 everywhere, as the template does); a page with more than one main heading is a small accessibility cost for screen-reader users, accepted.

## 3. The page: schema and placeholder

- The document's first block is a heading. TipTap's documented way is a custom Document: `Document.extend({ content: 'heading block*' })`. It is in the **shared extension list**, so the editor and the reader use one schema.
- A new post starts as `{ type: 'doc', content: [{ type: 'heading', attrs: { level: 1 } }] }`. The heading menu offers the template's levels (H1 to H4) everywhere except in the first block, where it is disabled so the title cannot become a paragraph.
- **Placeholder** (`Placeholder.configure`, from `@tiptap/extensions`): "Title" on the empty first heading, "Start writing..." on the first empty paragraph after it. It is drawn by CSS from `data-placeholder`, in the ink-muted token so it meets contrast. Placeholder changes no content, so it is added **by the editor only**; the shared list holds everything that decides what a document can contain.
- **Everything saved is one JSON text**, as now.

## 4. Wireframes (light theme)

Desktop, the page about 46rem wide and centred:

```text
| <- All posts                                         Saved 14:32 (status)
| Kind [Blog v]   Who can read it [Owner only v]   Cover [none][o][o]
|
| +-------------------------------------------------------------------+
| | [undo][redo] | [Heading v][List v][quote][code] | [B][I][S][<>][U][hl][link] |
| | [sup][sub] | [left][centre][right][justify] | [+ Add v]                    |
| |-------------------------------------------------------------------|
| |                                                                   |
| |   Title                       (large H1 placeholder)              |
| |                                                                   |
| |   Start writing...                                                |
| |   Text of the post, headings, lists, photos with captions.        |
| |                                                                   |
| +-------------------------------------------------------------------+
| [Publish to Owner only]  [Unpublish]  [Delete]            state: Draft
```

Phone: the toolbar wraps and stays above the text. It scrolls with the page and is not fixed, so the on-screen keyboard never covers it.

```text
| <- All posts       Saved 14:32
| Kind [Blog v]
| Who can read it [Owner only v]
| Cover [none][o][o]
| +-----------------------------+
| | [undo][redo] [Heading v]    |
| | [List v][quote][code]       |
| | [B][I][S][<>][U][hl][link]  |
| | [sup][sub] [L][C][R][J]     |
| | [+ Add v]                   |
| |-----------------------------|
| | Title                       |
| | Start writing...            |
| +-----------------------------+
| [Publish]  [Unpublish]  [Delete]
```

The page surface uses the site's panel tokens (white in the light theme, the dark panel colour in the dark theme) with a border, and the text inside uses the same `post-prose` styles as the reader, so the editor looks like the article. Reduced motion: menus and the status line appear without animation.

## 5. The toolbar and the template

**The editor is TipTap's own Simple Editor template** (MIT licence), copied into the project as source by TipTap's CLI and adapted. We do not hand-write the toolbar, its menus or its popovers. Its toolbar already has what you asked for: undo and redo, heading menu (H1 to H4), list menu, blockquote, code block, bold, italic, strike, inline code, underline, highlight, link, superscript, subscript, text alignment, and an "Add" button.

### 5.1 How the template got here

For an existing project the command is only `npx @tiptap/cli@latest add simple-editor` (no `init`), run in `Webs/NashaSite`. It was run in the main checkout and is **copied unchanged into this branch as one commit, "TipTap Simple Editor template as the CLI copied it"** (`92044073`), so the template can be diffed and replaced separately from our changes. It created 162 files, edited `package.json`, `pnpm-lock.yaml`, `pnpm-workspace.yaml` and `src/styles/global.css`, and installed no Tiptap Pro package.

How the `@/` alias resolved: the CLI read our `tsconfig.json` and wrote its imports as **`@site/...`** directly, so no rewrite is needed and the template already builds. The files have no header and use double quotes and no semicolons; Prettier reformats them.

### 5.2 The real file list (162 files) and what we do with each

| Folder under `Webs/NashaSite/src/` | Files | Keep or delete |
|---|---|---|
| `components/tiptap-templates/simple/` | `simple-editor.tsx`, `simple-editor.scss`, `theme-toggle.tsx`, `data/content.json` | **Keep** `simple-editor.tsx` (adapted) and `simple-editor.scss` (trimmed, section 5.3). **Delete `theme-toggle.tsx`**: the site has its own light and dark switch, which controls the editor too. **Delete `data/content.json`** (demo text). |
| `components/tiptap-ui/` | `undo-redo-button`, `heading-dropdown-menu`, `heading-button`, `list-dropdown-menu`, `list-button`, `blockquote-button`, `code-block-button`, `mark-button`, `text-align-button`, `link-popover`, `color-highlight-popover`, `color-highlight-button`, `image-upload-button`, `search-and-replace` | **Keep all.** `image-upload-button` is the Add button and its upload goes through our pipeline (section 6); the multicolour `color-highlight-popover` and `search-and-replace` stay as they are. |
| `components/tiptap-ui-primitive/` | `button`, `button-group`, `badge`, `card`, `dropdown-menu`, `input`, `input-group`, `popover`, `separator`, `spacer`, `switch`, `textarea`, `toolbar`, `tooltip` | **Keep all** (the kept buttons, the link popover and the search panel import them). |
| `components/tiptap-node/` | `blockquote-node`, `code-block-node`, `heading-node`, `list-node`, `paragraph-node`, `image-node`, `horizontal-rule-node` (extension and SCSS), `image-upload-node` (extension, node view, SCSS) | **Keep all.** The SCSS is the editor's text styling. `image-upload-node` is the placeholder block with progress (two small adaptations, section 6.2). |
| `components/tiptap-extension/` | `node-background-extension.ts` | Kept (the colour-highlight hook uses it). |
| `components/tiptap-icons/` | 43 icon components | **Keep** except the sun and moon icons that only the theme toggle uses. |
| `hooks/` (new folder `src/hooks/`) | `use-tiptap-editor`, `use-composed-ref`, `use-cursor-visibility`, `use-element-rect`, `use-is-breakpoint`, `use-menu-navigation`, `use-throttled-callback`, `use-unmount`, `use-window-size` | **Keep all.** The site had no `src/hooks/` folder, so they are the template's own; they are moved to `src/components/tiptap/hooks/` (section 5.4) so the copied code stays together. |
| `lib/tiptap-utils.ts` | helpers, `MAX_FILE_SIZE`, `isAllowedUri`, `sanitizeUrl`, `cn` | **Keep**; the template's `handleImageUpload` (a demo that faked an upload and named a third-party image) is deleted, the editor calls `uploadPostPhoto` from `use-editor.ts`, and `MAX_FILE_SIZE` is replaced by our limits (section 6.2); `isAllowedUri` is changed (5.3). |
| `styles/_variables.scss`, `styles/_keyframe-animations.scss`, `scss.d.ts` | the template's colour, radius and shadow variables (302 lines), keyframes, and a type declaration for `.scss` imports | **Keep** (adapted). `scss.d.ts` stays so TypeScript accepts the `import "x.scss"` lines. |

**Everything else is kept as the CLI wrote it,** including task lists, horizontal rule, typography, `Selection`, search and replace and the multicolour highlight popover: recipe posts use them.

### 5.3 What does not fit our site (found in the real files) and what we change

| Finding | Change |
|---|---|
| **`global.css` now imports both SCSS files** (`@import './_variables.scss'` and `'./_keyframe-animations.scss'`). The build still passes, but the template's variables and its `:root` rules (`text-size-adjust: none`, `text-rendering`, font smoothing, `overflow-wrap`) are now in `BaseLayout`'s CSS, which **every page loads**. | **Remove both lines from `global.css`.** Import the two SCSS files from the editor island (`simple-editor.tsx`), so their CSS lands in the editor page's own chunk. The rules that are page-wide (`:root` basics) are dropped. Result: public pages and the Journal carry none of the template's CSS (a dist-test checks it). |
| `simple-editor.scss` starts with **`@import url("https://fonts.googleapis.com/...")`**: a request to Google Fonts. | **Delete the line.** The site's own fonts are used (fontsource, no third party; the privacy page says so). The `body`, `html`, `#root`, scrollbar and `100vw` / `100vh` rules in the same file also go: they would restyle the whole page. |
| **Dark theme:** the template's colours switch on a `.dark` class. The site sets `.dark` or `.light` on `<html>` and, with neither, follows the device (`@custom-variant dark` in `global.css`). A `.dark`-only rule would stay light for a visitor whose device is dark and who has not pressed the switch. | The `.dark` variable block is repeated under `@media (prefers-color-scheme: dark) { :root:not(.light) { ... } }`. |
| **Colours are the template's purple** (`--tt-brand-color-*`, cursor, selection). Brand page 4 only; the purple scheme is never used. | The brand, gray, border, background and text variables are re-pointed at the site's tokens (teal, ink, panel). The template's own gray scale may stay for hover and borders once it passes contrast in both themes (axe). |
| **Mobile toolbar:** at 480 pixels and narrower the template makes the toolbar one **non-wrapping, horizontally scrolling row, pinned above the on-screen keyboard** (`position: absolute`, hooks `use-cursor-visibility`, `use-window-size`), with the link and highlight forms taking over the row. | **Kept as the template has it** (it handles the on-screen keyboard); on a wide screen the toolbar is one row that wraps as the template's does. |
| **Link rule:** the template's `isAllowedUri` accepts `http`, `https`, `ftp`, `ftps`, `mailto`, `tel`, `callto`, `sms`, `cid`, `xmpp`. The reader draws `https`, `http` and `mailto`. | `isAllowedUri` in `lib/tiptap-utils.ts` is cut to those three (a few lines) and the shared Link configuration says the same, so the editor and the reader agree. |
| **The template configures its own extension list** inside `simple-editor.tsx` (StarterKit, HorizontalRule, TextAlign, TaskList, TaskItem, Highlight multicolor, Image, Typography, Superscript, Subscript, Selection, FindAndReplace, ImageUploadNode) and the demo `content`. | The extensions that decide what a document can contain move into **our one shared list** (`post-extensions.ts`, which the reader uses too), with `TaskList`, `TaskItem`, `HorizontalRule` and multicolour `Highlight` in it. `Typography`, `Selection`, `FindAndReplace`, `Placeholder`, `FileHandler` and `ImageUploadNode` add no saved node or mark and are added by the editor only. The demo `content` goes. |
| **Highlight is multicolour** (`Highlight.configure({ multicolor: true })`): the mark carries a `color` attribute and its `renderHTML` writes `style="background-color: ..."`. | Kept. TipTap's static renderer **does** turn a `style` string into a React style object (checked in its source, `@tiptap/static-renderer/pm/react`: it splits the string and camel-cases the keys), so alignment and highlight colours render without extra code. Because the colour value is stored text, `PostBody` draws the `highlight` mark through a `markMapping` that accepts only `#hex`, `rgb()`, `hsl()` or `var(--...)` colours and otherwise draws a plain `mark`, so a stored value can never load an address or add other declarations (section 8). |
| `lodash.throttle`, `react-hotkeys-hook`, `class-variance-authority`, `clsx` are used by the hooks and primitives. | Stay; see 5.5. |
| The template's SCSS uses the Sass `@import` of the single file and global selectors such as `.dark &` and `body { ... }`. `sass-embedded` is a dev dependency; Astro and Vite compile it. | Fixed by the rows above; the compile has no warnings now (`pnpm build` shows none). |

### 5.4 How the copied code is kept apart

- **Move first, in its own commit:** everything under `components/tiptap-*` and `hooks/` and `lib/tiptap-utils.ts` into **`src/components/tiptap/`** (`templates/`, `ui/`, `ui-primitive/`, `node/`, `extension/`, `icons/`, `hooks/`, `tiptap-utils.ts`), imports adjusted. Then the deletions of 5.2, then the changes of 5.3, each its own commit, so the diff against the template stays readable.
- **Header:** each copied `.ts` and `.tsx` file gets our standard header (Module Name, Reference citing `docs/architecture/site/post-editor.md section 5`, Abstract "copied from TipTap's Simple Editor template (MIT), adapted as described there", Author) and keeps the template's licence line; `.scss` files get a comment with the same source note. `file-headers.test.ts` keeps its rule for these files.
- **Change only what 5.2 and 5.3 say.** No other restyling or behaviour change to menus, popovers, hooks or commands; a bug repair is the smallest line and is noted in the file header.
- **Our code does not live in those folders.** `PostEditor.tsx`, `AddMenu.tsx`, `post-fields.ts` and `post-extensions.ts` import from them, never the reverse; the copied code imports only the shared extension list and `@site/` helpers. The reader never imports them: a dist-test fails if `/journal/` or `/journal/post/` contain Radix, floating-ui or template CSS.
- **Lint, format and TypeScript.** The copied folders are **left out of ESLint entirely** (`globalIgnores` in `eslint.config.js`), and are formatted by Prettier once in the move commit (quotes and semicolons; whitespace only). TypeScript still checks them: the template already builds inside our `tsconfig` (`strictest`), `pnpm check` has not yet been run on it, and an `exactOptionalPropertyTypes` or `noUncheckedIndexedAccess` error is fixed with the smallest edit. The `var` rule and the loop-variable rule do not apply to copied code.
- **Updates.** A newer template is added by running the CLI in a scratch folder and diffing, never in place.

### 5.5 Packages the CLI added, and the weight

| Package | Used by | Stays? |
|---|---|---|
| `@tiptap/extension-highlight`, `-subscript`, `-superscript`, `-text-align`, `-typography`, `@tiptap/extensions` (Selection, Placeholder) | our list and the editor | **stay** (Highlight, Subscript, Superscript, TextAlign are in the shared list; Typography and `@tiptap/extensions` are editor-only) |
| `@tiptap/extension-list` (task list and item), `-horizontal-rule`, `-find-and-replace` | the shared list and the editor | **stay** (task lists and the horizontal rule are in the shared list so the reader draws them; find and replace is editor-only) |
| `@radix-ui/react-dropdown-menu`, `@radix-ui/react-popover` | the dropdown and popover primitives | stay |
| `@floating-ui/react` | the tooltip primitive | stays |
| `@base-ui/react` | `button-group` and `switch` | **A second UI library next to Radix, kept as the template has it.** |
| `class-variance-authority`, `clsx` | the button and badge primitives | stay |
| `lodash.throttle`, `@types/lodash.throttle` | `use-throttled-callback` | stay (small); could be replaced by a few lines, not worth it |
| `react-hotkeys-hook` | the buttons' shortcut hints | stay |
| `sass-embedded` (dev) | all `.scss` | stays |

The tiptap packages are exact (3.35.2, as pinned); the template's other packages are `^` ranges like the site's existing ones. Two packages are added by hand, because they are not part of the template: `@tiptap/extension-document` (the custom first-block Document of section 3) and `@tiptap/extension-file-handler` (dropping a file onto the text, section 6.2), both `-E` 3.35.2.

**Weight, measured** with a temporary page that mounted `SimpleEditor` (removed again, nothing of it is committed): the template's island is **458,957 bytes raw, 142,424 bytes gzip of JavaScript, plus 91,660 bytes raw, 11,633 bytes gzip of CSS**. That chunk already contains TipTap's core, ProseMirror, the starter kit, Radix, floating-ui, base-ui and the icons. Today's editor island is about 26 KB gzip of site code, plus TipTap's own code that the reader page loads as well (about 131 KB gzip, [journal pages, section 13](journal-design.md#13-what-the-reader-page-costs)). So the template adds an estimated 20 to 40 KB gzip of JavaScript (Radix, floating-ui, base-ui, the primitives and icons; not measured side by side) and 12 KB of CSS **on the editor page only**. Nothing is cut (the search panel, task lists and multicolour highlight stay); the build measures it again once the template is adapted. Because of the `global.css` imports (5.3) the template's variables are inside `BaseLayout.css`, which every page loads (73,310 bytes, 14,735 gzip in total; the template's share was not separated out); moving the imports to the editor island takes it off every page.

### 5.6 What was changed in the copied files

Only these, each small, so a later template can be compared with the first commit ("TipTap Simple Editor template as the CLI copied it"):

| File | Change |
|---|---|
| `templates/simple/simple-editor.tsx` | Takes the editor and the Add menu as props instead of making its own editor (our one shared list is used); the theme toggle, the demo content and the template's extension list are removed; the Heading menu is disabled while the caret is in the first block; the two SCSS files of the template's variables are imported here, so only the editor page loads them. |
| `templates/simple/simple-editor.scss` | The page-wide rules (Google Fonts, body, html, scrollbars, a 100vw by 100vh wrapper) are removed; the editor sits in a bordered page with the site's tokens; the first line is the large title; the placeholder text, the photo's resize handles and alignment, and the task-list checkbox (TipTap 3.35's task item no longer draws the box the template's styles expect) are styled here. |
| `templates/simple/theme-toggle.tsx`, `data/content.json` | Deleted. |
| `node/image-upload-node/image-upload-node.tsx` | The node inserted when an upload ends has `mediaId` only, never an address or the file name. |
| `ui/text-align-button/use-text-align.ts` | The button is no longer disabled when a photo is selected, so the align buttons align photos (`TextAlign` lists `image`). |
| `ui/heading-dropdown-menu/heading-dropdown-menu.tsx` | A `disabled` prop (the template's own `disabled` was overridden by its availability check). |
| `ui/color-highlight-button/use-color-highlight.ts` and 214 property types across `ui`, `node`, `ui-primitive` and `hooks` | `| undefined` added to optional property types so the code compiles under our `exactOptionalPropertyTypes`; no behaviour change. |
| `styles/_variables.scss` | The brand scale is teal (the template's was purple), the background is the site's surface colour, and the page-wide `:root` rules (text-size-adjust, smoothing, `overflow-wrap`) are removed. |
| `src/styles/global.css` | The CLI's two `@import` lines are removed. |

Our own, outside the copied folders: `post-extensions.ts` (one list, with `trailingNode` off because TipTap's trailing node would be a heading after the title), `post-fields.ts`, `AddMenu.tsx`, `use-effective-dark.ts` (the site is dark by choice or by the device, so it puts the class the template's dark styles and its menus, which are drawn outside the editor, need on the page body), and `PostEditor.tsx`.

The saved text leaves out the empty paragraphs left at the end of the page (the page starts with an empty paragraph after the title) and never holds a photo's read address.

The template's upload block gives each file an id with `crypto.randomUUID`, which a browser only has on https or on localhost: the end-to-end specs, served over plain http, define it first.

## 6. The photo flow

The template's in-place upload is kept: the **Add** button (the template's `image-upload-button`) puts a **placeholder block** in the text where the caret is. The writer picks a file or drops one on the block, the block shows the file name and a progress bar with a cancel, and when the upload finishes the block turns into the photo. The template's upload code is replaced by our pipeline (`handleImageUpload` in `lib/tiptap-utils.ts` and one line of the node view, section 6.2).

### 6.1 The Add menu

- **Photo** (the template's button and placeholder block): in-place upload, as above.
- **A photo already uploaded to this post** (one left out of the text, or deleted from it): lists the post's `Ready` photos with a thumbnail; choosing one inserts the image node.
- **YouTube video**: an address form (`youTubeId` checks it), then the standard node.

The Add menu's Insert section also has "A PDF" (uploaded as it is and inserted as the `file` block, with a note under the text that a PDF is published as it is) and the Kind dropdown has "Guide" ([locker](locker.md)). The Add menu is the template's button with a small menu in front of it (our `AddMenu.tsx`, built on the template's `dropdown-menu` primitive); a click on "Photo" is exactly the template's button action.

### 6.2 The upload through our pipeline

```mermaid
flowchart TD
    A["Add, Photo: the template inserts the placeholder block"] --> P["Writer picks a file or drops it on the block"]
    P --> V{"Our limits: type, size, photos in this post under 100?"}
    V -- "no" --> X["The block shows the reason in plain words, nothing is uploaded"]
    V -- "yes" --> S["Browser strips location and metadata: re-encodes the image"]
    S --> R4["Route 4: ask for an upload link, a Pending media item is added"]
    R4 --> PUT["PUT to the blob with the link, progress goes to the block's bar"]
    PUT --> R5["Route 5: complete, the server checks the file and sets Ready"]
    R5 --> OK{"Ready?"}
    OK -- "no" --> F["The block shows the failure and Try again, cancel removes it"]
    OK -- "yes" --> N["The block becomes an image node with mediaId and no src"]
    CAN["Cancel on the bar"] --> AB["Abort the PUT, the Pending item stays in the post list"]
```

- **The upload is `uploadPostPhoto`** (the template's `handleImageUpload` faked the upload and returned a demo URL, and is deleted): `use-editor.ts` calls our existing `uploadPostPhoto` (`src/lib/post-media.ts`: strip, route 4, PUT, route 5) with the template's `onProgress` and `abortSignal`, and returns the **media id** (the template calls it a URL; the value is only handed back to the node).
- **One line of the node view changes** (`image-upload-node.tsx`, `handleUpload`): the inserted image node gets `{ mediaId }` instead of `{ src, alt: filename, title: filename }` (the template writes the file name as alt text, which is not a description). The node never gets a `src`.
- **The template's limits are replaced by ours:** `maxSize` is the note-photo size limit and `limit` the count in [posts, section 9](../content/posts.md#9-limits-this-document-owns-them) (100 photos a post, the same photo size as note photos), read from our constants, not typed again. The template's 5 MB `MAX_FILE_SIZE` is deleted.
- **No description is asked for.** The image node keeps TipTap's own `alt` and `title` attributes (and `width`, `height`, `textAlign`) as TipTap gives them; nothing of ours writes `alt` or `title`, so a photo is drawn with an empty `alt`, as a decorative image (the reader's `PostPhoto`). There is no dialog and the publish check does not look at photos; the server does not look inside the body either.
- **The saved text never holds `src`.** `PostImage` adds one attribute, `mediaId`. In the editor an effect in `PostEditor.tsx` puts the read link of the media list into each node's `src` so the photo shows; `bodyOf` (`editor-model.ts`) leaves `src` out of the saved text, because the link expires. The reader draws the link from the media list by `mediaId`. `parseHTML` stays TipTap's own.
- **Resize and position:** the Image extension's own `resize` option is on in the shared list (corner handles, aspect ratio kept, at least 80 by 60 px; the handles are styled in `simple-editor.scss`, as TipTap ships none). Dragging a handle changes only the node's `width` and `height` attributes, which are saved in the text and drawn by the reader: the file is not changed and goes through no second resizing path. The file itself was re-encoded once at upload by `preparePhoto` (the logbook pipeline's maximum size and quality, location and metadata dropped; [post media](../content/post-media.md)). Alignment is the toolbar's own align buttons: `TextAlign` lists `image` among its types and the template's button no longer disables itself on a photo (`use-text-align.ts`); the editor shows it from the `text-align` attribute with a CSS rule, because the site's content security policy does not apply the inline style TipTap writes. Moving a photo is ProseMirror's own: a selected photo is dragged by the mouse to another place in the text (checked in a browser). Text wrapping round a photo is not offered: the Image extension has no float.
- **Drag and drop:** the template's own drop target is its placeholder block. TipTap's official `FileHandler` extension (editor only, `@tiptap/extension-file-handler`) adds dropping or pasting an image file anywhere in the text: its handler accepts image types only, uploads it through the same pipeline and puts the photo node at the drop position (the progress is the "Uploading" line under the page; there is no placeholder block for a dropped file).
- Photos are still stripped of location and metadata in the browser, one request each, with the 100-photo limit ([post media](../content/post-media.md)). A cancelled or failed upload leaves a `Pending` item that stays in the post's list until the post is deleted (post media, abandoned uploads).
- **YouTube:** as today (an address checked by `youTubeId`, then the standard node).

## 7. Extensions and packages

The shared list (`post-extensions.ts`) holds what decides what a document can contain, and is the only list: the template's own is not used. I read the starter kit 3.35.2's `package.json`: it **includes** Underline and Link, and, through `@tiptap/extensions`, the history (`UndoRedo`). It does not include Highlight, Superscript, Subscript, TextAlign, Placeholder, task lists or the file handler.

| Extension | Package | In starter kit / needs install | Shared list or editor only |
|---|---|---|---|
| Paragraph, Text, Heading, Bold, Italic, Strike, Code, CodeBlock, Blockquote, BulletList, OrderedList, ListItem, ListKeymap, HardBreak, HorizontalRule, UndoRedo, Dropcursor, Gapcursor | `@tiptap/starter-kit` | in the starter kit | shared |
| Underline | `@tiptap/extension-underline` | **in the starter kit** | shared |
| Link | `@tiptap/extension-link` | in the starter kit; already a direct dependency, configured separately (`link: false` in the kit) | shared |
| Document (custom: `heading block*`) | `@tiptap/extension-document` | a dependency of the kit; to import it ourselves it must be **direct**: installed by hand with the file handler | shared |
| Image (+ `mediaId`, no `src`), Youtube | `@tiptap/extension-image`, `@tiptap/extension-youtube` | already installed | shared |
| Highlight (multicolour), Superscript, Subscript, TextAlign | `@tiptap/extension-highlight`, `-superscript`, `-subscript`, `-text-align` | **installed by the CLI** | shared |
| Placeholder, Selection | `@tiptap/extensions` | **installed by the CLI** | editor only |
| Task list and task item, horizontal rule | `@tiptap/extension-list`, `@tiptap/extension-horizontal-rule` | **installed by the CLI** | shared (the reader draws them) |
| Typography, find and replace | `@tiptap/extension-typography`, `@tiptap/extension-find-and-replace` | **installed by the CLI** | editor only (no saved node or mark) |
| FileHandler (drop a file onto the text) | `@tiptap/extension-file-handler` | **installed by hand** (a one-off script, not kept) | editor only |

Other packages come with the template and are listed in section 5.5. All `@tiptap/*` stay one exact version; `pnpm audit` once.

The two packages installed by hand: `@tiptap/extension-document` and `@tiptap/extension-file-handler`, 3.35.2.

## 8. The reader

`src/lib/post-extensions.ts` stays the one list, with the extensions above and the two changes (Document extended, `PostImage` without `src`); `PostBody` never imports the editor's template code, and a dist-test keeps it so. `PostBody.tsx` (TipTap's static renderer to React elements) must draw everything the editor can write:

| Node or mark | Drawn as | Build check |
|---|---|---|
| underline, highlight, superscript, subscript | `u`, `mark`, `sup`, `sub` (the extensions' own `renderHTML`). Highlight colours: the mark's `color` is drawn through a `markMapping` that accepts only `#hex`, `rgb()`, `hsl()` or `var(--...)` and otherwise draws a plain `mark`; the plain `mark` gets a token colour with contrast in both themes | unit test renders each, and a colour with `url(` is refused |
| text align | `style="text-align: ..."` on the heading or paragraph: TipTap's static renderer turns the style string into a React style object (checked in its source) | unit test renders each alignment |
| task list, task item | `ul` of `li` with a read-only checkbox, checked as stored (a `nodeMapping` for the item draws the checkbox with `disabled` and no change handler) | unit test |
| horizontal rule | `hr` | unit test |
| headings H1 to H4 | `h1` to `h4` inside `post-prose` | existing facts plus H4 |
| code block, inline code, blockquote, lists | as now | existing |
| link | drawn only for `https:`, `http:` and `mailto:` (the editor accepts the same three) | unit test |
| image | `PostPhoto` from the media list by `mediaId`; the saved `width` and `height` are held to 40 to 2400 px and the page's width still caps them (`max-width: 100%`), and `textAlign` left, center or right is drawn as `data-align` on the figure (any other value is ignored) | unit tests (saved size, clamp, unknown alignment) and the post-view e2e |
| the leading heading | skipped when it is the body's first node and a level 1 heading (the article header draws the derived title instead) | unit test |

The editor and the reader take their prose styles from the one `post-prose` rule in `journal.css`; the template's own node styles are used in the editor only, re-pointed at the same tokens so the page looks the same.

## 9. Code and documents that change

- The contract change (no title, summary or slug anywhere on the server) is in [posts](../content/posts.md), [post API](../content/post-api.md), [post storage](../content/post-storage.md) and [journal pages](journal-design.md); this document is the site side. [Tech stack](../tech-stack.md): the template's packages (Radix, floating-ui, `sass`) are added to the site's list when built.
- Copied by the CLI, then moved and adapted: section 5.
- Ours, after the go: `post-extensions.ts` (list, Document, image), new `post-fields.ts`, `PostEditor.tsx` (the chrome row, the template's editor, the page), a new `AddMenu.tsx` (photo, uploaded photo, YouTube; built on the template's `dropdown-menu` primitive), `editor-model.ts` (`toRequest`, `checkForm`, `hasContent`, `sameForm` use the derived fields), `use-editor.ts` (title and summary derived, not edited), `PostBody.tsx` and `PostArticle.tsx`, `PostCard.tsx`, `EditorList.tsx` and the post page (derived title and summary, by id), `journal.css`, `logbook/notes/links.ts` (`mailto`), `eslint.config.js`, `package.json` and the lockfile. `PostToolbar.tsx` is deleted: the template's toolbar replaces it.

## 10. The tests

Written last, with the code; every `/api/*` call is stubbed in the specs.

| Test | Change |
|---|---|
| `unit/lib/post-text.test.ts` (also covers `post-extensions`) | The list holds the new extensions and the custom Document; the image has no `src` in `getJSON`. |
| new `unit/components/journal/post-fields.test.ts` | Title and summary: empty, heading with marks, no heading, a paragraph inside a list skipped, 400 and 401 characters, cut at a word. The first photo of the text (also in a list). |
| new `unit/components/journal/PostCard.test.tsx` | The list thumbnail: the cover, else the first Ready photo of the text; one small decorative image per card, none of the text's photos, for titled cards and untitled notes. |
| `unit/components/journal/editor/editor-model.test.ts` | `toRequest` (no title or summary), `checkForm` (the publish messages by kind), `hasContent`, `sameForm`. |
| `unit/components/journal/` PostBody facts | A photo's saved width, height and alignment, a size held to the safe range, an unknown alignment ignored; each mark, the alignments, task lists, the horizontal rule, highlight colours (a bad one refused), an `http` link as a link, the skipped leading heading. |
| `unit/lib/tiptap-utils` (new fact) | the upload calls `uploadPostPhoto` with progress and abort and returns the media id; over the size or count limit it refuses with the reason; the inserted node has `mediaId`, blank alt and no `src`. |
| `unit/components/journal/editor/` (publish check) | A body with an image node that has no alt publishes. |
| `unit/components/journal/editor/` | The Add menu items, the first-block rule, the title notice. The template's own buttons are not re-tested; one fact checks the toolbar has the buttons of this document. |
| `unit/file-headers.test.ts` | Covers the copied files through the same rule. |
| `dist-tests/` (new) | The `/journal/` and `/journal/post/` chunks contain no Radix, floating-ui or template code. |
| `e2e/journal-editor.spec.ts` | Types into the page (no Title or Summary fields), the toolbar's buttons, the heading menu disabled in the title, a heading and a link, Publish refused with "The post needs a heading at the top.", the character count, a journal note publishing with no heading, a photo uploaded in place (the three upload calls stubbed), and the save request carrying a mediaId and no title, summary or address. Opening a published post, changing a word and republishing sends the title and every paragraph. |
| `e2e/journal.spec.ts` | Cards and the article draw the title derived from the body, the post page opens by `?id=`, the stub bodies start with a heading, a photo draws its saved width and alignment. A card draws one small thumbnail on the left, not the photos of the text. |
| axe in both themes | The editor page, the open menus and the dialog (the likeliest place for contrast repairs in the copied SCSS). |
