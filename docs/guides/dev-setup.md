# Developer setup: a Mac from scratch to a local run

> Last updated: 2027-01-02 (the people verbs; earlier: the e2e job decides with plain git, not paths-filter; the e2e job runs on 4 workers; the e2e job caches its build and skips itself when no input changed; Local files are rows of the SQLite file; earlier: the attachment walkthrough adds a link); earlier: 2027-01-01 (the GitHub repository is renamed `svnasha`; earlier: 2026-12-31 (the local seed step uses the archive import; the local audit table has a `parent_id` column; earlier: 2026-12-30 (docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-25 (the dev sign-in `email` parameter; the export, import and verify verbs); earlier: 2026-12-21 (the Stats page description; earlier: 2026-12-20, scripts moved to Tests/Scripts; earlier: 2026-12-17; CSharpier owns C# layout; §5b boat registrations and settings; earlier: 2026-12-11; §4 the serverless end-to-end harness, default API stubs and `spec-impact.sh`; earlier: 2026-12-09; §3 trying uploads from the site; §3 photos and PDFs locally, Local data in SQLite and the PowerShell equivalents; §3 Test storage settings and §4 the live Cosmos store facts).))
> Goes with [tech-stack.md](../architecture/tech-stack.md), which owns the tool choices and versions (§8), the repo layout and ports (§2), and CI (§7). Project rules are in [CLAUDE.md](../../.claude/CLAUDE.md).

This guide gets a Mac from nothing to a running NashaWeb, site dev server and NashaFn, and explains the CI checks.
Versions aren't repeated here: the .NET SDK is pinned in [`global.json`](../../global.json), Node in [`.nvmrc`](../../.nvmrc), and pnpm in the `packageManager` field of [`Webs/NashaSite/package.json`](../../Webs/NashaSite/package.json).

> **Downloads on this Mac often fail on the first try and succeed when retried.** This happens with `brew`, `dotnet restore`, `pnpm install`, `az bicep install` and the corepack download of pnpm. Retry once before investigating.

## 1. Install the tools

Status on Navin's Mac is tracked in [tech-stack §8](../architecture/tech-stack.md#8-local-development). On a fresh Mac, install [Homebrew](https://brew.sh) first, then:

```bash
# GitHub CLI, then sign in (used for cloning, CI runs and Dependabot PRs)
brew install gh
gh auth login

# Azure CLI and Bicep. Sign in only when you need it; Azure changes go through Bicep and the pipeline (CLAUDE.md).
brew install azure-cli
az bicep install            # installs to ~/.azure/bin/bicep

# Azure Functions Core Tools 4 (the `func` command)
brew tap azure/functions
brew install azure-functions-core-tools@4

# nvm, for the Node version in .nvmrc. Follow brew's printed instructions to add nvm to ~/.zshrc.
brew install nvm
```

Clone the repo, then install the .NET SDK and Node versions it pins:

```bash
gh repo clone painavin/svnasha ~/projects/svnasha
cd ~/projects/svnasha

# .NET SDK: install the version global.json asks for into ~/.dotnet
curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
bash /tmp/dotnet-install.sh --jsonfile global.json
# add to ~/.zshrc if it isn't there yet:
#   export DOTNET_ROOT="$HOME/.dotnet"; export PATH="$DOTNET_ROOT:$DOTNET_ROOT/tools:$PATH"
dotnet --version            # must satisfy global.json

# Node: nvm reads .nvmrc. The nvm default may be an older Node, so run `nvm use` in each new shell.
nvm install
nvm use
node --version

# pnpm through corepack (bundled with Node); the first pnpm command downloads the pinned version
corepack enable pnpm
cd Webs/NashaSite && pnpm --version && cd ../..
```

**Editor:** VS Code with the extensions recommended in [`.vscode/extensions.json`](../../.vscode/extensions.json). VS Code offers to install them when you open the folder.

**Later, when the project needs them:**
- **Azurite** (storage emulator, no Docker): `npm install -g azurite` under the Node from `.nvmrc`. Run it with `azurite --location .azurite` from the repo root (`.azurite/` is gitignored).
- **gitleaks**, for the secret scan in `scripts/check.sh`: `brew install gitleaks` (see §4 and §6).

## 2. Build the .NET solution

```bash
cd ~/projects/svnasha
dotnet restore Nasha.sln
dotnet build Nasha.sln -m:1
```

**Why `-m:1`:**
- Without it, MSBuild starts worker nodes that talk over a local socket.
- The Claude Code sandbox blocks that socket, so the build hangs and then fails with 0 errors.
- `-m:1` keeps the build in one process.
- It's harmless outside the sandbox, so every command in this repo (VS Code tasks, CI, docs) uses it, and the commands stay the same everywhere.

Output goes to `Build/` (set by `Common.targets`, gitignored): `Build/bin/<Project>/<Configuration>/net11.0/`.

In VS Code, **Terminal → Run Build Task** (⇧⌘B) runs the same build (`build (solution)` in [`.vscode/tasks.json`](../../.vscode/tasks.json)).

## 3. Run locally

The ports below are the ones fixed in [tech-stack §2](../architecture/tech-stack.md#2-repository-layout).

### NashaWeb: built site and `/api` in one process

NashaWeb serves `Webs/NashaSite/dist`, so build the site first (§3, "Site"). Then:

```bash
Nasha__Environment=Local dotnet run --project Apps/NashaWeb
# open http://localhost:7180 and http://localhost:7180/api/health
```

NashaWeb **refuses to start** unless `Nasha__Environment` is `Local` or `Test`, so development sign-in can never run against production data ([tech-stack §2](../architecture/tech-stack.md#2-repository-layout), design rule 2). `Test` uses Cosmos and blob storage, so it also needs `Nasha__Storage__CosmosEndpoint` and `Nasha__Storage__BlobEndpoint` for a test account, and signs in to them as you (`az login`); `Local` keeps everything in memory unless you choose SQLite (next section) ([architecture §8](../architecture/logbook/logbook.md)).

NashaWeb runs **no timers**; to run a scheduled job once, use `NashaApp job run <name>` (when it exists).

**Signing in locally:**
- Click Sign in on the site (`/.auth/login/entra?post_login_redirect_uri=…`, which only exists in `Local`) to open a small chooser page with the sample users owner, editor, crew and lookout and an optional display name; it signs you in and returns you to the page you came from (a same-site path only, else `/`).
- The direct URL still works: `http://localhost:7180/.auth/login/dev?user=owner` (or `editor`, `crew`, `lookout`, `public`; `public` is signed in with no role, so it is a Guest), then `/account/`.
- Each sample user carries its role the way an Entra app role arrives (a `roles` claim through the real roles function code), only when `Nasha__Environment=Local`; for `Test` the route doesn't exist.
- Add `&name=Navin` (`?user=owner&name=Navin`) to sign in as that sample user under your own display name: it reaches the roles function as the `name` claim, so the people list and the "Tasks for" switch show it; the role, object id and email stay the sample user's.
- The name is 1 to 60 letters (any script), spaces, hyphens, apostrophes or full stops, anything else is a 400, and signing in without `name` restores the sample name.
- Add `&email=anna@example.org` to sign in as that sample user's **role** under that email, with an object id derived from the email (the same email is always the same person, and none is a sample id). It exists to test the people mapping of an import into Local ([export and backups §5.2](../architecture/export/export-and-backups.md#52-testing-the-mapping-in-local)): `/.auth/login/dev?user=crew&email=anna@example.org&name=Anna`. A plain address of up to 254 characters, stored in lower case; anything else is a 400; signing in without `email` restores the sample user; `Test` and `Prod` have no route at all.
- `/.auth/logout` signs out (and honours a same-site `post_logout_redirect_uri`).
- The real sign-in is described in [people §5](../architecture/people/people.md#5-sign-in-and-how-roles-reach-the-api); how its tenant is set up is in the [people, rebuilding the sign-in tenant](../architecture/people/people.md#rebuilding-the-sign-in-tenant).
- (`pnpm dev` forwards only `/api`, so sign in on port 7180.)

**One command (PowerShell 7):**
- [`scripts/run-local.ps1`](../../scripts/run-local.ps1) sets `Nasha__Environment=Local` and `Nasha__Storage__Provider=Sqlite` for that run only (your shell is restored afterwards), builds the site if `dist/` is stale, prints the sign-in URLs and the database path, and starts NashaWeb.
- `./scripts/run-local.ps1` starts it; `-Reset` deletes `.nasha-data/localdb/nasha.db*` (`-WhatIf` previews); `-BuildSite`, `-Port` and `-Force` do what they say.
- It refuses to run when `Nasha__Environment` is Test or Prod, and unsets the Cosmos and blob endpoints for the run.
- `Get-Help ./scripts/run-local.ps1 -Full` lists everything.

VS Code: the **NashaWeb** launch configuration ([`.vscode/launch.json`](../../.vscode/launch.json)) builds, sets `Nasha__Environment=Local` and starts the debugger. The `run NashaWeb` task does the same without the debugger.

**Basemap (map tiles, fonts, sprites):** NashaWeb serves them from `.nasha-data/basemap` (under the repository root) at `/basemap/...`; get them with `scripts/basemap-extract.ps1` and `scripts/basemap-fetch-assets.ps1`, which are for local development only ([basemap guide](../architecture/mapping/basemap-and-places.md)).

### Export, import and verify

`NashaApp export [<part>]`, `NashaApp import [<part>] <file>` and `NashaApp verify <file>` write, restore and check one SQLite archive file of what the boat creates or receives (parts: `documents`, `files`, `settings`, `audit`). An import is a dry run unless `--apply`. The design, the options and the flows are in [export and backups](../architecture/export/export-and-backups.md#5-the-commands) and [the SQLite archive](../architecture/export/sqlite-archive.md); the settings file alone is `export settings --out <file>` and `import settings <file>` (these replace the old `settings export` and `settings import`). Archives go under `.nasha-data/exports/` (git-ignored) and hold personal data. Against production, run them through `scripts/nasha-prod.ps1 export` (or `import <file>`, `import <file> --apply`): it sets the four production values the CLI needs ([deploy §4.3](deploy.md)) for that run, adds `--env prod` and removes them afterwards.

### Local data in SQLite

By default Local is **in memory and starts empty**.
To test with data that survives restarts and is shared by NashaWeb and NashaApp, set `Nasha__Storage__Provider=Sqlite` (Local only: Test and Prod refuse it at startup).
The provider values and defaults are in [storage §1](../architecture/common/storage.md#1-cosmos-db-svnasha-cosmos-database-nasha-1000-rus-shared-free-tier).

- **Where:** `.nasha-data/localdb/nasha.db` under the repo root (gitignored), whatever folder you start from, so both programs open the same file; plus `nasha.db-wal` and `nasha.db-shm` while it's open. **Everything Local keeps is in this one file**: documents, audit log, GPS fixes, raw payloads, photos and PDFs, and the site's public files. Wiping the file wipes all of it; earlier `media`, `raw` and `site-files` folders are no longer read (pre-production: import an archive again).
  - Change it with `Nasha__Storage__SqlitePath` (relative paths are under the repo root).
- **Run it:** the VS Code launch configuration **NashaWeb (SQLite)**, or the bash and PowerShell commands below.
- **Seed it:** `NashaApp import <archive-folder> --env local --apply` with the same setting writes an exported archive into that file, and NashaWeb shows it ([export and backups](../architecture/export/export-and-backups.md)).
  - Dev sign-in records each sample user in the people list, as in Azure.
- **Status migration:** `NashaApp logbook migrate-statuses [--apply] --env local` rewrites projects stored as `InProgress` or `Testing` as `Active` in that file ([logbook maintenance guide](logbook-maintenance.md)); a local file that still holds them fails on read until it has been run.
  - Try it on a copy of the file, pointed at with `Nasha__Storage__SqlitePath`.
- **People:** `NashaApp logbook people --env local` lists them, enabled or disabled ([logbook maintenance guide](logbook-maintenance.md#who-is-enabled-or-disabled-logbook-people)); `users disable` marks one disabled in production only, and its mark is tested against a copy of the file.
- **Logbook check:** `NashaApp logbook verify --env local` is a read-only consistency report over that file ([logbook maintenance guide](logbook-maintenance.md#checking-the-logbook-logbook-verify)).
- **Audit search:** the local `audit_log` table has a `parent_id` column and indexes since 2026-12-31; a file made before that fails on the first audit write, so delete it (below) once. `GET /api/audit` and the `search_audit_log` tool then search that table as the Owner ([audit search](../architecture/common/audit-search.md)); the Cosmos index and `NashaApp audit reindex` exist only in Test and Prod.
- **Wipe it:** stop NashaWeb, then delete the file (below). It's recreated empty on the next start.
- **What it can't prove:** Cosmos request charges (RU) and throttling (429), the indexing policy and the composite index, the exact ETag format (SQLite's is a random quoted GUID), partition behaviour, and Azure latency.
  - Run the live Cosmos facts (§4) for those.
  - The store logic itself (paging, counts, views, ETags, delete marks, people) is the same code.

```bash
Nasha__Environment=Local Nasha__Storage__Provider=Sqlite dotnet run --project Apps/NashaWeb
rm -f .nasha-data/localdb/nasha.db*       # wipe
```
A database made before the GPS fix rename (2026-12-11) keeps an unused old `fixes` table and its old GPS fixes are not read: wipe it as above and reimport with `NashaApp tracking import-garmin --apply`.

**PowerShell** (`VAR=value command` is bash-only; in PowerShell set `$env:` variables first, and they last for that session):

```powershell
$env:Nasha__Environment = "Local"
$env:Nasha__Storage__Provider = "Sqlite"
dotnet run --project Apps/NashaWeb
Remove-Item .nasha-data/localdb/nasha.db* -ErrorAction SilentlyContinue   # wipe, with NashaWeb stopped

# Production NashaApp verbs ([logbook maintenance guide](logbook-maintenance.md)); the endpoints are your Cosmos and blob account endpoints
$env:NASHA_OWNER_OBJECT_ID = az ad signed-in-user show --query id -o tsv
$env:Nasha__Storage__CosmosEndpoint = "https://<cosmos-account>.documents.azure.com:443/"
$env:Nasha__Storage__BlobEndpoint = "https://<storage-account>.blob.core.windows.net/"
Remove-Item Env:Nasha__Storage__Provider   # Prod uses Cosmos; a leftover Sqlite is refused
```

### Photos and PDFs locally

The upload flow runs without Azure: NashaWeb (Local only) answers the signed `/api/local-media/...` links the API hands out, the way a SAS link works in Azure.
By default the files are in memory and vanish on restart; with `Nasha__Storage__Provider=Sqlite` they are rows of the database's blobs table, inside `nasha.db`; there is no media folder.
The links are signed fresh per process, so a link from before a restart no longer works.

The numbers (link lifetimes, block size, limits) are in [storage §2 and §8](../architecture/common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only).
The site's Attach control ([site-design §8](../architecture/site/site-design.md#8-logbook-pages)) uploads through them, so to try it:

1. Build the site (`pnpm build` in `Webs/NashaSite`).
2. Start NashaWeb.
3. Sign in at `/.auth/login/dev?user=owner`.
4. Open a project and use Add note > Attach.

Curl below shows the same calls by hand.
The end-to-end spec `Tests/NashaSite.Tests/e2e/logbook-attachments.spec.ts` runs against it: start NashaWeb on your own port and run `E2E_BASE_URL=http://localhost:7181 pnpm exec playwright test e2e/logbook-attachments.spec.ts` (it skips itself without `E2E_BASE_URL`).
Local never uses block upload, so a PDF goes up in one write; block upload and CORS are only exercised against Azure.

Sign in with the development cookie (`nasha_dev_user=editor`, `crew`, `owner`).

```bash
Nasha__Environment=Local Nasha__Storage__Provider=Sqlite ASPNETCORE_URLS=http://localhost:7182 dotnet run --project Apps/NashaWeb
B=http://localhost:7182/api; E='Cookie: nasha_dev_user=editor'; J='content-type: application/json'
P=$(curl -s -H "$E" -H "$J" -d '{"title":"Winch service","category":"Rigging","priority":"Normal","status":"Planned"}' $B/vessels/nasha/projects | jq -r .id)
N=$(curl -s -H "$E" -H "$J" -d '{"text":"Serviced the winch."}' $B/vessels/nasha/projects/$P/notes | jq -r .id)
(printf '\xff\xd8\xff\xe0'; head -c 1996 /dev/zero) > winch.jpg          # 2000 bytes that start like a JPEG

# 1. ask for a slot: the attachment is Pending, and you get a write-only link (capture is optional, Owner and Editors only)
R=$(curl -s -H "$E" -H "$J" -d '{"kind":"Photo","fileName":"winch.jpg","contentType":"image/jpeg","sizeBytes":2000,"isMoney":false,"caption":"After service","capture":{"capturedAt":"2026-12-09T15:04:05Z","latitude":26.1,"longitude":-80.1}}' $B/vessels/nasha/projects/$P/notes/$N/attachments)
A=$(echo "$R" | jq -r .attachment.id); U=$(echo "$R" | jq -r .upload.url)
# 2. upload to the link (no sign-in: the signature is the credential)
curl -s -X PUT -H 'x-ms-blob-type: BlockBlob' --data-binary @winch.jpg "http://localhost:7182$U"
# 3. complete: the server checks the size and the first bytes, then marks it Ready
curl -s -H "$E" -X POST $B/vessels/nasha/projects/$P/notes/$N/attachments/$A/complete | jq '.attachments'
# 4. read: Crew get a read-only link (and no capture); the file is served private, no-store
RL=$(curl -s -H 'Cookie: nasha_dev_user=crew' $B/vessels/nasha/projects/$P/notes/$N/attachments/$A | jq -r .url)
curl -s -o out.jpg "http://localhost:7182$RL"
# 5. delete (Editor, Owner)
curl -s -H "$E" -X DELETE $B/vessels/nasha/projects/$P/notes/$N/attachments/$A | jq '.attachments'
# 6. a link goes through the same add route: Ready at once, no upload (upload is null)
curl -s -H "$E" -H "$J" -d '{"kind":"Link","url":"https://example.com/manual","title":"Manual"}' $B/vessels/nasha/projects/$P/notes/$N/attachments | jq '.attachment, .upload'
```

What to try: complete before uploading (400, the slot stays), upload a PNG as `image/jpeg` and complete it (400, the blob and the attachment are removed), upload with a read link (403), ask for an upload as Crew (403), a `capture` with latitude 91 (400).

`NashaApp logbook clean-pending --env local` lists uploads asked for but never completed and older than the stale age; `--apply` removes them. **What it can't prove:** a real SAS link, the blob CORS rule, block upload and resume from a browser, and the user-delegation key; those are first exercised in Azure ([deploy runbook §4.1](deploy.md)).

### Site: Astro dev server with hot reload

```bash
cd Webs/NashaSite
nvm use
pnpm install
pnpm dev                     # http://localhost:4321
```

The dev server forwards `/api` to NashaWeb, so run NashaWeb in a second terminal when a page calls the API. To produce the `dist/` that NashaWeb serves, run `pnpm build`.

### NashaFn: Azure Functions host

NashaFn reads its settings from `Webs/NashaFn/local.settings.json`, which is **gitignored and must never be committed**. Start from the committed example:

```bash
cp Webs/NashaFn/local.settings.example.json Webs/NashaFn/local.settings.json
# fill in local values only; secrets belong in Key Vault, never in this file's history
```

Then either:

```bash
cd Webs/NashaFn
func start                   # builds the project, then starts the host on http://localhost:7071
```

or, inside the Claude Code sandbox (where `func start`'s own build would hit the `-m:1` problem), build first and start the host from the build output:

```bash
dotnet build Nasha.sln -m:1
cd Build/bin/NashaFn/Debug/net11.0
func host start
```

If `local.settings.json` points `AzureWebJobsStorage` at `UseDevelopmentStorage=true`, start Azurite first (§1).

VS Code: the `func: host start` task does the second form. To debug, start it, then run **Attach to .NET Functions** and pick the worker process.

### NashaApp: the CLI

```bash
dotnet run --project Apps/NashaApp -- version              # environment defaults to local
dotnet run --project Apps/NashaApp -- version --env test   # --env goes before or after the verb
dotnet run --project Apps/NashaApp -- --help               # or -h; `version -h` for one verb
dotnet run --project Apps/NashaApp -- @args.rsp version    # response file holding options such as --env test
```

After changing a catalog entry (`SettingsCatalog.cs`), run `dotnet run --project Apps/NashaApp -- settings docs` to regenerate [settings-reference.md](settings-reference.md); `settings docs --check` says whether it is current, and a unit test fails when it is not.

Every verb that runs ends with a line such as `Took 12.3 s.` (`240 ms`, `12.3 s`, `2 min 05 s`), on success and on failure.
It goes to **stderr**, so a pipe reading the output never sees it, and it times only the work, not the `prod` confirmation.
`--help` and usage errors print no time.

Roles aren't managed with NashaApp: they're Entra app roles on `svnasha-web`, assigned in the Entra admin center ([people §5](../architecture/people/people.md#5-sign-in-and-how-roles-reach-the-api)).

Commands that touch production need `--env prod`, Navin's own Azure sign-in and a confirmation that you type (`prod`); piped or redirected input is refused ([CLAUDE.md](../../.claude/CLAUDE.md), "Privacy and Security").
The parsing rules and exit codes are in [tech-stack §2](../architecture/tech-stack.md#2-repository-layout), design rule 2.

## 4. Tests and checks

**After an API change**: run `NASHA_UPDATE_OPENAPI=1 dotnet test -m:1` to rewrite the OpenAPI snapshot `Webs/NashaSite/src/api/openapi.json`, then `pnpm api:types` in `Webs/NashaSite` to regenerate `src/api/schema.d.ts`, and commit both.
`OpenApiSnapshotFacts` and `pnpm api:types:check` (a `scripts/check.sh` and CI step) fail when either is stale ([architecture §8](../architecture/logbook/logbook.md)).

**In the Claude Code sandbox** the `dotnet test` step of `scripts/check.sh` fails with a vstest socket error (`SocketException 13`); run `dotnet build -m:1`, `dotnet csharpier check .`, `dotnet format style Nasha.sln --verify-no-changes` and `dotnet test -m:1` directly, and the Playwright tests with `NASHA_E2E_SERVERLESS=1`.

**The live Cosmos store facts** (`LiveCosmosLogbookStoreContractFacts`) run the store contract against a real Cosmos container, and are skipped unless `NASHA_COSMOS_TEST_ENDPOINT` is set (CI has no emulator).

- Point it at a **test** account, never `svnasha-cosmos` (the facts refuse it); `NASHA_COSMOS_TEST_DATABASE` and `NASHA_COSMOS_TEST_CONTAINER` default to `nasha` and `logbook`.
- The container must exist (as `cosmos.bicep` makes it) and your sign-in (`az login`) needs a Cosmos data role on it.
- Each run writes to vessel ids of its own and deletes what it made.

**Before every push, run `scripts/check.sh` at the repo root.** It runs what CI runs ([`ci.yml`](../../.github/workflows/ci.yml), §5), job by job and in the same order, and stops at the first failure.
If it passes, CI's check jobs pass too, except for the gaps listed below.

```bash
scripts/check.sh                  # every CI job: dotnet, site, secrets
scripts/check.sh dotnet site      # only the jobs named
scripts/check.sh --skip-e2e       # without the Playwright tests; the summary lists what wasn't run
                                  # (the Playwright tests use the preview server, or the serverless harness where no port opens)
```

| Job | Steps, in order (each is the CI step of the same name) |
|---|---|
| `dotnet` | `dotnet restore Nasha.sln`; `dotnet build -m:1 -c Release --no-restore`; `dotnet test -m:1 -c Release --no-build`; `dotnet tool restore`; `dotnet csharpier check .`; `dotnet format style` and `dotnet format analyzers` with `--verify-no-changes --no-restore` |
| `site` (CI splits the end-to-end tests into its own `e2e` job; locally they stay the last steps here) | Picks the Node in `.nvmrc` from nvm if the shell has another; then in `Webs/NashaSite`: `pnpm install --frozen-lockfile`, `check`, `lint`, `format:check`, `test`, `build`, `test:dist`, `test:e2e` |
| `secrets` | `gitleaks git --config .gitleaks.toml --redact --exit-code 1 .` over the whole history, then `gitleaks git --pre-commit` (and `--staged`) over uncommitted changes, which CI never sees until they're committed. Fails if gitleaks isn't installed (`brew install gitleaks`), and notes it if the version isn't the one CI pins (`GITLEAKS_VERSION` in `ci.yml`). |
| `live` (only when named) | `scripts/check-live-auth.sh`: a direct call to `svnasha-fn` with a forged `x-ms-client-principal` must get 401, and the same header through `www` must not come back as Owner. It calls **production**, so it's never in the default set; run `scripts/check.sh live` after every Infra deploy ([deploy runbook §4](deploy.md#4-routine-infrastructure-deploy)). CI runs it after every API deploy. |

It also does what CI's `CI=true` does: `.only` in a Vitest or Playwright test fails (`--allowOnly=false`, `--forbid-only`).
It warns when there are uncommitted or untracked files, because CI only sees what's committed.
[`publish.sh`](../../scripts/publish.sh) sources `check.sh`, so `scripts/publish.sh api` runs the `dotnet` job and `scripts/publish.sh site` the `site` job (§5a).

In VS Code, the **check (as CI)** task runs it.

**Opt-in pre-push hook:** `git config core.hooksPath .githooks` runs `scripts/check.sh` before every `git push` ([`.githooks/pre-push`](../../.githooks/pre-push)). `git push --no-verify` skips it once.

To fix what the checks report: `dotnet csharpier format .` (C# layout, width 80, [`.csharpierrc.yaml`](../../.csharpierrc.yaml), tool version pinned in [`.config/dotnet-tools.json`](../../.config/dotnet-tools.json)) and `pnpm format` (in `Webs/NashaSite`) rewrite formatting.

**The site's three kinds of test** live in [`Tests/NashaSite.Tests/`](../../Tests/NashaSite.Tests/), next to `Tests/NashaLib.Tests/`, and run through `Webs/NashaSite/package.json`:
- The folders are `unit/` (mirrors `Webs/NashaSite/src/`), `e2e/` and `dist-tests/`.
- It has no `package.json` of its own: `pnpm install` in `Webs/NashaSite` links `Tests/NashaSite.Tests/node_modules` to the site's (`scripts/link-test-modules.mjs`), so there is one install.
- The tests reach the site's code through the `@site/*` alias (`Webs/NashaSite/src/*`), set in `tsconfig.json`, `vitest.config.ts` and `vitest.dist.config.ts`.
- `pnpm check`, `pnpm lint` and `pnpm format:check` cover the tests too.

- **Unit** (`pnpm test`, `Tests/NashaSite.Tests/unit/**/*.test.ts`): logic in `src/lib/`, and components rendered with Astro's container API. Runs before the build.
- **Built pages** (`pnpm test:dist`, [`dist-tests/built-pages.test.ts`](../../Tests/NashaSite.Tests/dist-tests/built-pages.test.ts), config `vitest.dist.config.ts`): no browser and no server, so it runs anywhere, including the Claude Code sandbox.
  - It reads every `dist/**/*.html` and checks:
    - A `lang`.
    - Exactly one non-empty `<title>` in the head.
    - A meta description.
    - Exactly one `<h1>` and one `<main>`.
    - A canonical link or `noindex`.
    - Every inline script and style's SHA-256 in the page's CSP meta tag.
    - No `style=` attributes ([site plumbing §3](../architecture/site/site-plumbing.md#3-static-web-apps-config-and-the-content-security-policy)).
  - [`dist-tests/site-shell.test.ts`](../../Tests/NashaSite.Tests/dist-tests/site-shell.test.ts) checks the site shell on every page ([site design §7](../architecture/site/site-design.md#7-the-header-the-tabs-and-the-pages)):
    - The tab pages exist with unique titles and descriptions.
    - The shared header and every public tab link.
    - The right tab (and only it) marked current.
    - Logbook and Admin and every other role-gated element built hidden.
    - A signed-out Sign in link back to the same page.
    - No email addresses or coordinate-like numbers in any page.
  - It needs `pnpm build` first, so it isn't part of `pnpm test`, which CI runs before the build.
  - A new whole-page rule (something every page must have) goes here.
- **End-to-end** (`pnpm test:e2e`, `e2e/`, config `playwright.config.ts`): Playwright and axe-core in a real browser.
  - `home.spec.ts` checks that Home loads with a title and exactly one `h1`, and lets Tab reach the theme switch. `season-timelapse.spec.ts` covers the Stats season timelapse card with both calls stubbed (public, crew, no years, a failed call, keyboard, axe in both themes).
  - `navigation.spec.ts` covers the tabs (each opens its page and is marked current, Back, the keyboard, the phone tab bar's sideways scroll, the arrows and the cut-off tab, no sideways page scroll), the regions-only Where we are page, and axe in light and dark on every page.
  - `header.spec.ts` covers:
    - The header signed out, as a guest (no Logbook or Admin tab; the account page thanks them, in both themes), as crew and as owner.
    - The account menu (focus, Esc, focus leaving, a click outside, axe with it open).
    - The remembered tabs (drawn at parse with both calls delayed, corrected, cleared on sign-out, a tampered or expired entry ignored).
    - It stubs `/.auth/me` and `/api/me` with `page.route`, so it runs on any server (`e2e/support.ts`).
  - They use the installed **Edge** (`channel: 'msedge'`), locally and in CI (GitHub's `ubuntu-latest` image preinstalls it, so CI downloads no browser).
  - `E2E_BROWSER=chromium` runs Playwright's bundled Chromium instead (after `pnpm exec playwright install chromium`).
  - They start `pnpm preview --port 4400` themselves, or reuse one already running.
  - With `E2E_BASE_URL` set they start no server and test that address instead, for example NashaWeb (`E2E_BASE_URL=http://localhost:7180 pnpm test:e2e`) or the live site after a publish (`E2E_BASE_URL=https://www.svnasha.com pnpm test:e2e`).
  - `pnpm exec playwright test --list` lists them without a browser or server.

### The serverless harness

**Inside the Claude Code sandbox no port can be opened**, so there is no preview server, and Edge aborts at start-up if its profile directory is under the default `TMPDIR` (`SingletonSocket: Operation not permitted`).
The end-to-end tests still run there through a harness that needs no server:

```bash
cd Webs/NashaSite && pnpm build                                  # dist/ must exist
NASHA_E2E_SERVERLESS=1 pnpm exec playwright test                 # the whole suite, about 35 s
NASHA_E2E_SERVERLESS=1 pnpm exec playwright test e2e/header.spec.ts   # one spec
scripts/check.sh e2e                                             # only the end-to-end step, on the dist/ already built
scripts/check.sh site                                            # picks the harness itself when no port can be opened
```

**Known limit (2026-12-11, Claude sandbox on Navin's Mac):**
- The `pnpm exec playwright test` and `pnpm test:e2e` commands above pass when the Claude Bash tool runs them as the command itself (212 specs listed by `playwright test --list` on 2026-12-11; the last known run was 205 passed and 7 skipped; they passed three runs in a row when there were 198).
- The same command wrapped in a script (`scripts/check.sh`, `bash some.sh`) makes Edge abort with `Failed to bind() .../SingletonSocket: Operation not permitted`, whatever `TMPDIR` says, so `scripts/check.sh` picks the harness but cannot launch Edge there.
- Cause not found; it looks like the sandbox's process wrapper, which is not ours to change.
- In a normal terminal `scripts/check.sh` uses the preview server and is unaffected.
- In the sandbox, run `scripts/check.sh site --skip-e2e` for the rest and the e2e command above for the browser tests.

How it works ([`e2e/serverless.ts`](../../Tests/NashaSite.Tests/e2e/serverless.ts), [`e2e/support.ts`](../../Tests/NashaSite.Tests/e2e/support.ts), [`playwright.config.ts`](../../Webs/NashaSite/playwright.config.ts)):
- With `NASHA_E2E_SERVERLESS=1` the base URL is `http://nasha.test`, which has no DNS, and every browser context answers requests to it from `dist/` the way `astro preview` does: the exact file, then `<path>/index.html`, else `404.html` with status 404, with content types by extension.
  - Any other origin is refused, so a page that calls out (YouTube, blob storage) must be stubbed by the spec, as in CI.
- `/api/*` and `/.auth/*` are **never** served: they get a 404 problem answer unless the spec stubs them, as in CI (next section).
- The config sets `TMPDIR=/tmp/nasha-e2e-tmp` for the browser, because Edge binds a socket in its profile directory and the sandbox allows that under `/tmp` only. The browser is still the installed Edge (`channel: 'msedge'`).
- `scripts/check.sh` chooses the mode itself: the preview server when a port can be opened (CI, a normal terminal), the harness when not, and `E2E_BASE_URL` against that server.
  - Its log says which ran, and its closing note says when it was the harness.
  - `NASHA_E2E_SERVERLESS=1` forces the harness, `=0` forces the preview server.

**Differences from the preview server that matter:**
- None of the harness, the preview server or NashaWeb applies the `staticwebapp.config.json` route rules, headers or the `/admin/settings*` 301 (a Static Web Apps rule), so the specs don't depend on them.
- The harness has no HTTP layer: no real cache or response headers, no network errors beyond what a spec injects with `route.abort`.
- A spec that must hit a real server (`logbook-attachments.spec.ts`, which needs NashaWeb in Local mode) skips itself without `E2E_BASE_URL`, so it does not run in the harness.
- CI keeps the preview server and its retry (`retries: 1`); run the harness before pushing and CI as the proof.

**Default stubs and the guard.**
- Every spec imports `test` from `e2e/support.ts`, which registers a first, lowest-priority route for `/api/*` and `/.auth/*`: a 404 `application/problem+json` answer.
- A route the spec adds later wins.
- Any call that reached the default, except the ambient ones every page makes (`AMBIENT_API` in `support.ts`), is printed as `[e2e] <test>: no stub for GET /api/...` and added to the test's annotations.
- `NASHA_E2E_STRICT_API=1` fails the test instead.
- `ignoreApi(page, pattern)` marks calls a test is deliberately not about.

**Which specs does a change touch?**
- `scripts/spec-impact.sh --staged` (or `--commit <rev>`, or file names) greps `e2e/`, `Tests/NashaSite.Tests/unit/**/*.test.*` and `dist-tests/` for the changed routes, component names, visible text and API paths, so those can be run first.
- It is a grep: its header says what it misses.
- Writing specs: [e2e-specs.md](e2e-specs.md).

If a Claude session should run the whole check from the allowlist instead, the exact command can go on the project tool allowlist, which only Navin changes ([CLAUDE.md](../../.claude/CLAUDE.md)).
That is no longer needed for the end-to-end tests; `exact_match` means only the bare command `scripts/check.sh` from the repo root:

```text
scripts/check.sh,exact_match,Local CI check - runs Edge and the preview server for the e2e tests
```

**What `scripts/check.sh` can't reproduce**, so CI can still fail on it:
- **Linux and case-sensitive paths.** CI runs on Ubuntu; macOS file names aren't case-sensitive, so an import whose case doesn't match the file passes here and fails there.
- **The Edge version** for the end-to-end tests: CI uses the Edge that GitHub's runner image carries, which can differ from yours.
- **Static Web Apps headers.** Neither `pnpm preview` nor NashaWeb sends the headers in `staticwebapp.config.json` (the CSP header half, HSTS, caching, the 404 rewrite).
  - `test:dist` checks the meta half of the CSP; the header half is only exercised on the live site, by running the end-to-end tests with `E2E_BASE_URL=https://www.svnasha.com` after a publish.
  - CI doesn't do that yet.
- **A newer gitleaks rule set** if your gitleaks isn't the pinned version (the script warns), and a cold NuGet or pnpm cache, which only matters when a download fails.
- **The publish jobs** (`publish-site`, `publish-fn`) need Azure, so they aren't checked locally; `scripts/publish.sh` is their local equivalent (§5a).

## 5. Continuous integration

[`.github/workflows/ci.yml`](../../.github/workflows/ci.yml) runs on every push to `main` (we commit straight to `main`), on pull requests to `main` (Dependabot's, for now), and on demand.
Four check jobs run in parallel; on a push to `main`, two publish jobs follow once all four pass (§5a):

| Job | What it does |
|---|---|
| `dotnet` | Installs the SDK from `global.json`, restores (NuGet cache keyed on the `.csproj` files and `Directory.Packages.props`), builds Release, tests, and runs `dotnet csharpier check .` plus `dotnet format style` and `analyzers` (`--verify-no-changes`). Test results (`.trx`) are uploaded as the `test-results` artifact. |
| `site` | Installs pnpm from `packageManager` and Node from `.nvmrc` (pnpm store cached on `pnpm-lock.yaml`), then `pnpm install --frozen-lockfile`, `check`, `lint`, `format:check`, `test`, `build` and `test:dist`. The built site is uploaded as the `site-dist` artifact. |
| `e2e` | Same pnpm and Node setup, then `pnpm install --frozen-lockfile`, `build` (its own copy of `dist/`, restored from a cache when no site file changed: the key hashes `src`, `public`, `scripts`, the Astro, TypeScript and pnpm config, `package.json`, the lockfile and `.nvmrc`, and any new file that feeds the build must be added to it), a step that prints the preinstalled Edge's version, and `test:e2e`, which serves `dist/` with `pnpm preview` on port 4400, on 4 workers (`workers` in `playwright.config.ts`; Playwright's default would be 2 on the runner's 4 vCPUs; revert that one line if specs flake under load). Runs alongside the other jobs, and publishing waits for it. It first decides whether to run: a push to `main` is diffed against the last commit whose CI run was green (not the previous push, so a docs-only push after a failed one still runs the tests), a pull request against its base, with plain `git diff --name-only` on `Webs/NashaSite/`, `Tests/NashaSite.Tests/`, `.nvmrc` and `ci.yml` (not `dorny/paths-filter`: this repository's commit ids are SHA-256, 64 characters, which the action does not accept as a base). If none changed, every later step is skipped and the job ends green, so the publish jobs' `needs` still holds; a run by hand, or one with no green commit to compare with, always runs the tests. The Playwright report is uploaded as `playwright-report` when a test fails. |
| `secrets` | Runs the gitleaks CLI (pinned version and SHA-256 in the workflow) over the **whole git history** with [`.gitleaks.toml`](../../.gitleaks.toml). Findings are redacted in the log and in the `gitleaks-report` artifact. |

The workflow has read-only repository permissions (the publish jobs add only `id-token: write` for the Azure sign-in), and a newer push cancels an older run on other branches; runs on `main` are never cancelled, so a publish can't be stopped halfway.

```bash
gh workflow run ci.yml          # run it by hand
gh run watch                    # follow the latest run
gh run view --log-failed        # show the failing step's log
```

**Dependabot** ([`.github/dependabot.yml`](../../.github/dependabot.yml)) checks NuGet, the site's npm packages (pnpm lockfile) and the GitHub Actions weekly. Minor and patch updates come as one grouped PR per ecosystem; major updates come one PR each.

**If gitleaks fails:**
- Treat it as a real leak until proven otherwise.
- Rotate the secret first, then remove it from history; deleting it in a later commit isn't enough.
- Only a confirmed false positive goes into `.gitleaks.toml`'s allowlist, with a comment saying why.

## 5a. Publishing the site and the API

Deploying and rebuilding the infrastructure, rolling back and recovering are in the [deploy runbook](deploy.md).

The site lives on the static web app `svnasha-swa` at **https://www.svnasha.com**.
The API is the Functions app `svnasha-fn` (Flex Consumption), linked as the static web app's backend, so the site's `/api/*` is proxied to it (for example https://www.svnasha.com/api/health).
Both are created from [`Infra/main.bicep`](../../Infra/main.bicep).

**Automatically**, every push to `main` that passes all four CI check jobs runs two independent jobs at the same time in [`ci.yml`](../../.github/workflows/ci.yml).
Both sign in to Azure as `svnasha-id-github` through OIDC (no secret in GitHub; the repo has the variables `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`), and each has its own non-cancelling concurrency group, so two deploys of the same thing never overlap.

| Job | What it does |
|---|---|
| `publish-site` | Fetches the upload key for that run only, uploads the `site-dist` artifact. |
| `publish-fn` | `dotnet publish Webs/NashaFn/NashaFn.csproj -m:1 -c Release`, then deploys the output with [`Azure/functions-action@v1`](https://github.com/Azure/functions-action). |
| `verify-live` | Runs only once **both** publish jobs have succeeded. Checks the live site answers 200, waits up to 60 s for `https://www.svnasha.com/api/health` to return 200 with `"status":"ok"` (through the site's proxy, so it also proves the backend link), then runs [`scripts/check-live-auth.sh`](../../scripts/check-live-auth.sh). It needs no Azure sign-in. |

- **How the API deploy authenticates.** On Flex Consumption the only code deployment is *package deployment* ("one deploy"): the client posts the zip to `/api/publish` on the app's `scm` host, and the platform stores it in the app's deployment blob container ([Deployment technologies](https://learn.microsoft.com/azure/azure-functions/functions-deployment-technologies#flex-consumption-package-deployment), [Package-based deployment](https://learn.microsoft.com/azure/azure-functions/deployment-zip-push?pivots=flex-consumption-plan)).
  - After `azure/login`, the action uses that Entra (OIDC) session, finds the app through Resource Manager, detects Flex itself and posts with a bearer token, so **SCM basic auth stays disabled** and no publish profile exists ([GitHub Actions for Functions](https://learn.microsoft.com/azure/azure-functions/functions-how-to-github-actions)).
  - The `sku: flexconsumption` input is only for publish-profile sign-in, so we don't set it.
- **Required role:** `svnasha-id-github` needs **Website Contributor scoped to `svnasha-fn`** (granted by the Bicep), on top of its role on `svnasha-swa`. Running `scripts/publish.sh api` yourself needs the same role or higher on `svnasha-fn`.
- **The publish jobs are independent on purpose.** They run in parallel, so the site still publishes if the API deploy fails and the other way round.
  - `verify-live` is skipped if either one fails; a failing health check there means the app isn't deployed or isn't linked yet.
  - The landing page's health badge asks `/api/health` from the browser at view time, so it doesn't matter which job finishes first.
- **The brief mixed-version window.** The two deploys finish at different moments, so for about a minute the new site can be live with the old API, or the reverse.
  - Rule: a new API field must work with the old site, and a new site must tolerate the old API (a missing field or a 404 on a new route).
  - Split a breaking change over two pushes: API first, then the site that needs it.
- **The publish output must keep the hidden `.azurefunctions/` folder** (the function metadata loader).
  - The action and `scripts/publish.sh` zip the whole folder, so it is kept; if you ever pass the output through `actions/upload-artifact`, set `include-hidden-files: true`.
  - There's no `functions.metadata` file: the worker indexes the functions at startup (`workerIndexing` in `worker.config.json`).

**On demand**, use `scripts/publish.sh` at the repo root. It needs `az login` with access to `sub-free`.

```bash
scripts/publish.sh                      # the API, then the site
scripts/publish.sh api                  # scripts/check.sh dotnet, then publish NashaFn, deploy to svnasha-fn, check /api/health
scripts/publish.sh site                 # scripts/check.sh site (end-to-end tests included), then upload dist/, check the live site
scripts/publish.sh api --skip-checks    # skips the checks (the site is still built)
scripts/publish.sh site --skip-e2e      # the site checks without the end-to-end tests (inside the Claude Code sandbox, §4)
```

`publish.sh` runs the same checks as CI's `dotnet`, `site` and `e2e` jobs by sourcing `check.sh` (§4), but not the secret scan; run `scripts/check.sh secrets` (or the whole `scripts/check.sh`) first.
The API deploy runs `az functionapp deployment source config-zip`, Microsoft's documented CLI path for Flex.
For a Flex app the CLI always uses your sign-in's Entra token rather than basic auth.

After the deploy it waits about a minute for the triggers to sync, then fetches the host key through Resource Manager and checks the host status itself.
Neither the token nor the key is printed.

**Inside Claude Code**, the deploys need these domains on the allowlist. Navin decides; a session never changes the allowlist ([CLAUDE.md](../../.claude/CLAUDE.md)).

| Deploy | Domains |
|---|---|
| Site | `aka.ms`, `swalocaldeploy.azureedge.net`, `swalocaldeployv2-bndtgugjgqc3dhdx.b01.azurefd.net` (Microsoft's upload tool), `azurestaticapps.net` and `blob.core.windows.net` (the upload itself). |
| API | `login.microsoftonline.com` (tokens), `management.azure.com` (finding the app, its settings and host key), `svnasha-fn.scm.azurewebsites.net` (the package upload to `/api/publish` and the deployment status), `svnasha-fn.azurewebsites.net` (the CLI's host-status check), and `www.svnasha.com` (our health check). If the app is created with a unique regional default hostname, the two `azurewebsites.net` names look like `svnasha-fn-<hash>.<region>-01.azurewebsites.net` instead; `az functionapp show -n svnasha-fn -g svnasha-rg --query "hostNameSslStates[].name"` lists the real ones. `dotnet publish` also needs NuGet (`api.nuget.org`), as for any build. |

**Infrastructure changes** (`Infra/*.bicep`) are not deployed by CI. They're run by hand after a `what-if` preview that Navin approves:

```bash
export NASHA_DNS_SUBSCRIPTION_ID=$(az account show --subscription sub-paid --query id -o tsv)
az deployment sub what-if --subscription sub-free --location eastus2 --name svnasha-site \
  --template-file Infra/main.bicep --parameters Infra/main.prod.bicepparam
```

Once the boat registrations exist ([§5b](#5b-boat-sign-in-the-entra-registrations-and-settings)), also export `NASHA_BOAT_TENANT_ID`, `NASHA_BOAT_API_CLIENT_ID` and `NASHA_BOAT_DEVICE_CLIENT_IDS` before every deploy.
Without them the deploy clears svnasha-fn's `Nasha__Boat__*` settings and every boat is refused; `what-if` doesn't show app settings, so it won't warn you.
The same goes for `NASHA_DIRECTORY_TENANT_ID`, `NASHA_DIRECTORY_CLIENT_ID` and `NASHA_WEB_CLIENT_ID` (the logbook's people list, [deploy runbook §3](deploy.md#3-inputs-that-never-go-in-git)).

## 5b. Boat sign-in: the Entra registrations and settings

The checks the server makes and the boat's refresh rule are in [boat check-in §2](../architecture/boat/boat-checkin.md#2-how-the-boats-token-is-checked-and-renewed). **Not yet done:** the registrations don't exist, and the boat side isn't built, so whether the Static Web Apps proxy passes `Authorization` unchanged is unconfirmed. Each Azure or Entra change needs Navin's approval first (his sign-in needs the Application Developer role or higher; `what-if` isn't available for Graph resources).

1. **Throwaway credential:** `Tests/Scripts/trial1-get-token-and-call.sh make-cert` makes a key and a 30-day self-signed certificate in `/private/tmp/claude-501/trial1/` (never in the repo) and prints the public certificate (base64 DER).
2. **Registrations** (`svnasha-api`: v2 tokens, app role `Boat.CheckIn` for applications, assignment required; `svnasha-boat-gateway`: certificate credential; the role assignment). Outputs `tenantId`, `apiClientId`, `gatewayClientId`:
   ```bash
   az deployment group create -g svnasha-rg --name svnasha-boat-identity \
     --template-file Infra/entra/boatIdentity.bicep \
     --parameters gatewayCertificate="<output of step 1>"
   ```
   Fallback without the Graph extension (same result):
   ```bash
   API=$(az ad app create --display-name svnasha-api --sign-in-audience AzureADMyOrg \
     --app-roles '[{"id":"<uuidgen>","value":"Boat.CheckIn","displayName":"Boat check-in","description":"A boat device may check in.","allowedMemberTypes":["Application"],"isEnabled":true}]' --query appId -o tsv)
   az ad app update --id "$API" --set api.requestedAccessTokenVersion=2
   API_SP=$(az ad sp create --id "$API" --query id -o tsv)
   az ad sp update --id "$API_SP" --set appRoleAssignmentRequired=true
   GW=$(az ad app create --display-name svnasha-boat-gateway --sign-in-audience AzureADMyOrg --query appId -o tsv)
   az ad app credential reset --id "$GW" --cert @/private/tmp/claude-501/trial1/gateway.crt --append
   GW_SP=$(az ad sp create --id "$GW" --query id -o tsv)
   az rest -m POST -u "https://graph.microsoft.com/v1.0/servicePrincipals/$API_SP/appRoleAssignedTo" \
     -b "{\"principalId\":\"$GW_SP\",\"resourceId\":\"$API_SP\",\"appRoleId\":\"<the same uuid>\"}"
   ```
3. **Point `svnasha-fn` at them** (`boatTenantId`, `boatApiClientId`, `boatDeviceClientIds` in `Infra/main.bicep` become `Nasha__Boat__*` settings, empty by default; they are IDs, not secrets):
   ```bash
   export NASHA_DNS_SUBSCRIPTION_ID=$(az account show --subscription sub-paid --query id -o tsv)
   export NASHA_BOAT_TENANT_ID=<tenantId> NASHA_BOAT_API_CLIENT_ID=<apiClientId> NASHA_BOAT_DEVICE_CLIENT_IDS=<gatewayClientId>
   az deployment sub what-if --subscription sub-free --location eastus2 --name svnasha-site \
     --template-file Infra/main.bicep --parameters Infra/main.prod.bicepparam
   az deployment sub create  --subscription sub-free --location eastus2 --name svnasha-site \
     --template-file Infra/main.bicep --parameters Infra/main.prod.bicepparam
   az functionapp config appsettings list -g svnasha-rg -n svnasha-fn --query "[?starts_with(name,'Nasha__Boat')]"
   ```
   `what-if` can't show `siteConfig.appSettings`, so the last command is the check. **Every later deploy must export the same three variables**, or it clears them and every boat is refused (fail closed, logged as an error).
4. **Try it:** `Tests/Scripts/trial1-get-token-and-call.sh call` with `NASHA_BOAT_TENANT_ID`, `NASHA_BOAT_API_CLIENT_ID` and `NASHA_BOAT_GATEWAY_CLIENT_ID` exported. It gets a token (expect `expires_in` 3600 to 5400, `roles` = [`Boat.CheckIn`]) and calls `POST /api/boat/trial-echo` (`Libs/NashaApi/Boat/BoatTrialApi.cs`), which reads `Authorization` first, then `X-Boat-Authorization`, and answers 200 `{clientId, servicePrincipalId, expiresAt, tokenHeader}` or a bare 403. Expect:
   - 200 with `tokenHeader: Authorization` if the proxy forwards it; 403 (the log, in Application Insights `traces` as `Boat token in ... refused`, shows a foreign `iss`) if it replaces it, then use `X-Boat-Authorization` (200 expected);
   - no token or a tampered token: 403; straight to `svnasha-fn`: 401; `/api/health` through `www`: 200.
5. **Clean up:** `Tests/Scripts/trial1-get-token-and-call.sh clean`; deleting `svnasha-boat-gateway` revokes the throwaway credential.

## 6. Local secret scan

`scripts/check.sh secrets` runs CI's scan (§4). By hand:

```bash
gitleaks git --config .gitleaks.toml --redact .     # history
gitleaks dir --config .gitleaks.toml --redact .     # working tree, including uncommitted files
```

## 7. Troubleshooting

| Symptom | Fix |
|---|---|
| `dotnet build` hangs, then fails with 0 errors | Add `-m:1` (§2). |
| CI failed but `scripts/check.sh` passed | Look for a gap in §4 ("What `scripts/check.sh` can't reproduce"), or a file that isn't committed (the script warns). Then add a check that would have caught it. |
| `pnpm test:e2e` fails with `SingletonSocket: Operation not permitted` | You're in the Claude Code sandbox (§4); run it in a normal terminal. |
| A download fails (`restore`, `pnpm install`, `brew`) | Retry once; it usually works the second time. |
| `pnpm` is the wrong version or missing | `nvm use` in the repo, then `corepack enable pnpm`. |
| NashaWeb exits at startup | Set `Nasha__Environment=Local` (§3). |
| NashaWeb shows no site | Run `pnpm build` in `Webs/NashaSite` first. |
| `func` can't find `local.settings.json` | Copy it from `local.settings.example.json` (§3). |
| `verify-live` (after `publish-fn`) or `scripts/publish.sh api` fails the health check | Check the app is linked to `svnasha-swa` (the site's **APIs** page) and look at the app's logs in Application Insights. Before the Bicep has created and linked `svnasha-fn`, this failure is expected. |
| `config-zip` says "Deployment was successful but the app appears to be unhealthy" | The CLI's own check calls the app directly, not through the site. Check `https://www.svnasha.com/api/health` by hand; if that's fine, the direct call is being refused by the linked backend's sign-in rule (§5a). |
| Something is blocked by the Claude Code sandbox or allowlist | Don't change sandbox or allowlist settings from a session; note what was blocked and Navin decides ([CLAUDE.md](../../.claude/CLAUDE.md)). |
