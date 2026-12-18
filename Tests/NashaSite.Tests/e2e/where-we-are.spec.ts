/*
 * Module Name
 *
 *      where-we-are.spec.ts
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      Tests: every card has the same box in both views at ${width.toString()}
 *      px.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Locator, Page } from '@playwright/test';
import { sampleSettings } from '../unit/components/logbook/data/fixtures';
import {
  expect,
  expectNoAudienceLabels,
  expectNoBlockingAxeViolations,
  scrollIslandIntoView,
  stubSignIn,
  test,
  waitForAccount,
} from './support';

// Crew and public view use the same grid: every card has the same box in both,
// at every width. Only contents differ.
const WIDTHS = [1360, 1024, 820, 390] as const;

// One selector per card; the crew and public views use the same headings.
const CARDS = {
  season: 'section[aria-labelledby=season-heading]',
  map: '[class*="min-h-[340px]"]',
  passage: 'section[data-card=passages]',
  play: 'section[data-card=play]',
  privacy: 'section[aria-labelledby=position-rules]',
} as const;

async function boxes(page: Page): Promise<Record<string, string>> {
  return page.evaluate((cards) => {
    const out: Record<string, string> = {};
    for (const [name, selector] of Object.entries(cards)) {
      const shown = [...document.querySelectorAll(selector)].find(
        (element) => element.getClientRects().length > 0,
      );
      const box = shown?.getBoundingClientRect();
      out[name] = box
        ? [box.x, box.y + window.scrollY, box.width, box.height]
            .map(Math.round)
            .join(',')
        : 'missing';
    }
    return out;
  }, CARDS);
}

// CI has no API behind the site, so every call the page makes is answered here,
// or fails; none of these needs a server. Made-up open-ocean positions; never a
// real place.
function passage(idx: number, stepDeg = 0.05) {
  const start = Date.UTC(2026, 0, 1 + idx * 3);
  const times = [0, 2, 4].map((hours) =>
    new Date(start + hours * 3_600_000).toISOString(),
  );
  return {
    type: 'Feature',
    id: `passage-${idx.toString()}`,
    geometry: {
      type: 'LineString',
      coordinates: [0, 1, 2].map((stepIdx) => [
        -30 + stepIdx * stepDeg,
        1 + stepIdx * stepDeg,
      ]),
    },
    properties: {
      startedAt: times[0],
      endedAt: times[2],
      times,
      distanceNm: 14.2,
    },
  };
}

// A public Stay as the server sends it: a kind and a point, with no radius, no
// flag and no nights.
function publicStay(id: string, startedAt: string, kind = 'Anchor') {
  return {
    id,
    kind,
    startedAt,
    endedAt: new Date(Date.parse(startedAt) + 20 * 3_600_000).toISOString(),
    latitude: 1.2,
    longitude: -29.8,
  };
}

async function stubPublicPassages(
  page: Page,
  features: unknown[],
  privacyRulesOff = false,
  stays: unknown[] = [],
): Promise<void> {
  await page.route('**/api/public/passages', (route) =>
    route.fulfill({
      json: { type: 'FeatureCollection', features, privacyRulesOff, stays },
    }),
  );
}

// The map's scale bar changes with every fit, so two reads that agree mean the
// view has landed.
async function settledMapView(page: Page): Promise<string> {
  const scale = page.locator('.maplibregl-ctrl-scale');
  await expect(scale).toBeVisible();
  const read = async () =>
    `${(await scale.textContent()) ?? ''}${await scale.evaluate((node) => (node as HTMLElement).style.width)}`;
  let previous = '';
  await expect
    .poll(
      async () => {
        const current = await read();
        const same = current === previous;
        previous = current;
        return same;
      },
      { intervals: [400], timeout: 15_000 },
    )
    .toBe(true);
  return previous;
}

// One stored Leg in the segments answer, from a passage() feature: the crew
// view reads Legs and Stays from one call. publicVisible is what the server
// sends the Owner only; leave it out for any other role.
function legSegment(
  feature: ReturnType<typeof passage>,
  publicVisible?: boolean,
) {
  return {
    id: feature.id,
    kind: 'Leg',
    start: feature.properties.startedAt,
    end: feature.properties.endedAt,
    startPosition: { latitude: 1, longitude: -30 },
    endPosition: { latitude: 1.1, longitude: -29.9 },
    gpsFixCount: 3,
    distanceNm: feature.properties.distanceNm,
    straightLineNm: 14,
    movingSeconds: 14400,
    stoppedSeconds: 0,
    avgSogKn: 3.5,
    maxSogKn: 4,
    avgCourseDegTrue: 45,
    gapCount: 0,
    gapSeconds: 0,
    open: false,
    centre: null,
    radiusM: null,
    track: {
      type: 'Feature',
      geometry: feature.geometry,
      times: feature.properties.times,
    },
    ...(publicVisible === undefined ? {} : { publicVisible }),
  };
}

// What the server adds to a Stay: its kind and where the kind came from for
// every crew member, and the Owner-only flag.
interface StayExtras {
  stayKind?: string;
  stayKindSource?: string;
  publicVisible?: boolean;
  centre?: { latitude: number; longitude: number };
  place?: string;
}

// A Stay at a made-up place; gapCount above 0 is one found across a tracker gap
// (approximate).
function staySegment(idx: number, gapCount: number, extras: StayExtras = {}) {
  const start = Date.UTC(2026, 0, 1 + idx * 3, 12);
  return {
    ...legSegment(passage(idx)),
    id: `stay-${idx.toString()}`,
    kind: 'Stay',
    start: new Date(start).toISOString(),
    end: new Date(start + 18 * 3_600_000).toISOString(),
    distanceNm: 0,
    gapCount,
    gapSeconds: gapCount > 0 ? 36000 : 0,
    centre: { latitude: 1.2, longitude: -29.8 },
    radiusM: 150,
    track: null,
    stayKind: 'Marina',
    stayKindSource: 'Default',
    ...extras,
  };
}

// The crew view waits for the newest GPS fix (404 is "none yet"), the basemap
// token and the segments.
async function stubCrewBackend(
  page: Page,
  features: ReturnType<typeof passage>[],
  stays: ReturnType<typeof staySegment>[] = [],
  visible: boolean[] = [],
): Promise<string[]> {
  const asked: string[] = [];
  await stubPublicPassages(page, []);
  await page.route('**/api/vessels/nasha/logbook/settings', (route) =>
    route.fulfill({ json: sampleSettings('crew') }),
  );
  await page.route('**/api/tracking/latest', (route) =>
    route.fulfill({ status: 404, json: { title: 'Not Found', status: 404 } }),
  );
  await page.route('**/api/public-files/token**', (route) =>
    route.fulfill({
      json: {
        baseUrl: '/basemap',
        token: '',
        expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
        files: [],
        selected: { tiles: 'tiles.pmtiles' },
      },
    }),
  );
  await page.route('**/api/tracking/segments**', (route) => {
    asked.push(new URL(route.request().url()).pathname);
    return route.fulfill({
      json: {
        segments: [
          ...features.map((feature, idx) => legSegment(feature, visible[idx])),
          ...stays,
        ],
      },
    });
  });
  // The removed tracks route must never be called; if the page did, it would
  // fail here and the test below would notice.
  await page.route('**/api/tracking/tracks**', (route) => {
    asked.push(new URL(route.request().url()).pathname);
    return route.fulfill({ status: 500, json: { title: 'unused' } });
  });
  return asked;
}

// A working token, so the map is drawn (and its Stay markers with it) without
// any basemap file behind it.
async function stubWorkingBasemapToken(page: Page): Promise<void> {
  await page.route('**/api/public-files/token**', (route) =>
    route.fulfill({
      json: {
        baseUrl: '/basemap',
        token: '',
        expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
        files: [],
        selected: { tiles: 'tiles.pmtiles' },
      },
    }),
  );
}

// The basemap token fails, so no map (and no WebGL) is needed; the list and the
// Play card work without it.
async function stubBasemapToken(page: Page): Promise<string[]> {
  const asked: string[] = [];
  await page.route('**/api/public-files/token**', (route) => {
    asked.push(route.request().url());
    return route.fulfill({ status: 500, json: { title: 'down' } });
  });
  return asked;
}

// The box of the text itself, not of the block that holds it (a paragraph is as
// wide as its row).
async function textBoxOf(locator: Locator) {
  return locator.evaluate((node) => {
    const range = document.createRange();
    range.selectNodeContents(node);
    const { x, y, width, height } = range.getBoundingClientRect();
    return { x, y, width, height };
  });
}

async function boxOf(locator: Locator) {
  const box = await locator.boundingBox();
  if (box === null) {
    throw new Error('The element has no box on the page.');
  }
  return box;
}

test.describe('Where we are: crew and public share one layout', () => {
  for (const width of WIDTHS) {
    test(`every card has the same box in both views at ${width.toString()} px`, async ({
      page,
    }) => {
      await page.setViewportSize({ width, height: 900 });

      await stubPublicPassages(page, []);
      await stubBasemapToken(page);
      await stubSignIn(page, 'signedOut');
      await page.goto('/where-we-are/');
      await waitForAccount(page, 'signedOut');
      await scrollIslandIntoView(page, 'WhereView');
      await expect(
        page.getByText('No passages yet.').filter({ visible: true }).first(),
      ).toBeVisible();
      const publicBoxes = await boxes(page);

      await page.unroute('**/.auth/me');
      await page.unroute('**/api/me');
      await stubSignIn(page, 'crew');
      await stubCrewBackend(page, []);
      await page.goto('/where-we-are/');
      await waitForAccount(page, 'crew');
      await scrollIslandIntoView(page, 'WhereView');
      await expectNoAudienceLabels(page);
      // The page is settled once the crew's empty answer is on screen (below lg
      // the card is drawn after hydration).
      await expect(
        page.getByText('No passages yet.').filter({ visible: true }).first(),
      ).toBeVisible();
      const crewBoxes = await boxes(page);

      expect(crewBoxes).toEqual(publicBoxes);
      // Below lg the Passages list and the Play card are not there (the map's
      // picker and ribbon take over).
      const phoneOnly = width < 1024 ? ['passage', 'play'] : [];
      expect(
        Object.entries(crewBoxes)
          .filter(([, box]) => box === 'missing')
          .map(([name]) => name),
      ).toEqual(phoneOnly);
    });
  }

  // The phone layout (below lg): a Play ribbon over the map and a Passage
  // accordion row above it; no Play card, no list.
  test.describe('on a phone', () => {
    test.beforeEach(async ({ page }) => {
      await page.setViewportSize({ width: 390, height: 844 });
    });

    test('the public picks a passage from the accordion and plays it from the ribbon', async ({
      page,
    }) => {
      await stubPublicPassages(page, [passage(0), passage(1), passage(2)]);
      await stubBasemapToken(page);
      await stubSignIn(page, 'signedOut');
      await page.goto('/where-we-are/');
      await waitForAccount(page, 'signedOut');
      await scrollIslandIntoView(page, 'WhereView');

      // One titled card like the Stats timelapse: the accordion row under its
      // title, then the map and the ribbon.
      const card = page.locator('section[data-card=passage-picker]:visible');
      await expect(card).toHaveCount(1);
      await expect(
        card.getByRole('heading', { name: 'Past passages' }),
      ).toBeVisible();
      const row = card.getByRole('button', { name: /^Passage, / });
      await expect(row).toBeVisible();
      await expect(row).toHaveAttribute('aria-expanded', 'false');
      await expect(row).toContainText('1 of 3');
      await expect(card.getByRole('combobox')).toHaveCount(0);
      await expect(
        page.locator('section[data-card=passages]:visible'),
      ).toHaveCount(0);
      await expect(page.locator('section[data-card=play]:visible')).toHaveCount(
        0,
      );
      await expect(
        card.getByRole('region', { name: 'Voyage controls' }),
      ).toBeVisible();
      // Closed, the list is not in the page, so it has no tab stops.
      await expect(
        card.getByRole('region', { name: 'Past passages list' }),
      ).toHaveCount(0);

      const ribbon = page.getByRole('region', { name: 'Voyage controls' });
      await expect(ribbon).toBeVisible();
      const slider = ribbon.getByRole('slider', { name: 'Voyage time' });
      const firstStart = await slider.getAttribute('min');
      await row.click();
      await expect(row).toHaveAttribute('aria-expanded', 'true');
      const list = card.getByRole('region', { name: 'Past passages list' });
      await expect(list.getByRole('button')).toHaveCount(3);
      await expect(list.locator('button[aria-current=true]')).toHaveCount(1);
      await list.getByRole('button').last().click();
      // Choosing puts the list away, keeps focus on the row and opens the
      // choice.
      await expect(list).toHaveCount(0);
      await expect(row).toHaveAttribute('aria-expanded', 'false');
      await expect(row).toContainText('3 of 3');
      await expect(slider).not.toHaveAttribute('min', firstStart ?? '');

      // Keyboard: Enter opens on the open passage, Home moves to the first,
      // Escape puts the list away.
      await row.focus();
      await page.keyboard.press('Enter');
      await expect(list.locator('button[aria-current=true]')).toBeFocused();
      await page.keyboard.press('Home');
      await expect(list.getByRole('button').first()).toBeFocused();
      await page.keyboard.press('Escape');
      await expect(list).toHaveCount(0);
      await expect(row).toBeFocused();

      await ribbon.getByRole('button', { name: 'Play', exact: true }).click();
      await expect(
        ribbon.getByRole('button', { name: 'Pause playback' }),
      ).toBeVisible();
      await ribbon.getByRole('button', { name: 'Pause playback' }).click();
      await ribbon
        .getByRole('button', { name: /^Playback speed 100×/ })
        .click();
      await expect(
        ribbon.getByRole('button', { name: /^Playback speed 1000×/ }),
      ).toBeVisible();

      // Choosing the open passage again puts it away: the row asks to pick one
      // and the ribbon goes.
      await row.click();
      await list.locator('button[aria-current=true]').click();
      await expect(list).toHaveCount(0);
      await expect(row).toContainText('Pick a passage');
      await expect(row).toBeFocused();
      await expect(
        page.getByRole('region', { name: 'Voyage controls' }),
      ).toHaveCount(0);
      // Any passage opens it again.
      await row.click();
      await list.getByRole('button').first().click();
      await expect(row).toContainText('1 of 3');
      await expect(
        page.getByRole('region', { name: 'Voyage controls' }),
      ).toBeVisible();
    });

    test('crew gets the same accordion and ribbon', async ({ page }) => {
      await stubSignIn(page, 'crew');
      await stubCrewBackend(
        page,
        [passage(0), passage(1)],
        [staySegment(0, 0)],
      );
      await page.goto('/where-we-are/');
      await waitForAccount(page, 'crew');
      await scrollIslandIntoView(page, 'WhereView');

      const row = page.getByRole('button', { name: /^Passage, / });
      await expect(row).toBeVisible();
      await row.click();
      await expect(
        page
          .getByRole('region', { name: 'Passages list', exact: true })
          .getByRole('button'),
      ).toHaveCount(3);
      await expect(
        page.getByRole('region', { name: 'Voyage controls' }),
      ).toBeVisible();
      await expect(page.locator('section[data-card=play]:visible')).toHaveCount(
        0,
      );

      // Choosing the open passage again puts it away, as a second click on its
      // row does in the list.
      const list = page.getByRole('region', {
        name: 'Passages list',
        exact: true,
      });
      await list.locator('button[aria-current=true]').click();
      await expect(row).toContainText('Pick a passage');
      await expect(
        page.getByRole('region', { name: 'Voyage controls' }),
      ).toHaveCount(0);
    });

    test('with no passages it says so and shows no accordion or ribbon', async ({
      page,
    }) => {
      await stubPublicPassages(page, []);
      await stubBasemapToken(page);
      await stubSignIn(page, 'signedOut');
      await page.goto('/where-we-are/');
      await waitForAccount(page, 'signedOut');
      await scrollIslandIntoView(page, 'WhereView');

      await expect(
        page.getByText('No passages yet.').filter({ visible: true }).first(),
      ).toBeVisible();
      await expect(
        page.getByRole('button', { name: /^Passage, / }),
      ).toHaveCount(0);
      await expect(
        page.getByRole('region', { name: 'Voyage controls' }),
      ).toHaveCount(0);
    });
  });

  test('on a desktop the Passages list and the Play card stay, with no drop-down or ribbon', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubPublicPassages(page, [passage(0), passage(1)]);
    await stubBasemapToken(page);
    await stubSignIn(page, 'signedOut');
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');

    await expect(
      page.locator('section[data-card=passages]:visible'),
    ).toHaveCount(1);
    await expect(page.locator('section[data-card=play]:visible')).toHaveCount(
      1,
    );
    await expect(page.locator('section[data-card=passage-picker]')).toHaveCount(
      0,
    );
    await expect(page.getByRole('button', { name: /^Passage, / })).toHaveCount(
      0,
    );
    await expect(
      page.getByRole('region', { name: 'Voyage controls' }),
    ).toHaveCount(0);
  });

  test('the public view lists the public passages, plays one, and asks for nothing of crew', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    const requests: string[] = [];
    page.on('request', (request) =>
      requests.push(new URL(request.url()).pathname),
    );
    await stubPublicPassages(page, [passage(0), passage(1), passage(2)]);
    await stubBasemapToken(page);
    await stubSignIn(page, 'signedOut');

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');

    const list = page.getByRole('region', {
      name: 'Past passages',
      exact: true,
    });
    await expect(list.getByRole('button')).toHaveCount(3);
    // The newest public passage is open first; picking another marks it.
    await expect(list.getByRole('button').first()).toHaveAttribute(
      'aria-current',
      'true',
    );
    await list.getByRole('button').nth(2).click();
    await expect(list.getByRole('button').nth(2)).toHaveAttribute(
      'aria-current',
      'true',
    );
    await expect(
      page.getByRole('slider', { name: 'Voyage time' }),
    ).toBeVisible();
    await expect(
      page.getByRole('radiogroup', { name: 'Playback speed' }),
    ).toBeVisible();
    await expect(
      page.getByRole('region', { name: 'Last known GPS fix' }),
    ).toHaveCount(0);
    await expectNoAudienceLabels(page);
    // Only the public passages and the basemap token; never tracks, the latest
    // GPS fix, settings or any crew route.
    const api = requests.filter((path) => path.startsWith('/api/'));
    expect(api).toContain('/api/public/passages');
    expect(
      api.filter((path) => /\/api\/(tracking|vessels)\//.test(path)),
    ).toEqual([]);
    // The public never gets the Owner's hide/show eye.
    await expect(
      page.getByRole('button', { name: /Hide it|Show it/ }),
    ).toHaveCount(0);
  });

  test('with no public passages it says so in the same boxes and asks for no basemap', async ({
    page,
  }) => {
    await stubPublicPassages(page, []);
    const tokenRequests = await stubBasemapToken(page);
    await stubSignIn(page, 'signedOut');

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');

    await expect(
      page.getByText('No passages yet.').filter({ visible: true }).first(),
    ).toBeVisible();
    expect(tokenRequests).toEqual([]);
  });

  test('with the privacy rules switched off the page no longer says the passages are delayed', async ({
    page,
  }) => {
    await stubPublicPassages(page, [passage(0), passage(1)], true);
    await stubBasemapToken(page);
    await stubSignIn(page, 'signedOut');

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');

    await expectNoAudienceLabels(page);
    await expect(
      page.getByRole('region', { name: 'Past passages', exact: true }),
    ).toBeVisible();
  });

  test('when the passages cannot be loaded it says so and the layout holds', async ({
    page,
  }) => {
    await page.route('**/api/public/passages', (route) =>
      route.fulfill({ status: 500, json: { title: 'down' } }),
    );
    await stubSignIn(page, 'signedOut');

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');

    await expect(
      page
        .getByRole('alert')
        .filter({ hasText: 'could not be loaded' })
        .first(),
    ).toBeVisible();
    await expect(
      page.getByRole('region', { name: 'How we share our position' }),
    ).toBeVisible();
  });

  test('the public view has no blocking accessibility violations', async ({
    page,
  }) => {
    await stubPublicPassages(page, [passage(0), passage(1)]);
    await stubBasemapToken(page);
    await stubSignIn(page, 'signedOut');
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');

    await expectNoBlockingAxeViolations(page);
  });

  test('crew cards carry names, the Live card collapses and the scrubber is a labelled slider', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    // Without a leg the Play card says so and has no controls, so answer every
    // call the crew view makes before it shows its cards: no GPS fix yet, a
    // basemap token (the map itself may fail to start without WebGL; the cards
    // stay), one leg.
    await stubCrewBackend(page, [passage(0)]);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    await expect(
      page.getByRole('region', { name: 'Passages', exact: true }),
    ).toBeVisible();
    await expect(
      page.getByRole('region', { name: 'Play the voyage' }),
    ).toBeVisible();
    await expect(
      page.getByRole('radiogroup', { name: 'Playback speed' }),
    ).toBeVisible();
    await expect(
      page.getByRole('slider', { name: 'Voyage time' }),
    ).toBeVisible();
    const live = page.getByRole('region', { name: 'Last known GPS fix' });
    await expect(live).toBeVisible();
    await live.getByRole('button', { name: /Collapse/ }).click();
    await expect(live.getByRole('button', { name: /Expand/ })).toHaveAttribute(
      'aria-expanded',
      'false',
    );
  });

  test('the crew view reads the segments and lists Legs and Stays together, newest first', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    const asked = await stubCrewBackend(
      page,
      [passage(0), passage(1)],
      [staySegment(0, 0), staySegment(1, 2)],
    );

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    const passages = page.getByRole('region', {
      name: 'Passages',
      exact: true,
    });
    await expect(passages.getByRole('button')).toHaveCount(4);
    const order = passages.locator('li[data-passage]');
    await expect(order).toHaveCount(4);
    expect(
      await order.evaluateAll((nodes) =>
        nodes.map((node) => node.getAttribute('data-passage')),
      ),
    ).toEqual(['stay', 'leg', 'stay', 'leg']);
    // The newest Leg is open on arrival; a Stay shows its kind as plain words,
    // with no choice offered to crew.
    await expect(
      passages.locator('li[data-passage=leg]').first().getByRole('button'),
    ).toHaveAttribute('aria-current', 'true');
    await expect(passages.getByText('In a marina').first()).toBeVisible();
    await expect(passages.getByRole('radio')).toHaveCount(0);
    await expect(page.locator('button.nasha-stay')).toHaveCount(2);
    expect(asked.filter((path) => path.includes('/tracks'))).toEqual([]);
    expect(asked).toContain('/api/tracking/segments');
  });

  test('the crew list loads older passages by cursor on request, and says plainly when the page loads no more', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    await stubCrewBackend(page, [], []);
    const cursors: (string | null)[] = [];
    // Registered after the shared stub, so this answer is the one the page
    // gets.
    await page.route('**/api/tracking/segments**', (route) => {
      const cursor = new URL(route.request().url()).searchParams.get('cursor');
      cursors.push(cursor);
      return route.fulfill({
        json:
          cursor === null
            ? {
                segments: [legSegment(passage(1)), staySegment(1, 0)],
                nextCursor: 'older-1',
                capped: false,
                legsOlder: 1,
              }
            : {
                segments: [legSegment(passage(0)), staySegment(0, 0)],
                capped: true,
                legsOlder: 0,
              },
      });
    });

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    const passages = page.getByRole('region', {
      name: 'Passages',
      exact: true,
    });
    await expect(passages.locator('li[data-passage]')).toHaveCount(2);
    await passages.getByRole('button', { name: 'Load older passages' }).click();

    await expect(passages.locator('li[data-passage]')).toHaveCount(4);
    await expect(
      passages.getByText('Older passages are not shown.'),
    ).toBeVisible();
    await expect(
      passages.getByRole('button', { name: 'Load older passages' }),
    ).toHaveCount(0);
    expect(cursors).toEqual([null, 'older-1']);
  });

  test('a Stay row is picked like a Leg: it highlights on the map, the map zooms to it, and a second click puts it away', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    await stubCrewBackend(
      page,
      [passage(0, 0.5), passage(1, 0.5)],
      [staySegment(0, 0)],
    );
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');
    const passages = page.getByRole('region', {
      name: 'Passages',
      exact: true,
    });
    const stayRow = passages
      .locator('li[data-passage=stay]')
      .getByRole('button')
      .first();
    const legView = await settledMapView(page);

    await stayRow.click();

    await expect(stayRow).toHaveAttribute('aria-current', 'true');
    await expect(page.locator('button.nasha-stay--selected')).toHaveCount(1);
    await expect(passages.getByText('Position', { exact: true })).toBeVisible();
    // Crew get the nights, counted in the boat's zone: 12:00 to 06:00 the next
    // day is one night.
    await expect(passages.getByText('1 night').first()).toBeVisible();
    await expect(
      page.getByText('A stay has no track to play. Pick a leg to play it.'),
    ).toBeVisible();
    expect(await settledMapView(page)).not.toBe(legView);

    await stayRow.click();

    await expect(stayRow).not.toHaveAttribute('aria-current', 'true');
    await expect(page.locator('button.nasha-stay--selected')).toHaveCount(0);
    await expect(page.getByText('Pick a passage to play it.')).toBeVisible();
  });

  test('a click on a Stay marker picks its row', async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    // On the leg itself, so the marker is in view when the newest Leg is
    // fitted.
    await stubCrewBackend(
      page,
      [passage(0)],
      [staySegment(0, 0, { centre: { latitude: 1.05, longitude: -29.95 } })],
    );
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');
    const passages = page.getByRole('region', {
      name: 'Passages',
      exact: true,
    });

    await page.locator('button.nasha-stay').first().click();

    await expect(
      passages.locator('li[data-passage=stay]').getByRole('button').first(),
    ).toHaveAttribute('aria-current', 'true');
  });

  test('the public page lists Stays and marks them on the map through the same cards, with no radius, nights, eye or choice', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubPublicPassages(page, [passage(0), passage(1)], false, [
      publicStay('stay-a', '2026-01-02T12:00:00Z'),
      publicStay('stay-b', '2026-01-05T12:00:00Z', 'Mooring'),
    ]);
    await stubWorkingBasemapToken(page);
    await stubSignIn(page, 'signedOut');
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');
    const list = page.getByRole('region', {
      name: 'Past passages',
      exact: true,
    });

    await expect(list.getByRole('button')).toHaveCount(4);
    expect(
      await list
        .locator('li[data-passage]')
        .evaluateAll((nodes) =>
          nodes.map((node) => node.getAttribute('data-passage')),
        ),
    ).toEqual(['stay', 'leg', 'stay', 'leg']);
    await expect(list.getByText('On a mooring').first()).toBeVisible();
    await expect(
      page.locator('button.nasha-stay[aria-label^="Stay on a mooring"]'),
    ).toHaveCount(1);
    await expect(
      page.locator('button.nasha-stay[aria-label^="Stay at anchor"]'),
    ).toHaveCount(1);

    await list
      .locator('li[data-passage=stay]')
      .first()
      .getByRole('button')
      .click();

    await expect(
      list.locator('li[data-passage=stay]').first().getByRole('button'),
    ).toHaveAttribute('aria-current', 'true');
    await expect(page.locator('button.nasha-stay--selected')).toHaveCount(1);
    await expect(list).not.toContainText(/night/i);
    await expect(list.getByRole('radio')).toHaveCount(0);
    await expect(
      page.getByRole('button', { name: /Hide it|Show it/ }),
    ).toHaveCount(0);
    await list
      .locator('li[data-passage=stay]')
      .first()
      .getByRole('button')
      .click();
    await expect(page.locator('button.nasha-stay--selected')).toHaveCount(0);
  });

  test('with only Stays to show, the public page still lists them and draws the map', async ({
    page,
  }) => {
    await stubPublicPassages(page, [], false, [
      publicStay('stay-a', '2026-01-02T12:00:00Z'),
    ]);
    await stubBasemapToken(page);
    await stubSignIn(page, 'signedOut');
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');

    await expect(
      page
        .getByRole('region', { name: 'Past passages', exact: true })
        .getByRole('button'),
    ).toHaveCount(1);
    await expect(
      page.getByText('No passages yet.').filter({ visible: true }),
    ).toHaveCount(0);
  });

  test('a Guest sees the public view, not the crew one', async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'guest');
    await stubPublicPassages(page, []);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'guest');

    await expectNoAudienceLabels(page);
    await expect(
      page.getByRole('region', { name: 'Last known GPS fix' }),
    ).toHaveCount(0);
  });

  test('a Lookout sees the crew view too', async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'lookout');
    await stubCrewBackend(page, [passage(0)]);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'lookout');

    await expectNoAudienceLabels(page);
    await expect(
      page.getByRole('region', { name: 'Last known GPS fix' }),
    ).toBeVisible();
  });

  test('with no segments the cards say so, and only the Owner is told where to process them', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    await stubCrewBackend(page, []);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    const passages = page.getByRole('region', {
      name: 'Passages',
      exact: true,
    });
    await expect(passages.getByText('No passages yet.')).toBeVisible();
    await expect(
      page
        .getByRole('region', { name: 'Play the voyage' })
        .getByText('No passages yet.'),
    ).toBeVisible();
    await expect(page.getByText('Process the positions in')).toHaveCount(0);
  });

  test('the Owner is pointed at Settings when there are no segments', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'owner');
    await stubCrewBackend(page, []);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'owner');

    const passages = page.getByRole('region', {
      name: 'Passages',
      exact: true,
    });
    await expect(passages.getByText('Process the positions in')).toBeVisible();
    await expect(
      passages.getByRole('link', { name: 'Settings, under Map and tracking' }),
    ).toHaveAttribute('href', '/admin/');
  });

  // Three stubbed legs of very different length, so the fit has to differ; no
  // real GPS fixes are needed.
  test('picking a passage row moves the map to that leg, every time', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    await stubCrewBackend(page, [
      passage(0, 0.05),
      passage(1, 0.5),
      passage(2, 5),
    ]);
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');
    const rows = page
      .getByRole('region', { name: 'Passages', exact: true })
      .getByRole('button');
    await expect(rows).toHaveCount(3);
    const scale = page.locator('.maplibregl-ctrl-scale');
    await expect(scale).toBeVisible();
    const view = async () =>
      `${(await scale.textContent()) ?? ''}${await scale.evaluate((node) => (node as HTMLElement).style.width)}`;
    // A fit animates: the view has landed when two reads a moment apart agree.
    const settledView = async () => {
      let previous = '';
      await expect
        .poll(
          async () => {
            const current = await view();
            const same = current === previous;
            previous = current;
            return same;
          },
          { intervals: [400], timeout: 15_000 },
        )
        .toBe(true);
      return previous;
    };

    // Fitting is deterministic: the same leg gives the same view, a different
    // leg a different one.
    const seen: string[] = [];
    for (const rowIdx of [2, 0, 2]) {
      await rows.nth(rowIdx).click();
      await expect(rows.nth(rowIdx)).toHaveAttribute('aria-current', 'true');
      seen.push(await settledView());
    }
    expect(seen[2]).toBe(seen[0]);
    expect(seen[1]).not.toBe(seen[0]);
  });

  test('a second click on the open passage puts it away and the map shows every passage; another passage still opens', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    await stubCrewBackend(page, [
      passage(0, 0.05),
      passage(1, 0.5),
      passage(2, 5),
    ]);
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');
    const passages = page.getByRole('region', {
      name: 'Passages',
      exact: true,
    });
    const rows = passages.getByRole('button');
    await expect(rows).toHaveCount(3);
    const scale = page.locator('.maplibregl-ctrl-scale');
    await expect(scale).toBeVisible();
    const view = async () =>
      `${(await scale.textContent()) ?? ''}${await scale.evaluate((node) => (node as HTMLElement).style.width)}`;
    const settledView = async () => {
      let previous = '';
      await expect
        .poll(
          async () => {
            const current = await view();
            const same = current === previous;
            previous = current;
            return same;
          },
          { intervals: [400], timeout: 15_000 },
        )
        .toBe(true);
      return previous;
    };

    // The newest passage is open on arrival; the smallest one is picked, then
    // put away.
    await expect(rows.nth(0)).toHaveAttribute('aria-current', 'true');
    await rows.nth(2).click();
    await expect(rows.nth(2)).toHaveAttribute('aria-current', 'true');
    const small = await settledView();
    await rows.nth(2).click();
    await expect(rows.locator('xpath=self::*[@aria-current]')).toHaveCount(0);
    const all = await settledView();
    expect(all).not.toBe(small);
    await expect(page.getByText('Pick a passage to play it.')).toBeVisible();

    // Putting it away does not bring the newest back; another passage opens and
    // the map follows it.
    await rows.nth(1).click();
    await expect(rows.nth(1)).toHaveAttribute('aria-current', 'true');
    expect(await settledView()).not.toBe(all);
    await rows.nth(1).press('Enter');
    await expect(rows.locator('xpath=self::*[@aria-current]')).toHaveCount(0);
  });

  test('the Owner eye sits on the From and To line of the open passage and under the text of a closed one, in a rounded box', async ({
    page,
  }) => {
    for (const size of [
      { width: 1360, height: 900 },
      // The narrowest desktop width: below it the list is replaced by the
      // drop-down, which has no eye.
      { width: 1024, height: 800 },
    ]) {
      await page.setViewportSize(size);
      await stubSignIn(page, 'owner');
      await stubCrewBackend(page, [passage(0), passage(1)], [], [true, true]);
      await page.goto('/where-we-are/');
      await waitForAccount(page, 'owner');
      const passages = page.getByRole('region', {
        name: 'Passages',
        exact: true,
      });
      const items = passages.getByRole('listitem');
      const open = items.nth(0);
      const closed = items.nth(1);
      const eyeOpen = open.locator('[data-visibility]');
      const eyeClosed = closed.locator('[data-visibility]');
      await expect(eyeOpen).toBeVisible();

      // Open: vertically level with the From and To text, to its right and
      // never over it.
      const fromTo = await textBoxOf(open.getByText(/^From /));
      const eye = await boxOf(eyeOpen);
      expect(eye.y).toBeLessThan(fromTo.y + fromTo.height);
      expect(eye.y + eye.height).toBeGreaterThan(fromTo.y);
      expect(eye.x).toBeGreaterThanOrEqual(fromTo.x + fromTo.width - 1);
      // Closed: below the row's title line, and never under 24 px (WCAG 2.2
      // target size).
      const title = await boxOf(closed.getByText(/^Leg /).first());
      const closedEye = await boxOf(eyeClosed);
      expect(closedEye.y).toBeGreaterThan(title.y + title.height);
      expect(
        Math.min(closedEye.width, closedEye.height),
      ).toBeGreaterThanOrEqual(24);
      // The box is a rounded rectangle like the card, not a circle.
      await expect(eyeOpen).toHaveClass(/rounded-xl/);
      await expect(eyeOpen).not.toHaveClass(/rounded-full/);
    }
  });

  // Only the Owner is sent publicVisible, and only the Owner gets the eye. The
  // PUT is stubbed: CI has no API.
  const HIDE =
    'Not hidden. The public sees it only when the privacy rules allow. Hide it.';
  const SHOW = 'Hidden from the public. Show it.';
  const VISIBILITY_URL = '**/api/tracking/passages/*/visibility';

  test('the Owner has an eye on every Leg card, open or closed', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'owner');
    await stubCrewBackend(page, [passage(0), passage(1)], [], [true, false]);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'owner');

    const passages = page.getByRole('region', {
      name: 'Passages',
      exact: true,
    });
    // The newest Leg is open (hidden: Show it), the older one is closed
    // (visible: Hide it).
    await expect(passages.getByRole('button', { name: SHOW })).toHaveCount(1);
    await expect(passages.getByRole('button', { name: HIDE })).toHaveCount(1);
    await expect(passages.getByText('From ')).toHaveCount(1);
  });

  for (const role of ['crew', 'lookout', 'editor'] as const) {
    test(`a ${role} sees no eye on any Passage card`, async ({ page }) => {
      await page.setViewportSize({ width: 1360, height: 900 });
      await stubSignIn(page, role);
      // The server sends no publicVisible to anyone but the Owner.
      await stubCrewBackend(page, [passage(0), passage(1)]);

      await page.goto('/where-we-are/');
      await waitForAccount(page, role);

      const passages = page.getByRole('region', {
        name: 'Passages',
        exact: true,
      });
      await expect(passages.getByRole('button')).toHaveCount(2);
      await expect(
        page.getByRole('button', { name: /Hide it|Show it/ }),
      ).toHaveCount(0);
    });
  }

  test('the Owner hides a passage with one click: the server answers first, the card is not picked, and the name changes', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'owner');
    await stubCrewBackend(page, [passage(0), passage(1)], [], [true, true]);
    const sent: { method: string; url: string; body: unknown }[] = [];
    await page.route(VISIBILITY_URL, (route) => {
      sent.push({
        method: route.request().method(),
        url: new URL(route.request().url()).pathname,
        body: route.request().postDataJSON(),
      });
      return route.fulfill({ json: { visible: false } });
    });

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'owner');
    const passages = page.getByRole('region', {
      name: 'Passages',
      exact: true,
    });
    const rows = passages.getByRole('button', { name: /^Leg / });
    // The older card is closed: its eye is the second one.
    await passages.getByRole('button', { name: HIDE }).nth(1).click();

    await expect(passages.getByRole('button', { name: SHOW })).toHaveCount(1);
    expect(sent).toHaveLength(1);
    expect(sent[0]?.method).toBe('PUT');
    expect(sent[0]?.url).toBe('/api/tracking/passages/passage-0/visibility');
    expect(sent[0]?.body).toEqual({ visible: false });
    // The click did not pick or open the older card: the newest is still the
    // one marked.
    await expect(rows.first()).toHaveAttribute('aria-current', 'true');
    await expect(rows.nth(1)).not.toHaveAttribute('aria-current', 'true');

    await page.unroute(VISIBILITY_URL);
    await page.route(VISIBILITY_URL, (route) =>
      route.fulfill({ json: { visible: true } }),
    );
    await passages.getByRole('button', { name: SHOW }).click();
    await expect(passages.getByRole('button', { name: HIDE })).toHaveCount(2);
  });

  test('the eye is disabled while the request is in flight, and a failure keeps the old state with a plain message', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'owner');
    await stubCrewBackend(page, [passage(0)], [], [true]);
    let release: () => void = () => undefined;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    await page.route(VISIBILITY_URL, async (route) => {
      await gate;
      await route.fulfill({ status: 500, json: { title: 'down' } });
    });

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'owner');
    const passages = page.getByRole('region', {
      name: 'Passages',
      exact: true,
    });
    const eye = passages.getByRole('button', { name: HIDE });
    await eye.click();

    await expect(eye).toBeDisabled();
    release();
    await expect(passages.getByRole('alert')).toHaveText(
      'The change was not confirmed. Reload the page to check, then try again.',
    );
    await expect(passages.getByRole('button', { name: HIDE })).toBeEnabled();
    await expect(passages.getByRole('button', { name: SHOW })).toHaveCount(0);
  });
});

// The Owner's view of Stays: the eye and the kind menu button. Both calls are
// stubbed: CI has no API.
test.describe('Where we are: the Owner and a Stay', () => {
  const KIND_URL = '**/api/tracking/stays/*/kind';
  const owned = { publicVisible: true };

  async function openAsOwner(
    page: Page,
    extras: StayExtras = owned,
  ): Promise<Locator> {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'owner');
    await stubCrewBackend(
      page,
      [passage(0)],
      [staySegment(0, 0, extras)],
      [true],
    );
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'owner');
    return page.getByRole('region', { name: 'Passages', exact: true });
  }

  const kindButton = (stay: Locator) =>
    stay.getByRole('button', { name: /^Kind of stay: / });

  test('the Owner sees one kind button with the current kind, the same size as the eye and to its left', async ({
    page,
  }) => {
    const passages = await openAsOwner(page);
    const stay = passages.locator('li[data-passage=stay]');

    const button = kindButton(stay);
    await expect(button).toHaveAccessibleName(
      'Kind of stay: In a marina. Change',
    );
    await expect(button).toHaveAttribute('aria-haspopup', 'menu');
    await expect(button.locator('[data-stay-kind-icon="Marina"]')).toHaveCount(
      1,
    );
    await expect(stay.getByRole('radio')).toHaveCount(0);
    await expect(stay.getByText('Set by you')).toHaveCount(0);
    const eye = stay.getByRole('button', { name: /^Not hidden\./ });
    await expect(eye).toBeVisible();
    const kindBox = await button.boundingBox();
    const eyeBox = await eye.boundingBox();
    expect(kindBox).not.toBeNull();
    expect(eyeBox).not.toBeNull();
    // The same size, side by side (the kind button to the left of the eye),
    // nothing else asserted about pixels.
    expect(Math.round(kindBox?.width ?? 0)).toBe(
      Math.round(eyeBox?.width ?? -1),
    );
    expect(Math.round(kindBox?.height ?? 0)).toBe(
      Math.round(eyeBox?.height ?? -1),
    );
    expect((kindBox?.x ?? 0) + (kindBox?.width ?? 0)).toBeLessThanOrEqual(
      eyeBox?.x ?? 0,
    );
    expect(Math.abs((kindBox?.y ?? 0) - (eyeBox?.y ?? 99999))).toBeLessThan(2);
  });

  test('the two buttons sit side by side inside the card at the narrowest desktop width, 1024 px, with a long card in the list', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1024, height: 800 });
    await stubSignIn(page, 'owner');
    await stubCrewBackend(
      page,
      [passage(0)],
      [staySegment(0, 0, { ...owned, stayKindSource: 'Owner' })],
      [true],
    );
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'owner');
    const stay = page
      .getByRole('region', { name: 'Passages', exact: true })
      .locator('li[data-passage=stay]');
    const button = kindButton(stay);
    const eye = stay.getByRole('button', { name: /^Not hidden\./ });
    await button.scrollIntoViewIfNeeded();

    const card = await stay.boundingBox();
    const kindBox = await button.boundingBox();
    const eyeBox = await eye.boundingBox();
    expect(card).not.toBeNull();
    expect(kindBox).not.toBeNull();
    expect(eyeBox).not.toBeNull();
    expect(Math.round(kindBox?.width ?? 0)).toBe(
      Math.round(eyeBox?.width ?? -1),
    );
    expect(kindBox?.x ?? 0).toBeGreaterThanOrEqual(card?.x ?? 0);
    expect((eyeBox?.x ?? 0) + (eyeBox?.width ?? 0)).toBeLessThanOrEqual(
      (card?.x ?? 0) + (card?.width ?? 0),
    );
    // The page itself does not scroll sideways.
    expect(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= window.innerWidth,
      ),
    ).toBe(true);
    // The Owner's own choice is not announced on the card.
    await expect(stay.getByText('Set by you')).toHaveCount(0);
  });

  test('one pick from the menu saves the kind at once and the map marker says it too', async ({
    page,
  }) => {
    const sent: unknown[] = [];
    await page.route(KIND_URL, (route) => {
      sent.push({
        method: route.request().method(),
        url: new URL(route.request().url()).pathname,
        body: route.request().postDataJSON() as unknown,
      });
      return route.fulfill({ json: { kind: 'Anchor', source: 'Owner' } });
    });
    const passages = await openAsOwner(page);
    const stay = passages.locator('li[data-passage=stay]');

    await kindButton(stay).click();
    const menu = stay.getByRole('menu', { name: 'Kind of stay' });
    await expect(menu.getByRole('menuitemradio')).toHaveText([
      'At anchor',
      'On a mooring',
      'In a marina✓',
      'Laid up',
    ]);
    await expect(
      menu.getByRole('menuitemradio', { name: /In a marina/ }),
    ).toHaveAttribute('aria-checked', 'true');
    await menu.getByRole('menuitemradio', { name: 'At anchor' }).click();

    await expect(kindButton(stay)).toHaveAccessibleName(
      'Kind of stay: At anchor. Change',
    );
    await expect(stay.getByText('Set by you')).toHaveCount(0);
    await expect(menu).toHaveCount(0);
    await expect(kindButton(stay)).toBeFocused();
    await expect(
      page.locator('button.nasha-stay[aria-label^="Stay at anchor"]'),
    ).toHaveCount(1);
    expect(sent).toEqual([
      {
        method: 'PUT',
        url: '/api/tracking/stays/stay-0/kind',
        body: { kind: 'Anchor' },
      },
    ]);
    // Opening and picking did not pick the row.
    await expect(stay.getByRole('button').first()).not.toHaveAttribute(
      'aria-current',
      'true',
    );
  });

  test('the menu works from the keyboard: open, move, pick; Escape returns focus; Home and End; Tab closes', async ({
    page,
  }) => {
    const sent: unknown[] = [];
    await page.route(KIND_URL, (route) => {
      sent.push(route.request().postDataJSON() as unknown);
      return route.fulfill({ json: { kind: 'Mooring', source: 'Owner' } });
    });
    const passages = await openAsOwner(page);
    const stay = passages.locator('li[data-passage=stay]');
    const button = kindButton(stay);
    const items = stay.getByRole('menuitemradio');

    await button.focus();
    await page.keyboard.press('ArrowDown');
    await expect(items.nth(2)).toBeFocused();
    await page.keyboard.press('Home');
    await expect(items.nth(0)).toBeFocused();
    await page.keyboard.press('End');
    await expect(items.nth(3)).toBeFocused();
    await page.keyboard.press('ArrowUp');
    await expect(items.nth(2)).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(stay.getByRole('menu')).toHaveCount(0);
    await expect(button).toBeFocused();
    expect(sent).toEqual([]);

    await page.keyboard.press('Enter');
    await expect(items.nth(2)).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(stay.getByRole('menu')).toHaveCount(0);

    await button.focus();
    await page.keyboard.press('Space');
    await page.keyboard.press('ArrowUp');
    await page.keyboard.press('Enter');
    await expect(button).toHaveAccessibleName(
      'Kind of stay: On a mooring. Change',
    );
    await expect(button).toBeFocused();
    expect(sent).toEqual([{ kind: 'Mooring' }]);
  });

  test('a click outside closes the menu, and picking the kind already set sends nothing', async ({
    page,
  }) => {
    const sent: unknown[] = [];
    await page.route(KIND_URL, (route) => {
      sent.push(route.request().postDataJSON() as unknown);
      return route.fulfill({ json: { kind: 'Marina', source: 'Owner' } });
    });
    const passages = await openAsOwner(page);
    const stay = passages.locator('li[data-passage=stay]');

    await kindButton(stay).click();
    await expect(stay.getByRole('menu')).toBeVisible();
    await page.getByRole('heading', { name: 'Passages' }).click();
    await expect(stay.getByRole('menu')).toHaveCount(0);

    await kindButton(stay).click();
    await stay.getByRole('menuitemradio', { name: /In a marina/ }).click();
    await expect(stay.getByRole('menu')).toHaveCount(0);
    expect(sent).toEqual([]);
  });

  test('while it saves the button says so, and a failure puts the old kind back with a plain message', async ({
    page,
  }) => {
    let release: () => void = () => undefined;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    await page.route(KIND_URL, async (route) => {
      await gate;
      await route.fulfill({ status: 500, json: { title: 'down' } });
    });
    const passages = await openAsOwner(page);
    const stay = passages.locator('li[data-passage=stay]');

    await kindButton(stay).click();
    await stay.getByRole('menuitemradio', { name: 'On a mooring' }).click();

    await expect(stay.getByText('Saving…')).toBeVisible();
    await expect(kindButton(stay)).toHaveAccessibleName(
      'Kind of stay: On a mooring. Change',
    );
    await expect(kindButton(stay)).toHaveAttribute('aria-busy', 'true');
    release();
    await expect(stay.getByRole('alert')).toHaveText(
      'The kind was not saved. Try again in a moment.',
    );
    await expect(kindButton(stay)).toHaveAccessibleName(
      'Kind of stay: In a marina. Change',
    );
    await expect(kindButton(stay)).not.toHaveAttribute('aria-busy', 'true');
    await expect(stay.getByText('Set by you')).toHaveCount(0);
    await expect(
      page.locator('button.nasha-stay[aria-label^="Stay in a marina"]'),
    ).toHaveCount(1);
  });

  test('an Owner-set kind that the server sent shows the kind and no "set by you" text', async ({
    page,
  }) => {
    const passages = await openAsOwner(page, {
      publicVisible: true,
      stayKind: 'Mooring',
      stayKindSource: 'Owner',
    });

    const stay = passages.locator('li[data-passage=stay]');
    await expect(kindButton(stay)).toHaveAccessibleName(
      'Kind of stay: On a mooring. Change',
    );
    await expect(
      kindButton(stay).locator('[data-stay-kind-icon="Mooring"]'),
    ).toHaveCount(1);
    await expect(stay.getByText('Set by you')).toHaveCount(0);
    await expect(page.getByText(/Owner-set|Set by/i)).toHaveCount(0);
  });

  test('the eye on a Stay hides it through the same route as a Leg', async ({
    page,
  }) => {
    const sent: string[] = [];
    await page.route('**/api/tracking/passages/*/visibility', (route) => {
      sent.push(new URL(route.request().url()).pathname);
      return route.fulfill({ json: { visible: false } });
    });
    const passages = await openAsOwner(page);
    const stay = passages.locator('li[data-passage=stay]');

    await stay.getByRole('button', { name: /^Not hidden\./ }).click();

    await expect(
      stay.getByRole('button', { name: /^Hidden from the public\./ }),
    ).toBeVisible();
    expect(sent).toEqual(['/api/tracking/passages/stay-0/visibility']);
    await expect(stay.getByRole('button').first()).not.toHaveAttribute(
      'aria-current',
      'true',
    );
  });

  for (const role of ['crew', 'lookout', 'editor'] as const) {
    test(`a ${role} sees the kind as plain text, with no choice and no eye`, async ({
      page,
    }) => {
      await page.setViewportSize({ width: 1360, height: 900 });
      await stubSignIn(page, role);
      await stubCrewBackend(
        page,
        [passage(0)],
        [staySegment(0, 0, { stayKind: 'Anchor', stayKindSource: 'Owner' })],
      );
      await page.goto('/where-we-are/');
      await waitForAccount(page, role);
      const passages = page.getByRole('region', {
        name: 'Passages',
        exact: true,
      });

      await expect(passages.getByText('At anchor')).toBeVisible();
      await expect(passages.getByRole('radio')).toHaveCount(0);
      await expect(
        passages.getByRole('button', { name: /^Kind of stay/ }),
      ).toHaveCount(0);
      await expect(passages.getByText('Set by you')).toHaveCount(0);
      await expect(
        page.getByRole('button', { name: /Hide it|Show it/ }),
      ).toHaveCount(0);
    });
  }

  for (const colorScheme of ['light', 'dark'] as const) {
    for (const size of [
      { name: 'desktop', width: 1360, height: 900 },
      { name: 'small desktop', width: 1024, height: 800 },
    ]) {
      test(`the Stay rows have no blocking accessibility violations for the Owner in the ${colorScheme} theme on a ${size.name}`, async ({
        page,
      }) => {
        await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
        await page.setViewportSize({ width: size.width, height: size.height });
        await stubSignIn(page, 'owner');
        await stubCrewBackend(
          page,
          [passage(0)],
          [
            staySegment(0, 0, { ...owned, stayKindSource: 'Owner' }),
            staySegment(1, 2, owned),
          ],
          [true],
        );
        await page.goto('/where-we-are/');
        await waitForAccount(page, 'owner');
        const passages = page.getByRole('region', {
          name: 'Passages',
          exact: true,
        });
        await passages
          .locator('li[data-passage=stay]')
          .first()
          .getByRole('button')
          .first()
          .click();

        await expectNoBlockingAxeViolations(page);
        // And with the kind menu open.
        await passages
          .locator('li[data-passage=stay]')
          .first()
          .getByRole('button', { name: /^Kind of stay: / })
          .click();
        await expect(
          page.getByRole('menu', { name: 'Kind of stay' }),
        ).toBeVisible();
        await expectNoBlockingAxeViolations(page);
      });
    }
  }

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`the phone page with Stays, its accordion and its ribbon, has no blocking accessibility violations in the ${colorScheme} theme`, async ({
      page,
    }) => {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.setViewportSize({ width: 375, height: 800 });
      await stubPublicPassages(page, [passage(0)], false, [
        publicStay('stay-a', '2026-01-02T12:00:00Z'),
      ]);
      await stubBasemapToken(page);
      await stubSignIn(page, 'signedOut');
      await page.goto('/where-we-are/');
      await waitForAccount(page, 'signedOut');
      await expect(
        page.getByRole('region', { name: 'Voyage controls' }),
      ).toBeVisible();
      await expectNoBlockingAxeViolations(page);

      // A Stay has nothing to play, so the ribbon goes and the accordion stays.
      await page.getByRole('button', { name: /^Passage, / }).click();
      await expectNoBlockingAxeViolations(page);
      await page
        .getByRole('region', { name: 'Past passages list' })
        .getByRole('button')
        .first()
        .click();
      await expect(
        page.getByRole('region', { name: 'Voyage controls' }),
      ).toHaveCount(0);
      await expectNoBlockingAxeViolations(page);
    });
  }
});

// Leg titles from the places of the Stays around them (open item #124), pinned
// to leg-title.ts and segments-api.ts. Made-up places throughout. Oldest first,
// leg k comes just before stay k, so leg 5 is the newest and has no Stay after
// it.
const PLACES = [
  'Pelican Cove',
  'Coral Harbour',
  undefined,
  undefined,
  'Driftwood Bay',
];

function namedStays(): ReturnType<typeof staySegment>[] {
  return PLACES.map((place, idx) =>
    staySegment(idx, 0, place === undefined ? {} : { place }),
  );
}

function namedLegs(): ReturnType<typeof passage>[] {
  return [0, 1, 2, 3, 4, 5].map((idx) => passage(idx));
}

// The titles of the list rows, in the order the list shows them.
function rowTitles(list: Locator): Promise<string[]> {
  return list
    .locator('li[data-passage] > button > span:first-child > span:first-child')
    .allTextContents();
}

test.describe('Where we are: Leg titles from named Stays', () => {
  test('the list names each Leg from its Stays, falls back per Leg, and a Stay shows its place or the word Stay', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    await stubCrewBackend(page, namedLegs(), namedStays());
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    const passages = page.getByRole('region', {
      name: 'Passages',
      exact: true,
    });
    await expect(passages.locator('li[data-passage]')).toHaveCount(11);
    // Newest first. Legs: "From X" with no Stay after, "To Y" with no name
    // before, "Leg 4" with neither named, "X to Y".
    expect(await rowTitles(passages)).toEqual([
      'From Driftwood Bay',
      'Driftwood Bay',
      'To Driftwood Bay',
      'Stay',
      'Leg 4',
      'Stay',
      'From Coral Harbour',
      'Coral Harbour',
      'Pelican Cove to Coral Harbour',
      'Pelican Cove',
      'To Pelican Cove',
    ]);
    // Only the two Stays with no place say the plain word.
    await expect(passages.getByText('Stay', { exact: true })).toHaveCount(2);
  });

  test("the Play card carries the open Leg's title, and picking another Leg changes it", async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    await stubCrewBackend(page, namedLegs(), namedStays());
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    // The newest Leg is open on arrival.
    const play = page.getByRole('region', { name: 'Play the voyage' });
    await expect(play).toContainText('From Driftwood Bay');
    const legs = page
      .getByRole('region', { name: 'Passages', exact: true })
      .locator('li[data-passage=leg]');
    await legs
      .filter({ hasText: 'Pelican Cove to Coral Harbour' })
      .getByRole('button')
      .click();
    await expect(play).toContainText('Pelican Cove to Coral Harbour');
    await legs.filter({ hasText: 'Leg 4' }).getByRole('button').click();
    await expect(play).toContainText('Leg 4');
  });

  test("on a phone the accordion names Legs and Stays the same way and shows the open Leg's title", async ({
    page,
  }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await stubSignIn(page, 'crew');
    await stubCrewBackend(page, namedLegs(), namedStays());
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');
    await scrollIslandIntoView(page, 'WhereView');

    const row = page.getByRole('button', { name: /^Passage, / });
    await expect(row).toBeVisible();
    await expect(row).toContainText('From Driftwood Bay');
    await row.click();
    const list = page.getByRole('region', {
      name: 'Passages list',
      exact: true,
    });
    await expect(list.getByRole('button')).toHaveCount(11);
    // Each item's title is its first line: a Stay is its place name, or "Stay"
    // with no place.
    const names = await list
      .locator('li > button span.font-semibold')
      .allTextContents();
    expect(names).toEqual([
      'From Driftwood Bay',
      'Driftwood Bay',
      'To Driftwood Bay',
      'Stay',
      'Leg 4',
      'Stay',
      'From Coral Harbour',
      'Coral Harbour',
      'Pelican Cove to Coral Harbour',
      'Pelican Cove',
      'To Pelican Cove',
    ]);
    await expect(list.locator('button[aria-current=true]')).toContainText(
      'From Driftwood Bay',
    );
  });

  test('the oldest loaded Leg is titled from olderStay, which is never a row, and a later page keeps every title right', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    await stubCrewBackend(page, [], []);
    const cursors: (string | null)[] = [];
    // Registered after the shared stub, so this answer is the one the page
    // gets.
    await page.route('**/api/tracking/segments**', (route) => {
      const cursor = new URL(route.request().url()).searchParams.get('cursor');
      cursors.push(cursor);
      return route.fulfill({
        json:
          cursor === null
            ? {
                segments: [
                  legSegment(passage(1)),
                  staySegment(1, 0, { place: 'Coral Harbour' }),
                ],
                nextCursor: 'older-1',
                capped: false,
                olderStay: staySegment(0, 0, { place: 'Pelican Cove' }),
                legsOlder: 1,
              }
            : {
                segments: [
                  legSegment(passage(0)),
                  staySegment(0, 0, { place: 'Pelican Cove' }),
                ],
                capped: true,
                legsOlder: 0,
              },
      });
    });
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    const passages = page.getByRole('region', {
      name: 'Passages',
      exact: true,
    });
    await expect(passages.locator('li[data-passage]')).toHaveCount(2);
    expect(await rowTitles(passages)).toEqual([
      'Coral Harbour',
      'Pelican Cove to Coral Harbour',
    ]);
    await expect(
      passages.getByText('Pelican Cove', { exact: true }),
    ).toHaveCount(0);

    await passages.getByRole('button', { name: 'Load older passages' }).click();
    await expect(passages.locator('li[data-passage]')).toHaveCount(4);
    expect(await rowTitles(passages)).toEqual([
      'Coral Harbour',
      'Pelican Cove to Coral Harbour',
      'Pelican Cove',
      'To Pelican Cove',
    ]);
    expect(cursors).toEqual([null, 'older-1']);
  });

  test("the public page shows the server's Leg title as given, a public Stay's place when sent, and Leg N otherwise", async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    const first = passage(0);
    const titled = {
      ...first,
      properties: {
        ...first.properties,
        title: 'Sandbar Point to Pelican Cove',
      },
    };
    await stubPublicPassages(page, [titled, passage(1)], false, [
      {
        ...publicStay('stay-a', '2026-01-02T12:00:00Z'),
        place: 'Pelican Cove',
      },
      publicStay('stay-b', '2026-01-05T12:00:00Z'),
    ]);
    await stubWorkingBasemapToken(page);
    await stubSignIn(page, 'signedOut');
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');

    const list = page.getByRole('region', {
      name: 'Past passages',
      exact: true,
    });
    await expect(list.locator('li[data-passage]')).toHaveCount(4);
    // Newest first: the Stay with no place, the untitled second Leg, the named
    // Stay, the Leg as the server titled it.
    expect(await rowTitles(list)).toEqual([
      'Stay',
      'Leg 2',
      'Pelican Cove',
      'Sandbar Point to Pelican Cove',
    ]);
  });
});
