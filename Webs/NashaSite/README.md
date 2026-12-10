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

- `src/pages/`: one file per route, one per tab: `/`, `/journal/`, `/where-we-are/`, `/stats/`, `/the-boat/`, `/our-story/`, `/admin/` (Owner only by route rule), plus `/account/` and `/privacy/`. `src/pages/logbook/` belongs to the logbook pages. `src/layouts/BaseLayout.astro` is the shared page shell: the sticky header (brand, theme switch, account control, tabs), the footer, and the inline script that sets the theme before first paint. It marks the current tab from the page's path, or from a `tab` prop. The header and pages are described in [site design §7](../../docs/architecture/site-design.md#7-the-header-the-tabs-and-the-pages-decision-41).
- `src/components/`: Astro components, plus React islands hydrated only where a page needs them (`HealthBadge`, and `header/AccountControl`, both `client:load`). `header/` holds the tab bar and the account control; `brand/` the interim wordmark and emblem; `landing/` the sections the tab pages are built from; `where/` the regions-only sample map. `PageHeader.astro` is the eyebrow, `<h1>` and lead at the top of each tab page.
- `src/pages/logbook/` and `src/components/logbook/`: the logbook (prototype D; subfolders `project/`, `notes/`, `attach/`, `data/`, where the rules files below live in `data/`): `/logbook/` (count panels, the Tasks for filter, the sortable project list) and `/logbook/project/?id=<id>` (one project, its tasks and notes log). Both are built empty and fetch everything from `/api` after sign-in; edit controls and money appear only when the logbook settings allow them. The rules live in plain `.ts` files (`model.ts`, `forms.ts`, `time.ts`, `logbook-api.ts`) with Vitest tests; `fixtures.ts` is sample data for tests and the e2e mock only. Explained in [site design §8](../../docs/architecture/site-design.md#8-logbook-pages-p1p3-decisions-3641).
- `src/content/site.ts`: the public pages' words and photos (bios, captions, photo descriptions, categories, social links, the boat's specs and equipment, general plans), so they can be edited without touching the layout.
- `src/assets/photos/`: source photos, which `astro:assets` turns into AVIF, WebP and JPEG at several sizes, without metadata.
- `src/lib/`: plain TypeScript logic, kept out of components so Vitest can test it without a browser. `boat-data.ts` is the one source of boat data ([boat-data.md](../../docs/architecture/boat-data.md)). `site-tabs.ts` is the tab list and the sign-in links; `account-control.ts` is who is signed in and the account menu's rules.
- `dist-tests/`: checks every built page in `dist/` without a browser (title, `h1`, `main`, canonical, CSP hashes; the shared header and tabs, nothing role-gated shown, no personal data or coordinates). `e2e/`: Playwright end-to-end and axe-core tests. Both in [dev-setup §4](../../docs/guides/dev-setup.md#4-tests-and-checks).
- `src/api/`: `openapi.json` (a snapshot of NashaApi's OpenAPI document) and `schema.d.ts` (generated from it by `pnpm api:types`), both never edited by hand, plus `client.ts`, the typed `openapi-fetch` client every island uses ([architecture §8](../../docs/architecture/architecture.md#8-logbook-api-p1p3-decision-37)).
- `src/styles/global.css`: Tailwind, the brand colour tokens (`--color-nasha-*`) and the theme-aware ones (`page`, `ink`, `accent`, …). The values and their contrast ratios are in [site design](../../docs/architecture/site-design.md).
- `src/components/Seo.astro` and `src/lib/seo.ts`: canonical URL, link previews, JSON-LD. `public/staticwebapp.config.json`: security headers, caching and the 404 page. `scripts/make-og-image.mjs` redraws `public/og/default.png`. All explained in [site plumbing](../../docs/architecture/site-plumbing.md), including the CSP rules (no inline `style=` attributes, no third-party scripts).
