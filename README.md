# SV Nasha: sailingnasha.com

The website, logbook and boat-monitoring system for **SV Nasha** (Sailing Vessel Nasha), a 2020 Lagoon 42 catamaran. Her hailing port is Seattle, WA. The name comes from **Na**vin and **Sha**nnon.

**What it is and why:** [docs/features.md](docs/features.md) lists every feature, its status and the reasoning behind it. How each part is built is in [docs/architecture/](docs/architecture/), and every other document is listed in [docs/README.md](docs/README.md).

**What exists today:** an Astro site (landing page, Where we are, Stats, the signed-in logbook and admin pages), a .NET 11 API that runs the same code locally (`Apps/NashaWeb`) and in Azure Functions (`Webs/NashaFn`), the `NashaApp` command-line tool, the Bicep for the Azure resources, and the tests. The boat link, real alarms and cameras are planned and not built yet.

**Start working:** set up a machine with [docs/guides/dev-setup.md](docs/guides/dev-setup.md); build with `dotnet build -m:1` at the root and `pnpm build` in `Webs/NashaSite`; run everything CI runs with `scripts/check.sh`. Working rules for Claude Code are in [.claude/CLAUDE.md](.claude/CLAUDE.md).
