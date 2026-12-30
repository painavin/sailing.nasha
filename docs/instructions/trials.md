# SV Nasha: trials

> Last updated: 2026-12-30 (docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-20.
> This file holds only the trials not yet closed. Every closed trial (decided and built) has been removed; its outcome is in the owning docs. The list, with the numbers, is in [tech-stack §10](../architecture/tech-stack.md#10-trials-to-run-first).

## Trial 1: boat sign-in through the site's `/api`

**Question:** does the boat's Entra access token (client credentials with a certificate) reach `svnasha-fn` through the Static Web Apps proxy in `Authorization`, or must it travel in `X-Boat-Authorization`?
**Status:** prepared, never run; the boat side is not built yet. The echo endpoint (`POST /api/boat/trial-echo`) and `Tests/Scripts/trial1-get-token-and-call.sh` exist.
**Held in:** the token checks, the refresh rule and the header fallback are in [boat check-in §2](../architecture/boat/boat-checkin.md#2-how-the-boats-token-is-checked-and-renewed); the registrations and settings it needs are in [dev-setup §5b](../guides/dev-setup.md#5b-boat-sign-in-the-entra-registrations-and-settings).

## Never run

Left undecided; Navin decides whether any is wanted.

- Sign-in (former trial 2): tests 3, 5, 8b and 9 (a second test email, an unknown email) and test 6, the length of a Static Web Apps session (App Service's is 8 hours; Static Web Apps' is not documented and was never measured).
- Trials 3 to 6 (Magick.NET with HEIC on Flex, Cosmos full-text search and telemetry volume, Astro rebuild on publish, map tiles compared): no trial was ever written up and none has a result.

## Where each open trial's result lands

Trial numbers are the ones in [tech-stack §10](../architecture/tech-stack.md#10-trials-to-run-first). Only trials not yet closed are listed; closed ones are removed (their outcome is in the docs they decided).

| Trial | Decides |
|---|---|
| 1. OAuth tokens through the linked `/api` route (prepared, never run) | that the token reaches NashaApi intact ([boat check-in §2](../architecture/boat/boat-checkin.md#2-how-the-boats-token-is-checked-and-renewed)) |
| 3. HEIC on Flex | the photo pipeline ([photos and attachments](../architecture/logbook/photos-and-attachments.md)) |
| 4. Cosmos search and telemetry volume | `nextCheckInSeconds` ([boat check-in §1](../architecture/boat/boat-checkin.md#1-boat-check-in-contract)), the telemetry indexing and TTL ([storage §1](../architecture/common/storage.md#1-cosmos-db-svnasha-cosmos-database-nasha-1000-rus-shared-free-tier)) |
| 5. Rebuild on publish | how publishing a post rebuilds the static pages |
| 6. Map tiles | where map tiles come from (before the boat link is built) |
