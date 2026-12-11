// Shared by the e2e specs: sign-in stubs and the axe check. Not a spec, so Playwright doesn't run it.
import AxeBuilder from '@axe-core/playwright';
import { expect, type Page } from '@playwright/test';

export const WCAG_TAGS = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const BLOCKING_IMPACTS = new Set(['serious', 'critical']);

export const PUBLIC_PAGES = [
  { path: '/', tab: 'Home', title: /SV Nasha/ },
  { path: '/journal/', tab: 'Journal', title: /^Journal · SV Nasha$/ },
  { path: '/where-we-are/', tab: 'Where we are', title: /^Where we are · SV Nasha$/ },
  { path: '/stats/', tab: 'Stats', title: /^Stats · SV Nasha$/ },
  { path: '/the-boat/', tab: 'The boat', title: /^The boat · SV Nasha$/ },
  { path: '/our-story/', tab: 'Our story', title: /^Our story · SV Nasha$/ },
] as const;

export type SignInState = 'signedOut' | 'guest' | 'crew' | 'lookout' | 'owner';

const PEOPLE = {
  guest: { name: 'Sam Guest', roles: ['guest'], id: '00000000-0000-4000-8000-00000000d005' },
  crew: { name: 'Alex Sample', roles: ['crew'], id: '00000000-0000-4000-8000-00000000c001' },
  lookout: { name: 'Sam Lookout', roles: ['lookout'], id: '00000000-0000-4000-8000-00000000d004' },
  owner: { name: 'Dev Owner', roles: ['owner'], id: '00000000-0000-4000-8000-00000000d001' },
} as const;

export function personName(state: Exclude<SignInState, 'signedOut'>): string {
  return PEOPLE[state].name;
}

export function personId(state: Exclude<SignInState, 'signedOut'>): string {
  return PEOPLE[state].id;
}

export interface StubDelays {
  // How long each answer is held back, to show what the header draws while it waits.
  authMeMs?: number;
  apiMeMs?: number;
}

function wait(ms: number | undefined): Promise<void> {
  return ms ? new Promise((resolve) => setTimeout(resolve, ms)) : Promise.resolve();
}

// Stands in for Static Web Apps' /.auth/me and NashaApi's /api/me, whichever server is running.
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

export function siteTabs(page: Page) {
  return page.getByRole('navigation', { name: 'Site' });
}

export function accountButton(page: Page) {
  return page.getByRole('button', { name: /^Account menu, signed in as / });
}

// Waits until the account island has asked who is signed in, so the header has settled.
export async function waitForAccount(page: Page, state: SignInState): Promise<void> {
  if (state === 'signedOut') {
    // Sign in is in the built page already, so wait for the island's requests instead.
    await page.waitForLoadState('networkidle');
    await expect(page.getByRole('link', { name: 'Sign in', exact: true })).toBeVisible();
  } else {
    await expect(accountButton(page)).toBeVisible();
  }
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
