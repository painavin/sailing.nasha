/*
 * Module Name
 *
 *      support.ts
 *
 * Abstract
 *
 *      Shared by the e2e specs: the `test` every spec imports, sign-in stubs
 *      and the axe check. Not a spec.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import AxeBuilder from '@axe-core/playwright';
import { expect, test as base, type Page } from '@playwright/test';
import { isServerless, serveBuiltSite } from './serverless';

export { expect };

// Asked by every page whatever it shows; the preview server answers them 404
// too, so they aren't listed.
const AMBIENT_API = new Set([
  '/api/health',
  '/api/me',
  '/.auth/me',
  '/api/stats/lifetime', // the Home and Stats figures; tests about them stub it
  '/api/timelapse/years', // the Stats season timelapse; its 404 is the "could not be loaded" card; season-timelapse.spec.ts stubs it
  '/api/client-log', // fire-and-forget error reports
  '/api/public/site', // the public site values every page warms; its 404 shows nothing; season-card.spec.ts stubs it
  // The visit beacon every page sends; a 404 changes nothing.
  // visits.spec.ts stubs it.
  '/api/visits',
  // The On board today card asks for the readings; readings.spec.ts stubs it.
  '/api/readings',
]);

// The `test` every spec imports. In the serverless harness it serves dist/. Any
// /api or /.auth call that no spec stubbed gets a 404 problem answer and is
// named on the test (docs/guides/e2e-specs.md).
export const test = base.extend({
  context: async ({ context }, use) => {
    if (isServerless) await serveBuiltSite(context);
    await use(context);
  },
  page: async ({ page }, use, testInfo) => {
    const unstubbed = new Set<string>();
    // Registered first, so any route a spec adds later wins over it.
    await page.route(/\/(api|\.auth)\//, async (route) => {
      const request = route.request();
      const url = new URL(request.url());
      if (!AMBIENT_API.has(url.pathname))
        unstubbed.add(`${request.method()} ${url.pathname}`);
      await route.fulfill({
        status: 404,
        contentType: 'application/problem+json',
        json: { type: 'about:blank', title: 'No e2e stub', status: 404 },
      });
    });
    await use(page);
    if (unstubbed.size > 0) {
      const list = [...unstubbed].sort().join(', ');
      testInfo.annotations.push({ type: 'unstubbed-api', description: list });
      console.warn(
        `[e2e] ${testInfo.titlePath.slice(1).join(' > ')}: no stub for ${list}`,
      );
      if (process.env.NASHA_E2E_STRICT_API === '1') {
        throw new Error(`Unstubbed API calls: ${list}`);
      }
    }
  },
});

export const WCAG_TAGS = [
  'wcag2a',
  'wcag2aa',
  'wcag21a',
  'wcag21aa',
  'wcag22aa',
];
const BLOCKING_IMPACTS = new Set(['serious', 'critical']);

export const PUBLIC_PAGES = [
  { path: '/', tab: 'Home', title: /SV Nasha/ },
  { path: '/journal/', tab: 'Journal', title: /^Journal · SV Nasha$/ },
  {
    path: '/where-we-are/',
    tab: 'Where we are',
    title: /^Where we are · SV Nasha$/,
  },
  { path: '/stats/', tab: 'Stats', title: /^Stats · SV Nasha$/ },
  { path: '/the-boat/', tab: 'The boat', title: /^The boat · SV Nasha$/ },
  { path: '/our-story/', tab: 'Our story', title: /^Our story · SV Nasha$/ },
] as const;

export type SignInState =
  'signedOut' | 'guest' | 'crew' | 'lookout' | 'editor' | 'owner';

const PEOPLE = {
  guest: {
    name: 'Sam Guest',
    roles: ['guest'],
    id: '00000000-0000-4000-8000-00000000d005',
  },
  crew: {
    name: 'Alex Sample',
    roles: ['crew'],
    id: '00000000-0000-4000-8000-00000000c001',
  },
  lookout: {
    name: 'Sam Lookout',
    roles: ['lookout'],
    id: '00000000-0000-4000-8000-00000000d004',
  },
  editor: {
    name: 'Sam Editor',
    roles: ['editor'],
    id: '00000000-0000-4000-8000-00000000d003',
  },
  owner: {
    name: 'Dev Owner',
    roles: ['owner'],
    id: '00000000-0000-4000-8000-00000000d001',
  },
} as const;

export function personName(state: Exclude<SignInState, 'signedOut'>): string {
  return PEOPLE[state].name;
}

export function personId(state: Exclude<SignInState, 'signedOut'>): string {
  return PEOPLE[state].id;
}

export interface StubDelays {
  // How long each answer is held back, to show what the header draws while it
  // waits.
  authMeMs?: number;
  apiMeMs?: number;
}

function wait(ms: number | undefined): Promise<void> {
  return ms
    ? new Promise((resolve) => setTimeout(resolve, ms))
    : Promise.resolve();
}

// Stands in for Static Web Apps' /.auth/me and NashaApi's /api/me, whichever
// server is running.
export async function stubSignIn(
  page: Page,
  state: SignInState,
  delays: StubDelays = {},
): Promise<void> {
  const person = state === 'signedOut' ? null : PEOPLE[state];
  await page.route('**/.auth/me', async (route) => {
    await wait(delays.authMeMs);
    await route.fulfill({
      json: {
        clientPrincipal: person && {
          identityProvider: 'entra',
          userId: 'e2e',
          userDetails: person.id,
          userRoles: ['anonymous', 'authenticated', ...person.roles],
          claims: [{ typ: 'name', val: person.name }],
        },
      },
    });
  });
  await page.route('**/api/me', async (route) => {
    await wait(delays.apiMeMs);
    await route.fulfill({
      json: person
        ? { signedIn: true, id: person.id, roles: person.roles }
        : { signedIn: false, id: null, roles: [] },
    });
  });
}

// For a test that is not about these calls: answers them 404 and says so, so
// they aren't listed as unstubbed.
export async function ignoreApi(page: Page, pattern: string): Promise<void> {
  await page.route(pattern, (route) =>
    route.fulfill({
      status: 404,
      contentType: 'application/problem+json',
      json: { type: 'about:blank', title: 'Ignored by this test', status: 404 },
    }),
  );
}

export function siteTabs(page: Page) {
  return page.getByRole('navigation', { name: 'Site' });
}

export function accountButton(page: Page) {
  return page.getByRole('button', { name: /^Account menu, signed in as / });
}

// Waits until the account island has asked who is signed in, so the header has
// settled.
export async function waitForAccount(
  page: Page,
  state: SignInState,
): Promise<void> {
  if (state === 'signedOut') {
    // Sign in is in the built page already, so wait for the island's requests
    // instead.
    await page.waitForLoadState('networkidle');
    await expect(
      page.getByRole('link', { name: 'Sign in', exact: true }),
    ).toBeVisible();
  } else {
    await expect(accountButton(page)).toBeVisible();
  }
}

// client:visible islands wake only when scrolled into view, and a phone's first
// screen may not reach them (the Stats counters stack there). Scrolling the
// island's own markup into view is what a visitor does, and is the real signal.
export async function scrollIslandIntoView(
  page: Page,
  component: string,
): Promise<void> {
  await page
    .locator(`astro-island[component-url*="${component}"] > *:visible`)
    .first()
    .scrollIntoViewIfNeeded();
}

// The pages never tell the visitor which audience view they have (Navin,
// 2026-12-12).
export const AUDIENCE_WORDING =
  /exact positions?|crew:|public:|public view|crew view|owner view|rules off/i;

export async function expectNoAudienceLabels(page: Page): Promise<void> {
  const text = await page.locator('main').innerText();
  expect(text).not.toMatch(AUDIENCE_WORDING);
}

export async function expectNoBlockingAxeViolations(page: Page): Promise<void> {
  const results = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze();
  const blocking = results.violations
    .filter((violation) => BLOCKING_IMPACTS.has(violation.impact ?? ''))
    .map((violation) => ({
      id: violation.id,
      impact: violation.impact,
      targets: violation.nodes.map((node) => node.target.join(' ')),
    }));

  expect(blocking).toEqual([]);
}

// The posts API sends enums as numbers (Draft 0, Published 1, Unpublished 2;
// Public 0, Crew 1, Editor 2, Owner 3).
const POST_STATE_NAMES = ['Draft', 'Published', 'Unpublished'];
const POST_AUDIENCE_NAMES = ['Public', 'Crew', 'Editor', 'Owner'];

export function postToWire(post: { state: string; audience: string }): object {
  return {
    ...post,
    state: POST_STATE_NAMES.indexOf(post.state),
    audience: POST_AUDIENCE_NAMES.indexOf(post.audience),
  };
}

export function postFromWire(post: {
  state: number | string;
  audience: number | string;
}): object {
  return {
    ...post,
    state: POST_STATE_NAMES[Number(post.state)] ?? 'Draft',
    audience: POST_AUDIENCE_NAMES[Number(post.audience)] ?? 'Owner',
  };
}
