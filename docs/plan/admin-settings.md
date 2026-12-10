# Admin settings page

> Status: **DRAFT** (2026-12-10). The plan for the Owner's settings page and the settings store behind it. Decision [#88](../decisions/README.md). Requirements: A4 (Owner only), S3 and S5 (public delay and override), S4 (privacy zones), N-series (alarm recipients).

## 1. What Navin decided
- The page looks and behaves like the macOS System Settings and Windows 11 Settings apps: a sidebar of categories with a search box, grouped rows (label, one-line description, control), save per row.
- **Every setting we have ever thought of is on the page, even if the backend is not built.** Unwired settings are greyed out with a "Coming soon" badge; search finds them all.
- Saves are immediate per row; public text (cruising region, general plans) publishes on save; there is no Publish step.
- **Layout prototypes first** (two, A in the macOS style and B in the Windows style), then the real build.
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
One Cosmos document per area in the `logbook` container: `type: "setting"`, id `settings:<area>`, partition `/vesselId`. The existing `*Options` classes remain the defaults, so nothing changes until a value is edited. The API reads through a short cache (about a minute), validates every write with the options validators, checks the ETag, and writes an audit entry per change. Secrets and Bicep values are never stored here. Local development uses the same code over SQLite.

## 4. Build order
- [ ] Layout prototypes A and B (in progress), choose one, delete the prototype code.
- [ ] Settings store, API (Owner only), audit, validation, ETag; options read through it.
- [ ] The real page, with the full inventory from the prototype report (wired and "Coming soon" settings).
- [ ] Move the basemap file name from `current.json` into the store, with a dropdown of the dated files in the container.
- [ ] Wire the settings that already exist: public delay, lifetime start, boat time zone, categories, assignable roles, media and basemap-token limits, season text.
- [ ] Wire the rest as their features are built (privacy zones, per-passage visibility, alarm recipients, boat devices, public override).
