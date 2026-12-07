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
| `pnpm check`        | `astro check`: type-checks `.astro`, `.ts` and `.tsx` files.                    |
| `pnpm lint`         | ESLint: typescript-eslint (strict, type-aware), Astro and React hooks rules.    |
| `pnpm format`       | Prettier, with the Astro and Tailwind plugins, rewriting files.                 |
| `pnpm format:check` | The same, checking only (CI).                                                   |

## The `/api` proxy

`pnpm dev` forwards `/api/*` to NashaWeb, the local .NET host, on http://localhost:7180 (`vite.server.proxy` in `astro.config.mjs`). Start NashaWeb first, or the health badge on the home page shows "API: offline". For a production-like run, `pnpm build` and then run NashaWeb, which serves `dist/` and `/api` together on port 7180.

## Layout

- `src/pages/`: one file per route. `src/layouts/BaseLayout.astro` is the shared page shell.
- `src/components/`: React islands, hydrated only where a page needs them (for example `HealthBadge` with `client:load`).
- `src/lib/`: plain TypeScript logic, kept out of components so Vitest can test it without a browser.
- `src/api/`: API types. These are placeholders until the client generated from NashaApi's OpenAPI document replaces them; never edit generated files by hand.
- `src/styles/global.css`: Tailwind and the brand colour tokens (`--color-nasha-*`).
