# SV Nasha — Site design

> Feature: [Brand and themes](../../features.md#brand-and-themes), [Tabs and header](../../features.md#tabs-and-header), [Landing page and Our Story](../../features.md#landing-page-and-our-story).
> Last updated: 2027-01-02 (the Money card is one card with a period and a group control on Projects, Maintenance and Inventory, §8; no currency on the site; earlier: the logbook home list and the Inventory table scroll inside one shared box, §8; earlier: no "(former)" label: a disabled person is shown by name; earlier: the Inventory item's view is cards, §8; earlier: an Edit control on a PDF row, a link and a photo's larger view changes its caption or title in a small dialog; earlier: a link is added and removed like a file: one add call after the note or item is saved, removed by id; no links field or link editor on the forms). Earlier: 2027-01-02 (Inventory gains an Equipment kind, §8; earlier: 2027-01-01, an Inventory item's name opens its view, with Edit inside for Editor and Owner; earlier that day: the Inventory page's Tools: the Spare / Tool choice, the All / Spares / Tools switch, Tools spent and the Files area, §8; the Money card's Open and Completed sections and grand total; the project's Money box shows Remaining and its bar only for a project with a budget). Earlier: 2026-12-31 (the logbook's 403 note, section on failures). Earlier: 2026-12-21 (the role order Public, Crew, Lookout, Editor, Owner; the logbook Maintenance view; the logbook Projects and Maintenance buttons; the Boat page card and the Locker pages) (§8 the tab bar arrows and reduced motion; earlier: the logbook search box, Where we are one view, header account from /.auth/me)

The look of the public site: brand tokens, type, the light and dark themes, the interim brand assets, the header with its tabs and account menu, and the tab pages.
It follows page 4 of Shannon's PDF (never pages 6 and 7) and light and dark on every page ([brand and themes](../../features.md#brand-and-themes)).
This document **owns the colour tokens and their contrast ratios**; other docs link here rather than repeating them.

## 1. Direction

The page is built from page 4's own parts:

- The hero sets the interim wordmark large, with "SEATTLE, WA" right-aligned beneath it as on page 4.
  - It sits next to the sunset photo clipped to the shape of a mainsail, with the mainsail's crossing-curve lattice drawn over it.
- Below the hero, a full-width band copies the hull livery: a teal-to-indigo wave crossed by navy and pale ribbons.
- Everything else stays quiet: a cool sailcloth background, navy type, teal used as an accent and never as body text on a light background ([accessibility](accessibility-and-performance.md#1-accessibility-wcag-22-aa)).

## 2. Colour tokens

Defined in `Webs/NashaSite/src/styles/global.css` (`@theme`).

- **Sampled** values were read from the PDF itself: the vector fill colours in its content streams (`pdfimages`/`pdftoppm` from poppler plus a small Python script), and pixel samples of the page 1 and page 4 gradients.
- **Derived** values are not in the PDF; they were chosen to meet contrast in both themes.

| Token (`--color-…`) | Hex | Source | Use |
|---|---|---|---|
| `nasha-navy` | `#153066` | sampled (wordmark) | Ink in light theme, footer, ribbons |
| `nasha-teal` | `#00b4c5` | sampled (wordmark inline, emblem) | Decoration on light; accent text on dark |
| `nasha-teal-light` | `#73cdd9` | sampled (lattice) | Lattice lines |
| `nasha-pale-blue` | `#bcdfe6` | sampled (hull ribbon) | Lines, light ribbons |
| `nasha-ocean` | `#0066a1` | sampled (p1 gradient middle) | Gradients, button hover |
| `nasha-indigo` | `#283d91` | sampled (p1 gradient end) | Gradients, footer |
| `nasha-slate` | `#213f7d` | sampled (lattice stroke) | Lattice lines, dark-theme borders |
| `nasha-teal-ink` | `#006b78` | derived | Accent **text** on light backgrounds |
| `nasha-sailcloth` | `#f6fafb` | derived | Light page background |
| `nasha-night` | `#0a1530` | derived | Dark page background |
| `nasha-night-raised` | `#10214a` | derived | Dark cards and alternate sections |
| `nasha-mist` | `#e8f2f5` | derived | Ink in dark theme |
| `nasha-fog` | `#a8c0cc` | derived | Muted text in dark theme |
| `nasha-dusk` | `#3d5478` | derived | Muted text in light theme |

**Semantic tokens** switch with the theme.
Components use these (`bg-page`, `text-ink`, `text-accent`, …) rather than raw brand colours:

| Token | Light | Dark |
|---|---|---|
| `page` | sailcloth | night |
| `surface` | `#ffffff` | night-raised |
| `ink` | navy | mist |
| `ink-muted` | dusk | fog |
| `accent` | teal-ink | teal |
| `line` | pale-blue | slate |
| `ribbon` | navy | mist |

### Contrast (WCAG 2.2 AA needs 4.5:1 for body text, 3:1 for large text)

| Pair | Ratio |
|---|---|
| ink on page, light (navy on sailcloth) | 12.14 |
| ink on surface, light (navy on white) | 12.75 |
| ink-muted on page / surface, light | 7.30 / 7.67 |
| accent on page / surface, light (teal-ink) | 5.92 / 6.22 |
| ink on page / surface, dark (mist) | 15.87 / 13.78 |
| ink-muted on page / surface, dark (fog) | 9.53 / 8.28 |
| accent on page / surface, dark (teal) | 7.17 / 6.23 |
| mist on navy / indigo (footer, journal card) | 12.75 / 8.52 |
| fog on navy / indigo (footer muted) | 6.73 / 5.11 |
| pale-blue on navy / indigo | 9.01 / 6.85 |
| button: sailcloth on ocean (hover) | 5.85 |
| **Fails, never used for text:** teal on white | 2.52 |

The ratios were computed with the WCAG relative-luminance formula.
The Phase 1 accessibility review re-checks them in a browser with axe-core.

## 3. Type

| Role | Face | Notes |
|---|---|---|
| Display (`font-display`, `.display` utility) | **Source Serif 4** variable (`@fontsource-variable/source-serif-4`, OFL) | Sturdy serif whose capitals stay readable on phones. `.display` pins the optical size axis to `opsz 20`. (Font trial; Bodoni Moda's hairlines vanished on phones.) |
| Body and labels (`font-sans`) | **Figtree** variable (`@fontsource-variable/figtree`, OFL) | A geometric sans like page 4's "SEATTLE, WA". The `.eyebrow` utility is its tracked capitals. |

Only the Latin subsets download (each `@font-face` has a `unicode-range`): about 46 kB and 20 kB.
The scripts for the meanings section are Stream B's.

## 4. Light and dark

- `src/lib/theme.ts` holds the rules: the stored preference (`system`, `light`, `dark`; key `nasha-theme` in `localStorage`) and how it resolves against the device setting.
  Tested in `unit/lib/theme.test.ts`.
- `BaseLayout.astro` inlines `themeBootScript` in `<head>`, before any CSS paints, so there is no flash of the wrong theme.
  It sets `.light` or `.dark` on `<html>`.
- Tailwind's `dark:` variant (`@custom-variant dark` in `global.css`) matches `.dark`, and also the device's dark setting when the script hasn't run, so the page still follows the device without JavaScript.
- `src/components/ThemeToggle.astro` is the switch: three radio buttons (Match device, Light, Dark) in a `fieldset`, keyboard-operable, hidden if the boot script didn't run.

## 5. Interim brand assets

Shannon's vector files aren't available yet. Until they are:

- `src/components/brand/Wordmark.astro`: Bodoni Moda capitals (wght 750, opsz 6) converted to outlines, with the A crossbars replaced by navy wave swashes carrying a teal inline, plus teal inlines in the thick strokes.
  Outlines, so it renders the same before the web font loads.
  Letters use `currentColor`.
- `src/components/brand/Emblem.astro`: two tapered ribbons, navy (right loop) and teal (left loop, the navy one turned 180°), interlocked.
  The gap around each crossing uses `--emblem-gap` (default: the page colour), and the navy ribbon uses `--emblem-ribbon` (default: the `ribbon` token), so it works on any background.
- `public/favicon.svg`: the emblem in mist and teal on a navy tile.
- Standalone copies for other uses: `docs/site-design/brand/interim/wordmark.svg`, `docs/site-design/brand/interim/emblem.svg`.
- Decoration: `brand/Lattice.astro` (the mainsail lattice) and `brand/HullRibbon.astro` (the hull livery band). Both are `aria-hidden`.

When Shannon's vector files arrive, replace the paths inside `Wordmark.astro` and `Emblem.astro`, keep their props, and regenerate the favicon.

## 6. Photos

- Extracted with `pdfimages -j` from the concept PDF (pages 2 and 8).
  The untouched extractions are in `docs/site-design/photos/from-concept-pdf/` (the selfie is stored upside down and Saoirse's photo sideways, as they are inside the PDF).
  They are replaced by full-resolution originals later.
- The boat photo in "The boat" (`nasha-at-anchor.jpg`) is from Navin; the untouched original is `docs/site-design/photos/from-navin/nasha-at-anchor.png`.
- Site copies are in `Webs/NashaSite/src/assets/photos/`: turned upright, the selfie cropped to remove a bystander, and re-encoded with no EXIF, XMP, IPTC or ICC data.
- Components use `<Picture>` from `astro:assets` with AVIF and WebP plus a JPEG fallback, several widths and `sizes`, `quality={72}`.
  Sharp writes the outputs without metadata.
  This was checked on every file in `dist/_astro/` on 2026-12-07.
- The hero photo uses `priority` (eager, high fetch priority). The others load lazily.

## 7. The header, the tabs and the pages

The site is tabbed, following the approved prototype (`site-tabs.html`): one real page per tab, so links, Back and bookmarks work with no router.
Logic lives in:

- `src/lib/site-tabs.ts`: the tab list, which tab a path belongs to, the sign-in and sign-out links, the role-gating helper.
- `src/lib/account-control.ts`: who is signed in, the menu's rules.

Both are tested in Vitest.

### 7.1 Header (`layouts/BaseLayout.astro`)

Sticky, with the same two rows at every width.
`BaseLayout` sets `--header-h` to the header's height (a `ResizeObserver`) and `global.css` uses it for `scroll-padding-top`, so anchors and focused content are never hidden under it (WCAG 2.4.11).

| Row | Part | File |
|---|---|---|
| 1 | Emblem and "SV Nasha" (link to `/`) | `BaseLayout.astro`, `brand/Emblem.astro` |
| 1 | Theme switch | `ThemeToggle.astro` (§4) |
| 1 | Account control: **Sign in**, or the person's name and a menu | `header/AccountControl.tsx`, a React island (`client:load`) |
| 2 | The tab bar | `header/SiteTabs.astro` |

**Phones (under 480 px):**

- A smaller emblem, 28 px theme buttons, and the account button shows the initial.
- The name stays in the button's accessible name and at the top of the menu.
- Under 360 px "SV Nasha" is visually hidden too.

### 7.2 Tabs (`header/SiteTabs.astro`)

| Tab | Path | Shown to | Page |
|---|---|---|---|
| Home | `/` | everyone | `pages/index.astro` |
| Journal | `/journal/` | everyone | `pages/journal/index.astro` |
| Where we are | `/where-we-are/` | everyone | `pages/where-we-are/index.astro` |
| Stats | `/stats/` | everyone | `pages/stats/index.astro` |
| The boat | `/the-boat/` | everyone | `pages/the-boat/index.astro` |
| Captain's Locker | `/locker/` and `/locker/guide/?id=` | everyone (the API decides what a reader may see) | `pages/locker/index.astro`, `pages/locker/guide/index.astro` |
| Our story | `/our-story/` | everyone | `pages/our-story/index.astro` |
| Logbook (lock icon) | `/logbook/` | Crew, Lookout, Editor, Owner | the logbook pages under `pages/logbook/` |
| Admin (lock icon) | `/admin/` | Owner | `pages/admin/index.astro` (the settings page, [settings guide](../settings/settings.md); `/admin/settings/` redirects here) |

- **Real links**, and the current one has `aria-current="page"`.
  - `BaseLayout` works out the current tab from the page's path with `activeTabFor()` (`/logbook/project/` is under Logbook); a page can pass `tab="…"` to override it.
  - Pages outside the tabs (`/account/`, `/privacy/`, the 404) mark none.
- **Logbook and Admin are built `hidden`**, with a `data-show-for` attribute listing the roles, the same lists as their route rules (`LOGBOOK_ROLES`, `ADMIN_ROLES`; `swa-config.test.ts` checks they match).
  - The account island reveals them once it knows the roles.
  - On a Logbook or Admin page that tab is built visible, since only people with the role can open those pages.
  - **Hiding a tab is cosmetic**: the route rules gate the pages and NashaApi checks the area on every request.
  - Any element can use `data-show-for` the same way, as the "live position" box on Where we are does.
- Signed-in tabs sit after a thin divider, with a lock icon and "(signed in only)" for screen readers.
- **On a phone** the row scrolls sideways (the scrollbar is hidden) a tab is left cut off at the edge, and an arrow on a page-colour fade appears on whichever side has more tabs, only while the row overflows. Tapping the arrow scrolls the row by about 60% of its width, smoothly, or instantly under `prefers-reduced-motion` (which also removes the 150 ms fade of the arrows). A resize refreshes the arrows once per frame. The tab padding is adjusted so the cut-off tab is about half in view.
  - The current tab is scrolled into view on load.
  - Every tab is at least 48 px tall.
  - Not a bottom bar: there are six to eight tabs, more than a bottom bar holds.

### 7.3 Account control (`header/AccountControl.tsx`)

- The built page always contains the signed-out state, a **Sign in** link to `/.auth/login/entra?post_login_redirect_uri=<this page>`.
  - `signInHref()` (`src/lib/site-tabs.ts`, the one helper the header and the logbook share) accepts only a path on this site with at most a plain query, encoded into the one parameter (`/logbook/project/%3Fid%3D…`), refuses `//`, `\` and fragments, and falls back to `/`, so the link can never send someone elsewhere.
  - Once the page runs, the link uses the real path and query.
  - **Nothing personal is built into a page.**
- After load the island reads `/.auth/me` and, only if someone is signed in, `/api/me`.
  - The roles from `/api/me` (what the server checks) win; if it fails, the sign-in roles are used.
  - The name is the `name` claim, then the email, and never the object id ("Account" instead).
- **How the tabs are decided** (`checkAccount()` in `src/lib/account-control.ts`).
  Three steps, so Logbook and Admin don't flicker when someone changes tab:
  1. **At first paint**, a small inline script (`rolesBootScript` in `src/lib/roles-cache.ts`, placed in `BaseLayout.astro` right after the tab bar, so it runs before the browser draws it) reads the remembered roles and un-hides the matching `data-show-for` elements.
     - Not in `<head>`, because the tabs don't exist yet there; its hash is added to the CSP by hand ([site-plumbing §3](site-plumbing.md#3-static-web-apps-config-and-the-content-security-policy)).
  2. **When `/.auth/me` answers** (Static Web Apps serves it itself, so no cold Function), the tabs are drawn from its roles **and the account button is shown at once** (name, initial, the highest role from the principal), without waiting for `/api/me`.
     - If the remembered roles say someone was signed in, `/api/me` is requested at the same time as `/.auth/me`; otherwise only after it, and not at all for a signed-out visitor.
  3. **When `/api/me` answers**, its roles win (the server is the authority) and the tabs and the button's role label are corrected if they differ.
     - If it fails or times out, the `/.auth/me` roles stay.
     - A Guest is sent home only from this step, when the server answered signed in with no site role; never from the provisional roles of step 2.
  After steps 2 and 3 the remembered entry is rewritten; a signed-out answer removes it and hides the tabs.
  The tab bar redoes its arrows and cut-off on `TABS_CHANGED_EVENT` each time.
- **Timeout and the checking state.**
  - Each of the header's two calls gives up after **10 s** (`ACCOUNT_FETCH_TIMEOUT_MS` in `src/lib/account-control.ts`, the one place that states it): a hung `/api/me` falls back to the `/.auth/me` roles, a hung `/.auth/me` reads as signed out.
  - While checking, the built page's **Sign in** link is there (it works without JavaScript, and most visitors are signed out).
  - Except that when the boot script finds a fresh remembered entry it sets `data-account-hint` on `<html>` and `global.css` makes the checking link `visibility: hidden`: same size, so no layout shift, and out of the tab order and the accessibility tree.
  - A returning signed-in visitor therefore never sees "Sign in" flash; if the check says signed out, the link is redrawn without the checking marker and shows.
- **Caching checked (2026-12-09):** HTML is `no-cache` (revalidated every visit) and `/api/*` is `no-store` ([site-plumbing, Caching](site-plumbing.md)), so a signed-in return never needs a hard refresh.
- **The remembered entry** is `sessionStorage["nasha.roles"] = {"roles": [...], "at": <epoch ms>, "who": {"name", "initial"}}`.
  - It holds role names, a time and, for these two fields only, the display name and initial the header shows; never an email or id.
  - `who` is optional and ignored when the name is empty or over `WHO_NAME_MAX` characters or the initial is empty or over `WHO_INITIAL_MAX` (both in `src/lib/roles-cache.ts`, which states them).
  - The boot script fills the **placeholder chip** and sets `data-account-who` on `<html>`:
    - The chip is `PlaceholderChip` in `AccountControl.tsx`, `data-account-placeholder`, `aria-hidden`, same classes as the real button, so the same size; under 480 px the name is `sr-only` as in the real button.
    - `global.css` then shows the chip and hides the checking Sign in link, so the slot is the right size from first paint and the theme toggle never moves when the real button replaces the chip.
    - The chip's spans use an empty `dangerouslySetInnerHTML` so React's hydration leaves the script's text alone.
    - `e2e/header-who-chip.spec.ts` samples every frame across the swap.
  - It lives for **30 minutes** (`ROLES_CACHE_TTL_MS` in `src/lib/roles-cache.ts`, the one place that states it) and for the browser tab's session.
  - It is ignored:
    - if it is not valid JSON
    - if `roles` is not an array of the known site roles (`crew`, `lookout`, `editor`, `owner`, and `guest`)
    - if the time is missing, older than the lifetime or more than a minute ahead of the clock
    - or if storage is unavailable (private mode)
  - A first-ever visit and a signed-out visitor behave exactly as before.
  - **Sign out** (the menu's link and the one on `/account/`) removes it before navigating.
  - **It decides only which tabs are drawn**: the route rules gate the pages and NashaApi checks the area and role on every request, so a forged entry can at most show a tab whose page then asks for sign-in.
- **A Guest** (signed in, no role) is labelled "Guest" in the menu and sees no Logbook or Admin tab; the cache holds `guest` like any known role.
  - **Signed in**, it's a **disclosure button** (`aria-expanded`, `aria-controls`), not an ARIA menu, because its items are ordinary links.
  - The menu shows the name and the highest role ("Signed in · Owner"), then **Account** (`/account/`) and **Sign out** (`/.auth/logout?post_logout_redirect_uri=/`).
  - Opening it moves focus to Account; **Esc** closes it and returns focus to the button; it also closes when focus leaves it or on a click outside.

### 7.3a The account page for a Guest

**Where a Guest lands.**

- A Guest has the public's rights, so after signing in they go to the **home page `/`**, never an error page and not the account page.
- It is a client-side `location.replace('/')` made by the header island once `/api/me` has confirmed the person is a Guest (`guestLandingTarget()` in `src/lib/guest-landing.ts`, called from `checkAccount()`); `replace` keeps Back from looping.
- It happens only on **arrival from sign-in**, so a Guest who opens `/account/` from the menu stays there (sign-out, email row).

Arrival is either of two markers, both read once per page load:

- **the URL `?from=signin`**: the sign-up link (`UserRules.SignUpUrl`) and the account page's own Sign in link return to `/account/?from=signin` (`SIGN_IN_ARRIVAL_PATH`);
- **`sessionStorage["nasha.signin"]`** (the time, valid 15 minutes, `SIGN_IN_MARKER_TTL_MS`): the header's Sign in link still returns to the page it was clicked on, and sets this on click. It is removed as it is read, so only the first load after sign-in is affected.

There is no redirect when:

- the person has not arrived from sign-in
- the person has any real role (they keep the page they came back to)
- `/api/me` failed or said signed out (roles unconfirmed, so nobody is moved on a guess)
- the page is already `/` (no loop)

Other cases:

- A **deep link** to a private page (`/logbook/`) signed out goes 401 to sign-in and back.
- A signed-in person without the role gets the **403 response override, a 302 to `/`** (`responseOverrides` in `public/staticwebapp.config.json`), which opens no route: no rule names `guest`, and only `/account*` admits every signed-in person (`swa-config.test.ts`).
- Typing `/account/` directly and signing in lands on the account page without a marker, so a Guest stays on it and reads the message below.
- In the account menu a Guest sees one polite text line under "Signed in · Guest": "Guest: private areas need a role from Navin." (`GUEST_MENU_NOTE`, ordinary muted text token, so it holds in light and dark).

Tests: `guest-landing.test.ts`, `account-control.test.ts`, `swa-config.test.ts`, `e2e/guest-landing.spec.ts`.

`/account/` is open to every signed-in person (route `authenticated`). When the server's roles (`/api/me`, else `/.auth/me`'s) are only `guest`, its status line reads "Thanks for signing up. You don't have access yet; Navin will give you a role. You can sign out below." (`GUEST_MESSAGE` in `src/pages/account/_account.ts`) instead of an error.

The status line is an `aria-live` polite `role="status"` paragraph in the ordinary text colour. The details list still shows the person's roles as "Guest", and Sign out is shown. It uses the page's own tokens, so it is correct in light and dark.

Under "Signed in as" the page shows the person's own **Email**, for every role.

- It comes only from `/.auth/me` (`pickEmail()` in `_account.ts`; no API response carries an address): an `email` or `emails` claim, else `userDetails` if it looks like an address and does not end in `.onmicrosoft.com` (a GUID sign-in name must never be shown).
- With no address, the row stays hidden.
- It is plain text (not a mailto link) and wraps at 375 px.

#### 7.3b The Pushover alarms section

For Crew, Lookout, Editor and Owner only, `/account/` shows a "Pushover alarms" section (`src/components/alerts/PushoverSection.tsx`): the state ("Not subscribed" or "Subscribed since <date>"), a Subscribe or Unsubscribe button and plain wording about signing in at Pushover, every phone on their account and leaving any time. A Guest or a signed-out visitor sees nothing of it. The page Pushover sends people back to is `/alerts/subscribed/` (no tab, signed-in only). The flow is in [alarm delivery](../notify/alarm-delivery.md).

### 7.4 The pages

Each tab page has one `<h1>`, its own title and description, and a canonical URL (checked by `dist-tests/`).
Tab pages other than Home start with `PageHeader.astro` (eyebrow, `<h1>`, lead).
Section components are in `src/components/landing/` unless noted.

| Page | Sections, top to bottom | Feature |
|---|---|---|
| Home | `Hero.astro` (the `<h1>`, the sail photo, the hull band; buttons to Our story and Where we are), `StatsBar.astro` with a link to Stats, `Explore.astro` (a card into Journal, Where we are, The boat, Our story) | [Landing page and Our Story](../../features.md#landing-page-and-our-story) |
| Journal | The index island `JournalIndex` (posts read from the API, newest first, a kind filter, lazy loading) with an honest empty state: **no sample post cards**. The post view and the editor are at `/journal/post/` and `/journal/edit/`; see [journal pages](journal-design.md) | [Blog and journal](../../features.md#blog-and-journal) |
| Where we are | The cruising region (`cruisingRegion`, the `PublicText` island) and general plans (the `GeneralPlans.tsx` island: the setting, fetched and cached in the browser, never built into the page; [public site values](public-site-values.md)), "How we share our position" (the wording of the location rules; the delay's value isn't repeated), the Map, Passage and Play cards (islands in the list below the table); see [where-we-are](where-we-are.md) | [Where we are](../../features.md#where-we-are) |
| Stats | `StatsBar.astro` (heading "Lifetime"), `SeasonTimelapse.tsx` (the season timelapse island, [timelapse](../tracking/timelapse.md)), `ReadingsCard.tsx` (the On board today tiles, [readings](../readings/readings.md)) | [Stats page](../../features.md#stats-page), [Season timelapse](../../features.md#season-timelapse) |
| The boat | `BoatIntro.astro` (the `<h1>`, facts, the photo), the specs table, a "Captain's Locker" card linking to `/locker/` ([locker](locker.md)) above the equipment list (`boatSpecs` and `equipment`, names and makes only, both written in `site.ts`) | [The Boat page](../../features.md#the-boat-page) |
| Our story | `NameStory.astro` (NA + SHA), `Meanings.astro`, `Crew.astro`, and "Sailing with us" (a button to the Locker guide `sailing-with-us`) | [Landing page and Our Story](../../features.md#landing-page-and-our-story) |
| Admin | Owner only by its route rule. A placeholder naming what will load from the API (people and roles in the Entra admin center, alarm recipients, boat devices, public location and privacy zones, the AIS reminder). **No settings or recipients are built into it** | [Owner settings](../../features.md#owner-settings) |

The Where we are cards are one component, `WhereView`, in two islands over the same grid:

- the public island (`audience="public"`, data from `GET /api/public/passages`)
- the crew island (`audience="crew"`, built hidden, data fetched after sign-in)

Both draw the same Map, Passages and Play cards, so the page differs only by the data it is given and the role signed in. The Passages list holds Legs and Stays in time order.

A Stay row is picked like a Leg (`aria-current`, a second click puts it away, the map highlights and zooms to it); it shows its kind (At anchor, On a mooring, In a marina), its dates, its position and, for crew only, its nights.

The Owner alone gets the eye (the same as on a Leg) and, to its left and the same size, a kind button that opens a three-item menu (icon and words, the shared `components/ui/PopupMenu.tsx` that the logbook's Attach button also uses) and saves at once; the three kind icons are one module, `components/map/stay-kind-icons.tsx`.

On a phone the Passages list is replaced by an accordion row (`components/ui/AccordionPicker.tsx`, generic: items with `id`, `label`, optional `meta`, `icon` and spoken `kind`, plus `selectedId`, `onSelect`, `label`, `listLabel`, `placeholder`, `emptyText` and a `footer` slot; it opens inline into a list capped at 58 % of the viewport and is usable by other pages, the Stats page's Year row uses it too, and `allowDeselect` lets a second choice of the chosen item put it away (Where we are only); details in [Where we are](where-we-are.md#on-a-phone-below-lg-1023-px-and-under)).

The stats bar's eight counters (miles, passages, days sailed, the four kinds of night, countries) read the lifetime answer as it comes.

The footer (`SiteFooter.astro`: social links and email sign-up, both coming soon, and the API status badge) is on every page.

The API status badge:

- **What it is.** `HealthBadge.tsx`, and `lib/health-status.ts`, which owns the timeout, attempts and retry delay.
- **When it says offline.** Only after every attempt fails: a cold start of the Functions app can outlast a single short wait while the logbook's own calls queue, and a one-shot check wrongly showed "API: offline" on the live logbook (2026-12-09).
- **Keep-alive.** The badge also keeps the Functions HTTP instance loaded through `lib/health-keepalive.ts`:
  - It checks **`FIRST_CHECK_DELAY_MS` (3 s)** after load and once the page's own /api calls have settled (see background calls under API calls).
  - Then it checks every **45 s** (`KEEPALIVE_INTERVAL_MS`) while the tab is visible, pausing when hidden and checking at once on return if the last check is older than that.
  - It stops after **15 minutes** (`KEEPALIVE_IDLE_STOP_MS`) with no pointer, key, scroll or touch, and resumes on the next one.
  - Checks never overlap, only a change of status touches the live region, and visitors with data-saver or `prefers-reduced-data` get the load check only.
- **Tests:** `health-keepalive.test.ts` (fake timers) and `e2e/health-keepalive.spec.ts`.

- **Words and photos live in one file**, `src/content/site.ts`: bios, photo descriptions and captions, categories, social links, specs, equipment and general plans.
  - Lines marked `PLACEHOLDER` are for Navin to rewrite.
  - A social link appears as a link once its `url` is set.
- **Location:** pages name only the region: the Owner's `cruisingRegion` text and the computed region (state for the US, else country), never a place the Owner has not typed.
  - `dist-tests/site-shell.test.ts` fails if a page's text holds a coordinate-like number. `dist-tests/no-track-data.test.ts` fails if a page says the public sees a region only or never a point, because the public map draws real positions of past passages (the privacy card and page say so).
- **Motion:** one short entrance for the hero text, disabled under `prefers-reduced-motion`. Smooth scrolling is disabled the same way.
- **Keyboard:**
  - A "Skip to content" link.
  - One focus outline for everything (3 px, the `accent` token: teal ink in light, teal in dark, and teal in the always-navy footer, so it stays above 3:1).
  - Landmarks: `header`, `nav` ("Site"), `main`, `footer`.
- **Checked** on 2026-12-09: the 13 `remembered tabs` specs in `e2e/header.spec.ts` and the rest of the suite (102 specs) passed in Edge against NashaWeb with `E2E_BASE_URL`.
- **Checked** on 2026-12-08: the 48 e2e specs (tabs, each sign-in state, the menu and keyboard, the phone tab bar, axe in light and dark on every page) passed in Edge against NashaWeb with `E2E_BASE_URL`, and the header was looked at signed in through NashaWeb's development sign-in.

## 8. Logbook pages

Prototype D (approved as is; the prototype files were deleted once built) built into the site, with one change: notes can be edited and deleted.
Code is in `Webs/NashaSite/src/components/logbook/` (subfolders `project/`, `notes/`, `attach/`, `data/`, each with its tests); the pages are `src/pages/logbook/index.astro` and `src/pages/logbook/project/index.astro`.
Nothing imports from `docs/site-design/prototypes/`.

### Logbook routes

**Routes**

| Route | Island | What it shows |
|---|---|---|
| `/logbook/` | `LogbookHome.tsx` | Seven count tiles, the **Tasks for** switch, **All projects** (one sortable list), a side pane with the **Money card** above **Recently updated**, and, above them, the **Projects** and **Maintenance** buttons beside the **Tasks for** switch (Maintenance shows the same page for jobs, see "The Maintenance view" below) (details in the list below the table) |
| `/logbook/project/?id=<id>` | `ProjectPage.tsx` | One project: status and priority, the **Blocked because** box, the four dates (created, started, finished, due) with overdue flags, tasks, Money for Editor and Owner, and the notes log |

**The Maintenance view** ([maintenance](../logbook/maintenance.md#7-the-site)) is the same page with a kind: `LogbookHome` reads `?kind=maintenance` (and `series=<id>`) and mounts one `ScopedHome` per kind, so nothing of one kind is drawn for the other. Jobs are not kept in the remembered list snapshot.

- **Wording** is one helper, `data/kind.ts` (`wordsFor`, `statusLabel`): Cancelled reads "Skipped", "All projects" reads "All jobs", the button reads "Add a job". The stored names do not change.
- **Calls** carry the kind (`kindQuery()` in `data/logbook-api.ts`: `kind=Maintenance`, and `series` for one series, sent only for jobs, so project requests are unchanged); the generated query types are swapped in once the server stream's regeneration lands.
- **Rows** show the due date with an Overdue or Due soon chip (the server's `maintenance.overdue` and `dueSoon`) and "Due at 4370.5, 70.5 to go" for a meter job; there is no budget column and no Next task column. The Overdue card counts the overdue jobs.
- **The job form** is `ProjectFormDialog` with the repeat rule (`repeatDays`, `remindDays`) and, when the Owner has listed meters, the meter, `repeatUsage`, `remindUsage` and `dueReading` in place of the budget. Completing a job is the same edit: Status Complete, Date done (today by default) and, for a meter job, the reading box (`doneReading`).
- **A job's page** shows the repeat rule, the meter and its current reading, the chip, and "Earlier jobs in this series" (the list with `series`, view All).

The `/logbook/` page shows:

- Seven count tiles (Active, Planned, Blocked, High priority, Overdue tasks, Completed, Cancelled), each a toggle that filters the list.
- The **Tasks for** switch (Everyone plus the settings' assignees).
- **All projects**, one sortable list (open projects by default; no Show select), loading more as you scroll or on **Load more**.
- **Search box:** in the **All projects** card header, centred between the title and **New project** (its own full-width row on a phone). It is a labelled `role="search"` form in `LogbookSearch.tsx`, with the state in `use-logbook-search.ts` and the wording in `data/search.ts`.
  - **When it runs:** on Enter or the Search button, not as the person types, so a slow typist does not meet the 20-a-minute limit ([architecture §8, Search](../logbook/logbook.md#7-search)). An empty box sends nothing; Escape or **Clear search** returns to the normal list and keeps the focus in the box.
  - **Scope:** the search runs within the selected tile: with **Active** selected it covers only the Active projects, and with no tile it covers all projects.
    - The server's answer (all matches, ceiling 500) is narrowed in the browser to the ids of the tile's own view, read through the same `projects?view=` list the tile uses (`viewMemberIds`, `narrow` in `data/search.ts`), so no server change was needed.
    - The ids are read once per tile per search; choosing or deselecting a tile re-applies the same words without searching again. The tiles stay visible and usable while a search shows, and **Clear search** keeps the selected tile.
  - **What it shows:** the matching projects in the same table, in the server's order (sorting is off), each with "Matched in the project, its tasks and its notes" from `matchedIn`; one live line for the scope and count ("3 of the Active projects match “x”", "… of all projects …"), "No Active projects match", the cut-off (the server's `truncated`, with the scope: only the first 500 matches were looked at) or the failure.
    - The Sort control is not drawn while a search shows.
  - **429** says "Too many searches. Wait a minute, then search again."; 403 says the role cannot search. The box is drawn whenever the logbook is (Crew, Lookout, Editor and Owner may all search, so it needs no role check of its own); the server checks the role on every search.
- A side pane whose first panel is the **Money card** (Editor and Owner only) directly above **Recently updated**. One `MoneyCard` (`components/money/`) serves Projects, Maintenance and Inventory; see "The Money card" below.
- A **Projects** and a **Maintenance** button on the heading row, on the left of the **Tasks for** switch; Maintenance shows "Maintenance: coming soon." until the maintenance log is built.

Astro builds static pages, so there is one project page for every project: the id is in the query string and the island fetches it.

The pages don't use §7's `PageHeader.astro`:

- The project page's `<h1>` is the project's title, which only arrives from the API.
- The list page's heading shares its row with the Tasks for switch.

Layout and access:

- They keep D's 1320 px wrapper (`.lb-wrap`), wider than the tab pages, because the list has nine columns; the padding matches the shell's.
- The sticky side panes sit below the shell's sticky header (`--header-h`).
- Both pages are built with **no logbook data**, only a heading and a loading message; everything comes from `/api` after sign-in (CLAUDE.md).
- `/logbook*` is gated by the Static Web Apps route rule (Crew, Lookout, Editor, Owner) and `Seo.astro` marks every signed-in page `noindex`, without a canonical.

**Data** (`logbook-api.ts`, over `src/api/client.ts` and the generated `schema.d.ts`):
- Every call returns an `ApiResult`: the data, or a failure with its kind and the parsed problem details.
  - The kinds are `unauthorized` 401, `forbidden` 403, `notFound` 404, `conflict` 412, `validation` 400, and `failed` for anything else and for network errors.
  - Nothing is swallowed.
- **The landing page** makes three calls, `overview(view)`:
  1. The settings.
  2. The first page of **one view** of the project list (the view the URL's `tile` names, with each project's task summaries and note, photo and document counts).
  3. The dashboard.

  The **tiles come from the dashboard**, whose counts are for the whole vessel however few projects are loaded, so they never come from the loaded list.
  - Choosing a tile fetches only that view's first page (`loadPane()`).
  - `loadPane()` with a cursor loads the next page, and `loadUpTo()` repeats it until the pane holds a given number, for coming back to the list.
  - `mergePane()` (`logbook-api.ts`) appends a page without repeating a project and takes the newest total and cursor.
  - The Inventory table does the same with its own `fetchRows()` and `mergeSpares()`, and shares the end-of-list control (`MoreControl.tsx`: "n of total shown", Load more, the scroll marker).
- **Background calls wait for the page's own calls.**
  - `src/api/in-flight.ts` counts the page's `/api` calls (`apiInFlight`: the generated client's calls through `resilient-fetch.ts`, and the header's two calls), so background work never joins a burst.
  - The footer health check waits `FIRST_CHECK_DELAY_MS` (3 s) after load, then for `apiInFlight` to be idle (at most `IDLE_WAIT_MAX_MS`, 20 s, then it goes anyway so the keep-alive is never starved); the same wait precedes every 45 s check. Its 3 attempts of 15 s are unchanged (`lib/health-status.ts`).
  - The public site values refresh (`lib/public-site/start-refresh.ts`, every page) waits the same way: for the page load, then for `apiInFlight` to be idle, then one more look after a short settle ([public site values](public-site-values.md)).
  - Tests: `in-flight.test.ts`, `health-keepalive-delay.test.ts`.
- **API read timeouts (this paragraph owns the numbers).**
  - `src/api/resilient-fetch.ts` is the `fetch` of the generated client.
  - Every **GET** gets a per-attempt timeout of **20 s** (`READ_TIMEOUT_MS`, `AbortSignal.timeout` combined with the caller's signal and the page's request scope) and **one** automatic retry after a timeout, a network error, or a 502, 503 or 504; other statuses (including 500) are never retried.
  - POST, PUT, PATCH and DELETE pass through untouched, never timed out or retried (uploads have their own resume).
  - While any read is slower than **4 s** (`SLOW_NOTICE_MS`) `SlowNotice` shows "Still waiting for the server…" in a `role="status"` region that is always in the page, so it is announced once when the words appear; it has no animation (nothing for reduced motion to change) and uses the muted ink colour of both themes.
  - A read that fails for good (a second timeout, or an error) shows the failure note with a **Try again** button that runs the load again (`FailureView.actionLabel`).
  - Leaving the page (`useEffect` cleanup, `LogbookApi.abortReads()`) cancels the page's reads; a cancelled read is marked `aborted` and never clears the remembered list.
  - Sign-in and the roles check (`/.auth/me`, `/api/me`) use their own plain fetches and are unchanged.
  - Tests: `unit/api/resilient-fetch.test.ts` and `e2e/logbook-timeouts.spec.ts`.
- Only the latest answer is applied (`createRequestSequence()` in `model.ts`): a slow earlier load, reload or older-notes list that arrives after a newer one is dropped.
  While a reload is on its way the edit buttons are disabled.
- Every change sends the record's `etag` as `If-Match` (architecture §8).
  After a successful save the page reloads the project from the API rather than patching its copy.

**Who sees what.**
### The Money card

- **One component** (`Webs/NashaSite/src/components/money/MoneyCard.tsx`) on all three tabs; the tab passes its area (`Projects`, `Maintenance`, `Inventory`). Design: [money-card](logbook/money-card.md).
- **Controls:** **Period** (Last 12 months, the default; This year; each calendar year with spending, from the answer's `years`; All time) and **Group by** (Total, Year, Month, Category; Series on Maintenance; Kind on Inventory). Both are native selects, so they work from the keyboard and with a screen reader. Changing either asks the server again.
- **Shows:** the total (`spent`, with the item count) and, for a group other than Total, one row per line: label, amount, count and a thin bar scaled to the largest row. The server adds up; the card only draws.
- **States:** "Loading…", "Nothing spent in this period.", and a failure note with Reload (`FailureNote`).
- **Money readers only:** `settings.canSeeMoney` false draws nothing and makes no request.
- **USD only:** amounts are dollars; no currency code and no per-currency blocks (`formatMoney` has no currency parameter).

The islands draw edit controls only when the settings say `canEdit`, and money only when they say `canSeeMoney` (and the API sent it).

Crew get:

- no New project, Edit, Delete, Add task or Add note controls
- no Money panel, no money column or Budget sort, no money box
- no receipts or invoices: attachments marked `isMoney` are dropped on the page too (`visibleNote()`), even if a response carried them

A `?sort=budget` link falls back to Next task for them.

**People.**
Names are never in the code.

- The Tasks for switch, the task form's Assigned to list and the names on tasks all come from the settings' `assignees` (`{ key, name }`, from Entra app role assignments through the API), read in one place, `assigneesOf()` in `model.ts`.
- Keys are opaque.
- The switch takes any number of people; with more than three it wraps onto further rows on a phone.
- A task assigned to a key that is no longer in the list shows the name the API sent with it (`assignedToName`), else "Unknown member".

**Disabled people:**

- A person whose account is disabled is shown like anyone else: `Who` shows the name alone, with no label and no flag in the API response.
- The project and task forms keep a current assignee who is not in the picker (a disabled person) as a choosable option under their own name so saving other changes keeps them; they are not in the picker's own list, and the server refuses a change to one.

**Projects have an assignee too:**

- The project form's **Assigned to** list (same people, "Nobody yet", and a member missing from the picker kept only while unchanged).
- The name under the project's category in the list (not a new column), and on the project page under the title, all through `Who`.
- A **new** project or task starts on `settings.currentAssignee` (nobody when null); editing shows the stored value and never assigns.
- The **Tasks for** filter keeps a project assigned to the person or with a task for them, still over the loaded rows (the server has no person filter), and the note says "Projects assigned to, or with tasks for, Sam".

**Task checkbox:**

- For Editor and Owner the mark is a `role="checkbox"` button named "Mark task done: <name>" ("Mark task not done" when Done).
- A click saves Done or ToDo through the task PUT with that task's If-Match and its loaded fields, shows the tick at once, is `aria-disabled` while saving so double clicks can't race, and announces "Task marked done" or "Task reopened" politely.
- It puts the tick back on a 403, 400 or network error, and reloads the project after a 412 with the usual message.
- Crew keep the plain picture.
- Finishing the last task never changes the project's status.

A `?who=` key that isn't in the list falls back to Everyone.
The server enforces both anyway; hiding them is not the access control.

**Refusals** (`forms.ts`, `describeFailure`, which words a read, a page or list loading, differently from a write, a save or delete; `session.ts` acts on them):
- **401 on a read:** the page asks `/.auth/me`.
  - If the person is signed out, it sends them to sign in once, back to this page (`signInHref()` in `src/lib/site-tabs.ts`, the one helper, which keeps a plain query such as `?id=…`).
  - A `sessionStorage` timestamp stops a second automatic trip within `SIGN_IN_REDIRECT_WINDOW_MS` (`session.ts`), so an API that keeps refusing a fresh sign-in can't loop.
  - Then, and whenever `/.auth/me` still shows them signed in, the page shows the message with a **Sign in** link.
- **401 on a write:** never navigates away.
  - What was typed is kept in `sessionStorage` and comes back when the form is next opened.
  - The message says it wasn't saved and offers **Sign in**.
- **403:** a read says the account can't see the logbook; a write says it can't make changes. No retry. The logbook API itself now answers a signed-in caller without the role with 404, not 403 (the pages hide the controls such a caller cannot use, so the 404 wording is not reached in normal use); the 403 wording stays for other routes.
- **412:** "Someone else changed this while you were working on it…" with a **Reload** button, which fetches the current version and closes the form.
- **404:** a write offers **Reload**; a read says the record isn't there, with a link back to the list.
- **400:** the problem's `detail` above the buttons, and each message from its `errors` map next to its field (HttpValidationProblemDetails). A `detail` with no `errors` goes by the field it names first.
- **Anything else:** a read offers **Reload**; a write says nothing was saved.

The forms check the same rules before sending (title, the Blocked reason, date order, lengths, amounts); the limits are owned by [architecture §8](../logbook/logbook.md) and copied into `LIMITS` in `forms.ts`.

**The one list.**
Prototype D's list, as approved: count tiles above it, **Sort** in its header (the Show select was removed: the tiles cover it), and the page's **Tasks for** switch.

- A tile (`aria-pressed`) filters the list to its set and a second click clears it.
- The note above the list says what is applied ("Showing 87 · Completed") and offers **Clear panel filter** and **Show everyone**.
- Choosing a person clears a tile, as in D.
- `TILES`, `viewOf()` and `viewLabel()` in `model.ts` map the tile (none is the open projects) to the server's `view`.
- The **Cancelled** tile (muted, not an alert) is a count from the dashboard's count-only `Cancelled` panel and picks `view=Cancelled`.
- The pane's heading never says how many are loaded, only the server's total ("10 of 87 shown").
- A tile's number and the list's total agree because both are the dashboard panel's count, except **Overdue tasks**, which counts tasks (its list is their projects, as its sub-line says).
- The page order, the views and the page sizes are owned by [architecture §8](../logbook/logbook.md).
- **Load more** is a visible button (reachable by keyboard, named "Load more projects in Completed" for screen readers) **and** an `IntersectionObserver` marker at the end of the list (`MoreControl`): scrolling it into view loads the next page, and the button does the same. The tables and this control sit in one labelled, keyboard-focusable scroll box (`ScrollBox.tsx`, `.lb-scroll` in `logbook.css`: at most 70% of the screen height and 40 rem, headings kept at the top from 760 px), shared by the logbook home list (Projects, Maintenance, the search results and Tasks for) and the Inventory table, so loading more rows never makes the page longer; the marker is watched inside the box. The journal, a project's notes and the admin People list are not in a box.
  - A load never repeats while one is on its way, and a stale answer is dropped (`createRequestSequence()`; a reload or a change of tile or Show bumps a generation, so a load in flight for the old list is ignored).
  - After the button, focus moves to the first new row; after a scroll load it doesn't move.
  - The live region says "10 more loaded in Completed. 20 of 87 shown." politely, or what the tile and person narrowed the list to.
  - A failed load keeps the rows, shows the problem with a retry (the button), and stops the scroll trigger until it is pressed.
  - Choosing another tile or Show shows "Loading projects…" in place of the rows (the tiles stay), and a failure shows the problem with a retry.
  - Nothing animates, so reduced motion needs no special case; the button and marker use the shared tokens in both themes.
- **Tasks for** can only narrow the projects already loaded.
  - The server has no person filter (it would need a task-to-project join), so with a person chosen:
    - the note says "Showing 3 of the 10 loaded · Projects with tasks for Sam · More may be on the next pages"
    - the tiles and the list's total stay whole-vessel
    - the scroll trigger is switched off (a short filtered list would otherwise keep loading page after page)
    - **Load more** still works
  - Recently updated narrows the loaded projects too.
- **Sorting** (column headers, or the Sort menu on a phone) reorders the loaded projects.
  - With no sort chosen the list keeps the server's order (the default is not "next task", because re-sorting pages as they arrive would shuffle rows already seen), and **Back to default order** returns to it.

**List state in the URL.**
`who` (an assignee key), `tile` (a count tile; none is the open projects), `sort` and `dir` are kept in the query string (`?who=<key>&tile=blocked&sort=due`), only where they differ from the default, so Back, reload and a shared link show the same list.

- Unknown values fall back to the default.
- The retired `show=` is read, never written:
  - `Planned`, `Blocked`, `Complete` and `Cancelled` open the same-named tile.
  - `InProgress` and `Testing` the Active tile.
  - `open`, `all` or anything else the default.
  - `tile=` wins over `show=` (`OLD_SHOW_TILES` in `model.ts`), so old links and a saved list-return still open.
- The first load asks the server for the view the URL names (`parseView()` reads it before the settings arrive).
- Opening a project saves the list's query, scroll position, the project id and **how many projects were loaded** in `sessionStorage` (`nasha-logbook-list`).
- The project page's **All projects** link goes back through history when the person came from the list, and otherwise to `/logbook/` with the saved query.
- The first request asks for that many at once (`limit` = the saved count, cut to the API's page cap, `restoreLimit()` in `logbook-cache.ts`; a larger count loads the rest with `loadUpTo()`).
- Then the page restores the scroll position and focuses that project's row; if a load fails it says so and shows what it has.
- See "Remembered data" below.

**Remembered data and coming back.**
Code: `logbook-cache.ts`, `session.ts`, `LogbookHome.tsx`, `ProjectPage.tsx`.
Values owned here: a **snapshot** lives `SNAPSHOT_TTL_MS` = 5 minutes, the **settings** copy `SETTINGS_TTL_MS` = 30 minutes, and a snapshot over `SNAPSHOT_MAX_CHARS` = 512 KB is not kept.
- **What is kept**, in this tab's `sessionStorage` only:
  - `nasha.logbook.snapshot` (`{ v: 2, key: view, at, scope, settings, dashboard, pane }`, written after every good load and when a project is opened, so it holds the list as far as it was loaded).
  - `nasha.logbook.settings` (`{ v, at, scope, settings }`).
  - Each is exactly the API's answer to this role, so money is already redacted.
  - `scope` is the sorted role set from the roles cache (`nasha.roles`); a different set, an old `v`, a malformed shape, a time in the future, or a copy that gives a non-editor `canEdit`/`canSeeMoney` is ignored and removed.
  - Signed-out visitors, errors and anything unconfirmed are never kept.
- **Landing page.**
  - The snapshot for the URL's view is drawn at once (no skeleton), then the real answer is fetched and replaces it in place: no change to scroll, focus or how many are loaded, and "List updated" is announced politely only if something differed.
  - If the person chose another view or loaded more meanwhile, only the counts and settings change.
  - A refused or failed refresh drops the snapshot and the settings and shows the usual failure and sign-in handling.
  - A snapshot that could edit or show money is drawn only after the header has checked the roles (`data-roles-checked`), so a role taken away never sees the wider copy; one for Crew is drawn immediately.
- **Settings** are shared by both pages: the landing page and project page skip the request when a fresh copy exists, but draw it only after the header's check agrees (`confirmSettings()`), and fetch them otherwise.
  New copies are written only after that check.
- **Changes.**
  - Every create, edit, delete and task tick (anything through `createLogbookApi`'s write calls) drops the snapshot when it settles, so Back after an edit asks for the list again and never shows the old row.
  - Sign-out (the menu's Sign out, `/account/`, or a signed-out answer from the header) clears both entries together with the roles (`clearRolesCache()`).
- **Back/forward cache.**
  - `/logbook*` is `private, no-cache`, so the browser can keep the pages; nothing in the site blocks that (no `unload` or `beforeunload`, WebSocket, IndexedDB or intervals; `bfcache.test.ts` checks).
  - A persisted `pageshow` on either page re-checks `/.auth/me`: signed out clears the remembered data, blanks the page and goes to sign in, back to the same place; otherwise the data is revalidated quietly.
  - A restored list whose snapshot was dropped by a change is blanked and reloaded at the same scroll position instead of shown stale.
  - An offline check is "unknown", never "signed out".

**Dates.**
The API stores UTC.
The pages show every date in the boat's time zone and decide "today" and "overdue" there.

- The zone is the settings' `boatTimeZone` (IANA), read by `boatTimeZoneOf()` in `model.ts`; when it is missing or not a real zone, `BOAT_TIME_ZONE_FALLBACK` in `time.ts` stands in (`America/New_York`, the boat being in Florida).
- A date the person didn't touch in a form goes back exactly as loaded. Everything is USD: no form or page shows or sends a currency.
- A date picked in a form is sent as noon that day in boat time, so a later move of a few time zones can't change its day.
- Overdue, due today and due within a week use the same rule and the same tag for tasks and projects.

**Notes log.**

- Newest first: the project detail's `latestNotes` (the count is owned by architecture §8), then **Show N older notes** loads the full list from the notes route.
- Each entry shows the author, the time in boat time, how long ago, and "Edited …" when `updatedAt` is later than `recordedAt`.
- Editor and Owner get **Add note**, and **Edit** (the text and the cost) and **Delete** (after a confirmation) on every entry.
- Editor and Owner also get an optional **Cost (USD)** field with the note text (checked like the budget: an amount, never negative, empty means none; `NotesLog.tsx`), and an entry with a cost shows it as a money tag; Crew are shown no field and no cost.
- The project form has **Budget** beside **Assigned to** (stacked on a phone), no actual cost, and a read-only "Spent so far" with a hint that it is the total of the notes' costs; the Money panel's "Spent so far" is the same computed `money.spent`. The Money panel shows **Remaining** (`budget - spent`) and its bar only for a project with a budget above 0, like the home tile; without one it shows "Budget: Not set" and "Spent so far" alone.
- Focus:
  - A new or edited note takes focus after the reload.
  - After a note or task is deleted, focus goes to the Notes or Tasks heading.
  - Cancelling Add note or Edit returns focus to the button that opened it.
- Dialog titles take their ids from `useId()`.

**One Attach control.**
The note form (new and edit) has one **Attach** button on the Cost row (`.lb-attach-row`, right-aligned) with a menu: **Take photo** (touch devices only), **Choose photos**, **PDF or document**, **Link**.

- Choose photos and PDF open the standard file picker (`accept="image/*"`, `.pdf`, several files at once).
  - Android uses its system photo picker for a `multiple` input, which has no camera, so **Take photo** is its own single-file input (`capture="environment"`, no `multiple`) whose photo takes the same path as a chosen one.
  - It is shown only where `(pointer: coarse)` matches, decided after mount (`attach/use-touch.ts`); a desktop would only open a file chooser.
- Everything chosen is **one list under the note field** (`AttachPanel.tsx`; state and rules in `attach.ts`); each row has a Remove button before saving, and the Attach button shows the count.
- The menu is a real menu (`aria-haspopup`, arrow keys, Esc returns focus to the button).
- Crew never see the control: it is drawn only when the settings say `canEdit`.

- **Photos** are decoded, shrunk and re-encoded in the browser by `photo.ts` before anything is sent.
  - Capture time and GPS are read first with `exifr` (the offset from `OffsetTimeOriginal` when present, otherwise the time is read as the browser's local time).
  - The photo is decoded with `createImageBitmap(file, { imageOrientation: 'from-image' })` so the rotation is applied.
  - It is then scaled to a long edge of the [Photo long edge setting](../../guides/settings-reference.md#nasha-media-photolongedgepx) and encoded as JPEG at quality 0.85, lowering the quality stepwise to 0.5 and then the long edge stepwise down the rungs 1792, 1536, 1280 and 1024 px (any rung at or above the setting is dropped, so the ladder strictly descends) until it is under the [Largest photo setting](../../guides/settings-reference.md#nasha-media-maxphotobytes) ([architecture §8](../architecture.md)).
  - The original bytes are **never** uploaded.
  - **EXIF:**
    - The re-encode drops it, then `photo-exif.ts` writes the original EXIF block (GPS, date and time, camera make and model) back into the JPEG with Orientation 1 and the new pixel size, dropping the thumbnail and MakerNote, so the stored note photo carries its location for every Logbook role.
    - This is controlled by the single switch `NOTE_PHOTO_METADATA` in `photo.ts` (currently `'keep'`; `'strip'` restores the old behaviour), passed only by `AttachPanel.tsx`.
    - `preparePhoto` strips by default, so any other upload path stays stripped by the browser, and a test fails if another file uses the switch.
    - A PNG or HEIC, a JPEG with no EXIF, or a failed write uploads stripped (with a calm note on the row for a failure, and a `photo.failed` `exif` report).
  - A file the browser can't decode (for example HEIC in Chrome) is refused with "This photo can't be read. Choose a JPEG."
  - The row shows a thumbnail, "Resized to N KB." followed by "Location data kept in the photo." or "Location data removed.", an optional caption (the picture's alt text; the file name when empty) and, for Editor and Owner, a **Receipt or invoice** tick (`isMoney`).
  - `photo.ts` owns the rungs and qualities (the steps above); the byte ceilings and the top rung are the `Nasha:Media` settings, served on the logbook settings response as `media` and read by `attach/limits.ts` (`mediaLimitsOf`).
    - Until that response arrives the form uses the settings' committed defaults (`DEFAULT_MEDIA_LIMITS`) rather than blocking attaching or guessing another number. The server enforces the two byte ceilings again on every upload and does not check the long edge.
- **PDFs** show the name and size and the same Money tick; a new **link** shows an address field (https only, checked by `links.ts`), with the title behind **Add a title**; one the note already has is a fixed row with Remove, as a stored file is.
  A YouTube link keeps its **Play video** behaviour below.
- **Saving** stores the note first (the API takes no attachment with it), then adds the files and links **one at a time** (`attach-run.ts`; each request rewrites the note's document, so they are never parallel), each with a progress bar.
  - Photos are one write.
  - PDFs over one block use `@azure/storage-blob` block upload with 4 MiB blocks (the size is the server's grant), a failed block is tried again, and **Try again** carries on from the blocks already staged; an expired link is renewed through the renew route; `complete` ends each file.
  - A failure stays on its row (Try again or Remove) and the note is already saved.
  - Editing a note can add files and links and mark stored ones for removal ("Will be removed when you save the note", with Undo); removals and adds run after the note's own save, and the save itself never sends or replaces attachments.
  - Every write drops the remembered list snapshot like other note edits.
  - The limit is 1000 attachments a note; the server's message is shown if it is hit.

**Links on a note.**

- Each saved link shows as an anchor (`target="_blank"`, `rel="noopener noreferrer nofollow"`, an external-link mark, "(opens in a new tab)" for screen readers) labelled with its title or host; an address that fails the check is shown as plain text, not an anchor.
- A YouTube link also has a **Play video** button (`aria-expanded`): **nothing is loaded from YouTube until it is pressed**, then an iframe loads `https://www.youtube-nocookie.com/embed/<id>` (the id from the server, checked again), sandboxed, and **Close video** removes it.
- The CSP's `frame-src` allows only that host (both halves, [site-plumbing §3](site-plumbing.md)).
- A link removed in the edit form is deleted by its id after the note's own save, as a file is.

**A note as shown.**
The text comes first; **plain https addresses in it are links** (`autolink.ts`, drawn as React nodes by `LinkedText.tsx`, so text is never HTML).

- http stays text, the link shows the host plus a trimmed path, trailing punctuation and quotes stay outside, a bracket stays when it has its opener, and a pasted YouTube address is a plain link with no Play row.
- Below the text, in this order: the **photo grid** (lazy thumbnails; each asks the API for a short-lived read link when it comes near the screen, `read-link.ts`), then **PDF rows** (icon, name, size, **Open PDF** in a new tab with `rel="noopener"`), then **links**.
- A tile opens a larger view in a dialog (caption, "Photo i of n", Previous and Next, Close, left and right arrow keys, Esc, focus kept inside and returned to the tile).
- A file still `Pending` shows "Still processing" with Open disabled.
- **One Edit control for a caption or a title** (Editor and Owner only, `settings.canEdit`; Navin, 2027-01-02): a PDF row and a link have an **Edit caption** / **Edit title** button, and a photo has it in the larger view beside the author (`AttachmentTextDialog.tsx`, `EditButton`). It opens a small dialog with one text field (300 characters for a caption, the link limit for a title), **Save** and **Cancel**; Esc closes it, the field is labelled and its refusal is read out (`role="alert"`), and the focus returns to the Edit control. Saving sends `PUT .../attachments/{id}` with `caption` or `title`; a PDF row shows its caption under the file name. The same component serves an inventory item's view dialog (`SpareFilesView`), which reloads the list after a save.
- Photos come first, then PDFs, then links; the first 12 attachments show (`SHOWN_FIRST` in `NoteAttachments.tsx`, the one place) and the rest sit behind **Show all N attachments** / **Show fewer**.
- **By role:** the API sends capture data and Money-tagged files only to Owner and Editors.
  - So only they see the capture date and "Photo location is saved." in the larger view and a **Money** badge on a receipt's thumbnail.
  - Crew see none of it and nothing says that anything is hidden (`visibleNote()` drops Money attachments on the page too).

**Look.**
The colours are the tokens in §2; `logbook.css` adds D's status and alert tokens, built from the same brand colours, for the light and dark themes.

- Status is always a word plus its own icon (ring, half-filled, pause, tick, slash), never colour alone; priority is a word, and High also gets a flag.
- Overdue is D's inverted navy tag (mist in dark) with a warning icon and "Overdue N days".
- Bars set their width through the DOM, never a `style` attribute (site-plumbing §3).
- The one animation, the lightbox fade, is off under reduced motion.
- Below 760 px the list rows become cards and a Sort menu replaces the column headers; below 1440 px the side pane moves under the list, Money still above Recently updated.
- The tile row is seven tiles in the order Active, Planned, Blocked, High priority, Overdue tasks, Completed, Cancelled:
  - A phone has 2 columns with the last tile across both.
  - From 640 px a 12-column grid with four tiles over three (spans of 3 and 4, so no row is short).
  - From 1100 px one row of seven.
- The Cancelled tile is drawn quiet (the `--lb-surface-2` fill and muted count; contrast is checked by axe in both themes).
- The Money panel is a `group` named "Money" with its own **Money** heading, a Period and a Group by control, a total and one row with a bar for each line ([money card](../logbook/money-card.md)). It is not drawn at all for Crew.

| Pair (logbook) | Light | Dark |
|---|---|---|
| Planned chip (ink on surface) | 12.75 | 13.78 |
| Active chip (white on ocean) | 6.15 | 6.15 |
| Blocked chip (white on indigo) | 9.69 | 9.69 |
| Complete chip (white on teal-ink; night on teal) | 6.22 | 7.17 |
| Cancelled chip (dusk on white; fog on night-raised) | 7.67 | 8.28 |
| Overdue tag and panel (white on navy; night on mist) | 12.75 | 15.87 |
| Muted text on the second surface (dusk on mist; fog on `#172b5c`) | 6.74 | 7.21 |
| Accent on the second surface (teal-ink on mist; teal on `#172b5c`) | 5.47 | 5.42 |
| Lightbox text (mist, fog on night) | 15.87, 9.53 | the same |

**Tests.**

Vitest:

- `time.test.ts`
- `model.test.ts`: tiles, the pane's views and counts, the assignee filter, sorting, URL state, money hidden for Crew.
- `forms.test.ts`
- `rules.test.ts`: people from the settings, the boat time zone, money attachments, latest-answer-only, the sign-in redirect rule, the list mapping, merging a loaded page into the pane.
- `links.test.ts`: the link address and YouTube id checks, the player address.
- `photo.test.ts`: the pipeline against real JPEGs: GPS and time read first, no `Exif` segment left, rotation applied, the size steps, a photo that can't be decoded.
- `autolink.test.tsx`
- `attach.test.ts`: the Attach list, the saving rules, one-at-a-time uploads.
- `media-upload.test.ts`: block upload, retry and resume, renewal.
- `logbook-api.test.ts`: the generated client over a fake `fetch`: routes, `If-Match`, and 400, 401, 403, 404, 412 and network failures; the one-request restore and its cap fallback; writes telling the page.
- `logbook-cache.test.ts`: snapshot and settings cache: expiry, role scope, malformed, size cap, sign-out, invalidation.
- `bfcache.test.ts`
- `views.test.tsx`: the rendered pages for Crew and Owner.

`fixtures.ts` holds the sample data, with made-up people and opaque keys, for tests and the e2e mock only.

End to end:

- `e2e/logbook-attachments.spec.ts` (against NashaWeb in Local mode with `E2E_BASE_URL`, [dev-setup](../../guides/dev-setup.md#photos-and-pdfs-locally)):
  - a photo, PDF and link in one note
  - the viewer and its keys
  - no EXIF in the stored file
  - Crew seeing no Money or capture data
  - an unreadable photo
  - the fold at 12
  - removing an attachment
  - nothing from YouTube before Play
  - axe and no sideways scroll at 375 px in both themes
- `e2e/logbook-links.spec.ts`: add through the Attach menu (one add call per link), show, remove by id, change a link's title and a PDF's or photo's caption with the Edit control (focus returns, a refusal stays in the dialog, Crew see no control, axe in both themes with the form open), the bad-address errors, no YouTube request and no iframe until Play is pressed, then the nocookie player, axe and no sideways scroll at 375 px in both themes.
- `e2e/logbook.spec.ts` drives both pages against a mocked `/api`, including:
  - the three 401 cases
  - tile filtering (a second click clears; the Cancelled tile, old `?show=` links, no Show select, and the seven-tile row fitting at phone, tablet and desktop widths)
  - load more (button, keyboard, scroll, failure and retry)
  - tile counts matching list totals with 87 completed projects
  - a slow answer for a tile you left
  - Back restoring the loaded list
  - the remembered list (drawn before a 2 s answer, "List updated", an edit shown on return, sign-out clearing it, Crew never getting an Owner's copy, a refused refresh, persisted `pageshow` for both pages)
  - axe in both themes, with `/.auth/me` and `/api/me` stubbed through `e2e/support.ts`

### The Inventory page: Tools

Code is in `Webs/NashaSite/src/components/inventory/` ([inventory design](../inventory/inventory.md#7-the-site)).

- **Switch:** a four-way **All / Spares / Tools / Equipment** radio group (`lb-seg`) beside the search; it sends `kind` and the four cards and the list follow the answer. A Tool's or Equipment's row carries a kind tag, shows "-" for Minimum and Fits and keeps the − / + pair. Clicking the item's name (a button; Enter or Space) opens the read-only view for every reader, with an **Edit** button inside for Editor and Owner only; focus returns to the name on close and there is no Edit button on the row. The view shows the kind, and the price and purchase date when the server sent them.
- The **Money card** (area Inventory; group Kind gives Tools and Equipment) is at the top of the right-hand column, above To buy (after the list on a phone), for Editor and Owner; Crew get neither the card nor a request for it.
- **Dialog:** a **Spare / Tool / Equipment** choice first. A Tool or Equipment hides Minimum and Critical spare; Money readers get **Paid (USD)** and **Purchase date** under More details (the purchase date is noon that day in boat time). A Crew or Lookout never sees the price fields.
- **Files area:** the logbook's Attach control and list (`logbook/attach/`) as bordered cards, two to a row and one on a phone, in the Add and Edit dialog; a new item saves first, then its files and links are added one at a time through the item's attachment routes (`inventory-api.ts`, `SpareFiles.tsx`). Deleting a stored file or link asks first and is sent at once. The view (`SpareDetailsDialog`) is one `lb-panel` card each for **Details** (small muted capital labels over the values, two columns, one on a phone), **Money** (the page's Money card look, with the lock; Money readers only), **Files** (with a count) and **Recent changes**, under the kind and category tags. It draws the files as a note's are (`NoteAttachments`): photos in the grid, PDFs and links one to a row (so a long name wraps at its hyphens), no receipts for Crew (the API leaves them out).
- **Shared code changed:** `attach-run.ts` gained `runAttachments` (the upload steps take an `AttachTarget`; `finishAttachments` builds the note's); `media-upload.ts` makes `noteEtag` optional and `completeUpload` answer `unknown`; `NoteAttachments.tsx` takes `Pick<Note, ...>` and a read-only `readLink` API.
