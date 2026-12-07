# Decision log

> Status: live. **Add new decisions at the bottom.** Never edit an old decision. If it changes, add a new entry and mark the old one **Superseded by #N**.
> A decision big enough to need more than a few lines gets its own file, `NNNN-short-title.md`, linked from its entry here.

| # | Date | Decision | Why | Rejected options | Status |
|---|---|---|---|---|---|
| 1 | 2026-12-06 | Visual identity comes from **page 4** of Shannon's concept PDF. Pages 6 and 7 (red, orange, purple) are never used. | Navin's choice | Pages 3, 5, 6, 7 | Accepted |
| 2 | 2026-12-06 | **Hosted on Azure**, with a TypeScript stack *(language superseded by #19: the back end is C#)*: Static Web Apps (Standard), Functions (Flex Consumption), Cosmos DB (free tier), Blob Storage, Key Vault, Bicep, GitHub Actions | Low cost; Navin's preference for Azure; one language everywhere, matching Signal K's Node ecosystem | — | Accepted |
| 3 | 2026-12-06 | **No IoT Hub.** The boat checks in with **HTTPS every few seconds over mutual TLS**, and commands come back in the reply. | The boat side will do whatever the server requires, so judge only on server simplicity and cost. Saves about $25/month. | IoT Hub, our own MQTT broker, Event Grid MQTT | Accepted |
| 4 | 2026-12-06 | All connections **start from the boat**, and nothing on the boat accepts connections from the internet | Starlink blocks incoming connections by default, and it's more secure | The cloud connecting to the boat | Accepted |
| 5 | 2026-12-06 | **Pushover** for alarms and for Navin's and Shannon's routine updates. Browser notifications are optional, for other people only. Delivery is pluggable. | Works on iPhone and Android, repeats until acknowledged, $5 one-off per platform. Browser notifications on phones are unreliable (Navin's experience with Edge). | Our own app (iPhone critical alerts need Apple's approval), browser notifications only | Accepted |
| 6 | 2026-12-06 | **Two independent alarm paths:** the boat may alert phones directly, and the server raises the alarms only it can see, such as "boat gone silent" | Each path covers the other's blind spots | Relying only on the boat, or only on the server | Accepted |
| 7 | 2026-12-06 | **Public location shown as regions** (never a point, and no random jitter). Exact places are revealed only after departure; privacy zones; the owner can override. | A delay alone gives the position away once the boat has sat at anchor longer than the delay (Navin's catch). Jitter can be averaged out. | A delayed exact position, random jitter | Accepted |
| 8 | 2026-12-06 | **Hindi comes last** in the landing-page meanings: Slavic → Persian → Arabic → Hindi/Urdu | Navin's choice | — | Accepted |
| 9 | 2026-12-06 | **Named-storm watch** (N10) is a core requirement | The boat is in Florida | A later phase | Accepted |
| 10 | 2026-12-07 | **No blog comments** at launch | Moderation and spam work | Comments with moderation | Accepted |
| 11 | 2026-12-07 | **YouTube Live for Public camera streams.** Crew and Private streams never go to YouTube. | YouTube pays to serve any number of viewers. Unlisted YouTube links don't control access. | Our own relay for everyone, a third-party service for everyone | Accepted |
| 12 | 2026-12-07 | Domain is **sailingnasha.com**, which is in `sub-paid` with Azure DNS. **Sending email only at launch**, with a mailbox later. | Navin already owns it, and there's no email on it yet | — | Accepted |
| 13 | 2026-12-07 | **All resources go in `sub-free`.** Only the domain and its DNS stay in `sub-paid`. | Navin's choice | Production in `sub-paid` | Accepted. See the ⚠️ items in [tech-stack §6](../architecture/tech-stack.md#6-azure-layout) about the spending limit and licence terms. |
| 14 | 2026-12-07 | Docs live in `docs/` with an index (`docs/README.md`), folders by type, and this decision log | Many documents are expected | One flat folder | Accepted |

| 15 | 2026-12-07 | **Keep the spending limit on `sub-free`.** Rely on the $150/month credit, with budget alerts and an outside uptime check. | Navin's usage has been about $30 a month or less for 4 years, and this project is about $10–35 a month | Removing the spending limit | Accepted |

| 16 | 2026-12-07 | **MCP connectors:** Microsoft Learn and Playwright (with Edge, isolated profile) go in the project's `.mcp.json`. **Azure MCP Server** goes in local scope once Node 24 is installed, read-only if possible. | Current Azure docs for Claude; browser checks of the site; inspecting Azure resources | — | Accepted |

| 17 | 2026-12-07 | **Node.js 24 LTS** for the front end, build tools and any Node code | Node 20 is past end-of-life. Node 24 has the longer support window and is fully supported on Flex Consumption (Node 26 is only a preview there). | Node 22, Node 26 | Accepted |
| 18 | 2026-12-07 | **Astro with React islands** for the front end, built as static pages and rebuilt when something is published | Content pages that are fast, search-friendly and beautiful, plus React for the signed-in app. Works with Static Web Apps linked to our own Functions app. | Next.js, SvelteKit | Accepted |

| 19 | 2026-12-07 | **Back end in C# on .NET 11** (Azure Functions isolated worker, Flex Consumption). The front end stays TypeScript, and the API client is generated from OpenAPI. | Navin's main language, and he already runs a .NET 11 Functions app. Built-in certificate-chain checking for mutual TLS, and the most mature Durable Functions. .NET 11 is supported until 14 Nov 2028, the same as .NET 10. | TypeScript back end (one language, but weaker certificate tooling, and not Navin's main language). .NET 10 (same support end date, older). | Accepted |

| 20 | 2026-12-07 | **Repo structure follows `paisa`:** `Apps/NashaApp` (CLI) and `Apps/NashaWeb` (local host), `Libs/NashaLib` and `Libs/NashaApi` (host-independent API), `Webs/NashaFn` (Azure Functions) and `Webs/NashaSite` (Astro), `Tests/`, `Infra/`, `Build/` | Navin's established layout. The same API runs in Azure and locally without the Functions runtime, and a CLI handles utilities. | The `src/`/`apps/`/`packages/` layout proposed earlier | Accepted |

| 21 | 2026-12-07 | **`<Nullable>enable</Nullable>`** across the .NET projects, plus the SV Nasha design rules in [tech-stack §2](../architecture/tech-stack.md#2-repository-layout): safety logic as testable state machines in NashaLib, safeguards on each environment for NashaWeb and NashaApp, event processing in NashaLib, host-independent NashaApi | Safety-critical code should be testable locally and without Azure. The local development host must never be able to act on production data. | Nullable off (paisa's setting). Safety logic written directly inside Durable orchestrations. | Accepted |

| 22 | 2026-12-07 | **Commit directly to `main`** until the code matures. Branches and pull requests come later. | Solo project in its early stage, so the overhead isn't worth it yet | A branch per change | Accepted |

## Proposed (waiting on Navin)

| Topic | Proposal | Where it's described |
|---|---|---|
| *(none right now)* | | |
