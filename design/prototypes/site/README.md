# SV Nasha: site navigation prototype (tabs, sign-in and sign-out)

> Approved (decision #41). Screenshots were removed on 2026-12-08; open `site-tabs.html` to review.

**Status:** IN REVIEW · last updated 2026-12-08

A mock-up of the whole site's navigation, for Navin to review before anything is built: tabbed browsing instead of today's single long landing page, plus sign-in and sign-out in the header. **It's a prototype only.** It makes no API calls, and every number, project and device in it is sample data.

- **File:** [`site-tabs.html`](site-tabs.html). Double-click to open; it needs no build step, server, CDN or network. Fonts (Bodoni Moda and Figtree, both OFL), the five photos and the interim brand are inlined.
- **Prototype bar** (striped navy, at the top): "View as" switches between **Signed out**, **Crew** (sample person "Alex") and **Owner** ("Navin"). URL options for reviewing: `?as=signedout|crew|owner` and `?theme=light|dark`, with the tab as the hash, for example `site-tabs.html?as=owner&theme=dark#logbook`.
- Links that go to real routes (`/.auth/…`, `/account/`, `/logbook/projects/`, `/privacy`) can't open from a file. Clicking one shows a notice naming the real URL. **Sign in** and **Sign out** also act out what would happen.

## 1. The tabs, and why

| # | Tab | Hash (real route) | Who sees it | What's in it | Requirements |
|---|---|---|---|---|---|
| 1 | **Home** | `#home` (`/`) | everyone | The hero (wordmark, sail-clipped sunset photo, hull band), the stats bar, and four "Explore" cards that lead into the other tabs | L1–L3, L9, L10 |
| 2 | **Journal** | `#journal` (`/journal/`) | everyone | The honest "first entries are on their way" state, the layout of post cards with an All, Blog posts or Journal filter (sample cards), and the category cards | B1–B3, B6, L11 |
| 3 | **Where we are** | `#where` (`/where/`) | everyone; crew get more | The region ("Florida"), general plans, a **regions-only** map placeholder with no point, pin or track, and the S2–S4 privacy wording. Signed in, a box marks where the exact live position would load from the API (S6) | S1–S6 |
| 4 | **Stats** | `#stats` (`/stats/`) | everyone | The lifetime stats, the season timelapse (the same made-up South Indian Ocean loop as `boat-data.ts`), and today's power and solar figures | S1, S8, S9, L8, L9 |
| 5 | **The boat** | `#boat` (`/boat/`) | everyone | The photo at anchor, the facts, a specs table, equipment (names and makes only) and a refit history placeholder | F6, L11 |
| 6 | **Our story** | `#story` (`/story/`) | everyone | NA + SHA, the meanings of "Nasha" in their scripts, Navin and Shannon, Irish and Saoirse, and a "Sailing with us" placeholder | L3, L4, L7, L12, CR1 |
| 7 | **Logbook** (lock) | `#logbook` (`/logbook/`) | Crew, Editor, Owner | A dashboard with sub-navigation: Projects, Tasks, Maintenance, Equipment, Ship's log, and **Documents (Editor and Owner only)**. Owner sees the **Budget** column and a "New project" button; Crew sees neither, plus a note that budgets are for editors and the owner | P1–P7, A5 |
| 8 | **Admin** (lock) | `#admin` (`/admin/`) | Owner | People and roles (a pointer to the Entra admin center, decision #35), alarm recipients (read-only), boat devices, the public location override and privacy zones, and the AIS reminder | A4, S4, S5, S11 |

Why this set and order:

- **Public tabs come first and follow a visitor's questions:** who is this (Home), what's new (Journal), where are they (Where we are), how far have they gone (Stats), what's the boat (The boat), who are they (Our story). Signed-in tabs come last, after a divider, each with a lock icon, so crew always know which pages are not public.
- **"Our story" rather than "Crew and the name".** It's shorter, so it fits in the phone tab bar, and it covers the name, the meanings, the crew, the cats, and later the "Sailing with us" pages (CR1).
- **The map and the stats are separate tabs** (saillogger keeps Live, Stats and Timelapse apart too). "Where we are" is about now, and has the privacy rules; "Stats" is about the whole voyage, and the timelapse sits with it. If the tab bar ever feels long, the timelapse can move to "Where we are", and Stats can be folded in there as well.
- **Logbook and Admin are hidden when signed out**, not shown locked. Visitors don't need to see areas they can't enter, and the **Sign in** button goes straight to the logbook. Opening `#logbook` or `#admin` directly shows a short explanation instead (see §3).
- **Inspiration:** saillogger.com/svharmonie was opened in the Playwright browser for its structure only: a persistent header with five tabs (Live, Journal, Logbook, Stats, Timelapse), each a real path. Its design, text and images were not used. At 390 px its last tab runs off the screen with no sign of more, which the edge fade here addresses.

## 2. Phone navigation: a horizontally scrolling tab bar

The same two-row header at every width: brand, theme switch and account on row 1; the tabs on row 2. On a phone, row 2 scrolls sideways.

- **Not a bottom navigation bar:** there are six to eight tabs depending on who's signed in, and a bottom bar holds five at most, so it would need a "More" menu that hides half the site. A bottom bar also competes with Safari's bottom toolbar and the home indicator, and it would be a second navigation pattern to build and test.
- **Making the scroll obvious:** an edge fade appears on whichever side has more tabs (only while the row really overflows), the active tab is scrolled into view on every change, and the scrollbar is hidden. Every tab is at least 48 px tall.
- **Phone header (under 480 px):** a smaller emblem, 28 px theme buttons, and the account button shows the initial instead of the name. The name is still in the button's accessible name ("Account menu, signed in as Navin") and at the top of the menu. Below 360 px, "SV Nasha" is hidden visually too.

## 3. Sign-in and sign-out (Static Web Apps)

These are the URLs the built site uses. The provider name `entra` and the route rules are the ones already in `Webs/NashaSite/public/staticwebapp.config.json`. Sign-in is the email one-time code (decision #34).

| State | Header | Tabs |
|---|---|---|
| **Signed out** | A **Sign in** button: `/.auth/login/entra?post_login_redirect_uri=/logbook/` | Home to Our story |
| **Crew** | The name and an initial, a **disclosure button**. Its menu has the name and role, **Account** (`/account/`) and **Sign out** (`/.auth/logout?post_logout_redirect_uri=/`) | adds Logbook |
| **Owner** | The same, with role "Owner" | adds Logbook and Admin |

- **The account menu** is a button with `aria-expanded` and `aria-controls`. Opening it moves focus to the first link. **Esc** closes it and returns focus to the button, and it also closes when focus leaves it or when you click outside. It's a disclosure with links, not an ARIA `menu`, because its items are ordinary navigation.
- **Who someone is** comes from `/.auth/me` (name, roles) on the real site, fetched after the page loads. The tabs and the header are filled in from it, so static pages stay the same for everyone.
- **Opening a private page signed out:** the `/logbook*` rule returns 401, and the existing `responseOverrides` turn that into a redirect to sign-in that comes back to the same page. The prototype shows a "The logbook is for crew" panel with a Sign in button in that place.
- **Opening Admin as Crew:** the `/admin*` rule returns 403, which the config rewrites to `/account/`. The prototype shows "Admin is for the owner".
- **Hiding a tab isn't the access control.** The route rules gate the pages, and NashaApi checks the area and role on every request (A5, decision #36).

## 4. Public and signed-in content

- **Public (everyone):** Home, Journal, Where we are (the region only), Stats, The boat, Our story.
- **Crew, Editor, Owner:** the Logbook tab, and the live position box on "Where we are" (S6).
- **Editor and Owner:** budget and cost fields (the Money area) and Documents. In the prototype these appear for Owner and are missing for Crew. An Editor state isn't in the switcher; Editor would look like Owner without the Admin tab.
- **Owner:** Admin.
- **Location (S2–S5):** the public map shades a region and never shows a point, a pin or a live track. There's no jitter. The page says that anchorages appear only after departure and a delay (the delay's value isn't repeated here), and that privacy zones never appear.
- **Private and crew content is never built into static pages:** on the real site, the Logbook, Admin and live-position content are loaded from the API after sign-in.

## 5. How this maps onto the Astro site

1. **`src/layouts/BaseLayout.astro`** gets the new header: brand, `ThemeToggle.astro`, an `AccountControl` island (a small React or inline script that reads `/.auth/me` and renders Sign in or the account menu), and a `SiteTabs.astro` nav. Each page passes its tab id, so the server-rendered link gets `aria-current="page"`. Logbook and Admin links are in the markup but hidden until `/.auth/me` returns a matching role, which is cosmetic only.
2. **One page per tab:** `src/pages/index.astro` (Home, trimmed to the hero, stats and Explore cards), `journal/`, `where/`, `stats/`, `boat/`, `story/`, `logbook/` (with sub-pages), `admin/`. The existing landing components are reused: `Hero`, `StatsBar`, `NameStory`, `Meanings`, `Crew`, `AboutTeaser` (becomes the top of `boat/`), `TimelapseTeaser`, `JournalTeaser`. Real links replace the prototype's hashes, so Back and bookmarks work without a router.
3. **Route rules** already exist for `/logbook*` (crew, editor, owner), `/admin*` (owner) and `/account*` (authenticated). Adding Documents needs `/documents/*` (editor, owner) and `/documents/crew/*` (crew, editor, owner), per architecture §4. A `dist-tests/` check should make sure every built page uses the shared header and that no page under the public tabs contains private data.
4. **Docs to update when it's built:** `docs/architecture/site-design.md` §7 (the landing page becomes Home plus the other tab pages, and the header row changes), and the table of contents if a navigation doc is added.

## 6. Checks done, and what's left

- **axe-core 4.14.1** (WCAG 2.0, 2.1 and 2.2 A/AA, plus best practices) ran in Edge through the Playwright MCP, with the page served from memory to its own browser tab. It covered **Home signed out** and **Logbook as Owner**, both **light theme**, at 390 px and 1280 px. **No violations.** axe left colour-contrast "needs review" items (17–24 per state) for text over gradients and the photo, which it can't measure. The tokens are the site's own, whose ratios are in [site-design §2](../../../docs/architecture/site-design.md#2-colour-tokens).
- **Checked by script:** the account menu opens with focus on Account, and Esc closes it with focus back on the button; a tab click sets the hash, `aria-current` and the title, and moves focus to the page's heading; Back returns to Home; signed out shows only the six public tabs; Sign in lands on `#logbook` as Crew. No horizontal page scroll at 390 px. No console errors.
- **Screenshots:** [`screenshots/home-phone-light.png`](screenshots/home-phone-light.png) (390 px) and [`screenshots/home-desktop-light.png`](screenshots/home-desktop-light.png) (1280 px), full page, signed out.
- **Not done yet (after Navin picks a direction):** axe in **dark** and on the other tabs and states (Crew, Journal, Where we are, The boat, Our story, Admin, and the gate panels); the remaining screenshots (Home in dark, Logbook as Owner at both widths, signed out with the Sign in button in view, the account menu open, the phone tab bar scrolled); a manual screen-reader pass; checking reduced motion in a browser (it's in the CSS: the hero rise, the track drawing, the menu pop and smooth scrolling run only without `prefers-reduced-motion`); and real devices.
- **Sample values to confirm:** the specs table (the length, beam and draft are the Lagoon 42's usual published figures, written from memory and not checked; the rest say "Sample"), the equipment, and every Logbook and Admin entry.
