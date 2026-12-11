import type { Page } from '@playwright/test';
import { sampleSettings } from '../src/components/logbook/data/fixtures';
import { expect, expectNoBlockingAxeViolations, stubSignIn, test, waitForAccount } from './support';

// Crew and public view use the same grid: every card has the same box in both, at every width. Only contents differ.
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
        ? [box.x, box.y + window.scrollY, box.width, box.height].map(Math.round).join(',')
        : 'missing';
    }
    return out;
  }, CARDS);
}

// CI has no API behind the site, so every call the page makes is answered here, or fails; none of these needs a server.
// Made-up open-ocean positions; never a real place.
function passage(idx: number, stepDeg = 0.05) {
  const start = Date.UTC(2026, 0, 1 + idx * 3);
  const times = [0, 2, 4].map((hours) => new Date(start + hours * 3_600_000).toISOString());
  return {
    type: 'Feature',
    id: `passage-${idx.toString()}`,
    geometry: {
      type: 'LineString',
      coordinates: [0, 1, 2].map((stepIdx) => [-30 + stepIdx * stepDeg, 1 + stepIdx * stepDeg]),
    },
    properties: { startedAt: times[0], endedAt: times[2], times, distanceNm: 14.2 },
  };
}

async function stubPublicPassages(
  page: Page,
  features: unknown[],
  privacyRulesOff = false,
): Promise<void> {
  await page.route('**/api/public/passages', (route) =>
    route.fulfill({ json: { type: 'FeatureCollection', features, privacyRulesOff } }),
  );
}

// One stored Leg in the segments answer, from a passage() feature: the crew view reads Legs and Stays from one call.
function legSegment(feature: ReturnType<typeof passage>) {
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
    splitterVersion: 'sample',
    centre: null,
    radiusM: null,
    track: { type: 'Feature', geometry: feature.geometry, times: feature.properties.times },
  };
}

// A Stay at a made-up place; gapCount above 0 is one found across a tracker gap (approximate).
function staySegment(idx: number, gapCount: number) {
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
  };
}

// The crew view waits for the newest GPS fix (404 is "none yet"), the basemap token and the segments.
async function stubCrewBackend(
  page: Page,
  features: ReturnType<typeof passage>[],
  stays: ReturnType<typeof staySegment>[] = [],
): Promise<string[]> {
  const asked: string[] = [];
  await stubPublicPassages(page, []);
  await page.route('**/api/vessels/nasha/logbook/settings', (route) =>
    route.fulfill({ json: sampleSettings('crew') }),
  );
  await page.route('**/api/tracking/latest', (route) =>
    route.fulfill({ status: 404, json: { title: 'Not Found', status: 404 } }),
  );
  await page.route('**/api/basemap/token', (route) =>
    route.fulfill({
      json: {
        baseUrl: '/basemap',
        token: '',
        expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
        tilesFile: 'tiles.pmtiles',
      },
    }),
  );
  await page.route('**/api/tracking/segments**', (route) => {
    asked.push(new URL(route.request().url()).pathname);
    return route.fulfill({ json: { segments: [...features.map(legSegment), ...stays] } });
  });
  // The removed tracks route must never be called; if the page did, it would fail here and the test below would notice.
  await page.route('**/api/tracking/tracks**', (route) => {
    asked.push(new URL(route.request().url()).pathname);
    return route.fulfill({ status: 500, json: { title: 'unused' } });
  });
  return asked;
}

// The basemap token fails, so no map (and no WebGL) is needed; the list and the Play card work without it.
async function stubBasemapToken(page: Page): Promise<string[]> {
  const asked: string[] = [];
  await page.route('**/api/basemap/token', (route) => {
    asked.push(route.request().url());
    return route.fulfill({ status: 500, json: { title: 'down' } });
  });
  return asked;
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
      await expect(page.getByText('No public passages yet.').first()).toBeVisible();
      const publicBoxes = await boxes(page);

      await page.unroute('**/.auth/me');
      await page.unroute('**/api/me');
      await stubSignIn(page, 'crew');
      await stubCrewBackend(page, []);
      await page.goto('/where-we-are/');
      await waitForAccount(page, 'crew');
      await expect(page.getByText('Crew: exact positions')).toBeVisible();
      const crewBoxes = await boxes(page);

      expect(crewBoxes).toEqual(publicBoxes);
      expect(Object.values(crewBoxes)).not.toContain('missing');
    });
  }

  test('the public view lists the public passages, plays one, and asks for nothing of crew', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    const requests: string[] = [];
    page.on('request', (request) => requests.push(new URL(request.url()).pathname));
    await stubPublicPassages(page, [passage(0), passage(1), passage(2)]);
    await stubBasemapToken(page);
    await stubSignIn(page, 'signedOut');

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');

    const list = page.getByRole('region', { name: 'Past passages', exact: true });
    await expect(list.getByRole('button')).toHaveCount(3);
    // The newest public passage is open first; picking another marks it.
    await expect(list.getByRole('button').first()).toHaveAttribute('aria-current', 'true');
    await list.getByRole('button').nth(2).click();
    await expect(list.getByRole('button').nth(2)).toHaveAttribute('aria-current', 'true');
    await expect(page.getByRole('slider', { name: 'Voyage time' })).toBeVisible();
    await expect(page.getByRole('radiogroup', { name: 'Playback speed' })).toBeVisible();
    await expect(page.getByRole('region', { name: 'Last known GPS fix' })).toHaveCount(0);
    await expect(page.getByText('Crew: exact positions')).toBeHidden();
    // Only the public passages and the basemap token; never tracks, the latest GPS fix, settings or any crew route.
    const api = requests.filter((path) => path.startsWith('/api/'));
    expect(api).toContain('/api/public/passages');
    expect(api.filter((path) => /\/api\/(tracking|vessels)\//.test(path))).toEqual([]);
  });

  test('with no public passages it says so in the same boxes and asks for no basemap', async ({
    page,
  }) => {
    await stubPublicPassages(page, []);
    const tokenRequests = await stubBasemapToken(page);
    await stubSignIn(page, 'signedOut');

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');

    await expect(page.getByText('No public passages yet.').first()).toBeVisible();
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

    await expect(page.getByText('Public: every passage, including the current one')).toBeVisible();
    await expect(page.getByText('Public: past passages, delayed')).toHaveCount(0);
    await expect(page.getByRole('region', { name: 'Passages', exact: true })).toBeVisible();
  });

  test('when the passages cannot be loaded it says so and the layout holds', async ({ page }) => {
    await page.route('**/api/public/passages', (route) =>
      route.fulfill({ status: 500, json: { title: 'down' } }),
    );
    await stubSignIn(page, 'signedOut');

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');

    await expect(
      page.getByRole('alert').filter({ hasText: 'could not be loaded' }).first(),
    ).toBeVisible();
    await expect(page.getByRole('region', { name: 'How we share our position' })).toBeVisible();
  });

  test('the public view has no blocking accessibility violations', async ({ page }) => {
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
    // Without a leg the Play card says so and has no controls, so answer every call the crew view makes before it shows
    // its cards: no GPS fix yet, a basemap token (the map itself may fail to start without WebGL; the cards stay), one leg.
    await stubCrewBackend(page, [passage(0)]);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    await expect(page.getByRole('region', { name: 'Passages', exact: true })).toBeVisible();
    await expect(page.getByRole('region', { name: 'Play the voyage' })).toBeVisible();
    await expect(page.getByRole('radiogroup', { name: 'Playback speed' })).toBeVisible();
    await expect(page.getByRole('slider', { name: 'Voyage time' })).toBeVisible();
    const live = page.getByRole('region', { name: 'Last known GPS fix' });
    await expect(live).toBeVisible();
    await live.getByRole('button', { name: /Collapse/ }).click();
    await expect(live.getByRole('button', { name: /Expand/ })).toHaveAttribute(
      'aria-expanded',
      'false',
    );
  });

  test('the crew view reads the segments, lists Legs only and keeps the Stays off the list', async ({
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

    const rows = page.getByRole('region', { name: 'Passages', exact: true }).getByRole('button');
    await expect(rows).toHaveCount(2);
    await expect(page.getByRole('region', { name: 'Passages', exact: true })).not.toContainText(
      /Stay/,
    );
    expect(asked.filter((path) => path.includes('/tracks'))).toEqual([]);
    expect(asked).toContain('/api/tracking/segments');
  });

  test('a Guest sees the public view, not the crew one', async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'guest');
    await stubPublicPassages(page, []);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'guest');

    await expect(page.getByText('Crew: exact positions')).toBeHidden();
    await expect(page.getByRole('region', { name: 'Last known GPS fix' })).toHaveCount(0);
  });

  test('a Lookout sees the crew view too', async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'lookout');
    await stubCrewBackend(page, [passage(0)]);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'lookout');

    await expect(page.getByText('Crew: exact positions')).toBeVisible();
    await expect(page.getByRole('region', { name: 'Last known GPS fix' })).toBeVisible();
  });

  test('with no segments the cards say so, and only the Owner is told where to process them', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    await stubCrewBackend(page, []);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    const passages = page.getByRole('region', { name: 'Passages', exact: true });
    await expect(passages.getByText('No passages yet.')).toBeVisible();
    await expect(
      page.getByRole('region', { name: 'Play the voyage' }).getByText('No passages yet.'),
    ).toBeVisible();
    await expect(page.getByText('Process the positions in')).toHaveCount(0);
  });

  test('the Owner is pointed at Settings when there are no segments', async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'owner');
    await stubCrewBackend(page, []);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'owner');

    const passages = page.getByRole('region', { name: 'Passages', exact: true });
    await expect(passages.getByText('Process the positions in')).toBeVisible();
    await expect(
      passages.getByRole('link', { name: 'Settings, under Map and tracking' }),
    ).toHaveAttribute('href', '/admin/');
  });

  // Three stubbed legs of very different length, so the fit has to differ; no real GPS fixes are needed.
  test('picking a passage row moves the map to that leg, every time', async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    await stubCrewBackend(page, [passage(0, 0.05), passage(1, 0.5), passage(2, 5)]);
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');
    const rows = page.getByRole('region', { name: 'Passages', exact: true }).getByRole('button');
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

    // Fitting is deterministic: the same leg gives the same view, a different leg a different one.
    const seen: string[] = [];
    for (const rowIdx of [0, 2, 0]) {
      await rows.nth(rowIdx).click();
      await expect(rows.nth(rowIdx)).toHaveAttribute('aria-current', 'true');
      seen.push(await settledView());
    }
    expect(seen[2]).toBe(seen[0]);
    expect(seen[1]).not.toBe(seen[0]);
  });
});
