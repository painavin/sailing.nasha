import { defineConfig, devices } from '@playwright/test';
import { mkdirSync } from 'node:fs';

// End-to-end tests against the built site (`pnpm build` first). Not part of
// `pnpm test`.
const isCi = Boolean(process.env.CI);
const useBundledChromium = process.env.E2E_BROWSER?.trim() === 'chromium';
const port = 4400;
// NASHA_E2E_SERVERLESS=1 serves dist/ through Playwright routing and starts no
// server, for the Claude sandbox, which can't open a port
// (Tests/NashaSite.Tests/e2e/serverless.ts, docs/guides/e2e-specs.md). CI keeps
// the preview server.
const serverless = process.env.NASHA_E2E_SERVERLESS === '1';
// E2E_BASE_URL points the tests at a server that is already running (NashaWeb
// on 7180, or the live site); then Playwright starts no server of its own.
const externalBaseUrl = process.env.E2E_BASE_URL?.trim() ?? '';
const baseURL = serverless
  ? 'http://nasha.test'
  : externalBaseUrl || `http://localhost:${String(port)}`;

// Edge binds a socket in a temp directory, which the sandbox refuses under the
// default TMPDIR (only /tmp is allowed).
const browserTmp = '/tmp/nasha-e2e-tmp';
if (serverless) {
  mkdirSync(browserTmp, { recursive: true });
  process.env.TMPDIR = browserTmp;
}

export default defineConfig({
  testDir: '../../Tests/NashaSite.Tests/e2e',
  fullyParallel: true,
  // CI runners (public repository) have 4 vCPUs; the default is half.
  ...(isCi ? { workers: 4 } : {}),
  forbidOnly: isCi,
  retries: isCi ? 1 : 0,
  reporter: isCi ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL,
    trace: 'on-first-retry',
  },
  projects: [
    // tech-stack §7: the installed Edge, locally and on CI (ubuntu-latest
    // preinstalls it, so CI downloads no browser). E2E_BROWSER=chromium runs
    // Playwright's bundled Chromium instead (needs
    // `pnpm exec playwright install chromium`).
    useBundledChromium
      ? { name: 'chromium', use: { ...devices['Desktop Chrome'] } }
      : {
          name: 'msedge',
          use: { ...devices['Desktop Edge'], channel: 'msedge' },
        },
  ],
  ...(serverless || externalBaseUrl
    ? {}
    : {
        webServer: {
          command: `node scripts/e2e-preview.mjs ${String(port)}`,
          url: baseURL,
          reuseExistingServer: !isCi,
          timeout: 60_000,
        },
      }),
});
