# SV Nasha: parallel work with agents

> Last updated: 2026-12-21 (agents' commits are authored as agent-<id>; the branch, worktree and merge rules moved here from CLAUDE.md; the procedure is in the agent-orchestration skill; integration of several streams is done by an integration agent).
> How work is split between agents, and the rules agents work by. The few rules that must never be missed are in [CLAUDE.md](../../.claude/CLAUDE.md#working-with-agents); the detail is here.

## 1. The rule

**If a step can be split into streams for several agents, it is done by agents working in parallel. Small work is done in the main session.** (Navin, 2026-12-07; [CLAUDE.md](../../.claude/CLAUDE.md#working-with-agents).)

Work counts as **small**, and stays in the main session, when any of these is true:
- It's a handful of files in one folder, or a few tool calls.
- It's a **shared contract** that other streams build on: records, interfaces, Cosmos containers, the API's shape, design tokens. One author keeps it consistent.
- It needs back-and-forth with Navin, for example a design choice or anything in Azure.
- It's updating the status section, or merging one agent's branch into `main` when Navin says so. **Integrating several streams is not small:** it is done by an integration agent (Navin's rule, 2026-12-16).

## 2. How every step runs

Each step follows the same four stages. Only stage 2 runs in parallel.

| Stage | Where | What |
|---|---|---|
| **1. Contract** | Main session | Write the shared records, interfaces and folder layout the streams build on, and get them building. Each stream's brief lists the files it owns and the contract files it may **not** change. |
| **2. Streams** | Agents, in parallel | Each agent works in **its own git worktree** (`isolation: "worktree"`), so concurrent builds don't collide in `Build/` and agents don't edit each other's files. |
| **3. Integrate** | An integration agent | When Navin says so: it merges the streams' branches into a **new branch** (for example `demo/<feature>`, in its own worktree; never `main`), drops the stubs and temporary members the streams left, swaps hand-copied types for generated ones, regenerates the generated files once, hooks the pieces together, runs `dotnet build -m:1` of the whole solution and `scripts/check.sh --skip-e2e`, and starts a demo server. It deletes the streams' worktrees and branches when Navin asks (if a permission check refuses, it stops and reports). A single agent's branch goes into `main` by the main session, only when Navin says so: `git merge agent/<title>`, then `scripts/check.sh`. |
| **4. Review** | A separate agent | An independent review of the merged change that hasn't seen the authors' reasoning. **Required** for safety-critical code (alarms, the watchdog, commands, certificates) and for anything that decides visibility or location privacy. |

**The procedure is in the `agent-orchestration` skill** (`.claude/skills/agent-orchestration/SKILL.md`): splitting into streams, the shared contract and how agents copy it, briefs, progress files, pausing for review, resuming agents, triage into the open items, inspecting a branch with a local server, the integration agent's steps and cleanup. Building a whole feature from a design is the `feature-builder` skill.

**What stays here, always in force:**
- **One worktree per agent, always**, on its own branch (rules and first steps in [section 3](#3-branches-worktrees-and-merging)); each agent has its own ports and `.nasha-data/localdb`.
- **What every agent's brief contains:** the goal and the architecture document to build to; the files it owns; the contract files it must not change; what counts as done ([definition of done](../../.claude/CLAUDE.md#definition-of-done)); the doc it updates; the test placement; and one line that it does not edit `docs/instructions/open-items.md` and reports its open questions, leftovers and follow-ups instead.
- **Every agent plans first and reports as it goes** (Navin, 2026-12-08): 3 to 8 steps with weights in tens adding to 100, written to `.claude/progress/<stream>.md`, each ticked the moment it is done, one line to the main chat per step, and any blocked edit or denial reported at once.
- **Several streams are integrated by an integration agent into a new branch, never `main`** (Navin, 2026-12-16). One agent's branch goes into `main` by the main session only when Navin says so.
- **Keep an agent's worktree and branch after its work is merged into `main`**, so it can be resumed; delete them only when Navin says that stream is done (or asks for it with an integration merge).

**Practical limits:**
- **At most 3–6 agents at once.** More than that costs more to brief and merge than it saves.
- **Only one stream runs servers on the fixed ports** (NashaWeb on 7180, Astro on 4321). Other streams test through `dotnet test` and Vitest, or are given their own ports in their brief.
- **Downloads often fail on the first try on this Mac.** Briefs tell agents to retry `pnpm install` and `dotnet restore` once before reporting a failure.
- **Agent worktrees start from the last pushed commit (`origin/main`), not from local commits.** A contract that is not pushed is missing from the agents' worktrees: each agent copies the listed files from the main checkout (see the skill).

## 3. Branches, worktrees and merging

Every agent works in its own git worktree and on its own branch (Navin's rule, 2026-12-09, branches added 2026-12-11; launch with `isolation: "worktree"`). Never run an agent in the main working tree, and never ask an agent to edit files there.

- **The branch is named `agent/<title>`**, where `<title>` is a short kebab-case name of the work the agent is assigned (for example `agent/passage-visibility`, `agent/settings-export-import`). The agent's first step is to rename its worktree branch (`git branch -m agent/<title>`) and to say it in its first progress line. One branch per assignment; a follow-up to the same assignment stays on the same branch.
- **A worktree starts from the last pushed commit** (`origin/main`), not from local commits. The agent's second step is `git merge --ff-only main` to pick up the local `main`, and the brief says so when the work builds on unpushed commits.
- **An agent's commits are authored as `agent-<id>`** (Navin's rule, 2026-12-21), where `<id>` is the agent's own id (the one in its worktree name, `agent-<id>`), so `git log` shows which agent wrote what. The agent sets it on every commit with `GIT_AUTHOR_NAME=agent-<id> GIT_AUTHOR_EMAIL=agent-<id>@agents.invalid GIT_COMMITTER_NAME=agent-<id> GIT_COMMITTER_EMAIL=agent-<id>@agents.invalid git commit ...` (no global or repository git config is changed), and puts this line in its first progress note. Commits made by the main session keep Navin's name.
- **The agent commits its own work on its branch** (small commits are fine), runs its checks there and finishes the work there: code, tests, docs. It never commits to `main`, never merges into `main`, and never pushes any branch. Its report names the branch, its last commit and the output of `git diff --stat main...agent/<title>`; no patch files.
- **The main session does the shared contract first** (records, interfaces, containers, tokens). **A separate integration agent merges several streams** (Navin's rule, 2026-12-16) into a new branch in its own worktree, when Navin asks for it; it removes the stubs and temporary members, regenerates the generated files, hooks the pieces together and runs the full build and checks, and never merges into `main` or pushes. If a permission check refuses it an action, it stops and reports. A **separate review agent** then reviews the result; review is required for safety-critical, visibility and location-privacy code.
- **The main session merges a branch into `main` only when Navin says so, for that branch** (Navin's rule, 2026-12-11): `git merge agent/<title>`, conflicts resolved in the main session, then the full checks. Navin's merge instruction covers that merge commit; pushing is a separate approval. Until then the main session may read the branch (`git diff main...agent/<title>`) and review it, but never merges it unasked.
- **Keep an agent's worktree and branch after its work is merged**, so the agent can be resumed for follow-ups; **delete them (`git worktree remove`, `git branch -D`) only when Navin says that stream is done** (Navin's rule, 2026-12-10; when he asks for a merge into an integration branch he may ask for the streams' worktrees and branches to be deleted with it). Agent branches are never pushed.
- **Each agent gets its own ports** for servers and e2e (for example 7181, 7182) and its own `.nasha-data/localdb` database, so nothing is shared. Never use `git stash`, `checkout` or `reset` to move work between trees; a branch is moved only by a merge.
- **To continue a finished agent's work after `main` has moved**, resume the same agent: it merges `main` into its own branch (`git merge main`) and settles any conflict there.
- **Follow-up work goes to the agent that did the related work** (Navin's rule, 2026-12-10): resume it with SendMessage instead of launching a new one, because it already knows the code and its worktree is still there. If that agent is busy with another task, launch a new agent; a new agent starts from the last pushed commit, so its first step is `git merge --ff-only main`.
- **Agents never create Azure resources, push, commit to `main`, or change the sandbox, allowlists or permissions**, and never edit `docs/instructions/open-items.md` (Navin's rule, 2026-12-11): they put open questions, leftovers and status in their final report, and the main session puts them on the list. It is the file that conflicts on every merge.

