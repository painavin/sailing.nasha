# SV Nasha: parallel work with agents

> Last updated: 2026-12-15 (the per-phase stream tables and the phase plan are retired).
> How work is split between agents, and the rules agents work by. The short form of the rules is in [CLAUDE.md](../../.claude/CLAUDE.md#working-with-agents).

## 1. The rule

**If a step can be split into streams for several agents, it is done by agents working in parallel. Small work is done in the main session.** (Navin, 2026-12-07; [CLAUDE.md](../../.claude/CLAUDE.md#working-with-agents).)

Work counts as **small**, and stays in the main session, when any of these is true:
- It's a handful of files in one folder, or a few tool calls.
- It's a **shared contract** that other streams build on: records, interfaces, Cosmos containers, the API's shape, design tokens. One author keeps it consistent.
- It needs back-and-forth with Navin, for example a design choice or anything in Azure.
- It's integration: merging streams, running the full build and tests, updating the status section.

## 2. How every step runs

Each step follows the same four stages. Only stage 2 runs in parallel.

| Stage | Where | What |
|---|---|---|
| **1. Contract** | Main session | Write the shared records, interfaces and folder layout the streams build on, and get them building. Each stream's brief lists the files it owns and the contract files it may **not** change. |
| **2. Streams** | Agents, in parallel | Each agent works in **its own git worktree** (`isolation: "worktree"`), so concurrent builds don't collide in `Build/` and agents don't edit each other's files. |
| **3. Integrate** | Main session | When Navin says so, for that branch: `git merge agent/<title>` into `main`, resolve conflicts, then run `scripts/check.sh` on the result (details below the table). |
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

**One worktree per agent, always:** the rules, the branch name and the first steps are in [CLAUDE.md](../../.claude/CLAUDE.md#working-with-agents). Give each agent its own ports and `.nasha-data/localdb` database.

**What every agent's brief contains:**
- The goal, the feature name (a link into [features](../features.md)) and the architecture document to build to (the code then cites it, with the section, in the `Reference` block of each file's header, not in comments).
- The folders and files it owns.
- The contract files it must not change (if it needs a change, it stops and reports back).
- What counts as done ([definition of done](../../.claude/CLAUDE.md#definition-of-done)).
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

**What agents never do** is in [CLAUDE.md](../../.claude/CLAUDE.md#working-with-agents). Every brief also says, in one line, that the agent does not edit `docs/instructions/open-items.md` and reports its open questions, leftovers and follow-ups instead, one line each with the file and line.

**Practical limits:**
- **At most 3–6 agents at once.** More than that costs more to brief and merge than it saves.
- **Only one stream runs servers on the fixed ports** (NashaWeb on 7180, Astro on 4321). Other streams test through `dotnet test` and Vitest, or are given their own ports in their brief.
- **Downloads often fail on the first try on this Mac.** Briefs tell agents to retry `pnpm install` and `dotnet restore` once before reporting a failure.
- **Agent worktrees start from the last pushed commit (`origin/main`), not from local commits.** A contract commit that is not pushed is missing from the agents' worktrees.
  - Push the contract commit before launching agents, or tell each agent to bring the files in with `git checkout <commit> -- <files>`.
