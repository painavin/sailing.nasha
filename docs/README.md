# SV Nasha documentation

This is the table of contents for every project document. **Add new documents here** when you create them.

## Current status and next steps
*Last updated 2026-12-07. Update this section at the end of each working session.*

**Live (2026-12-07):** **https://www.sailingnasha.com** (the bare `sailingnasha.com` redirects to it) on `svnasha-swa` (Standard), linked to the API on `svnasha-fn` (the landing page shows "API: ok"). Also deployed: `svnashastorage`, `svnasha-log`/`appi`, `svnasha-kv`, `svnasha-cosmos`, `svnasha-email`/`acs` (sender `donotreply@sailingnasha.com`), `svnasha-evgt`, `svnasha-budget`/`alerts`. Published by `scripts/publish.sh` or automatically on every push to `main` that passes CI ([dev-setup §5a](guides/dev-setup.md#5a-publishing-the-site-and-the-api)); infrastructure per the [deploy runbook](runbooks/deploy.md).

**Local checks match CI (2026-12-07):** CI's first run of the landing page failed in the end-to-end tests (no `<title>`), which had never run locally. `scripts/check.sh` now runs every CI step in CI's order, `pnpm test:dist` checks every built page without a browser, and `.githooks/pre-push` is opt-in ([dev-setup §4](guides/dev-setup.md#4-tests-and-checks)). In the Claude Code sandbox the end-to-end tests still can't run (Edge can't start there).

**Trial 1 prepared (2026-12-07, not run):** boat sign-in with Entra client credentials (decision #32): the `POST /api/boat/trial-echo` endpoint, `BoatTokenValidator`, the Entra Bicep (`Infra/entra/boatIdentity.bicep`) and `scripts/trial1-get-token-and-call.sh`. The steps Navin approves are in [plan/trials.md](plan/trials.md#trial-1-boat-sign-in-through-the-sites-api).

**In progress:** Phase 0a is done (pushed 2026-12-07; CI's first run checks it). **Next: Phase 0c's `architecture/architecture.md`, then the first production Bicep** (trials 1–2 run on the real resources, decision #28).

**Done**
- Requirements collected: [product/requirements.md](product/requirements.md) (DRAFT, about 140 requirements with IDs).
- Technology proposal: [architecture/tech-stack.md](architecture/tech-stack.md) (DRAFT).
- Decision log started: [decisions/README.md](decisions/README.md) (decisions #1–29).
- Docs reorganised. Shannon's PDF copied to `design/concepts/`.
- Project rules for Claude Code written: [`.claude/CLAUDE.md`](../.claude/CLAUDE.md), adapted from paisa.
- MCP connectors **working** (checked 2026-12-07): `microsoft-learn` and `playwright` in `.mcp.json`, and `azure` in local scope, read-only. VS Code launches Claude through `~/.local/bin/claude-vscode-wrapper`, which supports the latest extension.
- Mac cleaned up: one Claude Code installation (Homebrew), the Xcode leftovers removed, and stale lines removed from `~/.zshrc`.
- First commit pushed to `main` on 2026-12-07 (docs, CLAUDE.md, `.mcp.json`, `.claude/apple/`, `.gitignore`, `.nvmrc`, Shannon's PDF).
- Execution plan drafted: [plan/plan.md](plan/plan.md) (DRAFT): phases 0–6, milestones M0–M6, what counts as done, and the Phase 0 task list. Order (decision #23): public face → accounts and publishing → **logbook** → boat link → stats and timelapse → alarms → crew and cameras, with placeholder boat data until live data arrives.

**Next steps**
1. Navin reviews the requirements and tech-stack drafts.
2. ~~Pending proposals~~: decided 2026-12-07. Node 24 and Astro with React islands for the front end, and **C# on .NET 11 (isolated worker)** for the back end (decision log #17–19).
3. ✅ First commit, on `main` (decision #22). Still to decide: the **LICENSE** (currently MIT), because the repo also holds Shannon's designs and personal photos.
4. Navin reviews [plan/plan.md](plan/plan.md).
5. ✅ **Phase 0a: solution skeleton (2026-12-07)**, by three agents in parallel, then System.CommandLine (decision #27) and paisa-style date versions. 105 .NET tests and 10 site tests pass; NashaWeb serves the site and `/api/health` on **port 7180** (7080 is held by Claude Code), checked in light and dark with Playwright; an independent review found no serious problems. **Still open:** `func start` for NashaFn (needs an allowlist entry).
6. **Next:** `architecture/architecture.md` (components, data model, security model, the boat check-in contract).
7. Then the first production Bicep (the Phase 0c resources in [tech-stack §6](architecture/tech-stack.md#6-azure-layout), names per decision #29), with trials 1–2 run on those real resources. **Navin approves the `what-if` preview before anything is created.**

**Tool setup** (done step by step, 2026-12-07)
- ✅ Node 24.23.0 through nvm, pinned in `.nvmrc`. pnpm 12.26.0 through corepack.
- ✅ Bicep CLI 0.49.2 (`~/.azure/bin/bicep`, used by `az deployment`).
- ⏸ Command Line Tools: **deferred** (2026-12-07). Software Update offers none for the seed build, and the project doesn't strictly need them (.NET and the front-end packages ship prebuilt binaries). Install them only if a native npm build or a Homebrew source build fails.
- Note: downloads from this Mac often fail on the first try and succeed when retried (pnpm, Bicep).

**Waiting on Navin, outside the project**
- Install the Command Line Tools (`xcode-select --install`, or the download that matches the seed build). The current `/Library/Developer/CommandLineTools` holds only an SDK.
- Rotate the Azure Storage key that's in plain text on line 1 of `~/.zshrc`, and move it out of that file.
- Get Shannon's vector design files (D4) and full-resolution photos (L5).
- Add domains to the Claude Code allowlist as they're needed (see [tech-stack §9](architecture/tech-stack.md#9-claude-code-setup)).

## How the docs are organised

| Folder | What goes in it |
|---|---|
| [`product/`](product/) | **What** we're building and why: requirements, user-facing behaviour |
| [`architecture/`](architecture/) | **How** it's built: technology, components, data model, security, contracts with the boat |
| [`decisions/`](decisions/) | **Decision log**: what was decided, when, and why, including the options we rejected |
| [`plan/`](plan/) | **When**: the execution plan, phases and milestones, and trial results |
| [`guides/`](guides/) | **How to work on it**: developer setup, conventions, testing |
| [`runbooks/`](runbooks/) | **How to operate it**: deploying, rotating certificates, what to do when alarms fail |

**Conventions**
- Every document starts with a **Status** line: `DRAFT`, `IN REVIEW`, `APPROVED` or `SUPERSEDED`, plus the date it was last updated.
- Requirements have **IDs** (for example `S2`, `T6`, `CR4`). Other docs cite these IDs rather than repeating the text.
- Significant decisions get an entry in the [decision log](decisions/README.md) as soon as they're made.
- Link between documents with relative links, so the links work on GitHub and in VS Code.

## Documents

| Document | Status | Summary |
|---|---|---|
| [Requirements](product/requirements.md) | DRAFT | All requirements, with IDs: access, brand, landing page, content, location privacy, logbook, maintenance, alarms, boat link, cameras, crew, data, platform, later phases, open questions |
| [Architecture](architecture/architecture.md) | DRAFT | Components, request flows, the data model (Cosmos containers, blob containers), the security model, and the boat check-in contract |
| [Technology and tools](architecture/tech-stack.md) | DRAFT | The technology stack, repo layout, Azure layout, CI/CD, local development tools, Claude Code setup, trials to run first |
| [Boat data on the site](architecture/boat-data.md) | DRAFT | The front end's `BoatDataSource` contract, the `PlaceholderBoatData` rules ("Sample data", a fictional track far from the boat), and the stats bar and timelapse teaser |
| [Site plumbing](architecture/site-plumbing.md) | DRAFT | Canonical addresses, link previews, sitemap, the Static Web Apps config (CSP, caching, 404), the analytics recommendation (Q16) and the privacy policy page (Q17) |
| [Site design](architecture/site-design.md) | DRAFT | The site's look: colour tokens and their contrast in light and dark, type, the theme switch, interim wordmark and emblem, photos, and the landing-page sections |
| [Decision log](decisions/README.md) | Live | Decisions made so far, with the reasons |
| [Developer setup](guides/dev-setup.md) | DRAFT | Setting up a Mac from scratch, running NashaWeb, the site, NashaFn and the tests, and what CI checks |
| [Deploying and publishing](runbooks/deploy.md) | DRAFT | Operating the Azure infrastructure: routine Bicep deploys with what-if, rebuilding from nothing (two-pass deploy, email verification, the bare domain), CI's OIDC identity, DNS ownership, rollback, Key Vault and Cosmos recovery, troubleshooting |
| [Parallel work with agents](plan/parallel-work.md) | DRAFT | How each phase is split into streams for agents working in parallel, what stays in the main session, and the rules agents follow |
| [Execution plan](plan/plan.md) | DRAFT | Order of work: phases 0–6 with milestones, what counts as done, the Phase 0 task list, and the inputs needed from Navin by phase |
| [Trials](plan/trials.md) | DRAFT | Trial questions, setup, the exact steps to run and the results. Trial 1 (boat sign-in with Entra client credentials through the site's `/api`, decision #32) and trial 2 (sign-in with an External ID email code, roles from Entra app roles, decisions #34 and #35) are prepared, not run |

## Source material
- [Shannon's design concepts](../design/concepts/50%20Nasha%20Exterior%20Graphics.pdf): **page 4 is the chosen design**. Pages 6 and 7 must never be used.
- `design/`: design assets. **Still needed:** Shannon's original vector files (requirement D4) and full-resolution photos (L5). They go in `design/brand/` and `design/photos/`.
