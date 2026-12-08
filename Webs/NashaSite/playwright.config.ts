import { defineConfig, devices } from '@playwright/test';

// End-to-end tests against the built site (`pnpm build` first). Not part of `pnpm test`.
const isCi = Boolean(process.env.CI);
const port = 4400;

export default defineConfig({
  testDir: './e2e',
  fullyParallel: true,
  forbidOnly: isCi,
  retries: isCi ? 1 : 0,
  reporter: isCi ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: `http://localhost:${String(port)}`,
    trace: 'on-first-retry',
  },
  projects: [
    // tech-stack §7: the installed Edge locally; CI runners get Playwright's Chromium.
    isCi
      ? { name: 'chromium', use: { ...devices['Desktop Chrome'] } }
      : { name: 'msedge', use: { ...devices['Desktop Edge'], channel: 'msedge' } },
  ],
  webServer: {
    command: `pnpm preview --port ${String(port)}`,
    url: `http://localhost:${String(port)}`,
    reuseExistingServer: !isCi,
    timeout: 60_000,
  },
});
