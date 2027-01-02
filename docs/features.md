# SV Nasha: features

> Last updated: 2027-01-02 (a note's cost has an optional spent-on day; earlier: 2027-01-02 (the Money card replaces the per-currency card and the Tools spent figures; earlier: 2027-01-02 (the logbook home list and the Inventory table share one scroll box; earlier: settings that depend on the new site are set by hand, not exported or imported; earlier: people: accounts are disabled, never deleted; earlier: a caption or a link's title is changed from the site and by the assistant; every attachment, a link included, is added, read, retitled and removed the same way, and the assistant adds any of them with `create_attachment`). Earlier: 2027-01-02 (Inventory gets an Equipment kind; earlier: every list that can grow pages by the server and loads on scroll). Earlier: 2027-01-02 (`delete_attachment` removes links too). Earlier: 2027-01-02 (the assistant connector has `delete_attachment`). Earlier: 2027-01-01 (the assistant connector takes the Tool fields and item files; earlier: the logbook money card has a Completed section and a grand total; a Complete project with no completed date gets the save time; a note or task write moves its project up in recently updated; earlier: `isMoney` required on the upload tool; earlier: no tool limits: upload `isMoney` and `capture`, series `audience`, `list_settings` and `list_alert_people` as the API answers; the assistant connector acts as the signed-in person; the first draft's never-rules are replaced); earlier: 2027-01-01 (the connector gains two upload tools and `get_attachment_download`); earlier: 2026-12-31 (the AI assistant connector's write tools of exposure levels 1 to 3 are built; earlier: one future-time limit of 15 minutes, the untrusted-time rule is gone; earlier: a Stay follows the Leg privacy rules, with the rules off the newest and open Stay are public; the Owner can end the newest Leg by hand; earlier: a Stay's kind is guessed from its place; earlier: a boundary between the boat's Signal K server and the site; earlier: no item number in the text; earlier: 2026-12-30 (the domain and email story is svnasha.com first; the site's address is `www.svnasha.com`; statuses of built features corrected; the AI assistant connector moves to Platform; earlier: the connector read tools; 2026-12-29, the connector serves Public and gates each tool by role; 2026-12-25, Export and backups built, the settings verbs are `export settings` and `import settings`; 2026-12-21, the role order Public, Crew, Lookout, Editor, Owner, the Locker, the dropped Documents library, Share links and Ship's log; 2026-12-20, escalation rules and Reprocess). The one list of what we build and why.
> Replaces the requirements list and the decision log, which are history in git.
> Flow: **feature** (this document: what we build and why) -> **architecture document** (how it is built, under [`docs/architecture/`](architecture/)) -> **code and tests**, which cite the architecture document and section in the `Reference` block of their file header.
> Reopen nothing recorded in a Why line without Navin. A change goes in as a dated note on the feature, never as a silent edit; a reversed choice keeps the old reasoning under a "Was:" line.

SV Nasha (Sailing Vessel Nasha, www.svnasha.com) is a 2020 Lagoon 42 catamaran. Her hailing port is Seattle, WA, and she is currently in Florida. The site must not assume one cruising area: weather, tides, regulations and border crossings depend on wherever the boat is. The name is **Na**vin + **Sha**nnon.

The system is:

1. The boat's **public face**: a landing page, a blog and journal, and public stats.
2. A **private logbook**: projects, maintenance, logs, documents, photos and costs.
3. A **monitoring and control link** to the boat: live data, alarms to phones, and remote commands.

**Success criteria:** a complete, searchable, shareable history of everything done to and with Nasha; safety alarms that don't fail silently; low running costs and easy upkeep.

**Scope right now:** the server, plus what it requires of the website. The devices on the boat (the gateway, Signal K or Node-RED on the Victron Cerbo GX, the sensors) are out of scope: they will be built to meet the server contract (boat check-in, device authentication, remote commands) plus the boat's own direct alerts and safety limits.

**Order of work.** Planned features are picked one at a time by Navin; the numbered list in [open items](instructions/open-items.md) says what is next. Until the server raises alarms itself, the alarms on board the boat are the only alarm path.

**How to read an entry.** Status is Built, Partial or Planned, with the date it was last checked against the code. "Who sees it" names the roles ([roles and area access](#roles-and-area-access)): Public, Guest (signed in with no role; same as Public), Crew, Lookout, Editor, Owner.

Why holds the reasoning and the options that were rejected, with the date of the choice. Design links to the architecture document that says how it is built; Code names the main folders.

A tunable value (a constant, default, threshold or limit) is stated in the one document that owns it; here it is only named.

**Lists that can grow page by the server and load on scroll** (Navin, 2027-01-02). Any list that can hold many rows (notes, projects, maintenance jobs, inventory items, visits, audit entries, and every list a new feature adds) is paged by the server with an opaque cursor and an exact total, and the page loads the next part when the reader scrolls to the end. The logbook home list and the Inventory table scroll inside one shared box of limited height, so the page itself does not grow as parts load. A new feature's list does this from the start; a list answers whole only when its size is capped small by a rule, and the document says which rule. The pattern to copy is the logbook's ([logbook](architecture/logbook/logbook.md), cursors and panes).

Sources of the original list: Shannon's concept PDF ([`docs/site-design/concepts/50 Nasha Exterior Graphics.pdf`](site-design/concepts/50%20Nasha%20Exterior%20Graphics.pdf)) and discussion with Navin, collected 2026-12-06.

## Contents

- [Public site](#public-site): landing page and Our Story, the Boat page, brand and themes, tabs and header, stats page, season timelapse, public site values, blog and journal, search engines and privacy policy
- [Sign-in and roles](#sign-in-and-roles): sign-in and account, roles and area access, people administration
- [Logbook](#logbook): projects tasks and notes, dashboard and search, photos and PDF attachments, equipment register, spares and inventory, maintenance and renewals, crew onboarding
- [Location and passages](#location-and-passages): public passages and location privacy, GPS fix intake, passage log, Where we are, basemap and place names
- [Alarms](#alarms): alarm delivery, alarm rules and escalation
- [Boat devices](#boat-devices): boat and site: who does what, NMEA 2000 connection, device gateway, boat check-in, Signal K data and charts, readings, remote commands and boat state, cameras
- [Platform and ways of working](#platform-and-ways-of-working): audit log, export and backups, vessels and sale, owner settings, monitoring and diagnostics, time and dates, domain and email, accessibility and speed, hosting and cost, ways of working, AI assistant connector
- [Planned later](#planned-later): other later phases
- [Open questions](#open-questions)

---

## Public site

### Landing page and Our Story

- **Status:** Partial (2026-12-15). Built: the landing page, Our Story, the name's story, the meanings, photos, the Crew section, the stats bar. Not built: a background video; the "Sailing with us" button opens the Locker guide `sailing-with-us`, which Navin still has to write.
- **Who sees it:** Public.
- **What:**
  - A **beautiful** landing page, the boat's public face. The name is shown as "SV Nasha" (**SV** stands for **Sailing Vessel**), and the site's address is `www.svnasha.com`. It tells the name's story: **Na**vin + **Sha**nnon.
  - It shows what "Nasha" means in several languages, in this order and in their native scripts, each as a **full sentence** about the word (no outer quotation marks):
    - (1) Russian, Ukrainian, Bulgarian (наша) and Serbian, Croatian, Slovak (naša): the feminine possessive "our / ours".
    - (2) Hindi and Sanskrit (नशा), shown once and labelled "Hindi and Sanskrit": a deep, intoxicating passion; spell it नशा, never नाश, which means "destruction"; there is no Urdu word and no Nastaliq font.
    - (3) Persian (نشئه): "judge", "intoxication" or "ecstasy".
    - (4) Arabic (نشأ): "alive", "full of life", the root n-sh-ʼ.
    - **Confirm the Arabic with a native speaker before launch.**
  - Fonts and right-to-left text for those meanings: Devanagari, Cyrillic and Arabic script (Arabic, Persian), with proper right-to-left layout. Load only the characters needed so the fonts stay small.
  - Starts with the photos from the concept PDF: the bow sailing photo (p2), the couple's selfie, the two cats, and the sunset from the bow (p8). Replace them with full-resolution originals when available. Editors can add more photos later through the website, without code changes.
  - A **Crew section** featuring Navin, Shannon and the two ship's cats: **Irish**, the black cat, and **Saoirse**, the medium-haired cat (pronounced "SEER-sha", Irish for "freedom"). Both are female. Photos of both are in the concept PDF (p8).
  - The **stats bar** on the landing page: counters such as miles sailed, passages, nights at anchor, countries visited, calculated from the logged data (see [stats page](#stats-page)), never typed in by hand, and following the privacy rules. The landing page has no timelapse; the season card lives on the stats page.
  - The top of the page can be a **photo or a short background video**. The video must be compressed and have a still image to show while it loads; phones on slow connections get the still image instead.
  - Sections, with Blue Buddha Adventures as a reference: a grid of recent posts and journal entries, an "About us" teaser with short bios, category cards, and a footer with social links (Facebook, Instagram, YouTube) and email sign-up.
- **Why:** The site is the boat's public face. The four meaning cards follow Navin's choice (2026-12-08): a sentence per language instead of a one-word gloss, Hindi and Sanskrit on one card, order Slavic, Hindi and Sanskrit, Persian, Arabic. Rejected: keeping the one-word glosses, keeping Urdu on the Hindi card, putting Hindi last.
- **Design:** [site-design, the pages](architecture/site/site-design.md#74-the-pages), [site-design, photos](architecture/site/site-design.md#6-photos).
- **Code:**

  ```text
  Webs/NashaSite/src/
    pages/
      our-story/index.astro
      index.astro
    components/landing/
    content/
  ```

### The Boat page

- **Status:** Partial (2026-12-16). Built: the page, its equipment list (names and makes written by hand in `site.ts`) and a Captain's Locker card above it.
- **Who sees it:** Public.
- **What:** A specs table (length, beam, draft, mast clearance, displacement, sail areas, engines, tank capacities); **equipment built automatically** from the [equipment register](#equipment-register).
  - The page shows a public summary of equipment (names and makes; no serial numbers, costs or locations aboard). To show a project publicly, write a blog or journal post about it: projects have no visibility setting of their own.
- **Why:** Items carry no visibility setting (2026-12-07, see [roles and area access](#roles-and-area-access)); a public summary is simpler and harder to get wrong.
- **Design:** [site-design, the pages](architecture/site/site-design.md#74-the-pages).
- **Code:**

  ```text
  Webs/NashaSite/src/pages/the-boat/index.astro
  ```

### Brand and themes

- **Status:** Partial (2026-12-15). Built: the identity, tokens, light and dark themes. Pending: Shannon's original vector files.
- **Who sees it:** Public.
- **What:**
  - The visual identity follows **page 4** of Shannon's concept PDF: the navy serif "NASHA" wordmark with wave-flourish A crossbars and "SEATTLE, WA" set beneath; the interlocking navy and teal wave emblem (the site icon); the crossing-curve lattice from the mainsail; the teal-to-deep-blue gradients and crossing ribbons.
  - **Never use pages 6 and 7** (the red, orange and purple scheme). The other pages are inspiration only: p1 a teal-to-indigo gradient with the logo centred; p2 oversized see-through numerals over a photo; p3 and p5 variants of the blue scheme; p8 a photo collage.
  - Use Shannon's **original vector files** (Illustrator, SVG or PDF) for the wordmark and emblem. *Pending: Navin to obtain them.* Interim assets are described in the design document.
  - **Light and dark themes** on every page and component: follow the visitor's device setting by default, offer a switch to override it, and check contrast in both themes.
- **Why:** Page 4 is Navin's choice (2026-12-06); rejected pages 3, 5, 6 and 7. Both themes: Navin's choice (2026-12-07); rejected light only.
- **Design:** [site-design](architecture/site/site-design.md#1-direction), sections 1 to 5.
- **Code:**

  ```text
  Webs/NashaSite/src/
    styles/
    layouts/
    components/ui/
  ```

### Tabs and header

- **Status:** Built (2026-12-15).
- **Who sees it:** Public (each tab by its area's roles).
- **What:** The site is tabbed: Home, Journal, Where we are, Stats, The boat, Our story, then Logbook (Crew and up) and Admin (Owner only), with Sign in and an account menu (Account, Sign out) in the header.
  - The boat's pages are Live, Journal, Logs, Stats and Timelapse, and what each visitor sees depends on their role. The header draws the roles it remembered from the tab's session at first paint, so private tabs do not pop in; cached roles decide only which tabs are drawn, never access.
  - The header shows the signed-in account as soon as the sign-in answer arrives (its two calls time out at 10 seconds), never flashes "Sign in" at a returning visitor, and draws a same-size placeholder chip with the remembered display name and initial at first paint.
- **Why:** The tabbed layout follows the site-tabs prototype Navin approved (2026-12-08); rejected prototypes A, B and C, append-only notes, a single long landing page.
  - Cached roles (2026-12-09): Navin saw private tabs pop in after a slow roles call; rejected Astro view transitions (a larger change to every page) and a cookie (sent with every request and readable by the server as if it were proof).
  - The header account (2026-12-09 and 2026-12-10): the header must tell the truth the moment the browser knows it, and a slow function must not decide that; rejected waiting with a spinner, a longer cache, showing the button only from the cache, a cookie or `localStorage` (longer-lived, shared across tabs), a fixed-width box with no name.
  - Three concurrent calls (2026-12-10): the slow first paint came from the platform queue; rejected raising the instance only, delaying the roles call, a hard cap in a queueing wrapper.
- **Design:** [site-design, tabs and account control](architecture/site/site-design.md#7-the-header-the-tabs-and-the-pages), [site-plumbing](architecture/site/site-plumbing.md#3-static-web-apps-config-and-the-content-security-policy).
- **Code:**

  ```text
  Webs/NashaSite/src/
    components/header/
    lib/
  ```

### Stats page

- **Status:** Built (2026-12-15). Open: the one map of every track.
- **Who sees it:** Public (the counters follow the public privacy rules).
- **What:**
  - A **public stats page** showing the general location, general travel plans, and boat stats such as distance sailed and the readings from on board (see [Readings](#readings)). Anything that does not harm privacy can be public. The general plans text is an Owner setting (see [public site values](#public-site-values)).
  - **Lifetime stats and map:** total miles; **passages** (each Leg is one: a Leg is a journey with no night in between).
    - **nights at anchor, on a mooring, in a marina and on passage** (Stays are detected automatically from the track; a night is a local midnight in the zone where the boat is, found from its position and stored on the Stay).
    - **days sailed** (the distinct local calendar dates on which any Leg was underway; API only); **countries visited**; and **one map of every track**.
    - The public version follows [the public privacy rules](#public-passages-and-location-privacy). The night counters count the stored Stays by kind, live, like the miles; a Laid up Stay counts in no night counter.
  - The stats are **live, with no delay**: the boat's AIS is public anyway, so hiding the totals adds nothing and the home page ticks up while the boat sails.
- **Why:** Computed on the server and stored as one derived record because the page is static: figures baked in at build time would change only on a deploy (2026-12-10); rejected counting at request time, building the numbers into the page, showing made-up numbers beside real ones, a delay cutoff on the stats.
  - Live and delay-free (2026-12-11): rejected a delay cutoff, a separate setting for the stats delay, a 24-hour floor. A passage is a Leg (2026-12-11); rejected a passage as a whole journey of several Legs and Stays.
  - Days sailed (2026-12-12): rejected counting only days with a Leg's GPS fixes (needs the position log, which the stats step never reads).
- **Design:** [gps-fix-processing, the lifetime stats](architecture/tracking/gps-fix-processing.md#7-step-2-the-lifetime-stats), [gps-fix-serving, the stats endpoint](architecture/tracking/gps-fix-serving.md#6-the-lifetime-stats-endpoint), [readings](architecture/readings/readings.md).
- **Code:**

  ```text
  Libs/NashaLib/Tracking/
    Domain
    Stats
  Libs/NashaApi/Tracking/StatsApi.cs
  Webs/NashaSite/src/components/StatsBar.astro
  ```

### Season timelapse

- **Status:** Partial (2026-12-15). Built: the season card on the stats page (a calendar year in the boat's zone, speed controls, colour by speed, a draggable timeline, the Live panel). Not built: a single-passage replay, every track ever sailed, journal entries and photos on the map, speed and wind overlays, MP4 export, stored pre-computed tracks.
- **Who sees it:** Public (delayed, zones trimmed) and Crew (exact).
- **What:** **Timelapse, a headline feature:** replay a single passage, a season or every track ever sailed as an animated track on the map, with speed controls and a draggable timeline.
  - journal entries and photos appear where they were taken; optional overlays for boat speed and wind; replays can be shared through a link and later exported as a video (MP4) for social media.
  - Public and shared replays follow the privacy rules: delayed, privacy zones trimmed out, never the current anchorage. The server pre-computes simplified tracks for each passage and season so replays load quickly.
  - A season is a calendar year (in the boat's time zone for crew, in UTC for the public); only Legs play, back to back, with every Stay cut out. The season card is on the stats page.
  - Camera snapshots will feed the timelapse (see [cameras](#cameras)).
- **Why:** A year is what a visitor means by "a season"; a role-picked source gives one card for every audience with no second privacy path to review; playing only Legs makes a year of mostly anchoring watchable (2026-12-11).
  - Rejected: choosing the source in the URL or query (the client could ask for the wrong one), a season as a date range or sailing season, a stored precomputed track per year (not needed until the measured payload says so), the landing page (the stats page already holds the voyage's numbers).
- **Design:** [timelapse](architecture/tracking/timelapse.md).
- **Code:**

  ```text
  Libs/NashaApi/Tracking/TimelapseApi.cs
  Webs/NashaSite/src/components/timelapse/
  ```

### Public site values

- **Status:** Built (2026-12-15).
- **Who sees it:** Public (the Owner edits).
- **What:** Owner-edited text shown on the public site (the general travel plans and the cruising region) is served by one allow-listed anonymous read, `GET /api/public/site`, and cached on the client (stale-while-revalidate).
  - The cruising region setting is shown verbatim on the landing page and the season card; the "Where we are" heading is the computed region of the last public GPS fix (the state for a US place, else the country name).
  - The boat name and hailing port are constants, not settings.
- **Why:** An Owner-edited text must not need a site rebuild and must show on the first paint of the next page (2026-12-11).
  - Rejected: building the text into the page (a deploy per edit, and it lands in crawlers and previews), exposing `GET /api/settings` or a key-list parameter (a caller could ask for any key), ETag or 304 (the static web app may not pass conditional headers), a version the client must trust over the text.
  - The cruising region (2026-12-14): the Owner wants to say what the season is without tying it to the last public GPS fix; rejected the setting as the heading (it would name a region the public track does not show) and a built-in constant (never the Owner's text, went stale).
- **Design:** [public-site-values](architecture/site/public-site-values.md).
- **Code:**

  ```text
  Libs/NashaApi/Settings/PublicSiteApi.cs
  Webs/NashaSite/src/components/PublicText.tsx
  ```

### Blog and journal

- **Status:** Partial (2026-12-21). Built, live and in use: one post type with a kind and an audience per post, the editor, photos, drafts, publish and unpublish, the Journal list and post pages. Not built: scheduled and held posts, categories, tags, series, search, an RSS feed, the email sign-up (the footer says "coming soon") and revision history.
- **Who sees it:** Public (published); drafts Editor and Owner.
- **What:**
  - A **blog** for the public. Editors write posts, which can include photos. A published post is public; drafts are seen by Editors and the Owner only. Shared links show proper previews (title, image, summary).
  - **Journal:** short updates (a note and photos) for followers, lighter than a blog post, public once published.
  - **Organising the blog:** categories and tags; **series** (for example "Refit, Part I and II"); authors with bios; estimated read time; search; share buttons; an **RSS feed**.
  - **Email sign-up** for new posts and journal entries: people confirm their address before being added and every email has a one-click unsubscribe.
  - **No blog comments at launch.** They may be added later if readers ask, and would need moderation and spam filtering.
  - **Hold a post until after departure:** a post or journal entry can wait to publish until the boat has left the place it describes, plus the usual public delay.
  - **The editor** is TipTap's own Simple Editor template: one page with a toolbar, photos uploaded in place, no title or summary fields (the browser works them out of the first heading and the first paragraph) and no slug (a post's page is found by its id).
  - **Publishing tools:** drafts, scheduled publishing, preview, revision history, and autosave that survives a dropped connection.
  - **Recipes** are posts of the kind `recipe`, written like any post with the layout blocks (lists, cards, callouts, photos, a YouTube video); they have no fields of their own.
  - **A print version** of a post: a Print button on the post page, and a printed page that is the post alone (no site header, footer or buttons, light colours, page breaks kept).
- **Why:** No comments (2026-12-07): moderation and spam work; rejected comments with moderation. The settings rows for hold-until-departure and for email sign-up and RSS were removed from the catalog until the feature is built (2026-12-15).
- **Design:** [posts](architecture/content/posts.md) (draft for review) for the pages, [journal pages](architecture/site/journal-design.md), and for the editor, [post editor](architecture/site/post-editor.md); the public location rule is [gps-fix-privacy](architecture/tracking/gps-fix-privacy.md).
- **Code:**

  ```text
  Webs/NashaSite/src/
    pages/journal/index.astro, post/index.astro, edit/index.astro
    components/journal/
    lib/post-extensions.ts, post-text.ts, ulid.ts
  ```


### Search engines and privacy policy

- **Status:** Partial (2026-12-15). Built: sitemap, link previews, canonical addresses, structured data for the pages built so far. The visitor numbers are the Visit telemetry feature; subscriber consent is not built.
- **Who sees it:** Public.
- **What:** A sitemap, link previews (Open Graph) on every page, clean permanent addresses and structured data (the timelapse uses it).
  - **Visitor analytics that respect privacy:** built as [Visit telemetry](#visit-telemetry): nothing is stored on the visitor's device and no address is kept. **Legal:** a privacy policy, records of email consent, and data deletion on request, for subscribers and for visitors from the EU or California.
  - The HTML of the logbook may be revalidated instead of never stored (it is a static shell with no private data), and the logbook remembers its list in the tab.
- **Why:** The logbook HTML revalidation (2026-12-09): Navin measured Back to `/logbook/` as slow because the HTML, settings, dashboard and list were fetched each time; nothing is cached server-side.
- **Design:** [site-plumbing](architecture/site/site-plumbing.md).
- **Code:**

  ```text
  Webs/NashaSite/
    src/components/Seo.astro
    public/staticwebapp.config.json
  ```

---

## Sign-in and roles

### Sign-in and account

- **Status:** Partial (2026-12-15). Built: email one-time-code sign-in, the account page. Not built: the sealed backup Owner account, the session list, new-sign-in emails.
- **Who sees it:** everyone who signs in.
- **What:**
  - Crew and Editors sign in without creating a new account. Today the only method is an **email one-time passcode**; Google, Apple and Microsoft sign-in can be added later.
  - **No second sign-in factor:** everyone, Editors and the Owner included, signs in with the email one-time code only, through one custom OpenID Connect provider and one app registration (`svnasha-web`).
    - The protection is the email account's own two-factor sign-in, plus server checks on every request and an audit trail ([audit log](#audit-log)). The website is the boat's management portal: the Owner manages alarm recipients and, later, boat commands there.
  - **Account recovery and sessions** (not built): a sealed **backup Owner account** so the Owner can never be locked out (Shannon will be an Editor and the custodian of it), a list of signed-in sessions that can be revoked, and email alerts on new sign-ins.
  - A signed-in Guest lands on the home page after sign-in, never on an error page; the account page stays reachable from the menu. The account page has the Pushover subscription card ([alarm delivery](#alarm-delivery)).
- **Why:** Email code only (2026-12-07): the simplest sign-in that works for everyone, free; rejected Google/Apple/Microsoft at launch (Apple needs a $99/year developer account).
  - No second factor (2026-12-07, Navin's call): the email account already has its own two-factor sign-in and remote compromise is hard; External ID cannot use the email code as a second factor and Conditional Access there targets apps, not groups, so a second factor for Editors alone would mean two sign-ins, two app registrations and an authenticator app.
  - Rejected:
    - a second factor for Editors and Owner through a second sign-in
    - a second factor for everyone
    - keeping risky actions out of the portal. Guest landing (2026-12-09): a Guest can browse the whole public site
    - so home is the friendly first page; static web apps have no hook between sign-in and the redirect target
    - and the role is known only after sign-in
    - so the site decides on arrival.
  - Rejected: a server-side redirect, rewriting 403 to a Guest page, always redirecting `/account/` for a Guest.
- **Design:** [people, security model](architecture/people/people.md#5-sign-in-and-how-roles-reach-the-api), [site-design, account control](architecture/site/site-design.md#7-the-header-the-tabs-and-the-pages), [people](architecture/people/people.md).
- **Code:**

  ```text
  Libs/NashaApi/
    Common/Auth/
    People/MeApi.cs
  Webs/NashaSite/src/
    pages/account/
    components/header/
  Infra/entra/
  ```

### Roles and area access

- **Status:** Built (2026-12-15).
- **Who sees it:** all roles; the Owner assigns them.
- **What:**
  - **The order** (Navin, 2026-12-21): **Public -> Crew -> Lookout -> Editor -> Owner**. Each role can do everything the roles before it can, and more; Guest sits with Public. The one rule is `RoleRules.Satisfies` ([security](architecture/common/security.md#1-roles-and-visibility-by-area-and-role)).
  - **Public:** anyone, no sign-in; expected scale **hundreds** of viewers; sees the landing page, blog, public stats and anything marked Public.
  - **Crew (semi-private):** signed-in, invited; **tens**; sees the exact live location and the logbook (but not money).
  - **Lookout** (earlier "Shore contact"): the person ashore keeping an eye out for the boat. Sees everything Crew sees (the logbook, Crew posts, the exact position **in real time, always**, with privacy zones applying to the public only) and more as the order grows; cannot edit: no money, logbook writes, settings, user management or commands to the boat.
  - **Editors:** **a few** people; include Lookout and Crew; create and edit projects, tasks, logs, photos and blog posts, and send commands to the boat.
  - **Owner/admin:** Navin; includes all; manages users, roles and boat devices. Roles are Entra app roles assigned in the Entra admin center.
  - **Guest:** anyone signed in who holds no role. Rights exactly as the public. Implicit, never assigned by hand, never an Entra role, replaced by any real role; a token claiming `guest` grants nothing.
  - **Visibility is by area and role, not per item.** Each area has a fixed list of roles that see it and that edit it:
    - *Public* (landing page, published blog and journal, the Boat page) seen by everyone, edited by Editor and Owner.
    - *Logbook* (projects, tasks, maintenance, equipment) seen by Crew, Lookout, Editor and Owner, edited by Editor and Owner.
    - *Money* (budget, cost and invoice fields, purchase records) Editor and Owner only.
    - *Admin* Owner only.
    - The server checks the role on every request and Static Web Apps route rules gate each area's pages; hiding something in the UI is not access control. Location privacy and photo location stripping are separate rules.
  - Roles are as fresh as the person's last sign-in. Crew access for a trip is removed by the Owner afterwards (Entra app roles have no automatic end date). Roles are not per vessel.
- **Why:** Entra app roles (2026-12-07, Navin: the standard Microsoft pattern, far less of our own security code; a custom role store produced a high-severity review finding).
  - Rejected: our own role store with automatic Crew expiry and portal role management, Static Web Apps role invitations (built-in providers only). Area visibility (2026-12-07, Navin: far simpler and harder to get wrong; lists, search and the dashboard need no per-item filtering and route rules gate whole areas).
  - Rejected: per-item Public/Crew/Private, one role list for the whole logbook (it would show Crew the money). Guest as an effective role (2026-12-09): nothing in Entra gives a new sign-up a default app role and doing it ourselves needs a cross-tenant Graph write permission and a security review; "assignment required" is turned off after the code is live (code first, then the setting) so a role-less sign-in reaches the site.
  - Lookout is one word (names considered: Watcher, Keeper); the old value `shorecontact` is rejected with a clear message. The Lookout sees location as Crew does (2026-12-10). 2026-12-21: Navin put Lookout above Crew in one order (Public, Crew, Lookout, Editor, Owner), so the Lookout also reads the logbook and Crew posts; was: Crew and Lookout separate, the Lookout seeing only its own pages and the position.
- **Design:** [people, security model](architecture/people/people.md#5-sign-in-and-how-roles-reach-the-api), [people](architecture/people/people.md), [site-design](architecture/site/site-design.md#73-account-control-headeraccountcontroltsx).
- **Code:**

  ```text
  Libs/NashaLib/Common/Domain/
    Roles.cs
    Areas.cs
    Visibility.cs
  Libs/NashaApi/Common/Auth/RoleGuard.cs
  ```

### People administration

- **Status:** Built (2026-12-15).
- **Who sees it:** Owner (the CLI), the logbook people list (Logbook-area calls).
- **What:** People are managed by `NashaApp users` (list, status, open-window, close-window, assign, unassign, set-role, disable, enable, roles) and the `NashaApp logbook` person verbs (people, reassign-person, reassign-people), not by a script and not in the portal.
  - The people list is built from sign-ins, not read from Entra: each sign-in records a person document (display name, roles, email, last seen). Tasks and projects store the assignee's object id; the site sees only an opaque person key.
  - Nobody is forgotten (2027-01-02): names and emails are kept so history stays correct, and an account is disabled, never deleted (`users disable`, `users enable`); the person document mirrors it (`disabledAt`), which keeps them out of the assignee picker and the alert recipients. One human with two sign-in identities is merged by a command, never automatically.
  - Email addresses are in no API response, audit entry or public page; the CLI prints them in full. Sign-in logs may name the person.
  - Admin screens (invite users, change roles, register and revoke boat devices, manage privacy zones) are the Owner's; role assignment itself stays in the Entra admin center.
- **Why:** The list is built from sign-ins (2026-12-08): reading role assignments through Graph from a Functions app needs app-only Graph access in the external tenant, which needs a premium add-on, and Navin takes no premium add-ons; rejected Graph with Application.Read.All and keeping people in settings.
  - `NashaApp users` (2026-12-14): testable against a fake directory, the same dry-run and `--apply` pattern as imports, the roles stay in Entra.
    - it uses the Owner's own `az` login in a separate profile folder, never an app secret, and a thin typed Graph client (a dozen calls, sign-up toggling exists only on the beta endpoint).
    - sign-up is off and opened only to add someone (the window is the only proven way to make a code account); rejected a timer that closes the window (an app registration in the tenant needs a security review) and closing it from `open-window` itself.
  - Merge (2026-12-09): rejected merging on sign-in (a claimed email can't be verified across providers) and keying people by email; `--merge` removes the old record, the one exception to "person records are never deleted" (Navin is one person with two accounts).
  - Retention (2026-12-09, Navin: crew come and go, their names must stay on their work). **Was:** "but a person can ask to be forgotten": a "former" mark and an erasure command. Changed 2027-01-02, Navin: nobody is forgotten, an account is disabled and never deleted; there is no former person and no erasure; the site is new, only 2 or 3 people existed, so nothing is backfilled. Rejected: reading `accountEnabled` from Graph on the picker and alert paths (a new failure mode on a safety path); the person document mirrors it instead. CLI prints emails in full (2026-12-09): it runs on the Owner's own terminal, masking only makes it harder to use; the risk is in what the hosts publish or store.
  - `users disable` also marks the person in the logbook in the same run (the replacement of `users remove`, Navin 2027-01-02: no `remove` verb and no alias stays). **Was (until 2027-01-02):** `users remove` deleted the account and retired the person. Logs name the person (2026-12-09): the failed recording could not be diagnosed without knowing whose it was; rejected anonymous logs.
  - The CLI has no second confirmation: `--apply` alone confirms (2026-12-13).
- **Design:** [people](architecture/people/people.md), [people, operations](architecture/people/people.md#4-operations-the-owners-step-by-step).
- **Code:**

  ```text
  Libs/NashaLib/People/
  Libs/NashaApi/People/
  ```

---

## Logbook

### Projects, tasks and notes

- **Status:** Built (2026-12-15).
- **Who sees it:** Crew read; Editor and Owner edit; Money fields Editor and Owner only.
- **What:**
  - **Projects:** title, description, category, priority, status, **date created** (recorded automatically), start date, completion date, **due date** (optional), budget, notes and tasks.
    - Statuses: Planned, Active, **Blocked** (with the reason, such as waiting for parts), Complete, Cancelled. A project has an **owner** ("Assigned to"; new projects and tasks default to the signed-in person; a task's mark is a checkbox).
    - Categories are placeholders for Navin to edit, kept in settings.
  - **Notes** are a dated log of entries (newest first), each with its date and author set by the server, optional text, photos, PDF documents (receipts, manuals) and web links (https only, never fetched by the server; YouTube plays only after a click).
    - A note's text may be empty when it has an attachment. Editors and the Owner can edit and delete notes, each change audited.
    - **A note can carry a cost, with an optional day it was spent** (so an old expense entered later counts in its own period on the Money card, 2027-01-02); what a project spent is the sum of its notes' costs, computed on read; the stored project has no actual cost. Receipts and invoices are Money-area; ordinary photos and manuals are Logbook-area.
    - Task notes stay a single short field.
  - **Tasks** belong to a project: name, status (To do, In progress, Blocked, Done), due date, person assigned, notes.
  - Budget and cost are Money: Editor and Owner only.
- **Why:** Project tracking comes first (2026-12-07, Navin: the logbook is what he needs first, and sign-in and roles were its only prerequisite); rejected blog and publishing first, and reading assignees from the tenant's role assignments.
  - Blocked with a reason (2026-12-08): waiting for parts is only one way a project gets stuck; rejected keeping "Waiting for Parts" or a separate waiting-for field.
  - Dated notes (2026-12-08): a project's history reads as a series of dated entries; rejected one text box and putting every note attachment in Documents (it would hide ordinary photos and manuals from Crew).
  - Designs approved from Navin's prototype review (2026-12-08): the count panels and sortable list, the Everyone/Navin/Shannon filter, a full-width detail page; Crew see everything in the logbook except prices.
  - Owner per project (2026-12-09): one person per project is how the boat's jobs are really divided. Cost on notes (2026-12-09): each cost is recorded where it happened and the total always agrees with the log; one typed total could drift.
  - Testing is a task, not a project status, and `InProgress` is called `Active` (2026-12-09): production had nothing to migrate, so a tolerance for the old names would only hide bad data; every store reads a stored status strictly; rejected keeping Testing, a compatibility window, accepting old words from old clients, a change-feed migration.
  - Web links (2026-12-09): Navin wants how-to videos and manuals next to the work, without uploads and without tracking visitors who never press Play; the only third-party origin the site allows is `youtube-nocookie.com`.
  - Empty note text with an attachment, and `logbook verify` not treating a Complete project without a completed date as a problem, are conveniences (2026-12-09).
- **Design:** [logbook](architecture/logbook/logbook.md), [site-design, logbook pages](architecture/site/site-design.md#8-logbook-pages), runbook-style guide [logbook maintenance verbs](guides/logbook-maintenance.md).
- **Code:**

  ```text
  Libs/NashaLib/Logbook/
  Libs/NashaApi/Logbook/
  Webs/NashaFn/Apis/Http/Logbook/
  Webs/NashaSite/src/components/logbook/
  ```

### Logbook dashboard and search

- **Status:** Partial (2026-12-15). Built: the project panels, the single list pane with count tiles, search over projects, tasks and notes. Not built: maintenance, alarm and boat-status panels; search of logs.
- **Who sees it:** Crew and up (search returns only what the person's role can see).
- **What:** **Dashboard:** active, planned, blocked, completed, high-priority and recently updated projects (later also upcoming and overdue maintenance, active alarms and boat status).
  - **Recently updated** (2027-01-01): creating or editing a note or a task moves its project up, as a project edit does; deleting and attachment uploads do not ([logbook section 5](architecture/logbook/logbook.md#5-project-notes-what-a-project-spent-note-authors)). Was: only editing the project itself moved it.
  - **Money card** (2027-01-02, Navin): one card on Projects, Maintenance and Inventory, with a period (default Last 12 months) and a grouping, everything in USD and no currency field ([money card](architecture/logbook/money-card.md)). The dashboard no longer carries money totals and Inventory no longer shows Tools spent or Equipment spent. Was: per-currency sections for open and completed projects on the Projects home (2027-01-01).
  - **Completed date** (2027-01-01): a project saved as Complete with no completed date gets the time it was saved; the owner can still send one ([logbook section 4](architecture/logbook/logbook.md#4-dates-blocked-projects-and-categories)). Was: the date stayed empty and completion was counted from the last update.
  - The landing page is one list pane with seven count tiles, paged by the server with exact totals and an opaque cursor; the tiles filter the pane; Cancelled is a count-only panel.
  - **Search** across projects, tasks, logs, documents and notes; results come only from areas the person's role can see. Search reads note text, matches every word across a project, its tasks and its notes, never reads Money, and returns every match.
- **Why:** One list pane (2026-12-09): Navin asked that 92 projects not all load every time, with accurate counts and endless scroll.
  - Rejected: a stacked layout of sections, a single list loading everything, keyset paging with composite indexes (breaks until the index is deployed), counters on the project document (can drift between two writes), a server-side person filter, one request per section merged in the browser, a Show select beside the tiles, adding Cancelled to the Completed tile.
  - Search (2026-12-12): at this boat's size it is the simplest thing certainly the same in every store; rejected per-word `CONTAINS` queries, a search index now, searching Money so Editors can find "$400" (a probe for hidden data).
- **Design:** [logbook](architecture/logbook/logbook.md), [site-design, logbook pages](architecture/site/site-design.md#8-logbook-pages).
- **Code:**

  ```text
  Libs/NashaApi/Logbook/
    LogbookApi.Dashboard.cs
    LogbookApi.Search.cs
  Libs/NashaLib/Logbook/Domain/LogbookSearch.cs
  ```

### Photos and PDF attachments

- **Status:** Partial (2026-12-15). Built: note attachments (photos, PDFs, links), all added, read and removed the same way (2027-01-02). Not built: a gallery view and automatic thumbnails.
- **Who sees it:** Logbook roles; capture data Owner and Editors only.
- **What:**
  - **Photos:** before and after shots, installation records, equipment photos; a gallery view and automatic thumbnails (later). Browsers upload files directly to storage; files larger than a typical phone photo must upload reliably.
  - **Uploading from a phone:** many photos at once, **uploads that resume** after a dropped connection, and conversion of iPhone HEIC photos (and HEVC video where needed) into formats browsers can show, done **in the browser**, which also shrinks each photo to under 1 MB. **The originals are not kept.**
  - **Strip location data (EXIF GPS) from photos that are Public** (2026-12-16, Navin: only Public; post photos are re-encoded in the browser at upload, which drops location and metadata, because an audience can change to public later; photos for every other audience are not required to be stripped). The browser's note-photo pipeline still re-encodes every photo it prepares.
    - Where and when a photo was taken is kept as separate capture data that only Owner and Editors can see. **Exception (2026-12-10, Navin's explicit choice):** photos attached to logbook project notes keep their EXIF, GPS included, so every Logbook role can read the location from the file; Guests and the public still see nothing.
    - Every Public photo must still be stripped before it is shown; Crew photos outside the Logbook notes are no longer covered by the rule (2026-12-16).
  - A note holds up to 1000 attachments (files and links together). One Attach control with Photo or camera, PDF or document and Link; every attachment, a link included, is added after the note exists and one at a time through the same add route, read and removed by its own id, and a file's caption or a link's title is changed through the same route; saving a note never touches its attachments. Plain https addresses in a note's text become links.
  - **Changing a caption or a title** (Navin, 2027-01-02): every kind has one Edit control on the note and on the inventory item, for Editor and Owner, opening a small dialog with one field, and the assistant has `update_attachment`; both use the one change route.
  - **Every attachment works identically** (Navin, 2027-01-02): files, photos and links share one add route, one read route, one change route, one delete route, one limit, one set of role rules and one audit; a link has no upload step and is Ready at once. Rejected: a `links` list on the note's create and update, which replaced every stored link on a save and gave the kept ones new ids.
- **Why:** No server image work (2026-12-09): Navin wants the simplest thing that keeps originals out of the site, with no image-processing service to run or pay for on the Flex free grant; rejected server-side processing with Event Grid, keeping originals (location risk and storage for little use), a limit of 10 (a refit's photos exceed it), account-key SAS (keys are off).
  - One Attach control and sequential uploads (2026-12-09): each upload rewrites the note document, so parallel uploads would race; rejected separate Links and files sections, parallel uploads, uploading the original when the browser can't decode it (it would carry GPS).
  - EXIF kept on note photos (2026-12-10): Navin keeps the full location and camera data on his refit photos; the cost is that every Logbook role can read it; rejected server-side stripping on read, uploading the original bytes, keeping only GPS, WebP output.
  - The security policy allows our own media container (2026-12-09): the first live upload failed because the policy blocked it. Orphaned files are found and removed by `NashaApp logbook clean-orphans`, run by Navin, not by a timer (2026-12-10): a timer can only delete, so a bad read becomes a silent mass delete; rejected a timer, deleting files before data, blob lifecycle rules.
- **Design:** [photos-and-attachments](architecture/logbook/photos-and-attachments.md), [photos and attachments, operations](architecture/logbook/photos-and-attachments.md#6-operations).
- **Code:**

  ```text
  Libs/NashaLib/Common/Media/  (the stores, shared with posts)
  Libs/NashaApi/Logbook/LogbookApi.Media.cs
  Webs/NashaSite/src/components/logbook/attach/
  ```

### Captain's Locker

- **Status:** Built, merged to `main` and deployed (2026-12-21; deployed status confirmed by Navin 2026-12-30). The two first guides are written by Navin in the editor; the sections are future work.
- **Who sees it:** Public, with crew-only guides shown to a signed-in crew member. A card on the Boat page opens `/locker/`.
- **What:** A page of cards in the site's theme, like the Captain's Locker at `bethecaptain.com/pages/locker`. A card is a **guide**: a post of the kind `guide`, written in the post editor with the layout blocks ([post blocks](architecture/content/post-blocks.md)) and drawn on its own sheet page with a title banner and a print layout. First two guides: the **Radio emergency protocol** (VHF channel 16: Mayday and Pan-Pan with fill-in lines) and the **Safety briefing** (ten boxes). A PDF, a link and a video are guides too: PDFs become an allowed file type on posts, with a `file` block. **More guides to write:** **Sailing with us** (rules aboard, what to bring, what the boat provides, shared costs and the food kitty, how to get to the boat, what happens if someone leaves early, and that two cats, Irish and Saoirse, live aboard so people with allergies know before they apply), opened from the "Sailing with us" button on Our Story; a **Float plan** sheet (destination, expected arrival, people aboard, with fill-in lines); and an **Emergency information** sheet (MMSI, call sign, EPIRB ID, a description of the hull and its colours, life raft and safety gear, people aboard, medical notes, emergency contacts), for Crew and the Lookout.
- **Why:** Navin writes and changes a guide on the site whenever he likes; no JSON files, build step or commit (Navin, 2026-12-21). It reuses the post editor, audiences, drafts and photo rules. Where equipment is stowed stays blank on a public guide (the public rule for the [Boat page](#the-boat-page)). Rejected: JSON files built into pages at site build (changing a card would need a commit and a deploy); a separate Documents library for PDFs and links (a second record type, editor and set of audiences: Navin dropped it 2026-12-21); an email sign-up for new guides (a list of people needs storage, consent and an unsubscribe).
- **Design:** [locker](architecture/site/locker.md).
- **Code:**

  ```text
  Libs/NashaLib/Content/PostKinds.cs              (the kind guide)
  Libs/NashaLib/Common/Media/MediaFiles.cs        (a PDF on a post)
  Libs/NashaApi/Content/ContentApi.Media.cs       (routes 4 and 5 take a PDF)
  Webs/NashaSite/src/lib/post-blocks/             (the six layout blocks and file.ts)
  Webs/NashaSite/src/components/locker/           (the Locker list, the sheet page, sheet.css)
  Webs/NashaSite/src/pages/locker/                (the two shells)
  ```

### Visit telemetry

- **Status:** Built (2026-12-18): deployed and checked on the Stats card. Not yet seen: the first nightly rollup.
- **Who sees it:** the Owner reads the numbers on a card on the Stats page; nobody else.
- **What:** every page view is recorded as the page, the visitor's city, region and country (worked out from the address, which is then discarded), how long the page was visible and a bot flag. Nothing is stored in the browser and no IP address, visitor id or browser string is kept. A tiny first-party script sends two beacons to our API, which forwards them to Application Insights. The card shows visits, time on a page, top pages and places and the latest visits (20 at a time, older ones as the Owner scrolls) for today, 7 and 30 days; detail is kept 90 days, and lifetime totals per region and per page from each region are kept in the settings store.
- **Why:** Navin wants to know which pages are visited, for how long, from where, and lifetime totals per region and per page and region (2026-12-17). Application Insights is the standard store that already exists and masks the address after the location lookup. A first-party beacon is not blocked by ad blockers. No address, id or storage on the device, so no personal data is kept and no consent banner is expected to be needed (not legal advice; the design explains it). Rejected: the browser SDK straight to Application Insights (blocked by ad blockers, no bot flag), our own store with a GeoIP file (more to build and keep), and unique visitors (they need a stored id). Was (same day): the full IP address, a visitor id, a session id and unique visitors, with no privacy and the legal risk accepted; replaced by Navin after the risk was explained, because his numbers need none of it.
- **Why (bounds, Navin 2026-12-20):** the permanent totals take only pages on an allow-list, with every other path folded into one "(other)" row, and are held to a row cap, because an unauthenticated caller could otherwise fill the permanent record with random paths. Both, not one: the list keeps the top pages useful, the cap is the backstop.
- **Design:** [visit telemetry](architecture/common/visit-telemetry.md).
- **Code:**

  ```text
  Libs/NashaApi/Visits/  (VisitsApi, VisitStatsApi, the sinks, the contract)
  Libs/NashaLib/Common/Visits/  (lifetime totals, roll-up rule and service, queries)
  Webs/NashaFn/Timers/VisitRollup.cs
  Webs/NashaSite/src/lib/visit-beacon.ts
  ```

### Public files

- **Status:** Built (2026-12-17). The token route and the Our story carousel are live.
- **Who sees it:** the public (read); the Owner adds and replaces files in Storage Explorer.
- **What:** photos for pages and the site's own documentation that change **without rebuilding the site**. One anonymous route serves a short-lived read-only token and a folder's file names for every public container (the map's `basemap` and a new `site` container); pages load the files straight from blob storage. The first use is a **Swiper coverflow** carousel of every photo in the `our-story/` folder on the Our story page (centre photo large, neighbours tilted behind it, dots below, turning by itself, Pause control), with the built-in photo as its fallback.
- **Why:** the site is static, and changing a photo should not need a build. One route for every public container keeps one place that signs tokens and lets a later page use another container without a new route (2026-12-16). Rejected: a public-read container (the account allows no public blob access), a manifest file kept by hand (the server lists the folder), and a separate route per container. The carousel is Swiper's coverflow because of Standard First (a maintained library for the motion, the dots and the keyboard behaviour) and because Navin's picture shows a coverflow (2026-12-17); the library loads on the Our story page only.
- **Design:** [public files](architecture/site/public-files.md).
- **Code:**

  ```text
  Libs/NashaApi/PublicFiles/
  Webs/NashaSite/src/lib/public-files.ts
  ```

### Spares and inventory

- **Status:** Built and in `main` (2026-12-30; Tools 2027-01-01), not yet deployed: the store, the routes, the Inventory page and tab, Tools with a price, and files, photos and links on every item, added the same way as a note's ([inventory](architecture/inventory/inventory.md)).
- **Who sees it:** Crew, Lookout, Editor and Owner read; only Editor and Owner write (add, edit, delete, − / +, Bought, flag to buy), the Logbook area's hierarchy with no exception (Navin, 2026-12-30).
- **What:** an Inventory tab beside Logbook, Projects and Maintenance: each spare has a location, the count on hand, a minimum, a part number, what it fits and a critical marker. Views: All items, **Low stock** (below the minimum), **To buy** (low stock plus anything flagged; Bought asks how many and adds them) and **Recently used** (the count went down in the last 30 days). The last 10 changes (who, when, by how much) show on each item.
- **Why:** the boat needs to know what spares are aboard and what to buy before a passage (Navin, 2026-12-30). A new document type in the existing `logbook` container rather than a new container, so no Bicep change; the count changes by an amount so two phones never undo each other; no unit or supplier field, no managed location list and no link from a job to its parts, to keep it minimal. (2027-01-01, Navin: tools are part of Inventory, as a kind of item: Spare or Tool; a Tool has one price (`paid`, with a purchase date, Money area) and what Tools cost is on the Money card; every item can carry links, photos and PDFs, each item owning its files; built on `demo/tools`, not yet merged or deployed, [inventory](architecture/inventory/inventory.md). (2027-01-02, Navin: a third kind, Equipment, for things aboard that are neither tools nor consumed (binoculars, a VHF, a life jacket); the Tool rules, no new fields: serial number, warranty and the like go in the item's notes, which the search does not cover; the Money card adds up Equipment with Tools.) Was: spares only, with no cost, no photos or PDFs and no kind; a Logbook category for tools was rejected, and so were a price per unit and a list of purchases.)
- **Design:** [inventory](architecture/inventory/inventory.md).
- **Code:** `Libs/NashaLib/Inventory/`, `Libs/NashaApi/Inventory/`, `Apps/NashaWeb/Apis/Inventory/`, `Webs/NashaFn/Apis/Http/Inventory/` and `Webs/NashaSite/src/components/inventory/`.

### Equipment register

- **Status:** Planned (2026-12-16). The Boat page equipment list is written by hand in `site.ts` until the register exists.
- **Who sees it:** Crew read; Editor and Owner edit (public summary on the Boat page).
- **What:** **Equipment register:** name, make and model, serial number, install date, warranty, manuals, location aboard.
  - Projects, maintenance and logs link to equipment, giving "everything ever done to the watermaker". It also stores **exact part numbers**, suppliers and notes on fit (for example, Yanmar 4JH57 engine mounts differ between saildrive and shaft-drive versions, and many online parts tools list the wrong size).
  - **Insurance values:** the value of each piece of equipment, plus photo evidence, ready for a claim, for example after a storm.
- **Why:** Everything ever done to a piece of equipment should be one query away.
- **Design:** none yet.
- **Code:** none.

### Maintenance and renewals

- **Status:** Built (2026-12-21; renewals 2026-12-30), in `main`: jobs, repeat rules, meters that are counter series of [Readings](#readings), the next job on completion, overdue and due soon, the Maintenance view and its Add reading button. Not built: the equipment link ([maintenance](architecture/logbook/maintenance.md#9-not-built)).
- **Who sees it:** Crew read; Editor and Owner edit.
- **What:**
  - **Maintenance jobs:** each time something comes due is a job, a project of the kind Maintenance, shown on the logbook's Maintenance page with the same cards, list and search as projects (Cancelled reads "Skipped"). A job records the date done, the meter's reading when done, a note (parts used and the vendor go in the note), cost and photos; completing a job creates the next one.
  - **Schedules:** a job is due by date, by a **meter**, or whichever comes first. A meter is a counter series of [Readings](#readings) ("Port engine hours", "Starboard engine hours", "Generator hours", "Nautical miles"), so nothing is specific to engines and twin engines are two items. Its reading now is the series' latest, typed on the site (the Add reading button on the Maintenance page) or, later, pushed from Signal K (see [Signal K data](#signal-k-data-and-charts)); a series that a job follows cannot be deleted.
  - **What to track** (a list to add by hand with "Add a job"; intervals from the manufacturers' manuals, never defaults): engine oil and filters, impellers, fuel filters; saildrive oil and rubber seal; saildrive and hull anodes; standing rigging inspection and replacement; watermaker membrane; bottom paint and haul-out; hull cleaning, needed far more often in warm water such as Florida's.
  - **Renewals (2026-12-30):** insurance, registration, passports, life raft service, flares, EPIRB battery, medications. A renewal is a job with a repeat rule and one flag ("This is a renewal"). Completing it asks for the **new date** (or "Not renewing", which creates no next job); the next one counts from the old due date, not from the day it was done. Skipping a renewal creates no next job. Overdue renewals show in the Maintenance page's Overdue card, and the Maintenance page has a **Renewals due** card with the next three. The serial or policy number and where it is aboard go in the description. Examples: life raft service; EPIRB registration and battery; flares; fire extinguishers; re-arming kits for inflatable life jackets; first aid kit; Coast Guard documentation renewal; state registration (Florida while she's there, otherwise Washington; check each state's rules for documented vessels); insurance renewal, including the insurer's hurricane-season conditions.
    - Due or overdue jobs show on the Maintenance page; no notification is sent (Navin looks at maintenance himself).
  - **Lagoon 42 inspection template**, from what other owners reported (for example Blue Buddha's refit write-ups), things to check, not assumed problems:
    - standing rigging swages, including the diamond stays (corrosion and cracks under the swage).
    - dinghy davits (stainless corroding from the inside and cracking).
    - escape hatches (any Goiot recall).
    - deck hatch and saloon window seals and the bonding of the aft windows.
    - boom-end topping lift attachment wear.
    - steering cables and the bolts on the rudder quadrant.
    - engine mounts.
    - whether shower and sink drains share a manifold with the bilge.
    - charging of both starter batteries.
- **Why:** Renewals are jobs with one flag, no new type, fields or filter (2026-12-30, Navin: keep it minimal; the word is "Renewal", not "expiry"). Manufacturer intervals only; never invented defaults. A meter is a Readings counter series, not a name in a settings list (2026-12-21): the names would drift from the readings and a rename would break them; a job keeps its own `doneReading` as history.
- **Design:** [maintenance](architecture/logbook/maintenance.md) (built, 2026-12-21).
- **Code:**

  ```text
  Libs/NashaLib/Logbook/  (the maintenance rules, the store, LogbookReadingsUsage)
  Libs/NashaApi/Logbook/  (the project kind Maintenance on the logbook routes)
  Webs/NashaSite/src/components/logbook/  (the Maintenance view)
  ```


### Crew onboarding and sensitive data

- **Status:** Planned (2026-12-21). A simple version; privacy still comes first, so the design is reviewed before building.
- **Who sees it:** the Owner (the answers); the Lookout sees the allergies, medical notes and emergency contact of the people aboard during an emergency.
- **What:** one short **crew form** a person fills in once on the site:
  - name, sailing experience and certifications, swimming ability, **allergies and medical notes**, diet, emergency contact, and the dates they expect to be aboard.
  - The Owner reads the answers, **gives the Crew role by hand** in People administration and **removes it by hand afterwards**. There is no onboarding workflow, no approval steps and no access that switches on and off by date.
  - **Deletion:** the Owner deletes a person's answers when the trip is over. Nothing is deleted automatically.
  - **No passport details and no payments are collected.**
  - **No online signing.** A waiver or the rules aboard, if wanted, are guides in the [Captain's Locker](#captains-locker) that people read and sign on paper. No legal review or consent system is built here; asking a person's permission before they appear in a photo or a post is done in person.
- **Why:** Navin wants it simple, without lawyers or legal machinery (2026-12-21). The answers are personal data, so they are kept to the Owner and an emergency reader and are never in a public page or a cacheable answer.
  - Was (2026-12-15): an application with onboarding steps, online signing with the typed name, IP address, browser and a hash of the document version, a PDF copy by email, encrypted passport and medical data deleted automatically after the trip, per-person consent for public photos and a maritime lawyer's review of the waiver and the crew agreement. Dropped as too heavy for a handful of crew.
- **Design:** none yet (write it, and have it reviewed, before building).
- **Code:** none.

---

## Location and passages

### Public passages and location privacy

- **Status:** Partial (2026-12-15). Built: the rules, the anonymous passages endpoint, hiding a passage, public Stays. Not built: the override text, and the AIS reminder.
- **Who sees it:** Public (past passages only); Crew, Lookout, Editor and Owner (exact, live).
- **What:**
  - **Public location privacy** (best effort; the boat's AIS is public): the public sees **past passages only**, each as a line of real recorded GPS fixes rounded to about 11 m, after the delay.
    - Never the current position, and nothing inside a privacy zone. The rules are applied when the page asks, from the stored Legs, so a new Leg, a hide or a changed setting shows without a reprocess.
    - **Never add random jitter**, because averaging repeated readings reveals the true position. There are no regions or grid squares and no hysteresis: they would hide nothing the AIS does not already show.
  - An anchorage's **exact location and track become public only after departure**, with a delay the Owner sets in whole minutes (range and default in the [settings reference](guides/settings-reference.md#nasha-public-delayminutes)).
    - The newest Leg and any Leg still open are never public, and a Leg that comes within the hold-back distance of where the boat is or may be is held back.
    - **A delay of 0 switches the public privacy rules off:** the Owner's deliberate choice, confirmed when saved and shown on the settings page; the newest and the open Leg then show too.
    - The places the boat stayed (Stays) are published through the same rules in the same order, each with its kind (anchor, mooring or marina); with the rules on the newest Stay and an open Stay are never public, and with the rules off they are public, exactly as the newest and open Leg are (2026-12-31, Navin: a Stay follows the Leg rules, no exceptions). Was: the newest Stay and an open Stay were never public, even with the rules off.
    - A Laid up Stay is hidden until the Owner shows it.
  - **Privacy zones**, for example the home marina or private moorings: tracks are trimmed at the edge of a zone plus a small margin using real GPS fixes, and a passage that crosses a zone is split.
    - While the rules are on these places are never public, and with no zone saved the public sees no passage at all; with the delay at 0 zones are not applied.
    - A Stay is dropped when its circle touches a zone plus the margin.
  - The Owner can **hide or override** the public location at any time. **Built:** hide any single passage or Stay (a field on the Leg or Stay, with one click on its card); hiding a Leg does not hide the Stay at its ends. **Not built:** the override text (for example "Somewhere in the Gulf Islands").
  - **Crew and the Lookout see the exact, live location**, including inside a privacy zone.
  - **AIS overrides location privacy:** while Nasha's AIS transmits, her exact position is public on MarineTraffic and similar sites, whatever the rules hide.
    - The site should remind the Owner of this and suggest silent AIS mode where legal and safe (at anchor, in a marina); switching it is a boat-side job.
    - Public camera, journal and photo features must not get around any of these rules.
- **Why:** Best effort (2026-12-11): an independent review found that a point invented at a zone's edge lay on the line to the first hidden GPS fix, so two legs could reveal the berth, and that lifetime miles including distance inside zones showed it; defending against that inference is not worth the complexity when AIS is public.
  - Rejected: defending against comparison of responses over time, keeping a published leg once it is out, checking straight runs of the latest leg against the hold-back, jitter (never). Original wording (2026-12-06) showed regions; superseded by the above.
  - The delay in minutes and 0 meaning off (2026-12-11): rejected a 24-hour floor. Hiding a single passage (2026-12-11): the flag on the Leg is the simplest thing that works, and a Leg id comes from its start time, so a reprocess that keeps a start keeps its flag; rejected a separate visibility document by time span (more moving parts; a malformed entry fails open), a catalog setting holding a list, publishing straight after a toggle (the queue and lock own processing).
  - Public passages computed at request time (2026-12-11): the anonymous endpoint applies the rules each request, so a new closed Leg or a settings change never blanks the list.
  - Public Stays go through the Leg rules in the same order (2026-12-12): no new way to learn where the boat is or was too recently.
  - A Stay behaves by the same rules as a Leg, no exceptions (2026-12-31, Navin): consistency over a stricter Stay. With the rules off the newest and open Stay are published like the newest and open Leg; with the rules on both stay withheld. Was (2026-12-12): the newest and open Stay were withheld even with the rules off. Still stricter than a Leg: a Stay is withheld whole at a zone and when it starts before the start date.
  - One future-time limit (2026-12-31, Navin): a GPS fix dated more than 15 minutes ahead of the clock is thrown away at ingest and at the Garmin import, and is counted as rejected; that is enough, so the public builder no longer has untrusted-time handling. Was: ingest allowed a GPS fix one day ahead, and the public builder treated a GPS fix or Leg more than 15 minutes ahead as having an untrusted time: never the newest GPS fix or the latest Leg, never moving the cutoff, counted, its position still a hold-back reference, dropped from a Leg's line with the rules off, and a Stay with such an end withheld whole.
  - A public passage title is built on the server from public Stays only (2026-12-14): the browser must not hold names of Stays the public must not see.
  - One shared rate limiter for anonymous routes (2026-12-11): there were four copies with different address rules, two dodgeable with a forged header; rejected the standard rate-limiting middleware (no injectable clock, windows reset on their own timers, no run-time limits).
- **Design:** [gps-fix-privacy](architecture/tracking/gps-fix-privacy.md), [gps-fix-serving](architecture/tracking/gps-fix-serving.md#5-the-anonymous-passages-endpoint), [rate-limiting](architecture/common/rate-limiting.md).
- **Code:**

  ```text
  Libs/NashaLib/Tracking/Domain/
    PublicPassagesBuilder.cs
    ZoneTrimmer.cs
  Libs/NashaApi/Tracking/
    PublicPassagesApi.cs
    PassageVisibilityApi.cs
  ```

### GPS fix intake

- **Status:** Built for Garmin KML import (2026-12-15); no boat feed yet. Open: the inReach poller, the Signal K check-in adapter, the simulator source, a source registry, a stored latest GPS fix, source events, the daily archive with its expiry, raw payload retention, and a size trial ([position-data section 10](architecture/tracking/position-data.md#10-planned-not-built)).
- **Who sees it:** Owner (the CLI); Crew read the stored GPS fixes through the segments API.
- **What:** Every way a position reaches the system goes through one **ingest core**: validate (a bad GPS fix refuses the batch), write only new GPS fixes, keep the raw payload, one audit entry, counts back.
  - GPS fixes live in the Cosmos `telemetry` container with a deterministic id, a hierarchical partition by the GPS fix's own UTC day, a trimmed index, no TTL and nothing about the device. Raw payloads are content-addressed, compressed and write-once.
  - Late, repeated and racing delivery is harmless (see [boat check-in](#boat-check-in)).
- **Why:** The storage shape (2026-12-10, Navin: build the hot telemetry store and load the 2025 inReach history, locally first): the id makes a retry and a re-import safe; the GPS fix's own day keeps it in one partition forever; the trimmed index keeps write cost low on the shared 1000 RU/s; expiry without an archive would lose history.
  - Rejected: a unique-key policy, a day taken from receipt time, the default full index, a default TTL, `time` as an ISO string, keeping the device id or message text.
  - One core (2026-12-10): no door reads stored GPS fixes, skips, chunks or audits on its own. No immutability policy on raw payloads yet (retention is open and a locked policy cannot be undone), so write-once is enforced by code.
- **Design:** [position-data](architecture/tracking/position-data.md).
- **Code:**

  ```text
  Libs/NashaLib/Tracking/
    Ingest
    Sources
    Storage
  ```

### Passage log

- **Status:** Partial (2026-12-15). Built: the automatic Legs and Stays, runs, reprocesses, Stay kinds (Laid up, Marina and Anchor are guessed; Mooring is set by hand), place names, Leg titles and countries. Not built: the trip summary on arrival. Open: conditions per Leg, people and photos on a Leg ([planned in the processing document](architecture/tracking/gps-fix-processing.md#14-changes-in-flight-not-built)).
- **Who sees it:** Crew and up read; only the Owner presses Process positions or Reprocess.
- **What:** **Passage log:** built automatically from the GPS fixes the boat sends every few seconds, with no input needed.
  - Each passage records departure and arrival (**named automatically** from the nearest place), track, distance and duration, and later **boat speed and wind speed (average and maximum)** and engine hours per engine. Editors can add notes and photos.
  - On arrival, a **trip summary** is sent to whoever has subscribed (Pushover or email).
    - not built. Rules: a Stay needs a local midnight (the tracker is often off); a silent gap never ends a segment; a sat-still gap belongs to the Stay; a boat swinging on its chain stays one Stay.
    - a Leg starts at the previous Stay's last GPS fix and ends at the next Stay's first.
  - **The Owner can end the newest Leg by hand** (2026-12-31): the last Leg stays open until a later GPS fix arrives, so a boat laid up for months has an open Leg and no Stay. One button on the newest Leg's card ("End this Leg here", one press, no confirmation) closes the Leg at its last GPS fix and starts an open Laid up Stay there, hidden until the Owner shows it; the same button, reading "Reopen this Leg", takes it back. A Laid up Stay counts in no night counter; one the Owner changes to Marina counts. Owner action only: there is no automatic rule.
  - Positions are processed when new GPS fixes arrive: the ingest door asks for a run and a delayed queue message starts it; a safety alarm never depends on it.
  - Two ways to run: **Process positions** and **Reprocess**; both buttons queue the work and answer 202. A Stay's kind is guessed (Laid up by its nights; Marina or Anchor from the place at its centre: a marina or harbour, an anchorage); Mooring is set by hand, and the Owner's kind always wins; a Stay's country and place name come from the place index; a Leg is titled from the Stays around it.
  - No rule, detector or formula version is tracked anywhere; after a change that destabilises derived data a Reprocess is always run. A run goes to the end: nothing stops it before the Functions timeout, and the run lock is a short lease renewed as the run goes (Navin, 2026-12-18: rejected a time budget, chunking and a restart from where it stopped; 2026-12-19: the lease line below; the values are in the processing document).
  - Hand-edits to derived data are not supported.
- **Why:** Every threshold is a setting, never a constant (2026-12-10). Processing on arrival rather than a timer (2026-12-10, Navin).
  - Only the Owner presses (2026-12-11): the button rewrites the stored passage log and then publishes passages and stats; rejected Editors, or the role as a setting.
  - The queue (2026-12-13, Navin: both button presses should put a message on the queue and let the user know; no need to wait). A failed Reprocess is aborted, not retried, and shown once to the Owner.
  - The boundary GPS fix is in two segments (2026-12-13). A sat-still gap belongs to the Stay (2026-12-13): otherwise a real Stay vanishes and its Legs merge.
  - The end-of-Leg mark is a field on the Leg, applied as an input to the splitter by every run and Reprocess (2026-12-31, Navin: an Owner action only, no automatic rule). Its Stay exists without the local-midnight test, the one exception to that rule. Rejected: a separate store of marks, an automatic close after a silence, a confirmation dialog.
  - Laid up (2026-12-14): a boat in a marina for a year must not read "Stay, 400 nights". No version tracking (2026-12-14): pre-production, data is rebuilt after every major decision and nothing reads a version stamp; rejected rule-version fields, an all-or-nothing version guard, stale markers.
  - Data changes are refused while a run is going (2026-12-19, Navin; review R-009): hiding a passage, setting a Stay kind and saving a setting a run reads answer Busy while a Process or Reprocess holds the lock, so a run is not working beside them (and a run never overwrites them in any case, the line below); rejected re-reading the flags just before the write (a window stays) and guarding the privacy zones, the public delay and the hold-back (a run does not read them, and refusing a privacy change would delay a protection).
  - The run lock is a short lease renewed after every successful operation, and the edit routes take it (2026-12-19, Navin): a 60 second lease, renewed by the run after each store call and each stage, with no timer and no background thread, so a hung or dead run stops renewing and its lease lapses on its own; a lost lease stops the run at once and audits it; the hide, the Stay kind and a save of a setting a run reads take the same lock for their own writes, which replaces the check-then-act guard. Was (2026-12-18): a lease set in minutes, longer than the host timeout, with no renewal, so a crash blocked everything for the whole lease and a long hand run could lose its lock unnoticed; and a guard that only checked the record. Considered and not chosen: a Blob lease (a standard Azure lease on a blob, one active lease per blob, 15 to 60 seconds): it would split the lock from the to-do flags in the run record and protect a blob, not the Cosmos writes; kept as a possible future option.
  - Renamed Rebuild to Reprocess 2026-12-19, Navin: it no longer purges or rebuilds from nothing; no compatibility fallback (pre-production): a Rebuild request pending in the run record, and the old audit names, are not read under the new name.
  - A Reprocess is a Process from the oldest GPS fix (2026-12-19, Navin: "a reprocess is identical to process with just another step of updating the hidden/stay/etc with values already in the segment"): the same chunked run, writing with `RefreshDerived`, so it refreshes what a run derives (spans, zones, country, detected kind and place) and never overwrites what the Owner set (the hide flag, an Owner Stay kind, an Owner place), and the stale ids inside the range the run covered are deleted once, at the end (never a segment outside it: the database may hold only part of the history, 2026-12-19, Navin); the loss confirmation stays and counts only what lies inside that range. 2026-12-20, Navin: "we should not be keeping any old segments after a Reprocess": a stored document with no readable start and end has no place in time, so it counts as inside the range and is deleted (one carrying an Owner choice is counted in the loss warning, and the replacement of a hidden one is not hidden unless it overlaps a hidden Leg with a readable span); one with a single readable time is judged by that time and kept when it lies outside the range (option A, Navin, 2026-12-20). Was: it was kept, and kept hidden. Was (2026-12-18): a separate path that read the Owner's choices into memory, wrote everything with an authoritative upsert and deleted the stale ids after; rejected because a hide that arrived between the read and the write was lost (review C-001).
  - Run design (2026-12-12): rejected a margin and step-back on the restart, a dirty time on the run record or queue message, reprocessing late GPS fixes automatically, a chunked reprocess (changed 2026-12-19: the Reprocess is chunked, see the line above), incremental stats, a separate checkpoint document.
  - The time zone of a Leg or Stay comes from its position, stored on it, never judged again by a run (2026-12-12): rejected a per-vessel zone setting re-read at every recount, storing a nights count. A 10-minute timeout (2026-12-13, Navin).
- **Design:** [gps-fix-processing](architecture/tracking/gps-fix-processing.md), [time-and-dates](architecture/common/time-and-dates.md), [when processing is stuck](architecture/tracking/gps-fix-processing.md#when-processing-is-stuck).
- **Code:**

  ```text
  Libs/NashaLib/Tracking/
    Domain/LegStaySplitter.cs
    Process
    Stats
  Libs/NashaApi/Tracking/ProcessApi.cs
  Webs/NashaFn/Apis/Queue
  ```

### Where we are

- **Status:** Built (2026-12-15).
- **Who sees it:** Public (the public view) and Crew, Lookout, Editor, Owner (real data).
- **What:** One page, one grid, two audiences: both fill the same cards at every width and only the contents differ, so nothing moves when the audience is decided.
  - The crew and public views share one set of components and differ only by the data they get and the role signed in. Maps offer a **chart or map view and a satellite view**.
  - The page may ask the browser for its location (only the new-zone map does), so a zone can be placed where the person is. The phone Passage card is an accordion picker.
  - The shared map component is behind one narrow interface (GeoJSON in, no library types out).
  - The Owner alone has, on the newest Leg's card, a button that ends the Leg where it is or reopens it (2026-12-31), beside the eye and the Stay kind button; the public and crew views have none.
- **Why:** One component set cannot drift between the views, and a page that enforces by hiding in the UI is not access control; the server stays the only authority (2026-12-12). Geolocation (2026-12-11): starting the map where the person is makes placing a zone quick; rejected keeping it blocked everywhere or allowing it for other origins or frames.
- **Design:** [where-we-are](architecture/site/where-we-are.md).
- **Code:**

  ```text
  Webs/NashaSite/src/
    pages/where-we-are/
    components/
      where/
      map/
  ```

### Basemap and place names

- **Status:** Built (2026-12-15).
- **Who sees it:** Public and signed-in roles (the map), by the privacy rules.
- **What:** Maps use MapLibre GL JS behind one narrow `TrackMap` interface; the basemap is OpenStreetMap data as PMTiles (a Protomaps build) in a private blob container, read with short-lived read-only tokens.
  - Place names and countries come from a GeoNames PMTiles file: the country of a segment is the country of the nearest place within a small radius, else a larger sea radius; countries visited counts the distinct countries of the stored Stays.
  - Place kinds are ranked; points and headlands are a `point` kind ranked after island and before town. A Stay stores its country and place name (the place is public with the Stay); the region text is computed from the last public GPS fix.
  - The Owner chooses the basemap and GeoNames files from the dated files in the container; there is no fallback.
- **Why:** A public-read container would let anyone hotlink the file and we would pay the egress; a map that fits one provider's API would make a later switch a rewrite (2026-12-10).
  - Rejected: Azure Maps and Google Maps (kept as a possible second implementation of the interface), a public-read container, a hard-coded delay, a small separate basemap for the public view (2026-12-10, Navin: one file for everyone; the egress alert and the monthly budget cover abuse, revisit only if it shows up).
  - Place names (2026-12-14):
    - rejected Natural Earth polygons (a GeoNames index serves both the country and the name from one file)
    - map-tile labels (no ISO code)
    - the time zone's country
    - a hosted geocoder (a third party would see every position)
    - counting countries a Leg only crosses
    - a Leg start and end name (a privacy-zone leak)
    - a stored region
    - `RegionInfo`
    - a crew route for the switches.
  - Points (2026-12-14): rejected loosening the small-town rule or island radius, ranking a point above a bay or island.
- **Design:** [basemap-and-places](architecture/mapping/basemap-and-places.md), operations in [basemap and places](guides/basemap-refresh.md).
- **Code:**

  ```text
  Libs/NashaLib/Mapping/
  Libs/NashaApi/Basemap/
  Infra/modules/storage.bicep
  ```

---

## Alarms

### Alarm delivery

- **Status:** Partial (2026-12-21). Built and deployed: the Pushover client, the application token in Key Vault, the subscription, the alert list, the test alarm button. Not built: the weekly test timer, the alert when nobody acknowledges a test, and every real alarm source.
- **Who sees it:** Owner (alert list, test alarm); every person on their Account page (their own subscription).
- **What:**
  - Alarms reach **both phones**: Navin's iPhone and Shannon's Android. Each person subscribes to the Pushover alarm app from their Account page; the Owner chooses who is on the alert list and in what order; a person's key stays off every response, log and audit entry.
  - **Delivery:** **Pushover** for Navin and Shannon, emergency priority for alarms (repeats until acknowledged), low or normal for everyday updates.
    - Browser push and email are **optional extras** for other crew and viewers; browser notifications on phones are unreliable (Navin's experience with Edge), so **alarms never depend on them**.
    - The Owner can give a person an informational alert email, never the deciding channel.
  - **Delivery is pluggable:** a custom phone app, SMS or **webhooks** can be added later without changing the server. Each person chooses which events they receive and how.
  - **Regular end-to-end alarm tests:** a weekly test alarm goes all the way from the server to every recipient and must be acknowledged. Includes a "send test alarm" button (built: the Owner rings every recipient at emergency priority and sees who acknowledged) and a **separate alert when nobody acknowledges a test** (not built). A broken alarm path must never go unnoticed.
  - Simulator alarms are marked [SIM].
- **Why:** Pushover (2026-12-06): works on iPhone and Android, repeats until acknowledged, $5 one-off per platform.
  - Rejected: our own app (iPhone critical alerts need Apple's approval), browser notifications only. A key per person from the URL-based subscription (2026-12-11):
    - a person's key is theirs to give and take back.
    - a shared group would make the server guess who is who.
    - the application token is a secret in Key Vault written through a custom set-secret-only role (the built-in Secrets Officer can also delete and purge).
  - Rejected: a Pushover group, the token in an app setting or the database, reading receipts only from a timer.
- **Design:** [alarm-delivery](architecture/notify/alarm-delivery.md).
- **Code:**

  ```text
  Libs/NashaLib/Notify/
  Libs/NashaApi/Alerts/
  Webs/NashaSite/src/components/alerts/
  ```

### Alarm rules and escalation

- **Status:** Planned (2026-12-15). Only the `EscalationMachine` exists, not wired to any source.
- **Who sees it:** Owner (recipients, thresholds); recipients get the alarms.
- **What:**
  - **Alarm types** (thresholds configurable): **Location:** anchor drag (the boat's own watch is the first alarm and the server's independent check the second) and boat moved outside its marina area (theft).
    - **Bilge:** pump running more often than set, high water; **Power:** shore power lost, batteries low; **Conditions:** wind above a set speed, heel above a set angle, fridge or freezer temperature.
    - **Engine room:** smoke, CO or heat (supplementary; they **never** replace the alarms on board); **Link:** boat gone silent.
  - **Context-aware to cut false alarms:** for example, if shower or sink water drains into the bilge, compare bilge-pump runs with use of the freshwater pump. **Monitor each battery separately:** the house bank and both starter batteries.
  - **Every alarm has:** a severity level; hysteresis or a gap before it can clear; acknowledgement; **escalation** (if not acknowledged within X minutes, alert the next person: Navin, then Shannon, then a third contact); quiet hours for low-priority alarms; a full history.
  - Alarms raised on the boat, carried as Signal K `notifications.*`, are sent on to the phones.
  - **Two independent alarm paths:** the boat may also alert the phones directly through the same Pushover app (client side, later); the server must still raise alarms only it can see, chiefly "boat gone silent". An alarm that cannot be delivered is itself an alarm.
  - **"Offline on purpose" mode** (for example Starlink off overnight to save power) suppresses "boat gone silent" for a set time and can be snoozed.
  - **Anchor watch runs on the boat:** its alarm is primary and goes to the phones directly.
    - the anchor point is set and cleared only in the boat's own UI, never from the website; the server shows the watch's state and forwards the boat's alarms.
    - the server also runs an independent check on the position stream and, when it trips, alerts both phones labelled as coming from the server.
    - Left open on purpose: what the boat sends (Signal K `navigation.anchor.*` is a proposal), the check's rules and thresholds, and whether the server's check alerts at all.
    - **Open:** show the anchor state (armed, position, radius, the boat's alarm state), always record the anchor paths and the alarm history whatever paths the Owner chose to show, and an anchor-drag scenario on the simulated vessel.
- **Why:** Two paths (2026-12-06): each covers the other's blind spots; rejected relying only on the boat or only on the server. The boat keeps its own local alarms; the site's part is delivery and escalation to people ([boat and site](#boat-and-site-who-does-what)).
  - Anchor watch (2026-12-10, Navin, while designing live tracking): the boat's alarm must work without the internet, an independent server check covers a boat-side failure; rejected a server-only anchor watch, arming from the website.
  - Until the check is built and reviewed no alarm behaviour or alert recipient changes. Until Phase 5 the boat's own alarms on board are the only alarm path.
  - Escalation rules (2026-12-20, Navin; the rules are stated once in [alarms, section 3](architecture/notify/alarms.md#3-escalation-built-as-a-machine-not-wired)): an acknowledgement from anyone on the list stops the alarm; a lost "sent" event cannot stall the escalation; a send of unknown outcome goes on to the next person at once and is retried once. *Was:* only the person being rung could acknowledge, a lost "sent" event stalled the escalation for good, and a send of unknown outcome was not covered. Not wired to any source yet.
- **Design:** [alarms](architecture/notify/alarms.md), [alarm-delivery, escalation](architecture/notify/alarm-delivery.md#11-emergency-timing-and-escalation).
- **Code:**

  ```text
  Libs/NashaLib/Notify/Domain/EscalationMachine.cs
  ```


---

## Boat devices

### Boat and site: who does what

- **Status:** Decided (2026-12-31, Navin). A boundary for the planned boat features; nothing is built from it yet.
- **Who sees it:** the Owner.
- **What:** the boat runs a Signal K server with its own plugins. The two sides split the work so nothing is built twice:
  - **The boat owns** the live instrument displays, the raw high-rate data, and the local alarms (anchor, bilge and the rest). A safety alarm never depends on the site.
  - **The site owns** what needs people, roles, privacy or an off-boat copy: the public site and its location rules, the logbook, maintenance and inventory, delivering and escalating alerts to people, the audit trail, remote commands with expiry, and the long-lived history.
  - **The site stores** only what the Owner chooses to record: summaries, counters, gauges and events, and notes pinned to a time (the [Readings](#readings) model). It does not store the raw high-rate stream.
  - **The site does not build** a live instrument display or its own full charting stack; the boat's server already has them.
- **Why:** The boat's server is the better place for real-time displays and local safety, and it works with no internet; the site is the place for people, roles, privacy and a copy that survives the boat (2026-12-31, Navin). Rejected: building live dashboards and alarm logic a second time on the site (two copies that can disagree, and an alarm that depends on the site).
- **Design:** none yet.
- **Code:** none.

### NMEA 2000 connection

- **Status:** Planned (2026-12-21).
- **Who sees it:** the Owner (the installation); the data it carries is shown by [Signal K data and charts](#signal-k-data-and-charts).
- **What:** the boat's NMEA 2000 network (the instruments and sensors that publish engines, tanks, wind, depth and batteries) read onto the boat's Signal K server, so the data can reach the site through the [device gateway](#device-gateway).
- **Why:** the boat's data starts on its instrument network; the site can only show what is read from it. The devices are built to meet the server contract, so the server work does not wait for them.
- **Design:** none yet.
- **Code:** none.

### Device gateway

- **Status:** Planned (2026-12-21).
- **Who sees it:** the Owner.
- **What:** the program on the boat (Signal K or Node-RED on the Victron Cerbo GX) that sends the boat's data to the server every few seconds by [boat check-in](#boat-check-in), receives remote commands, and keeps its own list of allowed commands and safety limits and its own direct alerts, so a safety alarm never depends on the site.
- **Why:** one place on the boat talks to the server over one authenticated route; the server contract is written first and the gateway is built to meet it.
- **Design:** the server side is [boat check-in](architecture/boat/boat-checkin.md); the gateway itself none yet.
- **Code:** none.

### Boat check-in

- **Status:** Partial (2026-12-15). Built: the token validator and a trial echo endpoint. Not built: `/api/boat/checkin`, ingest of boat data, credential expiry warnings.
- **Who sees it:** the boat's devices; the Owner manages devices.
- **What:**
  - The boat is online via **Starlink**. All connections **start from the boat and go out**; nothing on the boat accepts connections from the internet.
  - **A check-in endpoint** (server contract): the boat's gateway sends an HTTPS request **every few seconds** that uploads the latest data, reports the results of earlier commands and serves as a heartbeat. The **reply contains any commands waiting** for the boat.
  - **Device authentication:** every boat device has its **own credential**: an Entra app registration with a **certificate credential** whose private key never leaves the device.
    - It gets short-lived **OAuth 2.0 access tokens** (client credentials) and sends them with every request, to the same `/api/boat/...` route as the website. The server validates each token (issuer, audience, expiry, the `Boat.CheckIn` role, an allowed device client id) on every request; never accept a request merely because a token was presented.
    - Each device can be revoked on its own. The server **warns before a device's credential expires**.
  - **Late, out-of-order and buffered data is accepted.** Original timestamps are kept and duplicates are discarded, so the gateway can catch up after an outage.
- **Why:** No IoT Hub (2026-12-06): the boat side will do whatever the server requires, so judge only on server simplicity and cost; it saves about $25/month; rejected IoT Hub, our own MQTT broker, Event Grid MQTT.
  - Outbound only (2026-12-06): Starlink blocks incoming connections by default, and it is more secure.
    - rejected the cloud connecting to the boat. OAuth client credentials, not mutual TLS (2026-12-07, Navin: use standards): it works through the existing route (Static Web Apps drops client certificates), needs no CA of our own, and serves the AI connector later.
    - the boat refreshes tokens early so a short Entra outage does not stop check-ins.
  - Rejected: mutual TLS with our own CA, signed requests (fewer standard libraries), shared secrets and function keys (too weak), a tunnel, a device broker or Azure Arc (cost or complexity).
- **Design:** [boat check-in, boat check-in contract](architecture/boat/boat-checkin.md#1-boat-check-in-contract), [how the token is checked](architecture/boat/boat-checkin.md#2-how-the-boats-token-is-checked-and-renewed).
- **Code:**

  ```text
  Libs/NashaApi/
    Common/Auth/BoatTokenValidator.cs
    Boat/BoatTrialApi.cs
  Libs/NashaLib/Boat/DeviceIdentity.cs
  Infra/entra/
  ```

### Signal K data and charts

- **Status:** Planned (2026-12-15). Only GPS fixes are stored today.
- **Who sees it:** by area (Crew and up for logs and charts).
- **What:** **Data uses the Signal K format** (server contract): stored by Signal K path, with Signal K's metric (SI) units converted for display.
  - Raw high-rate data is kept for a limited time; summarised data, passages and summary statistics are kept for good. **Choose what is recorded:** the Owner picks which Signal K paths are stored and shown, and on which page; anything not chosen is discarded on arrival, except the anchor paths and the alarm history, which are always recorded.
  - **History charts** for every recorded reading, with **notes pinned to points in time** (for example "replaced the house battery bank here"). **Engine hours come in automatically** from Signal K (`propulsion.<port/starboard>.runTime`).
- **Why:** Signal K is the standard the boat already speaks. The site keeps summaries and notes, not the raw stream or live displays: [boat and site](#boat-and-site-who-does-what).
- **Design:** [readings](architecture/readings/readings.md) holds the values it records; write the rest of the design when building.
- **Code:**

  ```text
  Libs/NashaLib/Boat/README.md
  ```

### Readings

- **Status:** Built, phases 2 and 3 (2026-12-21): counters, gauges and events, the On board today tiles, the dialogs and the correction (phase 2, on `main`), and the maintenance link (phase 3, also in `main`). Not built: the check-in wiring (there is no check-in handler yet), charts, derived counters, a poller ([readings](architecture/readings/readings.md#11-not-built)).
- **Who sees it:** each series has an **audience** the Owner chooses (Public, Crew, Lookout, Editor or Owner, in that order, each seeing what the one before sees); a new series is for Crew. The public sees the Public series only, as tiles; Crew and above also see the feed and the history. Editor and Owner add readings and correct the latest (an Editor a manual one); the Owner makes, edits and deletes series.
- **What:**
  - **Series of readings kept with their history:** counters (engine hours, fridge compressor cycles, watermaker hours), gauges (a temperature, wind, current) and events (the bilge pump ran for 40 seconds). Any feature may read a series; the logbook's maintenance jobs follow a counter (phase 3). Nothing yet is done with the data except to record it and show it.
  - **The stats page's "On board today" card** shows a **tile** for each series, grouped under a heading for each **category** (Engines, Power, Water, Fuel, Refrigeration, Other): the value and unit (an event: the last run and how many runs in the last 24 hours), its source and age, with a warning in words and an icon for a manual series not read for a long time. An Editor and the Owner get two small icons on each tile: add a reading (opens the dialog with that series chosen) and correct the latest value in place. The Owner has one "Add a meter" button, and a menu on each tile to edit or delete it.
  - **Three sources, one way in:** typed on the site, polled (not built), or pushed by the boat's gateway through the check-in, matched to a series by its Signal K path with a scale to our unit.
  - **History is kept 90 days** by Cosmos's own expiry; the latest value of a series never expires.
- **Why:** A meter's reading must not depend on completing a job, and the same numbers are wanted for the stats page, charts and maintenance (2026-12-21); rejected a reading that exists only inside a job, a meter list held in settings (names would drift and a rename would break readings), keeping the readings inside the logbook (the stats page would depend on it), and a time-series service (the 90-day limit makes Cosmos enough).
  - A separate container `readings` (2026-12-21): the time-to-live is a container setting, so the logbook stays out of it; rejected sharing the logbook container. The audience is the Owner's choice per series (2026-12-21): rejected an automatic privacy check for gauges and a default of Owner-only. Only Editor and Owner add readings (2026-12-21): rejected letting Crew add. Gauges and events are built with the counters (2026-12-21); rejected counters first.
- **Design:** [readings](architecture/readings/readings.md).
- **Code:** `Libs/NashaLib/Readings/`, `Libs/NashaApi/Readings/`, `Apps/NashaWeb/Apis/Readings/`, `Webs/NashaFn/Apis/Http/Readings/`, `Webs/NashaSite/src/components/readings/`, the container in `Infra/modules/cosmos.bicep`.

### Remote commands and boat state

- **Status:** Planned (2026-12-15). Safety-critical.
- **Who sees it:** Editors and the Owner send; recorded for everyone with audit access.
- **What:** **Remote control:** commands are Signal K PUT requests (a path and a value).
  - Only **Editors and the Owner** can send them, checked on the server for every command. Every command **expires** and is never carried out late; every command is **recorded** (who sent it, when, the boat's reply); commands cannot be replayed and running the same one twice has no extra effect.
  - The gateway keeps the final say, with its own list of allowed commands and safety limits (client side, later). **Boat state:** the server keeps what the website wants (for example "anchor alarm armed, 40 m radius", set only in the boat's own UI) alongside what the boat reports and shows any difference.
- **Why:** No second factor means the audit trail and the server check carry the weight ([sign-in](#sign-in-and-account)); no assistant tool sends a command until one is built and decided ([AI assistant connector](#ai-assistant-connector)).
- **Design:** [alarms](architecture/notify/alarms.md) and [boat check-in, boat contract](architecture/boat/boat-checkin.md#1-boat-check-in-contract); state machine in `NashaLib/Domain` first.
- **Code:** none.

### Cameras

- **Status:** Planned (2026-12-15).
- **Who sees it:** by camera mode: Off, Private, Crew or Public.
- **What:**
  - **Cameras on the boat**, possibly several (cockpit, mast, interior). Each has its own **mode: Off, Private, Crew or Public**, changeable at any time by the Owner or an Editor. **Off means off:** the boat stops sending video (saving Starlink data); switching is a boat command, so [remote commands](#remote-commands-and-boat-state) apply.
  - **A mode change takes effect within seconds,** including for people already watching; Public to Private cuts off every public viewer straight away. Each viewer gets a short-lived, signed pass issued by the camera's current mode.
  - **Video flows from the boat to the cloud and out to viewers from there;** the boat sends one stream however many watch, authenticated like its check-ins (a certificate or key for each device, revocable).
  - **Privacy safeguards:** before a camera goes Public the site **warns** that scenery can give away the boat's location (overriding the location rules) and can show nobody is aboard; Public streams can show **only when underway** or **delayed snapshots instead of live video**; **audio is off by default** (Florida requires everyone's consent before audio is recorded).
  - **Automatic shut-off:** a Public or Crew stream turns off after a set time unless renewed; the site shows the **number of viewers** and the **data used**.
  - **Cost limits:** a maximum number of public viewers, a lower resolution for the public, and a monthly cap on data out; past the cap public viewers get snapshots only.
  - **Snapshots:** the boat can send still images every N minutes, even while video is off, shown by the camera's mode and feeding the timelapse.
  - *Later phase:* **security mode** while unattended: motion triggers snapshots and a Private alert, and short clips are kept for a set time.
  - **YouTube Live for Public mode:** Public streams go out on YouTube Live and show on our site in an embedded player that sets no cookies; YouTube carries the cost of any number of viewers, so the public viewer and data limits stop mattering.
    - **Crew and Private streams never go to YouTube** (an unlisted link is only a secret link anyone can pass on); they use our own relay, which serves tens of viewers.
    - The server manages YouTube through the YouTube Live Streaming API (creates, starts and ends broadcasts, sets privacy; switching away from Public ends the broadcast) and tells the boat where to send the stream.
    - The YouTube stream key is kept in Key Vault, given to the boat only while needed and changed regularly. YouTube saves recordings of past streams; a setting decides whether each is kept public, made private or deleted, because a saved recording can give away a past anchorage.
    - Watch for copyrighted background music (a marina bar's) that can get a stream taken down.
- **Why:** YouTube for Public only (2026-12-07): YouTube pays to serve any number of viewers and unlisted links do not control access; rejected our own relay for everyone and a third-party service for everyone.
- **Design:** none yet.
- **Code:** none.

---

## Platform and ways of working

### Audit log

- **Status:** Built (2026-12-15).
- **Who sees it:** Owner (blob access); exports with person ids replaced by aliases or roles.
- **What:** An **audit log** of every edit, command, role change and every device certificate issued or revoked. Our own entries (edits, commands, alarm-recipient changes, device changes) are appended to **write-once (immutable) blob storage**; role changes come from **Entra's own audit log**. Entries carry no email address and no photo capture data.
- **Why:** Write-once blob storage, not a Cosmos container (2026-12-07, Navin, from the standard-offerings review): a platform guarantee that history cannot be rewritten, at storage cost only.
  - The immutability policy stays unlocked while the code is young; locking it and its retention are Navin's call later because a locked policy cannot be shortened. Rejected: a Cosmos container append-only by convention, the Cosmos change feed.
  - Entra's log is kept 7 days on the free tier; exporting it through Azure Monitor is a later choice.
  - **Searchable (2026-12-31, Navin):** the log can be read back, because a record nobody can ask questions of is not much of an audit. An Owner-only `GET /api/audit` and the assistant tool `search_audit_log` answer "when was X last changed" and "show me every change to project X" (newest first, filtered by time, action, target, project and actor, paged). The blobs stay the record; the search reads a **copy** in a Cosmos `audit` container (partition key the vessel, document id the entry's own id) that is written after the blob, filled again from the blobs by the command-line-only `NashaApp audit reindex` (a dry run unless `--apply`), and that nothing else calls. A note, task or attachment entry now carries its project.
  - Was (2026-12-07): Cosmos rejected as the audit record. That stands: a Cosmos container is never the record. It is only a copy that can be made again for search, so losing or wrongly changing it loses nothing.
  - **Promise and what is built (2026-12-31):** the **What** line promises every edit, command, role change and every device certificate issued or revoked. Built: the edits and commands listed in [audit search §1](architecture/common/audit-search.md#1-what-entries-can-answer). Not built: post create and update, person create and update, device certificates, boat commands, alarm acknowledgements and escalations, and role changes ([audit search §7](architecture/common/audit-search.md#7-not-recorded-today)). Proposed wording, for Navin to accept: "an audit log of every edit the site stores, every command sent to the boat and every device certificate issued or revoked; role changes are in Entra's own log".
  - **In the archive (2027-01-02, Navin):** the vessel's own entries go into the one-file archive (the `audit` part) and are imported into another site as history under `imported/`, marked and never mixed into that site's own log; the search route and tool are unchanged. Was: the log was left out of the archive and only the history package for a sale was to carry it, with person ids replaced by aliases or roles (that package is still planned, apart). Design: [the SQLite archive, section 9](architecture/export/sqlite-archive.md#9-the-audit-part).
- **Design:** [storage, the audit container](architecture/common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only), [audit search](architecture/common/audit-search.md), [people, security model](architecture/people/people.md#5-sign-in-and-how-roles-reach-the-api).
- **Code:**

  ```text
  Libs/NashaLib/Common/Audit/
  Libs/NashaApi/Audit/AuditSearchApi.cs
  Libs/NashaApi/Mcp/McpAuditTools.cs
  Infra/modules/storage.bicep
  Infra/modules/cosmos.bicep
  ```

### Export and backups

- **Status:** Built (2026-12-25; status corrected 2026-12-30). The settings export and import (`NashaApp export settings` and `import settings`); the data export, verify and import by CLI (one SQLite archive file of documents, files and settings; everything including personal content by default; a dry-run import; the audit part is built too); Cosmos backup in Bicep. Not built: printable documents, and the automatic off-Azure copy (Navin: where it goes is decided later). The live run against real Cosmos and Blob is still to be checked.
- **Who sees it:** Owner.
- **What:** **Export everything**, data and files, into one SQLite file (an open format): the documents as plain JSON and the original files as uploaded.
  - **Printable documents:** a **season logbook** (PDF) and a **history package for a sale** (a PDF summary plus attachments) for a buyer or surveyor. **Automatic backups** of the database and files from the start; restoring is tested.
  - **Backups outside Azure:** a regular automatic export to storage the Owner controls, so the boat's history never depends on one cloud account. Settings can be exported to and imported from a JSON file by the CLI (`export settings`, `import settings`); import is a dry run with a diff that validates everything first and writes only the keys in the file.
- **Why:** No CSV (2026-12-25, Navin): JSON is the one data format of the documents; rejected CSV files (a second format to keep in step with the documents). One SQLite file (2027-01-02, Navin): the export needs nothing of the site to be read, and no other readable copy is made.
  - Repeatable exports are not a requirement (2027-01-02, Navin): byte-identical archives of unchanged data were a goal of the folder design; a restore needs the data back, not matching hashes, so a SQLite archive need not keep it. Was: a fixed key and line order so two exports of unchanged data are byte-identical.
  - Set by hand (2027-01-02, Navin): the alert recipients and the three map-file choices depend on the new site (subscribers, map files) and are left out of settings export and import; the dry run lists them and never fails for them. A flag on the catalog entry, not a separate list, so a new setting is carried unless flagged. Was: every editable setting was exported and imported, so restoring into a new site was refused whole for these four.
  - Settings import (2026-12-11): a new site or a restore needs dozens of settings set in one reviewed step; refusing the whole file on one error means a typo never half-applies; alarm and privacy settings are never reset as a side effect.
  - Rejected: a file of defaults in the repository (it would drift from the catalog), an import with no dry run, skipping bad entries, a guard refusing a path inside the repository (Navin: "we do not want to plan for user stupidity"), a `--replace` that resets absent settings.
- **Design:** [export-and-backups](architecture/export/export-and-backups.md), [the SQLite archive](architecture/export/sqlite-archive.md).
- **Code:**

  ```text
  Libs/NashaLib/Export/Settings/SettingsTransfer.cs
  Libs/NashaLib/Export/Settings/SettingsExporter.cs
  Libs/NashaLib/Export/Parts/DocumentsExporter.cs
  Libs/NashaLib/Export/Parts/FilesExporter.cs
  Libs/NashaLib/Export/Commands/ExportCommands.cs
  Libs/NashaLib/Export/Commands/ImportCommands.cs
  Libs/NashaLib/Export/Commands/ArchiveVerifyCommands.cs
  Libs/NashaLib/Export/Import/ArchiveImportRunner.cs
  Infra/modules/cosmos.bicep
  ```

### Vessels and sale

- **Status:** Partial (2026-12-15). Built: `vesselId` on records, the simulated vessel. Not built: the Signal K replay simulator, a GPS fix source for the `sim` vessel, and Leg and Stay scenarios.
- **Who sees it:** Owner.
- **What:** **Keep the boat's records separate from personal content:** on a sale the boat's records (maintenance, equipment, documents, logs) can be handed to the new owner while personal content (blog, journal, recipes, crew, photos of the cats) stays with Navin and Shannon; the data is organised this way from the start.
  - The audit log goes over only as an export that replaces every person's object id with an alias or role; its original blobs are never handed over.
  - **Designed for more than one boat:** every record belongs to a vessel, so a future boat can be added without a redesign; only one boat at launch.
  - **Test setup and a simulated boat:** a simulator that replays recorded Signal K data so alarms, passage building, commands and cameras can be tested without the boat; it reports as a separate, always-Private simulated vessel whose alarms are marked [SIM].
- **Why:** Production only (2026-12-07, Navin: the code is young and a second set of resources is not worth it yet); every push to `main` that passes CI deploys; Bicep changes deploy only after Navin approves; nothing blocks adding a test environment later (names derive from an `environment` parameter); local development uses a local store, never production data.
  - Rejected a test environment from the start.
- **Design:** [vessels](architecture/boat/vessels.md).
- **Code:**

  ```text
  Libs/NashaLib/Common/Domain/Vessels.cs
  ```

### Owner settings

- **Status:** Built (2026-12-15).
- **Who sees it:** Owner (Admin area).
- **What:** **Admin screens:** invite users, change roles, register and revoke boat devices, manage privacy zones, and edit the Owner's settings.
  - Settings live in the `logbook` Cosmos container, one document per area, saved immediately per row, validated by the options validators, audited and ETag-checked. Every setting is in a catalog with its default and a design reference; the settings reference document is generated from it.
  - Only settings that are wired to code exist (twelve unused or display-only rows were removed on 2026-12-15).
- **Why:** No new Azure resource, one place for every setting, per-field validation and our own audit log (2026-12-10).
  - Azure App Configuration was checked: its Free tier is for non-production evaluation (1,000 requests a day, no SLA) and the paid tiers charge daily. Rejected: App Configuration, settings in blob files such as `current.json`, a separate Cosmos container.
  - The CLI has no second confirmation (2026-12-13): `--apply` alone confirms; there is no `--confirm`, `--replace` or `--yes`.
- **Design:** [settings](architecture/settings/settings.md), generated [settings reference](guides/settings-reference.md).
- **Code:**

  ```text
  Libs/NashaLib/Settings/
  Libs/NashaApi/Settings/
  Webs/NashaSite/src/components/admin/
  ```

### Monitoring and diagnostics

- **Status:** Partial (2026-12-15). Built: logs, timing, dependency telemetry, rate limits, health badge, budget alerts. Deferred: the outside availability test. Open: poller health, archive lag and ingest errors, and a runbook line for a source that stops.
- **Who sees it:** Owner (portal and CLI); the public sees the health badge.
- **What:** **Monitoring of the site itself:** a status page, alerts on server errors, rate limits on public pages.
  - **Billing protection and spending alerts:** an Azure budget with alerts at set amounts (for example $25, $50 and $100 a month), alerts on billing problems such as a card expiring, and a backup way to pay; if Azure suspends the subscription **the alarms stop working**.
  - Failures are diagnosed from the logs: a trace reference in every error, structured server lines, and a first-party endpoint the browser reports its own failures to. Every API call is timed and Cosmos and Blob calls are Application Insights dependencies.
  - Logbook reads time out and retry once on the site; the server states its own timeouts. The footer health badge re-checks `/api/health` periodically from the browser, which also keeps the Functions HTTP instance warm.
- **Why:** The health badge as keep-warm (2026-12-09, Navin: cold starts after short idle gaps made the first call slow); rejected a timer function (wakes the wrong instance on Flex), always-ready instances (baseline cost), an outside synthetic ping (a new service, and it pings when nobody browses).
  - Timeouts (2026-12-10): rejected a custom retry library, retrying writes (a repeated POST could create a second note), lowering the function timeout below the Cosmos limits.
  - Dependency timing (2026-12-09): the documented Application Insights integration, rejected OpenTelemetry mode (it switches the whole telemetry model), hand instrumentation, a custom timing table. Diagnosis (2026-12-09): rejected the Application Insights JavaScript SDK (adds an origin and storage and loosens what is sent), an anonymous endpoint, logging free-text messages from the page, showing the full trace id.
- **Design:** [observability](architecture/common/observability.md), [rate-limiting](architecture/common/rate-limiting.md), [observability, operations](architecture/common/observability.md#8-operations-diagnosing-a-failure-and-reading-timing).
- **Code:**

  ```text
  Libs/NashaApi/
    Common/Diagnostics/
    Diagnostics/
  Infra/modules/
    monitoring.bicep
    budget.bicep
    availabilityTest.bicep
    actionGroup.bicep
  ```

### Time and dates

- **Status:** Built (2026-12-15).
- **Who sees it:** everyone (the display).
- **What:** **All times are stored in UTC** and shown in the **boat's** local time zone, which changes as the boat cruises.
  - Stored dates are UTC epoch milliseconds (a JSON integer) and readers accept nothing else; the API sends ISO. Code uses `DateTimeOffset` throughout.
  - The boat's time zone is derived from the last GPS fix a process run handled and stored by the system, read-only on the Settings page. Local midnights (for nights) come from the stored zone of the Leg or Stay.
- **Why:** Epoch milliseconds only (2026-12-10): everything stored is already epoch milliseconds, so a reader that also accepts ISO costs code (two branches in every reader, two parameters in the Cosmos due-date query) and ambiguity; rejected readers that accept both.
  - Derived zone (2026-12-15): the boat moves, so a zone typed in once is wrong after the first long passage; rejected a lookup on every read, a lookup per GPS fix, keeping the Owner's dropdown beside the system value (two writers for one value).
- **Design:** [time-and-dates](architecture/common/time-and-dates.md).
- **Code:**

  ```text
  Libs/NashaLib/
    Common/Storage/StoredInstant.cs
    Tracking/BoatTimeZoneDeriver.cs
  ```

### Domain and email

- **Status:** Partial (2026-12-15). Built: the domains, DNS, HTTPS, sending domain. Not built: a mailbox, the contact form.
- **Who sees it:** Public.
- **What:** **The site's address is `www.svnasha.com`** (**SV** stands for **Sailing Vessel**). **Domain: `svnasha.com`**, registered through Azure (an App Service Domain) in `sub-paid`, with its DNS in **Azure DNS** so the records are managed as code. `sailingnasha.com`, also ours, is a second name that serves the same site.
  - Keep **auto-renew on** and alert well before it expires: its renewal bills to the same subscription, so a billing problem could also let the domain lapse.
  - HTTPS on the main domain and `www`; email sending set up for `svnasha.com` (SPF, DKIM, DMARC) so mail from the site is not marked as spam; subdomains if needed (for example `api.` or `boat.` for check-ins).
  - `sailingnasha.com` serves the same site from the same static web app, with no redirect; the canonical host is `www.svnasha.com`. **Mailbox at svnasha.com** (Microsoft 365, Google Workspace or forwarding), for example `crew@` or `hello@`, comes later.
  - Until then **site emails are sent from an alert address (`alert@`)** and replies and contact go through a **contact form** that forwards to Navin's existing email; the sending DNS records are set up so adding a mailbox later does not break them.
- **Why:** The domains are in `sub-paid` because Navin already owns them and there is no mailbox yet: sending only at launch, mailbox later (2026-12-07). Two names (2026-12-15): both are the boat's and visitors who type either get the site without a hop; rejected a redirect (not wanted) and a second static web app. Mail is sent from `svnasha.com`, the site's own name.
- **Design:** [domain-and-email](architecture/site/domain-and-email.md), [site-plumbing](architecture/site/site-plumbing.md#1-canonical-addresses), runbook [deploy](guides/deploy.md).
- **Code:**

  ```text
  Infra/modules/
    dnsApexAlias.bicep
    dnsApexTxt.bicep
    dnsCname.bicep
    email.bicep
    emailDns.bicep
    staticSite.bicep
    staticSiteApexDomain.bicep
    staticSiteBackend.bicep
    staticSiteDomain.bicep
  ```

### Accessibility and speed

- **Status:** Built (2026-12-15).
- **Who sees it:** everyone.
- **What:** Pages work well on phones. **WCAG 2.2 AA:** videos have captions; everything works with a keyboard alone; timelapse and background video calm down for people who reduce motion; text colours meet contrast rules, which **matters for teal on white**.
  - **Speed:** images in modern formats (AVIF/WebP) at sizes to fit each screen, served through a CDN; pages load quickly on a slow or satellite connection, and the timelapse loads quickly too.
- **Why:** The boat's connection is often slow, and the site must be usable by everyone.
- **Design:** [accessibility-and-performance](architecture/site/accessibility-and-performance.md), [site-design](architecture/site/site-design.md#2-colour-tokens).
- **Code:**

  ```text
  Webs/NashaSite/
  Tests/NashaSite.Tests/
    dist-tests/
    e2e/
  ```

### Hosting and cost

- **Status:** Built (2026-12-15).
- **Who sees it:** Owner.
- **What:** Hosted entirely on **Microsoft Azure**, target **about $10 to $35 a month**. Static Web Apps (Standard) with Entra External ID, Azure Functions (Flex Consumption, C# on .NET 11 isolated), Cosmos DB (free tier), Blob Storage, Key Vault, Application Insights and Azure Monitor, Bicep and GitHub Actions; the boat link is direct HTTPS check-ins with Entra tokens, no IoT Hub.
  - All SV Nasha resources are in one resource group, `svnasha-rg`, in subscription `sub-free`, named `svnasha-<type>`; only the domain and its DNS are in `sub-paid`. The whole setup is defined as code in the repo and can be reprocessed from scratch.
  - Scale assumption: a small personal site, a few visitors a day, for its whole life; the Functions app is capped at one instance.
- **Why:** Azure (2026-12-06): low cost and Navin's preference. Everything in `sub-free` (2026-12-07, Navin's choice; rejected production in `sub-paid`); the subscription question is closed.
  - Keep the spending limit (2026-12-07): Navin's usage has been about $30 a month or less for 4 years; rejected removing it. One resource group (2026-12-07); rejected separate groups for production, test and spikes and `<type>-sailing-nasha` names.
  - One instance (2026-12-07); rejected Flex's default of 100. C# on .NET 11 (2026-12-07): Navin's main language, the most mature Durable Functions, supported until 14 Nov 2028; rejected a TypeScript back end and .NET 10.
  - Node 24 LTS for the front end and tools (2026-12-07): Node 20 is past end of life and Node 26 is only a preview on Flex; rejected Node 22 and 26.
  - Astro with React islands (2026-12-07): fast, search-friendly static pages plus React for the signed-in app; rejected Next.js and SvelteKit.
- **Design:** [tech-stack](architecture/tech-stack.md), [security §4](architecture/common/security.md#4-environments-and-data-separation), runbook [deploy](guides/deploy.md).
- **Code:**

  ```text
  Infra/
  .github/workflows/ci.yml
  ```

### Ways of working

- **Status:** Built (2026-12-15).
- **Who sees it:** developers and agents.
- **What:** The repository layout follows `paisa` (`Apps/NashaApp` CLI and `Apps/NashaWeb` local host, `Libs/NashaLib` and `Libs/NashaApi`, `Webs/NashaFn` and `Webs/NashaSite`, `Tests/`, `Infra/`, `Build/`); code is organised by feature, not by technical layer (`Logbook/`, `Tracking/`, `People/`, `Boat/`, `Common/`, with `Domain/`, `Storage/`, `Sources/<System>/`, `Commands/` inside).
  - Safety logic is written as plain state machines in `NashaLib/Domain`; the local development host must never act on production data. `<Nullable>enable</Nullable>` across the .NET projects. `NashaApp` parses its command line with `System.CommandLine`.
  - Local can keep its data in a SQLite file (`Nasha:Storage:Provider`, Local only). One private, git-ignored working folder, `.nasha-data/`. Docs live in `docs/` with an index. MCP connectors: Microsoft Learn and Playwright in `.mcp.json`; the Azure MCP server read-only.
  - Commit directly to `main` until the code matures. Use standard libraries, packages and platform offerings before building our own. Phase order: the logbook before the boat link and alarms.
- **Why:** Repo layout (2026-12-07): Navin's established layout; the same API runs in Azure and locally without the Functions runtime; rejected the `src/apps/packages` layout.
  - Nullable (2026-12-07): safety-critical code should be testable locally and without Azure; rejected Nullable off and safety logic inside Durable orchestrations. By feature (2026-12-10, Navin: easy to understand, with alarms, cameras, blog and crew still to come a feature had spread over 11 to 16 folders).
  - Commit to `main` (2026-12-07): solo project in its early stage; rejected a branch per change. `System.CommandLine` (2026-12-07, Navin: we don't want to own a parser in a safety-related CLI); rejected a rewrite or a copy of paisa's parser.
  - SQLite locally (2026-12-09, Navin: test every feature on his Mac with data that survives restarts); rejected the Cosmos emulator (needs Docker, unsupported in the sandbox), JSON files, EF Core. Docs in a folder (2026-12-07): many documents are expected.
  - MCP (2026-12-07): current Azure docs, browser checks, inspecting Azure. Pre-production, data is rebuilt after every major decision: no guards for old or newer versions.
  - Logbook before the boat link (2026-12-07): Navin wants projects and maintenance tracked early; rejected alarms before the logbook.
- **Design:** [tech-stack](architecture/tech-stack.md), [code-layout](guides/code-layout.md), [dev-setup](guides/dev-setup.md).
- **Code:** the whole repository.

### AI assistant connector

- **Status:** Built and in `main` (2026-12-30). The first five tools are deployed and confirmed by Navin in Claude.ai; the 14 read tools were deployed and tested under their earlier names (Navin, 2026-12-30); `list_spares`, the renamed tools and the new ones are built, not yet deployed. Twenty-five read tools (every read named `get_`, `list_` or `search_`, and fifteen write tools since 2026-12-31, see the safety rules) that forward to the site's API classes: `get_lifetime_stats`, `list_public_passages`, `list_posts`, `get_post`, `whoami`, `get_site_info`, `get_readings`, `list_timelapse_years`, `get_timelapse_year`, `get_latest_gps_fix` and `list_track_segments` (Crew and above get a position, nobody below does), the logbook and maintenance reads `list_projects`, `get_project`, `list_project_notes`, `get_logbook_dashboard`, `search_logbook`, the inventory read `list_spares`, the settings read `list_settings` (Editor and above; alarm and privacy-zone settings are listed without their values), the people list `list_people` (Editor and above), the alerts reads `get_alert_status` (Crew and above) and `list_alert_people` (Owner), the Owner's `get_visit_stats` and `list_latest_visits`, and the Owner's `search_audit_log` ([audit log](#audit-log)). Each shows what the caller's role sees on the site. No alarm history tool yet: no read route returns it. The fifteen write tools of exposure levels 1 to 3 are built, not yet deployed or tried; the rest of the write plan is not built ([the tools](architecture/common/mcp-tools.md#8-write-tools-the-plan)).
- **Who sees it:** any site user may connect (the public, that is a signed-in person with no role, and every role); each tool is gated by its roles (Navin, 2026-12-29).
- **What:** An **MCP server** so assistants such as Claude can read the boat's data, logs and maintenance records (summaries, explaining alarms, flagging unusual readings overnight, logging boatyard invoices from photos). Lives in the `svnasha` tenant with `svnasha-web` as its server, so the site roles ride on its tokens; a token with no role is the Public caller. `tools/list` shows only the tools the caller's roles allow, a refused call looks like an unknown tool, and each call is audited. Built so far: the tools above, on NashaFn and NashaWeb, each calling the API class the site uses as the caller (the tool adds no rule); the role is the only gate, the registration has the one scope `mcp.access`.
  - Safety rules: **writes are switched on level by level, each kind separately per connected app** (2026-12-31, Navin: the assistant can now write at exposure levels 1 to 3 through fifteen thin tools, each forwarding to one existing write route as the caller, so the API's role check, limits, audit entry and refusals apply unchanged: creates of notes, tasks, spares and projects, readings, edits of tasks, notes, spares, projects, reading series and the latest reading, the spare count, a Stay's kind, the end of a Leg and the failure notice of a Reprocess. Nothing above level 3 and no delete is built. Built, not yet deployed or tried; the tools are in [the tools](architecture/common/mcp-tools.md#9-the-write-tools-built). None of the fifteen sends a boat command, turns off or weakens a safety alarm or changes who receives alerts.). (2027-01-01, Navin: two thin write tools let an assistant add a file to a note; 2027-01-02, Navin: one tool, `create_attachment`, adds any attachment, a link included: for a file it returns a short-lived write-only upload address, the assistant PUTs the file itself and `complete_attachment_upload` (files only) completes it; for a link it takes `url` and `title` and the link is Ready at once; built, not yet deployed or tried; no video file (a YouTube address goes in as a link). Was: no tool returned an address; also no capture and no money flag, which the tool now passes (2027-01-01, Navin).) (2027-01-01, Navin: the read tool `get_attachment_download` returns one short-lived read-only link to one attachment file of a note, as the site's own read link does; the rule is that a tool may return the write-only upload address and this one read address, never a storage key, secret, Pushover token or long-lived address; built, not yet deployed or tried. Was: no tool returned a read address.) Was: **read-only by default**, each kind of change switched on separately per connected app.
    - **No tool limits** (2027-01-01, Navin): every tool passes the API's whole request and returns its whole answer for the caller's role. Adding a file takes `isMoney` (required on every call for a file, no default, so a forgotten flag cannot put an invoice in the Logbook area; no tool changes the flag on a stored file; Was: optional, default false) and `capture`, `update_reading_series` takes `audience`, `create_note` takes `filesFollow`, `list_settings` keeps the values of Sensitive rows and `list_alert_people` keeps the person id, and a refusal carries its field errors. Was: each of these was left out, hidden or blanked.
    - **An assistant acts as the person who signed in** (2027-01-01, Navin): a tool is a thin wrapper that forwards to one API route as the caller, so the API's role check, limits, audit entry and refusals decide, and a tool hides or drops nothing the API allows, except what cannot be passed at all (a secret) or has no route. Was: assistants could **never** send commands to the boat, turn off or weaken safety alarms (anchor, geofence, gone silent, bilge), change who receives alerts, or change visibility to Public (the first requirements draft, 2026-12-06, written for a read-only start).
    - **Tools in the inventory** (2027-01-01, Navin): `list_spares` takes `kind`; `create_spare` and `update_spare` take `kind`, `paid` and `purchasedAt`; the attachment tools take a note (`projectId` + `noteId`) or an item (`spareId`), exactly one. Each still forwards the whole request and returns the API's whole answer, so the Money rules decide. Was: the spares tools had no Tool fields and the attachment tools took a note only.
    - **`update_attachment`** (2027-01-02): Editor; it changes one file's caption or one link's title on a note or an item, forwarding to the attachment change route as the caller.
    - **`delete_attachment`** (2027-01-02): the first delete tool; Editor, destructive; it removes one file, photo or link from a note or an item, by its id, permanently; its description tells the assistant to confirm with the person first. Every other delete is still not built.
    - **Not built yet, decided one at a time when built:** commands to the boat (no API yet; it first needs its expiry, id and audit entry), changes to the alarms and to who receives alerts, the settings writes and the deletes ([the plan](architecture/common/mcp-tools.md#8-write-tools-the-plan)).
    - changes are rate-limited, recorded in the audit log and can be undone; access can be revoked and expires if unused.
- **Why:** The same Entra token mechanism that serves the boat serves this connector ([boat check-in](#boat-check-in)).
  - The official C# MCP SDK (2026-12-29, Navin). Rejected: the Azure Functions MCP extension: its tools cannot see the caller's claims (only the raw request headers), it cannot run in NashaWeb, and its built-in sign-in is in preview. Rejected: the SDK's `MapMcp` inside NashaFn: it needs a placeholder function per route, leaves a failed invocation per call and answered 500 once authorization was on; an HTTP trigger that hands the request to the SDK's public transport works.
  - The connector's server is `svnasha-web` in the `svnasha` tenant (2026-12-29, Navin): one source of roles, no second assignment per person; assignment is not required, so a person with no role connects as Public and the roles gate each tool, not the sign-in (2026-12-29, Navin; was: a token with no site role was refused). Was: a separate `svnasha-mcp-server` registration in the old tenant, assignment required.
- **Design:** [AI assistant connector](architecture/common/mcp-connector.md), [the tools](architecture/common/mcp-tools.md).
- **Code:** `Libs/NashaApi/Mcp/`, `Webs/NashaFn/Apis/Http/Mcp/`, `Apps/NashaWeb/Apis/McpEndpoints.cs`.

---

## Planned later

### Other later phases

- **Status:** Planned (2026-12-15). No code; write one design document each when picked up.
- **What:**
  - **Spare parts and consumables** with locations aboard (hull, cabin, locker) and minimum quantities, feeding a **shopping list**.
  - **Fuel and expense log:** fuel bought, price and engine hours give fuel use per hour; expenses grouped (moorage, fuel, maintenance, insurance) with yearly totals and receipts.
  - **Tank monitoring:** fuel, water and holding tank; alarm at 80% holding tank with pump-out reminders; warn when entering a No Discharge Zone (for example the Florida Keys National Marine Sanctuary or Puget Sound).
  - **Tides, currents and weather** near the boat, from NOAA, and from local agencies abroad (for example Environment Canada), on the crew page, to time passages through inlets.
  - **Border crossings:** a crew list and a log of each crossing for every international trip (Bahamas, Caribbean, Canada) and for re-entering the US.
  - **Checklists:** departure, arrival, anchoring, leaving the boat unattended, winterizing; a **guest guide** (safety briefing, heads, gas shut-off, man overboard).
  - **Damp and heat monitoring:** cabin humidity and temperature, heater, dehumidifier and air-conditioning status, mould-risk alerts.
  - **Contractors:** rigger, diesel mechanic, canvas maker and others, with contact details and links to their work.
  - An **offline mode**, QR codes on equipment linking to its documentation, and a custom phone app.
  - **Performance polars** (speed for each wind speed and angle) from logged passages.
  - **PredictWind integration:** import tracks and position from a PredictWind tracking link.
  - **Itinerary and calendar:** planned trips and maintenance due dates, with an iCal feed phones can subscribe to, shared at the Crew or Public level following the location rules.

---

## Open questions

1. **Public location:** how long after departure an anchorage becomes public is the Owner's delay setting; the old default idea was 24 hours.
2. Is the code on **GitHub**, and which **Azure region**? Built: East US 2, near where the boat is now.
3. **Shannon's vector design files** (brand and themes).
4. **Native-speaker check** of the Arabic meaning (landing page).
5. Confirm with Pushover whether emergency priority breaks through **silent mode on iPhone** (Critical Alerts), and check its message limits.
6. Check current **Entra External ID** pricing and sign-in options.
7. Who is the **third escalation contact**?
8. **Map provider** for maps and the timelapse (decided: MapLibre with a PMTiles basemap; nautical chart overlays such as OpenSeaMap or NOAA charts are still to compare).
9. **Email service** for sign-ups and alerts: Azure Communication Services Email is in use for sending; alternatives not needed yet.
10. **Video service** for the cameras: Public is YouTube Live; Crew and Private need our own media server on Azure (Container Apps or a small virtual machine) or a managed service such as Cloudflare Stream or Mux (a managed service would break "Azure only").
    - Also needed: how many cameras, the Starlink data plan, and whether the YouTube channel is set up for live streaming (it must be verified, and the first live stream may need a waiting period).
11. Who receives the **off-Azure backups**, and where are they stored?
