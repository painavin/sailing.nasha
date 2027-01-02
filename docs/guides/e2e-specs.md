# Writing end-to-end specs

> Last updated: 2027-01-02 (time is moved with `page.clock`, never waited for); earlier: 2026-12-10.
> For anyone adding or changing a Playwright spec in [`Tests/NashaSite.Tests/e2e/`](../../Tests/NashaSite.Tests/e2e/). How to run the suite, including inside the Claude sandbox, is in [dev-setup §4](dev-setup.md#4-tests-and-checks).

A spec that has never been run is the usual reason CI fails. Run what you write: `NASHA_E2E_SERVERLESS=1 pnpm exec playwright test e2e/<file>.spec.ts` works with no server and no port, so it works in the sandbox too.

## The rules

1. **Import `test` and `expect` from `./support`, never from `@playwright/test`** (types only come from there). `support.ts` wraps `test` so that the serverless harness serves `dist/` and every `/api` call has a default answer.
2. **Stub every `/api` and `/.auth` call the page makes, in the spec.** CI has no API: an unstubbed call gets a 404 problem answer (like the preview server), which shows the page's failure state, not what you meant to test.
   - The wrapper lists each unstubbed call in the test's output as `[e2e] <test>: no stub for GET /api/...`; make that list empty.
   - Set `NASHA_E2E_STRICT_API=1` to turn it into a failure.
   - Not about a call? `ignoreApi(page, '**/api/vessels/**')` says so on purpose (it answers 404 and isn't listed).
   - Sign-in is `stubSignIn(page, 'crew' | 'owner' | ...)`. A route added later wins over an earlier one, so use narrow patterns: a broad `**/api/**` added after `stubSignIn` would swallow `/api/me`.
   - Calls every page makes whatever it shows (`/api/health`, `/api/me`, `/.auth/me`, `/api/stats/lifetime`, `/api/timelapse/years`, `/api/client-log`) are answered 404 without being listed (`AMBIENT_API` in `support.ts`).
3. **Never depend on data CI lacks:** no real GPS fixes, no NashaWeb, no `/.auth/login/dev` (only NashaWeb has it). A spec that needs NashaWeb says so at the top and skips unless `E2E_BASE_URL` is set (`logbook-attachments.spec.ts`; the serverless harness skips it).
4. **Wait for a state, not for time.** Use web-first assertions (`await expect(locator).toBeVisible()`) and `expect.poll` for numbers that settle (scroll positions, map views, sizes).
   - Never `waitForTimeout`, and never read a layout number straight after an input event: poll until two reads agree.
   - Waiting for the page's own time (a carousel turning, an autosave delay, a "still waiting" notice): `await page.clock.install()` before `goto`, then `await page.clock.runFor(ms)` once the page has drawn what owns the timer. The clock also ticks by itself while the page loads, so assert "not yet" at a half-way step, not at the exact edge (`logbook-timeouts.spec.ts`).
   - `page.clock` moves page timers and `Date` only. `AbortSignal.timeout` runs on the browser's own timer and a stub's `setTimeout` runs in Node, so neither moves: swap the first for a `setTimeout`-based stand-in with an init script (`timeoutOnPageClock` in `logbook-timeouts.spec.ts`), and make the second a promise the test resolves.
   - "Nothing happened" after an answer or an event: wait for the answer (`page.waitForResponse`), then two drawn frames (`settle` in `logbook.spec.ts`), not a pause.
5. **No exact layout numbers** (pixels, row counts that depend on the viewport).
   - Compare relations: A is above B, the pane scrolled, the toggle did not move between frames.
   - If a count must be exact, make the content that fixes it (a spacer, a list of known length) and remove what varies.
   - Example: the logbook specs remove `IntersectionObserver` so the list doesn't load a page by itself when its end happens to be on screen (`autoLoad` in `logbook.spec.ts`).
6. **No timing assumptions.** A page drawn from a cache, an animation frame, a font swap or a slow answer can come before or after your check.
   - Wait for the event you depend on (`expect.poll` on the recorded frames, not on the clock).
   - Use `page.clock` to move time on purpose.
7. **Look for the shared helpers first** in [`e2e/support.ts`](../../Tests/NashaSite.Tests/e2e/support.ts) (`stubSignIn`, `waitForAccount`, `accountButton`, `siteTabs`, `ignoreApi`, `scrollIslandIntoView`, `expectNoBlockingAxeViolations`, `PUBLIC_PAGES`) and the fixtures the components already use (`src/components/*/data/fixtures.ts`, `src/components/admin/settings/fixtures.ts`).
   - Add a helper to `support.ts` when a second spec needs the same thing.
   - A `client:visible` island (Stats timelapse, Where we are) wakes only when scrolled into view, and on a phone the content above it can push it below the first screen. Call `scrollIslandIntoView(page, 'SeasonTimelapse')` before expecting what the island draws (the phone Play ribbon spec failed in CI without it, 2026-12-12).
8. **Don't weaken a test to make it pass.** A test that asserts nothing is worse than a failing one. If a check is flaky, find what it races with and wait for that.

## Which specs does my change touch?

`scripts/spec-impact.sh --staged` (or `--commit <rev>`, or file names) lists the e2e specs, `Tests/NashaSite.Tests/unit/**/*.test.*` and `dist-tests/` files that mention the changed routes, component names, visible text or API paths.
It is a grep, so treat it as "run these first": [its header](../../scripts/spec-impact.sh) lists what it misses.

## What the harness is not

The harness answers from `dist/` through Playwright routing.
It is the preview server's behaviour without a socket, so it does **not** exercise: response headers, real HTTP caching, real network failures, service workers, or `staticwebapp.config.json` route rules (the preview server doesn't apply them either).
Anything else goes to CI or `E2E_BASE_URL`.

Details: [dev-setup §4](dev-setup.md#the-serverless-harness).
A stale preview server on port 4400 left running from another checkout can answer the e2e run with the wrong build, so run it with `NASHA_E2E_SERVERLESS=1`.
