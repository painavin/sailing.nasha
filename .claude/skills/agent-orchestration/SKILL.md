---
name: agent-orchestration
description: How to run SV Nasha work with parallel agents - split into streams, write the shared contract, brief and launch agents in worktrees, track their progress, resume them, hand over to an integration agent, inspect a branch with a local server, and clean up. Use whenever work is split between several agents, an agent is launched, resumed or reviewed, or a branch is merged. The rules themselves are in docs/instructions/parallel-work.md and CLAUDE.md; this is the procedure.
---

# Agent orchestration

The rules are in [parallel-work.md](../../../docs/instructions/parallel-work.md) and `.claude/CLAUDE.md` (Working with agents); read them first. This skill is the procedure. For building a whole feature from a design, use the `feature-builder` skill, which calls this one.

## 1. Split the work
- Split a step into streams only when they can run in parallel. List the dependencies: what blocks what, how many agents (3 to 6 at once), and which parts stay in the main session (the shared contract, small edits, answers to Navin).
- Give every stream **file ownership**: the files it owns, the shared files it may add one line to (service registration, endpoint mapping, audit actions, areas), and the contract files it may not change. Exactly **one stream regenerates generated files** (`openapi.json`, `schema.d.ts`).
- Each stream gets its own ports for servers and e2e (for example 7181, 7182, 4322) and its own `.nasha-data/localdb`.

## 2. The shared contract (main session)
Write the records, interfaces, route constants and request/response shapes the streams build on, and **compile it** (`dotnet build -m:1`). Agents' worktrees start from the last **pushed** commit, so uncommitted contract files are missing there. Do not commit unasked; instead write a list of the contract and design files to `.nasha-data/<feature>-contract-files.txt` (git-ignored) and tell each agent to copy those paths from the main checkout and commit them as its first commit (identical copies merge cleanly later). If a stream finds a gap, **the main session changes the contract** and tells the agents to re-copy: agents never edit it.

## 3. Brief and launch
- Write one common brief per feature to `.nasha-data/<feature>-agent-brief.md` (git-ignored; start from the template in the `feature-builder` skill) and give each agent a short assignment that points at it. Launch with `isolation: "worktree"` and `run_in_background: true`, all agents in one message.
- Every brief says: the goal and the architecture document to build to; the files owned; the contract files not to change; what counts as done (CLAUDE.md definition of done); the document to update; the test placement under `Tests/`; and the standing rules (own worktree and branch `agent/<title>`, never commit to `main`, never merge into `main`, never push, never create Azure resources, never edit `docs/instructions/open-items.md`, never change the sandbox or permissions, no secrets).
- First steps for every agent, said in its first progress line: `git branch -m agent/<title>`, `git merge --ff-only main`, copy the contract files, commit them.
- **Progress:** each agent writes a plan of 3 to 8 steps with weights in tens adding to 100 to `.claude/progress/<title>.md` (git-ignored), ticks each step the moment it is done, and sends one line to the main chat per step. Some agents have no messaging tool, so the file and the final report are the channels. Report a blocked edit or denied permission at once with the path; never work around it.
- **Pause for review (when Navin wants documents first):** the agent writes its architecture document with Mermaid flow charts and schema, commits, and stops with "PAUSED FOR REVIEW:" and a link. It builds nothing until it is resumed with Navin's answers.
- Tests are written last, after the code compiles. Agents compile what they touch and run only their own tests. The sandbox cannot run Playwright: they say which specs they wrote but did not run. Tell agents that a function passed to a store's `UpdateAsync` may run several times, so it has no I/O inside.

## 4. While they work
- **Triage every report into `docs/instructions/open-items.md` before replying** (agents never edit it): each question, dependency and leftover becomes part of an item, and the reply says "added as #N".
- Give Navin each document as a **clickable markdown link** (a worktree file is `.claude/worktrees/agent-<agentId>/<path>`), the choices with the agent's default and your recommendation, and what agents found about each other's files.
- **Resume** a paused or finished agent with SendMessage: its worktree and context are intact. Read each agent's comments table (`awk '/Navin: comments/{f=1} f' <file>`) first and pass on only what Navin answered. Follow-up work goes to the agent that did the related work; a new agent only when it is busy.
- A **contract change** after agents started: send each agent the re-copy command, what changed, which of its choices are now void, and "trim your document and pause again".
- To show a status table, read the progress files.

## 5. Inspect a branch (Navin, 2026-12-13)
When an agent has something to look at (a page, a route, a tool), run a local server from its worktree on its own port after building what it serves, and give the URL. Point it at the main checkout's local database with an absolute path (`Nasha__Storage__SqlitePath=<repo>/.nasha-data/localdb/nasha.db`; a worktree's own `.nasha-data/` is empty). Local data only, never `--env prod`. Restart it after every further change on that branch (stop the old one first) and give the URL again.

## 6. Integration (an integration agent, on Navin's word)
Several streams are integrated by **an integration agent**, never by the main session. It works in its own worktree on `agent/<feature>-integration` and creates the merged branch `demo/<feature>` (never `main`):
1. Merge the streams' branches into it; resolve conflicts.
2. Drop the stubs and temporary members the streams left, swap hand-copied types for the generated ones, regenerate the generated files once, update every caller of anything that moved, hook the UI to the real API.
3. Check every tool that scans shared storage (for example `logbook clean-orphans`) skips the new feature's blob prefix; add cacheable route rules in `staticwebapp.config.json` for any public read (`/api/*` is no-store).
4. `dotnet build -m:1` of the whole solution and `scripts/check.sh --skip-e2e`; say what was not run.
5. Delete the streams' worktrees and branches (`git worktree remove`, `git branch -D`) when Navin asked. A permission check may refuse an agent a deletion: it stops and reports, and the main session deletes on Navin's word.
6. Start the demo server (own port) and put the URL in its report.
A single agent's branch goes into `main` by the main session only when Navin says so (`git merge agent/<title>`, then `scripts/check.sh`); his merge instruction covers that merge commit, pushing is a separate approval.

## 7. Review and finish
A **separate review agent**, which has not seen the authors' reasoning, reads the merged change: required for safety-critical code and for anything that decides visibility or location privacy. Then `scripts/check.sh`; Navin runs the full check, including e2e, before pushing. Keep an agent's worktree and branch after its work is merged into `main` so it can be resumed; delete them only when Navin says the stream is done (the demo-branch case in section 6 is the exception he asks for).
