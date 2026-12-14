# SV Nasha: trials

> Status: **DRAFT** (2026-12-14).
> This file holds only the trials not yet closed. Every closed trial (decided and built) has been removed; its outcome is in the decision log and the owning docs. The numbers are those of [plan §0b](plan.md#0b-trials); the list is in [tech-stack §10](../architecture/tech-stack.md#10-trials-to-run-first).

## Trial 1: boat sign-in through the site's `/api`

**Question:** does the boat's Entra access token (client credentials with a certificate, decision #32) reach `svnasha-fn` through the Static Web Apps proxy in `Authorization`, or must it travel in `X-Boat-Authorization`?
**Status:** prepared, never run; the boat side is not built yet. The echo endpoint (`POST /api/boat/trial-echo`) and `scripts/trial1-get-token-and-call.sh` exist.
**Held in:** the token checks, the refresh rule and the header fallback are in [architecture §5.1](../architecture/architecture.md#51-how-the-boats-token-is-checked-and-renewed-decision-32); the registrations and settings it needs are in [dev-setup §5b](../guides/dev-setup.md#5b-boat-sign-in-the-entra-registrations-and-settings).

## Never run

Left undecided; Navin decides whether any is wanted (open item #115).

- Sign-in (former trial 2): tests 3, 5, 8b and 9 (a second test email, an unknown email) and test 6, the length of a Static Web Apps session (App Service's is 8 hours; Static Web Apps' is not documented and was never measured).
- Trials 3 to 6 (Magick.NET with HEIC on Flex, Cosmos full-text search and telemetry volume, Astro rebuild on publish, map tiles compared): no trial was ever written up and none has a result.
