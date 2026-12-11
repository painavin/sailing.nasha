# Admin settings page

> Status: **DRAFT** (2026-12-10).
> How it works (the guide): [admin settings](../guides/admin-settings.md); every setting and its default: [settings reference](../guides/settings-reference.md).
> The plan for the Owner's settings page and the settings store behind it.
> Decision [#88](../decisions/README.md).
> Requirements: A4 (Owner only), S3 and S5 (public delay and override), S4 (privacy zones), N-series (alarm recipients).

## 1. What Navin decided
- The page looks and behaves like the macOS System Settings and Windows 11 Settings apps: a sidebar of categories with a search box, grouped rows (label, one-line description, control), save per row.
- **Every setting we have ever thought of is on the page, even if the backend is not built.** Unwired settings are greyed out with a "Coming soon" badge; search finds them all.
- Saves are immediate per row; public text (cruising region, general plans) publishes on save; there is no Publish step.
- **Layout prototypes first** (A in the macOS style, B in the Windows style, then C), then the real build.
- **Chosen: Prototype C** (2026-12-10):
  - A's left navigation and search.
  - A **Home** entry at the top of the navigation (B's category tiles and recently changed list).
  - Windows-style scrolling where the navigation stays in view and only the right pane scrolls.
  - Phones keep the iOS-style drill-in list with a sticky Back.
  - Rows are A's inset grouped rows; an edit conflict offers "Reload their version" or "Overwrite with mine".
- **Display preferences are per browser, not boat settings** (they live in the browser, not the settings store): for example "Remember my place in each category" (default off: the pane returns to the top when you switch category).
- All settings move into one store, including the basemap file name that today sits in `current.json` ([basemap guide](../guides/basemap.md)).

## 2. Categories
| Group | Category | Holds |
|---|---|---|
| The boat | General | boat name, boat time zone, cruising region, general plans |
| | Public and privacy | public delay (S3), location override (S5), privacy zones (S4), per-passage visibility, AIS reminder (S11), share-link defaults (S10) |
| | Map and tracking | basemap file in use, lifetime stats start, stats refresh, detector settings |
| The logbook | Projects | categories, assignable roles, page sizes and limits |
| | Media | link lifetimes, upload block size, stale-file age |
| People and alerts | People and access | roles (link to Entra), sign-up window, invitations |
| | Alerts and devices | alarm recipients and escalation, quiet hours, boat devices |
| System | Advanced | tunable limits (basemap token lifetime and rate limit, page maxima) |
| | About | version, build, environment, read-only facts about the Azure setup |

## 3. Storage
One Cosmos document per area in the `logbook` container: `type: "setting"`, id `settings:<area>`, partition `/vesselId`.
The existing `*Options` classes remain the defaults, so nothing changes until a value is edited.

The API does the following:
- Reads through a short cache (about a minute).
- Validates every write with the options validators.
- Checks the ETag.
- Writes an audit entry per change.

Secrets and Bicep values are never stored here.
Local development uses the same code over SQLite.

## 4. Build order
- [x] Layout prototypes A, B and C built; C chosen. Delete the prototype code when the real page merges.
- [x] Settings store, API (Owner only for writes), audit, validation, per-setting ETag; options read through it: [settings guide](../guides/admin-settings.md) (2026-12-10, built in a worktree, not deployed).
- [x] The real page at `/admin/` (the one address: it is the settings page, and `/admin/settings/` redirects to it), built to Prototype C, with the full inventory (wired and "Coming soon" settings); the prototype pages are deleted ([settings guide §11](../guides/admin-settings.md), 2026-12-10, built in a worktree, not deployed).
- [x] Move the basemap file name from `current.json` into the store, with a choice of the dated files in the container (`current.json` stays as a fallback for one release).
- [x] Wire the settings that already exist for the consumers that take `IOptionsMonitor`: public delay, hold-back, zones and lifetime start (the public-passages and lifetime-stats processors reload them at the start of every run and fail if the store can't be read).
  - Wired 2026-12-10: boat time zone, categories, assignable roles, page sizes, latest notes, link lifetimes, upload block size, stale upload age, basemap token lifetime, renewal margin and rate limit, and the public rate limit (see [settings guide §3](../guides/admin-settings.md)).
  - **Still to wire** (the site holds a copy, so they need a public endpoint or a front-end change): the photo and PDF limits, photo long edge, season text, boat name, hailing port, theme, units and default map view.
- [x] Privacy zones, the hold-back distance and the public delay are in the catalog for the public passages builder; alarm recipients and thresholds are editable with confirmation (nothing reads them yet).
- [ ] Wire the rest as their features are built (per-passage visibility, boat devices, public override).

## 5. Roles and sign-up stay in Entra (Navin, 2026-12-10)
Roles and the sign-up window need tenant-wide Graph permissions, so the page only **shows** them, read-only, for the Owner and Editor:
- A link to the Entra admin center.
- "Managed in Entra" for the window (no live value, no Graph permission requested).
- A list of who has which role from the sign-in records (decision #43).

No write endpoint, no "Coming soon" switch.
See [admin settings guide §8](../guides/admin-settings.md).
