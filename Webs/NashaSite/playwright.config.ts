import { defineConfig, devices } from '@playwright/test';

// End-to-end tests against the built site (`pnpm build` first). Not part of `pnpm test`.
const isCi = Boolean(process.env.CI);
const useBundledChromium = process.env.E2E_BROWSER?.trim() === 'chromium';
const port = 4400;
// E2E_BASE_URL points the tests at a server that is already running (NashaWeb on 7180 in the Claude
// sandbox, which can't open the preview port); then Playwright starts no server of its own.
const externalBaseUrl = process.env.E2E_BASE_URL?.trim() ?? '';
const baseURL = externalBaseUrl || `http://localhost:${String(port)}`;

export default defineConfig({
  testDir: './e2e',
  fullyParallel: true,
  forbidOnly: isCi,
  retries: isCi ? 1 : 0,
  reporter: isCi ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL,
    trace: 'on-first-retry',
  },
  projects: [
    // tech-stack §7: the installed Edge, locally and on CI (ubuntu-latest preinstalls it, so CI downloads no browser).
    // E2E_BROWSER=chromium runs Playwright's bundled Chromium instead (needs `pnpm exec playwright install chromium`).
    useBundledChromium
      ? { name: 'chromium', use: { ...devices['Desktop Chrome'] } }
      : { name: 'msedge', use: { ...devices['Desktop Edge'], channel: 'msedge' } },
  ],
  ...(externalBaseUrl
    ? {}
    : {
        webServer: {
          command: `pnpm preview --port ${String(port)}`,
          url: baseURL,
          reuseExistingServer: !isCi,
          timeout: 60_000,
        },
      }),
});
