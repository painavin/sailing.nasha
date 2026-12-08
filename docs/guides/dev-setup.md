# Developer setup: a Mac from scratch to a local run

> Status: **DRAFT** (2026-12-07).
> Goes with [tech-stack.md](../architecture/tech-stack.md), which owns the tool choices and versions (§8), the repo layout and ports (§2), and CI (§7). Project rules are in [CLAUDE.md](../../.claude/CLAUDE.md).

This guide gets a Mac from nothing to a running NashaWeb, site dev server and NashaFn, and explains the CI checks. Versions aren't repeated here: the .NET SDK is pinned in [`global.json`](../../global.json), Node in [`.nvmrc`](../../.nvmrc), and pnpm in the `packageManager` field of [`Webs/NashaSite/package.json`](../../Webs/NashaSite/package.json).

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
gh repo clone painavin/sailing.nasha ~/projects/sailing.nasha
cd ~/projects/sailing.nasha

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
- **gitleaks**, to run the CI secret scan locally: `brew install gitleaks` (see §6).

## 2. Build the .NET solution

```bash
cd ~/projects/sailing.nasha
dotnet restore Nasha.sln
dotnet build Nasha.sln -m:1
```

**Why `-m:1`:** without it, MSBuild starts worker nodes that talk over a local socket. The Claude Code sandbox blocks that socket, so the build hangs and then fails with 0 errors. `-m:1` keeps the build in one process. It's harmless outside the sandbox, so every command in this repo (VS Code tasks, CI, docs) uses it, and the commands stay the same everywhere.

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

NashaWeb **refuses to start** unless `Nasha__Environment` is `Local` or `Test`, so development sign-in can never run against production data ([tech-stack §2](../architecture/tech-stack.md#2-repository-layout), design rule 2). NashaWeb runs **no timers**; to run a scheduled job once, use `NashaApp job run <name>` (when it exists).

VS Code: the **NashaWeb** launch configuration ([`.vscode/launch.json`](../../.vscode/launch.json)) builds, sets `Nasha__Environment=Local` and starts the debugger. The `run NashaWeb` task does the same without the debugger.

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

Commands that touch production need `--env prod`, Navin's own Azure sign-in and a confirmation that you type (`prod`); piped or redirected input is refused ([CLAUDE.md](../../.claude/CLAUDE.md), "Privacy and Security"). The parsing rules and exit codes are in [tech-stack §2](../architecture/tech-stack.md#2-repository-layout), design rule 2.

## 4. Tests and checks

Run these before handing work over; they're the same commands CI runs (§5).

```bash
# .NET
dotnet build Nasha.sln -m:1
dotnet test Nasha.sln -m:1
dotnet format Nasha.sln --verify-no-changes     # drop --verify-no-changes to fix formatting

# Site
cd Webs/NashaSite
pnpm check          # Astro and TypeScript type check
pnpm lint           # ESLint
pnpm format:check   # Prettier (pnpm format to fix, if the site defines it)
pnpm test           # Vitest
pnpm build          # → Webs/NashaSite/dist
pnpm test:e2e       # Playwright + axe-core against the built dist/ (run pnpm build first)
```

**End-to-end tests** (`Webs/NashaSite/e2e/`, config in `playwright.config.ts`) aren't part of `pnpm test`. They start `pnpm preview --port 4400` themselves (or reuse one already running) and use the installed **Edge** locally (`channel: 'msedge'`) and Playwright's Chromium when `CI` is set. They check that the home page loads with exactly one `h1`, has no serious or critical axe violations in the light and the dark theme (Q13, decision #25), shows "Sample data" by the stats and timelapse ([boat-data §2](../architecture/boat-data.md#2-placeholder-rules-and-how-the-code-meets-them)), keeps the timelapse still under reduced motion, and lets Tab reach the theme switch. `pnpm exec playwright test --list` lists them without a browser or server. Inside the Claude Code sandbox the preview server can't open its port, so run them in a normal terminal.

## 5. Continuous integration

[`.github/workflows/ci.yml`](../../.github/workflows/ci.yml) runs on every push to `main` (we commit straight to `main`, [decision #22](../decisions/README.md)), on pull requests to `main` (Dependabot's, for now), and on demand. Three check jobs run in parallel; on a push to `main`, two publish jobs follow once all three pass (§5a):

| Job | What it does |
|---|---|
| `dotnet` | Installs the SDK from `global.json`, restores (NuGet cache keyed on the `.csproj` files and `Directory.Packages.props`), builds Release, tests, and runs `dotnet format --verify-no-changes`. Test results (`.trx`) are uploaded as the `test-results` artifact. |
| `site` | Installs pnpm from `packageManager` and Node from `.nvmrc` (pnpm store cached on `pnpm-lock.yaml`), then `pnpm install --frozen-lockfile`, `check`, `lint`, `format:check`, `test` and `build`. The built site is uploaded as the `site-dist` artifact. |
| `secrets` | Runs the gitleaks CLI (pinned version and SHA-256 in the workflow) over the **whole git history** with [`.gitleaks.toml`](../../.gitleaks.toml). Findings are redacted in the log and in the `gitleaks-report` artifact. |

The workflow has read-only repository permissions (the publish jobs add only `id-token: write` for the Azure sign-in), and a newer push cancels an older run on other branches; runs on `main` are never cancelled, so a publish can't be stopped halfway.

```bash
gh workflow run ci.yml          # run it by hand
gh run watch                    # follow the latest run
gh run view --log-failed        # show the failing step's log
```

**Dependabot** ([`.github/dependabot.yml`](../../.github/dependabot.yml)) checks NuGet, the site's npm packages (pnpm lockfile) and the GitHub Actions weekly. Minor and patch updates come as one grouped PR per ecosystem; major updates come one PR each.

**If gitleaks fails:** treat it as a real leak until proven otherwise. Rotate the secret first, then remove it from history; deleting it in a later commit isn't enough. Only a confirmed false positive goes into `.gitleaks.toml`'s allowlist, with a comment saying why.

## 5a. Publishing the site and the API

Deploying and rebuilding the infrastructure, rolling back and recovering are in the [deploy runbook](../runbooks/deploy.md).

The site lives on the static web app `svnasha-swa` at **https://www.sailingnasha.com**. The API is the Functions app `svnasha-fn` (Flex Consumption), linked as the static web app's backend, so the site's `/api/*` is proxied to it (for example https://www.sailingnasha.com/api/health). Both are created from [`Infra/main.bicep`](../../Infra/main.bicep).

**Automatically**, every push to `main` that passes all three CI jobs runs two independent jobs in [`ci.yml`](../../.github/workflows/ci.yml). Both sign in to Azure as `svnasha-id-github` through OIDC (no secret in GitHub; the repo has the variables `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`), and each has its own non-cancelling concurrency group, so two deploys of the same thing never overlap.

| Job | What it does |
|---|---|
| `publish-site` | Fetches the upload key for that run only, uploads the `site-dist` artifact, and checks the live site answers 200. |
| `publish-fn` | `dotnet publish Webs/NashaFn/NashaFn.csproj -m:1 -c Release`, then deploys the output with [`Azure/functions-action@v1`](https://github.com/Azure/functions-action), then waits up to 60 s for `https://www.sailingnasha.com/api/health` to return 200 with `"status":"ok"`. |

- **How the API deploy authenticates.** On Flex Consumption the only code deployment is *package deployment* ("one deploy"): the client posts the zip to `/api/publish` on the app's `scm` host, and the platform stores it in the app's deployment blob container ([Deployment technologies](https://learn.microsoft.com/azure/azure-functions/functions-deployment-technologies#flex-consumption-package-deployment), [Package-based deployment](https://learn.microsoft.com/azure/azure-functions/deployment-zip-push?pivots=flex-consumption-plan)). After `azure/login`, the action uses that Entra (OIDC) session, finds the app through Resource Manager, detects Flex itself and posts with a bearer token, so **SCM basic auth stays disabled** and no publish profile exists ([GitHub Actions for Functions](https://learn.microsoft.com/azure/azure-functions/functions-how-to-github-actions)). The `sku: flexconsumption` input is only for publish-profile sign-in, so we don't set it.
- **Required role:** `svnasha-id-github` needs **Website Contributor scoped to `svnasha-fn`** (granted by the Bicep), on top of its role on `svnasha-swa`. Running `./publish.sh api` yourself needs the same role or higher on `svnasha-fn`.
- **The jobs are independent on purpose.** The site still publishes if the API deploy or its check fails, and the API check failing tells us something's wrong (the app isn't deployed or isn't linked yet). The landing page's health badge asks `/api/health` from the browser at view time, so it doesn't matter which job finishes first.
- **The publish output must keep the hidden `.azurefunctions/` folder** (the function metadata loader). The action and `publish.sh` zip the whole folder, so it is kept; if you ever pass the output through `actions/upload-artifact`, set `include-hidden-files: true`. There's no `functions.metadata` file: the worker indexes the functions at startup (`workerIndexing` in `worker.config.json`).

**On demand**, use `./publish.sh` at the repo root. It needs `az login` with access to `sub-free`.

```bash
./publish.sh                      # the API, then the site
./publish.sh api                  # dotnet build and test Nasha.sln, publish NashaFn, deploy to svnasha-fn, check /api/health
./publish.sh site                 # site checks and tests, build, upload, check the live site
./publish.sh api --skip-checks    # skips the .NET build and tests (or, for the site, its checks and tests)
```

The API deploy runs `az functionapp deployment source config-zip`, Microsoft's documented CLI path for Flex. For a Flex app the CLI always uses your sign-in's Entra token rather than basic auth. After the deploy it waits about a minute for the triggers to sync, then fetches the host key through Resource Manager and checks the host status itself. Neither the token nor the key is printed.

**Inside Claude Code**, the deploys need these domains on the allowlist. Navin decides; a session never changes the allowlist ([CLAUDE.md](../../.claude/CLAUDE.md)).

| Deploy | Domains |
|---|---|
| Site | `aka.ms`, `swalocaldeploy.azureedge.net`, `swalocaldeployv2-bndtgugjgqc3dhdx.b01.azurefd.net` (Microsoft's upload tool), `azurestaticapps.net` and `blob.core.windows.net` (the upload itself). |
| API | `login.microsoftonline.com` (tokens), `management.azure.com` (finding the app, its settings and host key), `svnasha-fn.scm.azurewebsites.net` (the package upload to `/api/publish` and the deployment status), `svnasha-fn.azurewebsites.net` (the CLI's host-status check), and `www.sailingnasha.com` (our health check). If the app is created with a unique regional default hostname, the two `azurewebsites.net` names look like `svnasha-fn-<hash>.<region>-01.azurewebsites.net` instead; `az functionapp show -n svnasha-fn -g svnasha-rg --query "hostNameSslStates[].name"` lists the real ones. `dotnet publish` also needs NuGet (`api.nuget.org`), as for any build. |

**Infrastructure changes** (`Infra/*.bicep`) are not deployed by CI. They're run by hand after a `what-if` preview that Navin approves (decision #26):

```bash
export NASHA_DNS_SUBSCRIPTION_ID=$(az account show --subscription sub-paid --query id -o tsv)
az deployment sub what-if --subscription sub-free --location eastus2 --name svnasha-site \
  --template-file Infra/main.bicep --parameters Infra/main.prod.bicepparam
```

## 6. Local secret scan (optional)

```bash
gitleaks git --config .gitleaks.toml --redact .     # history
gitleaks dir --config .gitleaks.toml --redact .     # working tree, including uncommitted files
```

## 7. Troubleshooting

| Symptom | Fix |
|---|---|
| `dotnet build` hangs, then fails with 0 errors | Add `-m:1` (§2). |
| A download fails (`restore`, `pnpm install`, `brew`) | Retry once; it usually works the second time. |
| `pnpm` is the wrong version or missing | `nvm use` in the repo, then `corepack enable pnpm`. |
| NashaWeb exits at startup | Set `Nasha__Environment=Local` (§3). |
| NashaWeb shows no site | Run `pnpm build` in `Webs/NashaSite` first. |
| `func` can't find `local.settings.json` | Copy it from `local.settings.example.json` (§3). |
| `publish-fn` or `./publish.sh api` deploys, then the health check fails | Check the app is linked to `svnasha-swa` (the site's **APIs** page) and look at the app's logs in Application Insights. Before the Bicep has created and linked `svnasha-fn`, this failure is expected. |
| `config-zip` says "Deployment was successful but the app appears to be unhealthy" | The CLI's own check calls the app directly, not through the site. Check `https://www.sailingnasha.com/api/health` by hand; if that's fine, the direct call is being refused by the linked backend's sign-in rule (§5a). |
| Something is blocked by the Claude Code sandbox or allowlist | Don't change sandbox or allowlist settings from a session; note what was blocked and Navin decides ([CLAUDE.md](../../.claude/CLAUDE.md)). |
