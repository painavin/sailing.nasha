# SV Nasha - Claude Development Instructions

SV Nasha (sailingnasha.com) is the website, logbook and boat-monitoring system for a 2020 Lagoon 42 catamaran. Its hailing port is Seattle, WA, and it is currently in **Florida**. The name comes from **Na**vin and **Sha**nnon. This project carries alarms and remote commands for a real boat, and it publishes information about real people, so **safety and privacy rules outrank convenience**.

## Read the Docs First
- **Start every session at `docs/instructions/open-items.md`** (Navin's rule, 2026-12-11): the numbered list of what is open and who each item waits on. Say which item you are working on. Anything not on the list is a tangent: add it to the list first, and when it is finished return to the next item (the rules for the list are at its top). Keep the list current as work lands, with item numbers that never change. Agent findings go on the list before the reply (Navin's rule, 2026-12-11): every unresolved finding, follow-up or decision an agent reports becomes an item, and the reply says "added as #N".
- Then read **`docs/README.md`**: its "Current status and next steps" section, then the table of contents. Update that status section at the end of each working session.
- Features are in `docs/features.md`: for each, its status, who sees it, what it does, **why** (with the options that were rejected, and the date) and a link to its architecture document. The flow is feature, then architecture document, then code and tests. Name the feature in commits and briefs; don't copy its text.
- Technology choices are in `docs/architecture/tech-stack.md`. The reasons are the Why lines of the features. **Don't reopen a recorded why without Navin.** If something contradicts it, raise it with Navin. If Navin changes it, add a dated note to the feature and keep the old reasoning under a "Was:" line; never edit it silently.
- Before changing a subsystem, read its doc. When the doc and the code disagree, the code is the truth: fix the doc in the same change.
- A subsystem with no doc gets one the next time you work on it.

## Documentation Requirements
- Update the docs in `docs/` as part of every code change, not afterwards. New docs go in the right folder (`architecture/<code area>/` (one sub-folder per top-level folder of `Libs/NashaLib`, plus `site/`; only `architecture.md` and `tech-stack.md` sit at the top), `instructions/`, `guides/`; `docs/features.md` sits at the docs root) and are added to the table of contents in `docs/README.md`.
- Every doc starts with a **Last updated** line with the date it was last changed.
- **When a feature is dropped, remove every trace of it from the docs, as if it had never existed** (Navin, 2026-12-16): the entry, mentions, links, tables and "was dropped" notes. There is no "Dropped" section. Settings, code and generated docs that still carry it are reported and handled in the same change.
- Include specific file paths, examples and implementation details.
- State a tunable value (a constant, a default, a threshold or limit) **in one doc only**, the one that owns it. Elsewhere, name it and link to it.
- Link between docs with relative links.

## Standard First (Navin's rule)
- **Use standard libraries, standard packages and the platform's own offerings instead of rolling our own.** Before building something (auth, roles, crypto, caching, scheduling, storage patterns), check whether Azure, Entra, .NET or the framework already provides it, and use that. Example: roles are Entra app roles, not our own store.
- Build our own only when the standard option can't meet a stated requirement. Say which feature need it can't meet, and record the choice in that feature's Why line.

## Repository Structure
Same layout as `~/projects/paisa`. Details are in `docs/architecture/tech-stack.md` §2.
- `Apps/NashaApp`: CLI. `Apps/NashaWeb`: local ASP.NET Core host (port 7180) serving the built site and `/api`.
- `Libs/NashaLib`: all logic, in the folders `Domain/` (pure rules, no I/O), `Storage/`, `Notify/`, `Boat/`, `Commands/` (one class per CLI verb).
- `Libs/NashaApi`: API operations, independent of the host. **No Functions SDK references.**
- `Webs/NashaFn`: Azure Functions (.NET 11 isolated, Flex Consumption). These are thin triggers, timers and Durable orchestrations that call into NashaApi and NashaLib.
- `Webs/NashaSite`: Astro + React islands front end (TypeScript, Node 24).
- `Tests/`, `Infra/` (Bicep), `Build/` (all build output, set by `Common.targets`; gitignored).
- **Hosts stay thin.** If logic is creeping into NashaFn or NashaWeb, move it into NashaLib or NashaApi.
- **Timers and Durable workflows run only in NashaFn.** NashaWeb never runs scheduled jobs. Locally, use `NashaApp job run <name>`.

## Safety-Critical Code
This covers alarms, the watchdog, escalation, float plans, anchor watch, commands to the boat, and checking the boat's credentials.
- Write the logic as **plain state machines in `NashaLib/Domain`**: *(state, event, time) → next actions*. They take an injected clock and do no I/O. Durable orchestrations and timers only drive them.
- **Every change to safety logic comes with xUnit tests**, including the edge cases: a missed acknowledgement, a late or duplicate event, a clock jump, the boat going offline, and a value sitting right on the threshold.
- **Fail loudly, never silently.** If an alarm can't be delivered, that is an alarm too. Don't catch and swallow exceptions on alarm or command paths.
- **Never weaken or disable a safety alarm**, and never change who receives alerts, as a side effect of other work. These change only when Navin explicitly asks.
- Every command sent to the boat **expires**, carries an ID so that repeating it has no extra effect, and is written to the audit log.
- Boat requests carry an Entra access token. Validate it with the standard libraries (Microsoft.IdentityModel's `JsonWebTokenHandler` with the tenant's OpenID Connect metadata, in `BoatTokenValidator`): issuer, audience, expiry, the `Boat.CheckIn` role and an allowed device client id. **Never accept a request merely because a token was presented**, and never hand-roll token or crypto checks.

## Privacy and Security
- **Visibility is by area and role**: each area has a fixed list of roles that can see and edit it, checked **on the server for every request**, with Static Web Apps route rules gating the pages. Money (budgets, costs, invoices) and documents are Editor and Owner only. Hiding something in the UI isn't access control.
- **Location privacy:**
  - The public sees only past passages as lines of recorded GPS fixes, after the delay, never the current position.
  - Never add random jitter to positions.
  - Exact places become public only after departure, with the agreed delay. A delay of 00:00 switches the public privacy rules off: a deliberate choice by the owner, never a default and never changed as a side effect.
  - While the rules are on, privacy zones are always trimmed out.
  - Public camera, journal and photo features must not get around these rules.
- **Public photos are stripped of GPS and EXIF** (Navin, 2026-12-16): post photos are re-encoded in the browser at upload, which drops location and metadata, because a post's audience can change to public later. Photos for any other audience are not required to be stripped. The browser's note-photo pipeline strips by default and keeps its single `NOTE_PHOTO_METADATA` switch for the logbook.
- **Never commit secrets** (keys, tokens, connection strings, certificates or private keys) or **people's personal data** (crew passports, medical details, emails). Use Key Vault and `local.settings.json` (gitignored), and use managed identity rather than keys.
- **Development sign-in in NashaWeb must never run against production data.** `NashaApp` actions on production need `--env prod`, Navin's own Azure sign-in and a confirmation. Don't create anything that bypasses this.
- **Don't change the Claude Code sandbox, the domain or tool allowlists, or permission settings.** If something is blocked, say what was blocked and let Navin decide.
- The Azure MCP server is **read-only**. Nothing changes Azure resources except Bicep through the pipeline, unless Navin explicitly asks.

## Code Style (C#)
- `net11.0`, `<Nullable>enable</Nullable>`. Treat warnings as errors in NashaLib and NashaApi.
- **Comments are one or two lines.** Explain the non-obvious *why*; never restate what the code does.
  - If a comment is longer than the code beneath it, cut it. The reasoning belongs in the commit message and in `docs/`; the comment gets the conclusion only.
  - A `<summary>` that just paraphrases the method name adds nothing, so delete it.
  - Keep the standard file header (Module Name / Abstract / Author) short.
  - Cite the architecture document and section in the file header's `Reference` block (one path per line, for example `docs/architecture/tracking/gps-fix-privacy.md section 9`), not in comments. Tests cite it in their header too, never in a test name.
- **Write the type, not `var`** (Navin's rule, 2026-12-11). Use `var` only where it is necessary: anonymous types, types that cannot be written (a lambda or a tuple projection with no clear name), or `await using`/`using` forms that need it. Everywhere else name the type (`List<Segment> segments = ...`, `string name = ...`; use target-typed `new()` where the type is on the left). `.editorconfig` enforces it.
- **Never use `i` or `j` as loop variables.** Name them for what they index: `gpsFixIdx`, `passageIdx`, `alarmIdx`.
- **Say "GPS fix" for a position report, never a bare "fix"** (Navin's rule, 2026-12-11), so it is never confused with a bug fix. Code: `GpsFix`, `gpsFix`, `gpsFixes`; files and URLs: `gps-fix`; prose and text shown to people: "GPS fix". The stored sequence stays the "position log". Stored and wire names that already say `fix` stay until a rename is approved.
- Use **dependency injection** (`Microsoft.Extensions.DependencyInjection`) in every host. Don't create services by hand inside the logic.
- Use **async all the way down**, with a `CancellationToken` on every I/O and long-running method. No sync-over-async.
- Return **`Result<T>` for expected failures** (validation, not found, forbidden, the boat being offline). Exceptions are for bugs and infrastructure failures.
- Use **`IOptions<T>` configuration with validation at startup.** No reading environment variables directly in the logic.
- Use **records** for immutable data: API contracts, Signal K deltas, events.
- **Always use `DateTimeOffset` for dates and times**, stored and sent in UTC; never `DateOnly`, `DateTime` or date strings, except where a standard library's API requires `DateTime` (for example IdentityModel's token lifetimes). The site shows them in the **boat's** local time zone, which changes as she cruises.
- **Options pattern:** a method with 4 or more parameters gets an options class. Required values go in the constructor; optional ones are properties with sensible defaults, set with property initialisers.
- Prefer small constructors plus property initialisers over many constructor overloads.
- When you change a signature or a pattern, **update every caller in the same change**. Search for all of them first.

## Code Style (Front End)
- TypeScript in strict mode. Astro builds static pages, with React islands only where the page is interactive.
- **Private and Crew content is never built into static pages.** It's fetched from the API after sign-in.
- The API client is **generated** from NashaApi's OpenAPI document. Never edit the generated files by hand.
- **Brand:** follow page 4 of Shannon's design (`docs/site-design/concepts/`). **Never use pages 6 and 7** (the red, orange and purple scheme).
- **Light and dark themes** on every page and component. Follow the visitor's device setting by default, offer a switch, and check contrast in both themes.
- **Accessibility to WCAG 2.2 AA**: keyboard use, reduced-motion support, and contrast (teal on white often fails).

## Thoroughness and Completeness
- **Before a change that touches many files, find every file of that type** (for example `**/*.cs`, `**/*.astro`, `**/*.bicep`) and make a checklist of the affected files before starting.
- Check that the change is applied the same way across all similar files: every endpoint gets its area's role check, every page gets the shared layout, every alarm type gets its tests.
- Before creating a file, look at the similar files and follow their naming and placement.

## Build, Test and Change Management
- **Always run `dotnet build -m:1` at the solution root after changes**, before reporting the work as done. Report the result honestly; if it fails, say so and show the output.
  - `-m:1` is required: without it, MSBuild's worker nodes try to open a socket that the Claude Code sandbox blocks, and the build hangs, then fails with 0 errors.
- **Run long-running commands in the background** (`run_in_background`): builds of the whole solution, test runs, deploys, uploads, servers. The chat stays interactive, and you're told when they finish.
- **Before handing over, run `scripts/check.sh` at the repo root**: everything CI runs, in CI's order. Inside the Claude Code sandbox, run `scripts/check.sh --skip-e2e` and say plainly what wasn't run (the end-to-end tests). **Navin runs the full `scripts/check.sh` before pushing.** A rule every built page must follow gets a check in `Tests/NashaSite.Tests/dist-tests/`.
- Front-end changes: `pnpm build` in `Webs/NashaSite`. NashaWeb serves the built `dist/`.
- Track multi-step work with a todo list, and mark each item done as soon as it's finished.
- **Committing and pushing is Navin's call.** Build and verify, then hand over. **For now, commit directly to `main`** (Navin's choice). Branches and pull requests come in once the code matures.
- Updating the docs is the last step of every feature.

## Definition of done
A feature is done only when all of these hold (the commands are in [dev-setup §4](../docs/guides/dev-setup.md#4-tests-and-checks)):
- `scripts/check.sh` passes, end-to-end tests included (see Build, Test and Change Management).
- Safety logic has xUnit tests for its edge cases (see Safety-Critical Code).
- Every new endpoint checks its area's roles on the server and has a test that a role outside the list can't read or edit it.
- Anything shown publicly has been checked against the location-privacy rules and photo-location stripping.
- New pages pass the axe-core check and work with a keyboard, **in both the light and the dark theme**.
- It works locally through NashaWeb and, if it depends on Azure, in production.
- The docs in `docs/` are updated, and the status section of `docs/README.md` says what changed.
- Order of work: prove a risky assumption with a trial first (`docs/instructions/trials.md`), and build every boat-facing feature against `NashaApp simulate` before the real boat.

## Working with agents
- **If a step can be split into streams, agents do it in parallel. Small work stays in the main session** (Navin's rule, 2026-12-07). The streams for each phase, what counts as small, and the briefing rules are in `docs/instructions/parallel-work.md`.
- The main session always does the **shared contract** first (records, interfaces, containers, tokens). **A separate integration agent does the integration** (Navin's rule, 2026-12-16): it merges the streams' branches into a new branch (never `main`), removes the stubs and temporary members they left, regenerates the generated files, hooks the pieces together and runs the full build and checks, and the main session reads its report. A **separate review agent** then reviews the result. Review is required for safety-critical, visibility and location-privacy code.
- **Every agent works in its own git worktree and on its own branch** (Navin's rule, 2026-12-09, branches added 2026-12-11; launch with `isolation: "worktree"`). Never run an agent in the main working tree, and never ask an agent to edit files there.
  - **The branch is named `agent/<title>`**, where `<title>` is a short kebab-case name of the work the agent is assigned (for example `agent/passage-visibility`, `agent/settings-export-import`). The agent's first step is to rename its worktree branch to that name (`git branch -m agent/<title>`) and to say it in its first progress line. One branch per assignment; a follow-up to the same assignment stays on the same branch.
  - A worktree starts from the last **pushed** commit (`origin/main`), not from local commits. The agent's second step is `git merge --ff-only main` to pick up the local `main`, and the brief says so when the work builds on unpushed commits.
  - **The agent commits its own work on its branch** (small commits are fine), runs its checks there and finishes the work there: code, tests, docs. It never commits to `main`, never merges into `main`, and never pushes any branch. Its report names the branch, its last commit and the output of `git diff --stat main...agent/<title>`; no patch files.
  - **The merge of several agents' branches into a new integration branch is done by an integration agent** (Navin's rule, 2026-12-16), in its own worktree, when he asks for it; it never merges into `main` and never pushes. If a permission check refuses it a deletion, it stops and reports.
  - **The main session merges a branch into `main` only when Navin says so, for that branch** (Navin's rule, 2026-12-11): `git merge agent/<title>`, conflicts resolved in the main session, then the full checks. Navin's merge instruction covers that merge commit; pushing is a separate approval. Until then the main session may read the branch (`git diff main...agent/<title>`) and review it, but never merges it unasked.
  - **Keep an agent's worktree and branch after its work is merged**, so the agent can be resumed for follow-ups; **delete them (`git worktree remove`, `git branch -D`) only when Navin says that stream is done** (Navin's rule, 2026-12-10; when he asks for a merge into an integration branch he may ask for the streams' worktrees and branches to be deleted with it). Agent branches are never pushed.
  - Each agent gets its own ports for servers and e2e (for example 7181, 7182) and its own `.nasha-data/localdb` database, so nothing is shared. Never use `git stash`, `checkout` or `reset` to move work between trees; a branch is moved only by a merge.
  - To continue a finished agent's work after `main` has moved, resume the same agent: it merges `main` into its own branch (`git merge main`) and settles any conflict there.
- **Follow-up work goes to the agent that did the related work** (Navin's rule, 2026-12-10, replacing "small tasks only"): resume it with SendMessage instead of launching a new one, because it already knows the code and its worktree is still there (see above). If that agent is busy with another task, launch a new agent; a new agent starts from the last pushed commit, so its first step is `git merge --ff-only main` to pick up unpushed local commits.
- Agents never create Azure resources, push, commit to `main`, or change the sandbox, allowlists or permissions.
- **Agents never edit `docs/instructions/open-items.md`** (Navin's rule, 2026-12-11): they put open questions, leftovers and status in their final report, and the main session puts them on the list. It is the file that conflicts on every merge.

## Tests move with the code (Navin's rule, 2026-12-10)
CI has failed again and again because a page changed and a spec did not, or because a spec was written without ever running. A change is not done until its tests are.
- **Same patch, same change.** Any change to a page, component, route, role rule, setting or API response updates the unit tests **and every e2e spec that touches it**. Never leave a spec for later.
- **Find the affected specs before finishing.** Search `Tests/NashaSite.Tests/e2e/`, the unit tests and the dist-tests for the route, the component names, the visible text and the API paths you changed. List each spec in your report with what you changed in it, or why it needed nothing.
- **CI has no API behind the site.** Every `/api/*` call a spec depends on is stubbed in the spec (see `e2e/support.ts` and the stubs in `e2e/where-we-are.spec.ts`), or the spec says why a failure is fine. A spec that needs data stubs it.
- **Say what ran.** The agents' sandbox cannot run Playwright. Every report names the tests that were actually run, and flags each e2e edit that was only read. Read every spec edit against the page code before delivering.
- **No exact-number layout assertions** (scroll positions, pixel sizes) unless the test creates the content that makes them true, for example a spacer that forces overflow. Test behaviour, not the font.
- **Before any push, the main session runs the full `pnpm test:e2e`** (it can: `pnpm` is on the tool allowlist; agents' sandboxes cannot) and reports the counts. An e2e change is never pushed until it has run green. `scripts/check.sh --skip-e2e` is never proof that CI will pass. A test that passes alone but fails under load is flaky and gets fixed, not retried.
- Put this paragraph in every agent brief that touches a page, a route, a role rule or an API response.

## Quality Assurance
- Before calling a feature complete, check that every affected file is updated, and search to confirm nothing was missed.
- Check the feature end to end: locally through NashaWeb, and in Azure for anything that depends on it (blob triggers through Event Grid, Durable workflows, the boat's token check-ins). **There is only production for now**: simulator traffic uses the separate simulated vessel, and its alarms are marked [SIM].

## Communication Style
- Be concise and direct. Lead with the result, then what Navin needs to do.
- Give file references as `path:line`.
- Summarise changes at the end. **Always mention any other files you found that needed updating.**
- Use they/them for anyone whose pronouns aren't known.
- Server first: when designing server-side features, don't weigh how much work the boat side will be. The boat devices will do whatever the server requires. Write it down as a contract.

## Project-Specific Notes
- **Azure:** everything is in subscription `sub-free` (Visual Studio, $150/month credit, spending limit on), in **one resource group, `svnasha-rg`**. Every resource is named `svnasha-<type>` (storage: `svnashastorage`); the static web app is `svnasha-swa` and the linked Functions app is `svnasha-fn`. The full list is in tech-stack §6. Only the `sailingnasha.com` domain and its Azure DNS zone are in `sub-paid`. The region is East US 2.
- **Never create, change or delete Azure resources without Navin's confirmation first**, each time.
- **Toolchain:** .NET 11 SDK (pinned in `global.json`, with `Azure.Functions.Sdk` 1.1.0), Node 24 for the site (`.nvmrc`), pnpm through corepack.
- **MCP servers:** `microsoft-learn` (use it for current Azure and .NET facts instead of memory), `playwright` (UI checks, using Edge), `azure` (read-only inspection).
- **Blob triggers on Flex** must use the Event Grid source. Locally, NashaWeb calls the same NashaLib processing directly.
- **Boat side** (gateway, Signal K, Victron Cerbo GX) is out of scope. The server defines the contract. Signal K data arrives as JSON deltas with metric (SI) units.
- **Alarms** are delivered by Pushover (emergency priority) to both Navin's iPhone and Shannon's Android. Browser notifications are never relied on for alarms.
