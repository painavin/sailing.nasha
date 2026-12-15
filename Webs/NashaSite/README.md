# NashaSite

The SV Nasha front end: Astro with static output, React islands, Tailwind CSS and strict TypeScript. The architecture is in [tech-stack §3](../../docs/architecture/tech-stack.md#3-front-end).

> **Private and Crew content is never built into static pages.** Everything in `dist/` is public. Anything else is fetched from `/api` after sign-in, and the server checks visibility on every request.

## Setup

Node 24 (`.nvmrc` at the repo root) and pnpm through corepack (pinned by `packageManager` in `package.json`):

```sh
nvm use
corepack enable
pnpm install
```

## Scripts

| Script              | What it does                                                                    |
| ------------------- | ------------------------------------------------------------------------------- |
| `pnpm dev`          | Dev server on http://localhost:4321 with hot reload. `/api` is proxied (below). |
| `pnpm build`        | Static build into `dist/`, which NashaWeb and Static Web Apps serve.            |
| `pnpm preview`      | Serves the built `dist/` (add `--port 4400` to avoid other servers).            |
| `pnpm test`         | Vitest, run once (`src/**/*.test.ts`).                                          |
| `pnpm test:dist`    | Vitest over the built `dist/` pages (`dist-tests/`). Run `pnpm build` first.    |
| `pnpm test:e2e`     | Playwright and axe-core on the built `dist/` (`e2e/`). Not part of `pnpm test`. |
| `pnpm check`        | `astro check`: type-checks `.astro`, `.ts` and `.tsx` files.                    |
| `pnpm lint`         | ESLint: typescript-eslint (strict, type-aware), Astro and React hooks rules.    |
| `pnpm format`       | Prettier, with the Astro and Tailwind plugins, rewriting files.                 |
| `pnpm format:check` | The same, checking only (CI).                                                   |

Before pushing, run `scripts/check.sh` at the repo root: every CI step, in CI's order ([dev-setup §4](../../docs/guides/dev-setup.md#4-tests-and-checks)). `E2E_BASE_URL=<url> pnpm test:e2e` tests a server that's already running (NashaWeb on 7180, or the live site) instead of starting `pnpm preview`.

## The `/api` proxy

`pnpm dev` forwards `/api/*` to NashaWeb, the local .NET host, on http://localhost:7180 (`vite.server.proxy` in `astro.config.mjs`). Start NashaWeb first, or the health badge on the home page shows "API: offline". For a production-like run, `pnpm build` and then run NashaWeb, which serves `dist/` and `/api` together on port 7180.

## Layout

### Pages and components

| Folder                                                   | What is in it                                                                                                                                                                                                                         |
| -------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `src/pages/`                                             | One file per route, one per tab: `/`, `/journal/`, `/where-we-are/`, `/stats/`, `/the-boat/`, `/our-story/`, `/admin/` (Owner only, by route rule), plus `/account/` and `/privacy/`.                                                 |
| `src/layouts/BaseLayout.astro`                           | The shared page shell: the sticky header (brand, theme switch, account control, tabs), the footer, and the inline script that sets the theme before first paint. It marks the current tab from the page's path, or from a `tab` prop. |
| `src/components/`                                        | Astro components, plus React islands hydrated only where a page needs them (`HealthBadge` and `header/AccountControl`, both `client:load`).                                                                                           |
| `src/components/header/`, `brand/`, `landing/`, `where/` | The tab bar and account control; the interim wordmark and emblem; the sections the tab pages are built from; the regions-only sample map.                                                                                             |
| `src/components/PageHeader.astro`                        | The eyebrow, `<h1>` and lead at the top of each tab page.                                                                                                                                                                             |

The header and the pages are described in [site design section 7](../../docs/architecture/site/site-design.md#7-the-header-the-tabs-and-the-pages).

### The logbook

| Folder                         | What is in it                                                                                                                                           |
| ------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `src/pages/logbook/`           | `/logbook/` (count panels, the Tasks for filter, the sortable project list) and `/logbook/project/?id=<id>` (one project, its tasks and notes log).     |
| `src/components/logbook/`      | Subfolders `project/`, `notes/`, `attach/` and `data/`. The rules files live in `data/`.                                                                |
| `src/components/logbook/data/` | Plain `.ts` rules with Vitest tests: `model.ts`, `forms.ts`, `time.ts`, `logbook-api.ts`. `fixtures.ts` is sample data for tests and the e2e mock only. |

Both pages are built empty and fetch everything from `/api` after sign-in. Edit controls and money appear only when the logbook settings allow them. See [site design section 8](../../docs/architecture/site/site-design.md#8-logbook-pages).

### Content, assets and logic

| Folder                                       | What is in it                                                                                                                                                                                                                                                                      |
| -------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `src/content/site.ts`                        | The public pages' words and photos (bios, captions, photo descriptions, categories, social links, the boat's specs and equipment, general plans), editable without touching the layout.                                                                                            |
| `src/assets/photos/`                         | Source photos, which `astro:assets` turns into AVIF, WebP and JPEG at several sizes, without metadata.                                                                                                                                                                             |
| `src/lib/`                                   | Plain TypeScript logic, kept out of components so Vitest can test it without a browser.                                                                                                                                                                                            |
| `src/lib/boat-data.ts`                       | The one source of boat data ([boat data](../../docs/architecture/boat/boat-data.md)).                                                                                                                                                                                              |
| `src/lib/site-tabs.ts`, `account-control.ts` | The tab list and the sign-in links; who is signed in and the account menu's rules.                                                                                                                                                                                                 |
| `src/api/`                                   | `openapi.json` (a snapshot of NashaApi's OpenAPI document) and `schema.d.ts` (generated from it by `pnpm api:types`), both never edited by hand, plus `client.ts`, the typed `openapi-fetch` client every island uses ([logbook API](../../docs/architecture/logbook/logbook.md)). |
| `src/styles/global.css`                      | Tailwind, the brand colour tokens (`--color-nasha-*`) and the theme-aware ones (`page`, `ink`, `accent`). The values and contrast ratios are in [site design](../../docs/architecture/site/site-design.md).                                                                        |

### Tests and plumbing

| Folder                                       | What is in it                                                                                                                                                                            |
| -------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `dist-tests/`                                | Checks every built page in `dist/` without a browser: title, `h1`, `main`, canonical, CSP hashes, the shared header and tabs, nothing role-gated shown, no personal data or coordinates. |
| `e2e/`                                       | Playwright end-to-end and axe-core tests. Both test folders are explained in [dev-setup section 4](../../docs/guides/dev-setup.md#4-tests-and-checks).                                   |
| `src/components/Seo.astro`, `src/lib/seo.ts` | Canonical URL, link previews, JSON-LD.                                                                                                                                                   |
| `public/staticwebapp.config.json`            | Security headers, caching and the 404 page.                                                                                                                                              |
| `scripts/make-og-image.mjs`                  | Redraws `public/og/default.png`.                                                                                                                                                         |

All of this is explained in [site plumbing](../../docs/architecture/site/site-plumbing.md), including the CSP rules (no inline `style=` attributes, no third-party scripts).
