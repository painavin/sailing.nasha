# SV Nasha: parallel work with agents

> Last updated: 2026-12-16 (the procedure moved to the agent-orchestration skill; integration of several streams is done by an integration agent).
> How work is split between agents, and the rules agents work by. The short form of the rules is in [CLAUDE.md](../../.claude/CLAUDE.md#working-with-agents).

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
- **One worktree per agent, always**, on its own branch (rules and first steps in [CLAUDE.md](../../.claude/CLAUDE.md#working-with-agents)); each agent has its own ports and `.nasha-data/localdb`.
- **What every agent's brief contains:** the goal and the architecture document to build to; the files it owns; the contract files it must not change; what counts as done ([definition of done](../../.claude/CLAUDE.md#definition-of-done)); the doc it updates; the test placement; and one line that it does not edit `docs/instructions/open-items.md` and reports its open questions, leftovers and follow-ups instead.
- **Every agent plans first and reports as it goes** (Navin, 2026-12-08): 3 to 8 steps with weights in tens adding to 100, written to `.claude/progress/<stream>.md`, each ticked the moment it is done, one line to the main chat per step, and any blocked edit or denial reported at once.
- **Several streams are integrated by an integration agent into a new branch, never `main`** (Navin, 2026-12-16). One agent's branch goes into `main` by the main session only when Navin says so.
- **Keep an agent's worktree and branch after its work is merged into `main`**, so it can be resumed; delete them only when Navin says that stream is done (or asks for it with an integration merge).

**Practical limits:**
- **At most 3–6 agents at once.** More than that costs more to brief and merge than it saves.
- **Only one stream runs servers on the fixed ports** (NashaWeb on 7180, Astro on 4321). Other streams test through `dotnet test` and Vitest, or are given their own ports in their brief.
- **Downloads often fail on the first try on this Mac.** Briefs tell agents to retry `pnpm install` and `dotnet restore` once before reporting a failure.
- **Agent worktrees start from the last pushed commit (`origin/main`), not from local commits.** A contract that is not pushed is missing from the agents' worktrees: each agent copies the listed files from the main checkout (see the skill).
