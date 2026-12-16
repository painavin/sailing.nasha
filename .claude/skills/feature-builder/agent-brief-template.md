# Template: the common brief for the agents of a feature

Save a filled copy as `.nasha-data/<feature>-agent-brief.md` (git-ignored) and point every agent at it. Replace the angle brackets.

---
# Common brief for the <feature> agents
Read this whole file first. Your own assignment is in your launch prompt.

## What we are building
<one paragraph>. The design is `docs/architecture/<area>/<feature>.md` (read all of it first). It is reviewed and answered by Navin: do not reopen its decisions; if something is wrong or missing, stop and report it. The feature entry is in `docs/features.md`.
The shared contract is written (main session): <list the files>. **You may not change them.** If you need a change, stop and report what and why.

## First steps (say them in your first progress line)
1. `git branch -m agent/<title>`; 2. `git merge --ff-only main`; 3. for each path in `/Users/navinpai/projects/sailing.nasha/.nasha-data/<feature>-contract-files.txt`: `mkdir -p "$(dirname path)" && cp "/Users/navinpai/projects/sailing.nasha/path" "path"`, then `git add` and commit "Contract and design copied from main (uncommitted there)"; 4. write your plan (3 to 8 steps, weights in tens adding to 100) to `.claude/progress/<title>.md` and tick each step the moment it is done; send one line to the main chat per step; report a blocked edit or denial at once, never work around it.

## Order of work: documentation first, then pause
1. Write your architecture document in `docs/architecture/<area>/` (named in your assignment): `> Last updated: <date>`, Mermaid flow charts (quoted labels, no semicolons), the schema where you store data, short numbered sections with file paths, no wall of text; end with a small table of your real choices for Navin with an empty `Navin: comments` column.
2. Commit it, then STOP and send a final report starting "PAUSED FOR REVIEW:" with the markdown link. No code before Navin reviews.
3. After the go: build. No tests and no test runs until the end, but you MUST compile what you touched (`dotnet build -m:1`, `pnpm check`, `pnpm lint`) with no errors or warnings (warnings are errors in NashaLib and NashaApi). Docs updated in the same change.
4. Last: write the tests under `Tests/` as the document says (headers cite the document; never a test name) and run only your own.

## Rules that always apply (read `.claude/CLAUDE.md`)
Own worktree and branch only; never commit to main, merge, push, create Azure resources, or edit `docs/instructions/open-items.md` (report leftovers one line each with file and line); never change sandbox or permissions; no secrets. Do not change files you do not own: stop and report. C# style and front-end style as CLAUDE.md. Safety and privacy: visibility checked on the server for every request; what the caller may not read is a 404; the ETag rules of the design are mandatory; no draft or non-public record in a cacheable answer. Tests move with the code; CI has no API, so every `/api/*` call in a spec is stubbed. Your own ports and `.nasha-data/localdb`. Retry `pnpm install` / `dotnet restore` once. Final report: branch, last commit, `git diff --stat main...agent/<title>`, what compiled, tests written and run, tests not run, leftovers.

## Who owns what
<one paragraph per stream: files owned, shared files with one-line additions, who regenerates openapi.json and schema.d.ts>

## Merging (not your job)
The main session merges the branches into a new branch, deletes the worktrees and branches, and starts a demo server. Keep your files separate so the merge is clean.
