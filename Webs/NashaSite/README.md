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

- `src/pages/`: one file per route. `src/layouts/BaseLayout.astro` is the shared page shell: header, theme switch, footer, and the inline script that sets the theme before first paint.
- `src/components/`: Astro components, plus React islands hydrated only where a page needs them (for example `HealthBadge` with `client:load`). `brand/` holds the interim wordmark and emblem; `landing/` the landing-page sections.
- `src/content/site.ts`: the landing page's words and photos (bios, captions, photo descriptions, categories, social links), so they can be edited without touching the layout.
- `src/assets/photos/`: source photos, which `astro:assets` turns into AVIF, WebP and JPEG at several sizes, without metadata.
- `src/lib/`: plain TypeScript logic, kept out of components so Vitest can test it without a browser. `boat-data.ts` is the one source of boat data ([boat-data.md](../../docs/architecture/boat-data.md)).
- `dist-tests/`: checks every built page in `dist/` without a browser (title, `h1`, `main`, canonical, CSP hashes). `e2e/`: Playwright end-to-end and axe-core tests. Both in [dev-setup §4](../../docs/guides/dev-setup.md#4-tests-and-checks).
- `src/api/`: API types. These are placeholders until the client generated from NashaApi's OpenAPI document replaces them; never edit generated files by hand.
- `src/styles/global.css`: Tailwind, the brand colour tokens (`--color-nasha-*`) and the theme-aware ones (`page`, `ink`, `accent`, …). The values and their contrast ratios are in [site design](../../docs/architecture/site-design.md).
- `src/components/Seo.astro` and `src/lib/seo.ts`: canonical URL, link previews, JSON-LD. `public/staticwebapp.config.json`: security headers, caching and the 404 page. `scripts/make-og-image.mjs` redraws `public/og/default.png`. All explained in [site plumbing](../../docs/architecture/site-plumbing.md), including the CSP rules (no inline `style=` attributes, no third-party scripts).
