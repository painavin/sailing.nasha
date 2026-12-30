# SV Nasha - Claude Development Instructions

SV Nasha (Sailing Vessel Nasha, www.svnasha.com) is the website, logbook and boat-monitoring system for a catamaran. It carries alarms and remote commands for a real boat, and it publishes information about real people, so **safety and privacy rules outrank convenience**.

This file holds **rules**. Facts about the system live in the docs (start at [docs/README.md](../docs/README.md)): the project in brief, the repository layout and toolchain in [tech-stack](../docs/architecture/tech-stack.md), who may see what in [security](../docs/architecture/common/security.md), the location rules in [GPS fix privacy](../docs/architecture/tracking/gps-fix-privacy.md), the photo rule in [photos and attachments](../docs/architecture/logbook/photos-and-attachments.md#5-where-the-photo-location-lives-privacy), how agents work in [parallel work](../docs/instructions/parallel-work.md). A fact that is only here belongs in its document: move it there.

## Read the Docs First
- **Start every session at `docs/instructions/open-items.md`** (Navin's rule, 2026-12-11): the numbered list of what is open and who each item waits on. Say which item you are working on. Anything not on the list is a tangent: add it to the list first, and when it is finished return to the next item (the rules for the list are at its top). Keep the list current as work lands, with item numbers that never change. Agent findings go on the list before the reply: every unresolved finding, follow-up or decision an agent reports becomes an item, and the reply says "added as #N".
- Then read **`docs/README.md`**: its "Current status and next steps" section, then the table of contents. Update that status section at the end of each working session.
- Features are in `docs/features.md`: for each, its status, who sees it, what it does, **why** (with the options that were rejected, and the date) and a link to its architecture document. The flow is feature, then architecture document, then code and tests. Name the feature in commits and briefs; don't copy its text.
- Technology choices are in `docs/architecture/tech-stack.md`. The reasons are the Why lines of the features. **Don't reopen a recorded why without Navin.** If something contradicts it, raise it with Navin. If Navin changes it, add a dated note to the feature and keep the old reasoning under a "Was:" line; never edit it silently.
- Before changing a subsystem, read its doc. When the doc and the code disagree, the code is the truth: fix the doc in the same change.
- A subsystem with no doc gets one the next time you work on it.

## Documentation Requirements
- Update the docs in `docs/` as part of every code change, not afterwards. New docs go in the right folder (`architecture/<code area>/` (one sub-folder per top-level folder of `Libs/NashaLib`, plus `site/`; only `architecture.md` and `tech-stack.md` sit at the top), `instructions/`, `guides/`; `docs/features.md` sits at the docs root) and are added to the table of contents in `docs/README.md`.
- Every doc starts with a **Last updated** line with the date it was last changed.
- **When a feature is dropped, remove every trace of it from the docs, as if it had never existed** (Navin, 2026-12-16): the entry, mentions, links, tables and "was dropped" notes. There is no "Dropped" section. Settings, code, tests and generated docs that still carry it are reported and handled in the same change.
- **Facts go in the document that owns them, not here** (Navin, 2026-12-17): a rule about one feature, a list of roles, a limit or a name is written once, in its feature or architecture document; elsewhere it is linked.
- Include specific file paths, examples and implementation details.
- State a tunable value (a constant, a default, a threshold or limit) **in one doc only**, the one that owns it. Elsewhere, name it and link to it.
- Link between docs with relative links.

## Standard First (Navin's rule)
- **Use standard libraries, standard packages and the platform's own offerings instead of rolling our own.** Before building something (auth, roles, crypto, caching, scheduling, storage patterns), check whether Azure, Entra, .NET or the framework already provides it, and use that. Example: roles are Entra app roles, not our own store.
- Build our own only when the standard option can't meet a stated requirement. Say which feature need it can't meet, and record the choice in that feature's Why line.

## Structure rules
The layout is in [tech-stack §2](../docs/architecture/tech-stack.md).
- **Hosts stay thin.** NashaFn and NashaWeb hold triggers, timers and mapping only; if logic is creeping in, move it into NashaLib or NashaApi. `Libs/NashaApi` has **no Functions SDK references**.
- **Timers and Durable workflows run only in NashaFn.** NashaWeb never runs scheduled jobs.
- All build output goes to `Build/` (set by `Common.targets`; gitignored).

## Safety-Critical Code
This covers alarms, the watchdog, escalation, anchor watch, commands to the boat, and checking the boat's credentials.
- Write the logic as **plain state machines in a `Domain` folder** of its area: *(state, event, time) → next actions*. They take an injected clock and do no I/O. Durable orchestrations and timers only drive them.
- **Every change to safety logic comes with xUnit tests**, including the edge cases: a missed acknowledgement, a late or duplicate event, a clock jump, the boat going offline, and a value sitting right on the threshold.
- **Fail loudly, never silently.** If an alarm can't be delivered, that is an alarm too. Don't catch and swallow exceptions on alarm or command paths.
- **Never weaken or disable a safety alarm**, and never change who receives alerts, as a side effect of other work. These change only when Navin explicitly asks.
- Every command sent to the boat **expires**, carries an ID so that repeating it has no extra effect, and is written to the audit log.
- Boat requests are checked with the standard libraries, as the [boat check-in](../docs/architecture/boat/boat-checkin.md) contract says. **Never accept a request merely because a token was presented**, and never hand-roll token or crypto checks.

## Privacy and Security
- **Visibility is by area and role**: each area has a fixed list of roles that can see and edit it, checked **on the server for every request**, with Static Web Apps route rules gating the pages. The lists are in [security](../docs/architecture/common/security.md). Hiding something in the UI isn't access control.
- **Location privacy** rules are in [GPS fix privacy](../docs/architecture/tracking/gps-fix-privacy.md): the public never sees the current position, no random jitter, privacy zones are always trimmed, and a delay of 00:00 (rules off) is the Owner's deliberate choice, never a default and never changed as a side effect. Public camera, journal, photo and visitor features must not get around them.
- **Public photos carry no GPS or EXIF** (Navin, 2026-12-16); the rule and how each kind of photo is stripped are in [photos and attachments](../docs/architecture/logbook/photos-and-attachments.md#5-where-the-photo-location-lives-privacy).
- **Visitor analytics store no IP address, no visitor id and nothing in the browser** (Navin, 2026-12-17); see [visit telemetry](../docs/architecture/common/visit-telemetry.md).
- **Never commit secrets** (keys, tokens, connection strings, certificates or private keys) or **people's personal data** (crew passports, medical details, emails). Use Key Vault and `local.settings.json` (gitignored), and use managed identity rather than keys.
- **Development sign-in in NashaWeb must never run against production data.** `NashaApp` actions on production need `--env prod`, Navin's own Azure sign-in and a confirmation. Don't create anything that bypasses this.
- **Don't change the Claude Code sandbox, the domain or tool allowlists, or permission settings.** If something is blocked, say what was blocked and let Navin decide.
- **Never create, change or delete Azure resources without Navin's confirmation first**, each time. Resources change only by Bicep, which Navin deploys after a `what-if`; the Azure MCP server is read-only.

## Code Style (all code)
- **Break lines at about 80 characters, comments as well as code** (Navin's rule, 2026-12-17; the existing files are far too long). Applies to every new file, in C#, TypeScript, Astro and Bicep, and to new code and new comments written in a file that is already long: wrap arguments, parameters, chains, comments and long strings at about 80, and prefer a shorter name or a local variable to one very long line. Existing code is not reformatted for this alone, so a change never carries a whole-file rewrap. Prose in Markdown is not wrapped. The site and its tests are formatted by Prettier at 80 (`pnpm format`, checked by `pnpm format:check`); Prettier does not wrap comments or long strings, so wrap those by hand.
- **Comments are one or two lines.** Explain the non-obvious *why*; never restate what the code does.
  - If a comment is longer than the code beneath it, cut it. The reasoning belongs in the commit message and in `docs/`; the comment gets the conclusion only.
  - A `<summary>` that just paraphrases the method name adds nothing, so delete it.
  - Keep the standard file header (Module Name / Abstract / Author) short.
  - Cite the architecture document and section in the file header's `Reference` block (one path per line, for example `docs/architecture/tracking/gps-fix-privacy.md section 9`), not in comments. Tests cite it in their header too, never in a test name.

## Code Style (C#)
- `net11.0`, `<Nullable>enable</Nullable>`. Treat warnings as errors in NashaLib and NashaApi.
- **C# is formatted by CSharpier at a width of 80** (Navin, 2026-12-17): run `dotnet csharpier format .` before handing over (`scripts/check.sh` checks it); `dotnet format` keeps the style and analyzer rules. CSharpier does not wrap comments or long strings: wrap those by hand.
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
- **Brand:** follow the design the site's documents name ([tech-stack](../docs/architecture/tech-stack.md), `docs/site-design/concepts/`); the rejected scheme is never used.
- **Light and dark themes** on every page and component. Follow the visitor's device setting by default, offer a switch, and check contrast in both themes.
- **Accessibility to WCAG 2.2 AA**: keyboard use, reduced-motion support, and contrast (teal on white often fails).

## Thoroughness and Completeness
- **Before a change that touches many files, find every file of that type** (for example `**/*.cs`, `**/*.astro`, `**/*.bicep`) and make a checklist of the affected files before starting.
- Check that the change is applied the same way across all similar files: every endpoint gets its area's role check, every page gets the shared layout, every alarm type gets its tests.
- Before creating a file, look at the similar files and follow their naming and placement.

## Build, Test and Change Management
- **Always run `dotnet build -m:1` at the solution root after changes**, before reporting the work as done. Report the result honestly; if it fails, say so and show the output. `-m:1` is required inside the Claude Code sandbox: without it MSBuild's worker nodes open a socket the sandbox blocks, and the build hangs.
- **Run long-running commands in the background** (`run_in_background`): builds of the whole solution, test runs, deploys, uploads, servers. The chat stays interactive, and you're told when they finish.
- **Before handing over, run `scripts/check.sh` at the repo root**: everything CI runs, in CI's order. If the sandbox stops it at a step (the .NET test run can fail on a blocked socket), run that step's command by hand and say plainly what ran and what didn't. **Navin runs the full `scripts/check.sh` before pushing.** A rule every built page must follow gets a check in `Tests/NashaSite.Tests/dist-tests/`.
- Front-end changes: `pnpm build` in `Webs/NashaSite`. NashaWeb serves the built `dist/`.
- Track multi-step work with a todo list, and mark each item done as soon as it's finished.
- **Committing and pushing is Navin's call.** Build and verify, then hand over; stage and show files, and commit only when he says; one approval covers only the work named. **For now, commit directly to `main`** (Navin's choice).
- Updating the docs is the last step of every feature.
- **Scripts for Navin to run are committed in the repo** (Navin, 2026-12-21): `scripts/` for the project's own tools used again and again (check, publish, run-local, deploy-infra), `Tests/Scripts/` for one-off operations and checks. Never in `.nasha-data/` (git-ignored: imported data and throwaway files in `.nasha-data/tmp`). PowerShell, no multi-line bash blocks, read-only or preview by default, a typed `yes` before a change; the guide that needs the script points to it.
- **Commit messages say only what the commit changes** (Navin, 2026-12-21): a short subject, and a few lines only when needed. Never refer to open items, closed items, review items or item numbers (`#173`); describe the work instead. No essays.

## Definition of done
A feature is done only when all of these hold (the commands are in [dev-setup §4](../docs/guides/dev-setup.md#4-tests-and-checks)):
- `scripts/check.sh` passes, end-to-end tests included.
- Safety logic has xUnit tests for its edge cases (see Safety-Critical Code).
- Every new endpoint checks its area's roles on the server and has a test that a role outside the list can't read or edit it.
- Anything shown publicly has been checked against the location-privacy rules and photo-location stripping.
- New pages pass the axe-core check and work with a keyboard, **in both the light and the dark theme**.
- It works locally through NashaWeb and, if it depends on Azure, in production.
- The docs in `docs/` are updated, and the status section of `docs/README.md` says what changed.
- Order of work: prove a risky assumption with a trial first (`docs/instructions/trials.md`), and build every boat-facing feature against `NashaApp simulate` before the real boat.

## Working with agents
The detail (branch names, first steps, merging, ports, follow-ups) is in [parallel work](../docs/instructions/parallel-work.md); the procedure is the `agent-orchestration` skill. The rules that must never be missed:
- **If a step can be split into streams, agents do it in parallel. Small work stays in the main session** (Navin's rule, 2026-12-07). The main session writes the **shared contract** first; a separate **integration agent** merges the streams into a new branch (never `main`); a separate **review agent** reviews safety-critical, visibility and location-privacy code.
- **Every agent works in its own git worktree and on its own branch `agent/<title>`**, launched with `isolation: "worktree"`. Never run an agent in the main working tree. Agents commit on their branch and never commit to `main`, merge into `main` or push.
- **The main session merges a branch into `main` only when Navin says so, for that branch.** Pushing is a separate approval.
- **Delete an agent's worktree and branch only when Navin says that stream is done.** Follow-up work goes to the agent that did the related work (resume it with SendMessage).
- Agents never create Azure resources or change the sandbox, allowlists or permissions, and **never edit `docs/instructions/open-items.md`**: they report, and the main session puts findings on the list.

## Tests move with the code (Navin's rule, 2026-12-10)
CI has failed again and again because a page changed and a spec did not, or because a spec was written without ever running. A change is not done until its tests are.
- **Same patch, same change.** Any change to a page, component, route, role rule, setting or API response updates the unit tests **and every e2e spec that touches it**. Never leave a spec for later.
- **Find the affected specs before finishing.** Search `Tests/NashaSite.Tests/e2e/`, the unit tests and the dist-tests for the route, the component names, the visible text and the API paths you changed. List each spec in your report with what you changed in it, or why it needed nothing.
- **CI has no API behind the site.** Every `/api/*` call a spec depends on is stubbed in the spec (see `e2e/support.ts` and the stubs in `e2e/where-we-are.spec.ts`), or the spec says why a failure is fine. A spec that needs data stubs it.
- **Say what ran.** The agents' sandbox cannot run Playwright except through the serverless harness. Every report names the tests that were actually run, and flags each e2e edit that was only read. Read every spec edit against the page code before delivering.
- **No exact-number layout assertions** (scroll positions, pixel sizes) unless the test creates the content that makes them true, for example a spacer that forces overflow. Test behaviour, not the font.
- **Before any push, the main session runs the full `pnpm test:e2e`** and reports the counts. An e2e change is never pushed until it has run green. A test that passes alone but fails under load is flaky and gets fixed, not retried.
- Put this paragraph in every agent brief that touches a page, a route, a role rule or an API response.

## Quality Assurance
- Before calling a feature complete, check that every affected file is updated, and search to confirm nothing was missed.
- Check the feature end to end: locally through NashaWeb, and in Azure for anything that depends on it. **There is only production for now**: see [architecture](../docs/architecture/architecture.md) for how simulator traffic is kept apart.

## Communication Style
- Be concise and direct. Lead with the result, then what Navin needs to do.
- Give file references as `path:line`.
- Summarise changes at the end. **Always mention any other files you found that needed updating.**
- Use they/them for anyone whose pronouns aren't known.
- **Server first:** when designing server-side features, don't weigh how much work the boat side will be. The boat devices will do whatever the server requires. Write it down as a contract.
