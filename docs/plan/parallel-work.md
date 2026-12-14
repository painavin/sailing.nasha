# SV Nasha: parallel work with agents

> Status: **DRAFT for review** (2026-12-13).
> Goes with the [execution plan](plan.md), which owns the order of phases. This doc owns **how the work inside each phase is split between agents**, and the rules agents work by.

## 1. The rule

**If a phase step can be split into streams for several agents, it is done by agents working in parallel. Small work is done in the main session.** (Navin, 2026-12-07; [CLAUDE.md](../../.claude/CLAUDE.md#working-with-agents).)

Work counts as **small**, and stays in the main session, when any of these is true:
- It's a handful of files in one folder, or a few tool calls.
- It's a **shared contract** that other streams build on: records, interfaces, Cosmos containers, the API's shape, design tokens. One author keeps it consistent.
- It needs back-and-forth with Navin, for example a design choice or anything in Azure.
- It's integration: merging streams, running the full build and tests, updating the status section.

## 2. How every phase step runs

Each step follows the same four stages. Only stage 2 runs in parallel.

| Stage | Where | What |
|---|---|---|
| **1. Contract** | Main session | Write the shared records, interfaces and folder layout the streams build on, and get them building. Each stream's brief lists the files it owns and the contract files it may **not** change. |
| **2. Streams** | Agents, in parallel | Each agent works in **its own git worktree** (`isolation: "worktree"`), so concurrent builds don't collide in `Build/` and agents don't edit each other's files. |
| **3. Integrate** | Main session | When Navin says so, for that branch: `git merge agent/<title>` into `main` (decision #22), resolve conflicts, then run `scripts/check.sh` on the result (details below the table). |
| **4. Review** | A separate agent | An independent review of the merged change that hasn't seen the authors' reasoning. **Required** for safety-critical code (alarms, the watchdog, commands, certificates) and for anything that decides visibility or location privacy. |

**Stage 3, integrate (details of the table row above):**
- Run `scripts/check.sh` on the result: everything CI checks.
  - Inside the Claude Code sandbox: `scripts/check.sh --skip-e2e`, then the end-to-end tests with `NASHA_E2E_SERVERLESS=1 pnpm exec playwright test` in `Webs/NashaSite` ([dev-setup §4](../guides/dev-setup.md#the-serverless-harness)).
- **Keep a worktree and its `agent/<title>` branch after its changes are merged into `main`**, so the agent can be resumed for follow-ups (Navin, 2026-12-10).
  - Merged branches are never pushed, so they are harmless.
  - Delete them (`git worktree remove <path>`, then `git branch -D <branch>`) only when Navin says that stream is done.

**Inspecting the change (Navin, 2026-12-13).** When an agent has finished work that has something to look at (a page, a route, a tool), a local server runs on the agent's branch and its URL goes in the report, so Navin inspects it before anything is staged or merged into `main`.
- The agent starts the server from its own worktree (after building what it serves, for example `pnpm build`), on the port its brief gave it, and puts the URL in its final report. If the agent cannot leave a server running after it finishes, the main session starts it from the agent's worktree and gives Navin the URL.
- The server points at the main checkout's local database (`Nasha__Storage__SqlitePath` with the absolute path of `<repo>/.nasha-data/localdb/nasha.db`), because a worktree's own `.nasha-data/` is empty. Local data only, never `--env prod`.
- After every further change on that branch the server is restarted (the old one stopped first), and the URL is given again. Staging or merging into `main` happens only when Navin says so.
- Every brief for work with something to inspect says this, and names the port.

**One worktree per agent, always**
- (Navin, 2026-12-09): every agent, including a single agent working alone, runs in its own git worktree (`isolation: "worktree"`), never in the main tree.
- Each agent works on its own branch `agent/<title>` (the title is the work it is assigned), commits there, and never touches `main` (Navin, 2026-12-11). The main session merges a branch into `main` only when Navin says so, runs the full checks, and keeps the worktree and branch until Navin says the stream is done. Pushing is a separate approval.
- Because a worktree starts from the last pushed commit, the agent's first steps are to rename its branch to `agent/<title>` and `git merge --ff-only main` to pick up local commits.
- Give each agent its own ports and `.nasha-data/localdb` database.

**What every agent's brief contains:**
- The goal and requirement IDs.
- The folders and files it owns.
- The contract files it must not change (if it needs a change, it stops and reports back).
- What counts as done (the build and test commands from [plan §3](plan.md#3-what-done-means-for-every-feature)).
- The doc for its subsystem, which it updates.

**Progress reporting (Navin, 2026-12-08).** Every brief makes the agent plan first and report as it goes:
- Break the work into 3 to 8 steps, each with a weight in multiples of 10 that adds up to 100%. Weights measure planned effort, not time, and the agent gives no hour estimates.
- Write the plan to `.claude/progress/<stream>.md` (gitignored; never committed).
  - **Tick a step the moment it finishes, and before starting the next one:** an unticked step counts as not done, and the file is how Navin and the main session see progress.
  - Agents often can't send messages, so the file is the channel that always works.
  - Every brief repeats this rule in one line.
- After each step, send one line to the main chat, for example `A: step 3/6 done, 60% — role matrix tests passing`. Say so when the plan changes.
- Report a blocked edit or a permission denial at once, with the path, and never work around it.
- The main session doesn't reply to progress lines unless something is wrong. For a status table it reads the progress files.

**What agents never do:**
- Create, change or delete Azure resources. Agents write Bicep and trial code; deploying happens in the main session after Navin approves.
- Push, commit to `main`, or merge its branch. An agent commits only on its own `agent/<title>` branch; the main session merges when Navin says so.
- Change the sandbox, the allowlists or permission settings.
- Edit `docs/plan/open-items.md` (Navin, 2026-12-11). Every branch that touched it conflicted at merge. An agent puts its open questions, leftovers, status and follow-ups in its final report, one line each with the file and line where it applies, and the main session puts them on the list. Every brief says so in one line.
- Weaken a safety alarm, change who receives alerts, or loosen a visibility or privacy rule.

**Practical limits:**
- **At most 3–6 agents at once.** More than that costs more to brief and merge than it saves.
- **Only one stream runs servers on the fixed ports** (NashaWeb on 7180, Astro on 4321). Other streams test through `dotnet test` and Vitest, or are given their own ports in their brief.
- **Downloads often fail on the first try on this Mac.** Briefs tell agents to retry `pnpm install` and `dotnet restore` once before reporting a failure.
- **Agent worktrees start from the last pushed commit (`origin/main`), not from local commits.** Found in Phase 0a: the contract commit wasn't pushed, so the agents' worktrees didn't have it.
  - Push the contract commit before launching agents, or tell each agent to bring the files in with `git checkout <commit> -- <files>`.
- **Worktrees in the Claude Code sandbox are untested.** The first fan-out (Phase 0a) checks them. If they don't work, agents share the main tree and own separate folders, and only the main session runs builds.

## 3. Streams by phase

The tables below say what's done in the main session first (the contract), which streams then run in parallel, and what must wait. Requirement IDs are in [requirements.md](../product/requirements.md).

### Phase 0a: solution skeleton

| | Work |
|---|---|
| **Main session first** | Root files: `global.json`, `Common.targets`, `Directory.Packages.props`, `Nasha.sln`, `.editorconfig`. The project names and folder paths that every stream uses. |
| **Stream A: .NET** | NashaLib (`Result<T>`, `Visibility`, `TimeProvider`), NashaApi (`/api/health`), NashaWeb, NashaApp, NashaFn, `Tests/NashaLib.Tests` |
| **Stream B: site** | `Webs/NashaSite`: Astro, React, Tailwind, strict TypeScript, Vitest, the placeholder page, the `/api` proxy |
| **Stream C: tooling** | GitHub Actions CI, Dependabot, gitleaks, `.vscode/`, `guides/dev-setup.md` |
| **Main session after** | Integrate, then check that NashaWeb serves the built site and that `func start` works. |

### Phase 0b: trials

All six trials are independent of each other. **Agents write the trial code, Bicep and test scripts in parallel, and the main session deploys them after Navin approves.**

| Stream | Trial | Navin's part |
|---|---|---|
| A | 1. Boat sign-in with Entra client credentials (decision #32) | Approving the Entra registrations and the app-settings deploy |
| B | 2. Static Web Apps + Entra External ID | Creating the External ID tenant and the Google and Apple sign-in apps in the portal |
| C | 3. Magick.NET with HEIC on Flex Linux | Supplying a few iPhone HEIC photos |
| D | 4. Cosmos DB: full-text search and how much telemetry it takes in | — |
| E | 5. Astro rebuild on publish | — |
| F | 6. Map tiles: desk research on cost and looks, plus a MapLibre demo page | — |

Trials 1 and 2 shape the architecture, so they go in the first wave. The rest can wait for a second wave.

### Phase 0c: architecture and the production environment

| | Work |
|---|---|
| **Main session first** | `architecture/architecture.md`: it is the contract for every later phase, including the boat check-in contract. Also `Infra/main.bicep`, with its module list and parameters. |
| **Stream A: data and storage Bicep** | Storage, Event Grid system topic, Cosmos DB (free tier), Key Vault |
| **Stream B: hosting Bicep** | Functions app (Flex), Static Web Apps, Application Insights and Log Analytics, budget alerts, the DNS module scoped to `sub-paid` |
| **Stream C: pipeline** | OIDC sign-in, the deploy-to-production workflow with approval for Bicep changes, `runbooks/deploy.md` |
| **Main session after** | The `what-if` preview, deploying after Navin approves, then the `what-if` checks in plan §4 0c |

### Phase 1: public face

| | Work |
|---|---|
| **Main session first** | Design tokens from page 4 (colours, gradients, type scale), the shared page layout, and the `PlaceholderBoatData` interface ([plan §1, point 5](plan.md#1-principles-for-the-order-of-work)) |
| **Stream A: landing page** | The page's visual design and sections (L1–L3, L5–L7, L10, L11). **One agent owns the look**, so the page stays coherent. It uses the `frontend-design` skill. |
| **Stream B: meanings and fonts** | The meanings component in its scripts, right-to-left layout, and fonts trimmed to the characters needed (L4, L12) |
| **Stream C: site plumbing** | Sitemap, link previews, analytics without cookies, privacy policy page, image formats and sizes (Q14–Q17) |
| **Stream D: domain** | `sailingnasha.com` and `www` over HTTPS on the production static web app (Q10) |
| **Stream E: placeholders and tests** | `PlaceholderBoatData`, the stats bar and timelapse placeholders labelled "Sample data", the Playwright and axe-core harness (Q13) |
| **Review** | Accessibility and contrast review of the whole page in both the light and dark themes (teal on white) |

### Phase 2: accounts and publishing

| | Work |
|---|---|
| **Main session first** | The signed-in user and roles, the visibility check that every endpoint uses, the audit-log interface (X4), Cosmos containers for content, and the OpenAPI to TypeScript client pipeline |
| **Stream A: accounts** | Entra External ID sign-in (email code, decision #34), recovery, sessions, backup owner, development sign-in, admin screens for users (A1–A7, A9, Q5) |
| **Stream B: blog and journal** | API and screens, TipTap editor, drafts, scheduling, autosave, hold until departure, RSS, rebuild on publish (B1–B3, B5–B7) |
| **Stream C: email** | Azure Communication Services, SPF, DKIM and DMARC, sign-up and unsubscribe, the contact form, consent records (B4, Q10, Q17, LP16) |
| **Stream D: photos** | Direct uploads that resume, HEIC conversion, thumbnails, stripping photo location, the Event Grid blob trigger (F2, F3, F7, S7) |
| **Main session** | Small items: consent per person (A10), time zones per user (Q3) |
| **Review** | Security review of sign-in, and a visibility check that no Private content can be read without permission |

### Phase 3: logbook

| | Work |
|---|---|
| **Main session first** | Records and Cosmos containers for projects, tasks, maintenance entries, equipment and documents; how they link to equipment; the reminder interface |
| **Stream A: projects** | Projects, tasks, the dashboard (P1–P3) |
| **Stream B: maintenance** | Maintenance log, schedules by date or engine hours per engine, templates, the Lagoon 42 inspection list (P4, M1, M3–M6). The due-date rules are a tested state machine in `NashaLib/Domain`. |
| **Stream C: equipment and documents** | Equipment register, documents, expiry dates, "The Boat" page (F1, F4–F6) |
| **Stream D: reminders** | Email and Pushover at normal priority for everyday updates (N2) |
| **Second wave** | **Stream E:** ship's log and search across all content (P6, P7). **Stream F:** export, the printable logbook and sale package, backups and their restore test, backups outside Azure (X1–X3, X5). Both need the first wave's content types to exist. |

### Phase 4a: boat link and location

| | Work |
|---|---|
| **Main session first** | Signal K delta records, the telemetry storage layout, and the real data source behind the `PlaceholderBoatData` interface |
| **Stream A: device credentials** | Device app registrations, `NashaApp device add/revoke`, token checks on every check-in, credential-expiry warnings (T3, T9). Safety-critical. |
| **Stream B: check-in and ingestion** | The check-in endpoint, late and duplicate data, choosing what's recorded, keeping raw data for a limited time (T2, T4, T5, T8, T10) |
| **Stream C: simulator** | `NashaApp simulate` and the recorded Signal K data it replays (Q12) |
| **Stream D: passages** | Passage detection as a state machine, naming, trip summaries, engine hours from Signal K, GPX export (P5, M2, X1) |
| **Stream E: location privacy** | Regions, hysteresis, release after departure, privacy zones, owner override, AIS reminder, share links, and admin screens for privacy zones (S1–S6, S10, S11, Q5) |
| **Stream F: charts** | History charts with notes, and the maps chosen in trial 6 (T11) |
| **Main session after** | Switch every screen from placeholders to the real data, and remove the "Sample data" labels |
| **Review** | Device token checks (safety) and location privacy (privacy) |

### Phase 4b: stats and timelapse

| | Work |
|---|---|
| **Main session first** | The records for stats and for simplified tracks |
| **Stream A: stats** | Stay detection and lifetime stats (S8), the stats bar (L9) |
| **Stream B: timelapse data** | Simplified tracks computed in advance for each passage and season, with the privacy rules applied (S9) |
| **Stream C: timelapse screen** | deck.gl `TripsLayer` replay, controls, photos and journal entries on the map, the season timelapse on the landing page (S9, L8) |
| **Stream D: boat sections** | Live, Journal, Logs, Stats and Timelapse sections (Q9) |
| **Review** | Privacy check of public replays |

### Phase 5: alarms and commands

| | Work |
|---|---|
| **Main session first** | The alarm state machine's shape (state, event, time → actions), alarm event types, and the delivery interface. These are safety-critical, so they get the most care. |
| **Stream A: alarm engine** | Severity, hysteresis, acknowledgement, escalation, quiet hours, history (N5) |
| **Stream B: delivery** | Pushover emergency priority to both phones, pluggable delivery, an alarm when delivery fails (N1–N3) |
| **Stream C: alarm rules** | Each alarm type and the context-aware rules (N4, N4a), alarms raised on the boat (N6), boat gone silent and offline on purpose (N7, N8), each with a simulator scenario |
| **Stream D: float plans and emergencies** | Float plans, the Lookout role, the emergency information page (N9, A8, N12) |
| **Stream E: storm watch** | National Hurricane Center forecasts against the boat's position and planned destination (N10) |
| **Stream F: commands** | Commands with expiry, an ID so repeating has no effect, the audit trail, wanted state compared with reported state (T6, T7) |
| **Second wave** | **Stream G:** the weekly test alarm and monitoring of the site itself (N11, Q6), once delivery and the engine are merged |
| **Review** | **Required:** an independent review of every alarm and command change and its tests, before M5 |

### Phase 6: crew and cameras

Crew and cameras don't depend on each other at all.

| | Work |
|---|---|
| **Main session first** | Crew records and how they're encrypted; camera modes and the short-lived viewing pass |
| **Stream A: crew pages and applications** | "Sailing with us" pages, application form, onboarding steps (CR1–CR3, CR6) |
| **Stream B: signing and crew data** | Signing documents, PDFs, encryption, automatic deletion (CR4, CR5) |
| **Stream C: camera control** | Modes, changes taking effect within seconds, automatic shut-off, limits, snapshots (C1–C3, C5–C8) |
| **Stream D: streaming** | Our relay for Crew and Private streams, and YouTube Live for Public (C4, C10) |
| **Review** | Privacy review of crew data and camera modes |
