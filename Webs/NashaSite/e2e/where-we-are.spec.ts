import { expect, test, type Page } from '@playwright/test';
import { expectNoBlockingAxeViolations, stubSignIn, waitForAccount } from './support';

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
function passage(idx: number) {
  const start = Date.UTC(2026, 0, 1 + idx * 3);
  const times = [0, 2, 4].map((hours) => new Date(start + hours * 3_600_000).toISOString());
  return {
    type: 'Feature',
    id: `passage-${idx.toString()}`,
    geometry: {
      type: 'LineString',
      coordinates: [
        [-30, 1],
        [-29.95, 1.05],
        [-29.9, 1.1],
      ],
    },
    properties: { startedAt: times[0], endedAt: times[2], times, distanceNm: 14.2 },
  };
}

async function stubPublicPassages(page: Page, features: unknown[]): Promise<void> {
  await page.route('**/api/public/passages', (route) =>
    route.fulfill({ json: { type: 'FeatureCollection', features } }),
  );
}

// The crew view waits for the newest fix (404 is "none yet"), the basemap token and the legs, with a leg index on each.
async function stubCrewBackend(page: Page, features: ReturnType<typeof passage>[]): Promise<void> {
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
  await page.route('**/api/tracking/tracks**', (route) =>
    route.fulfill({
      json: {
        type: 'FeatureCollection',
        features: features.map((feature, legIdx) => ({
          ...feature,
          properties: { ...feature.properties, legIdx },
        })),
      },
    }),
  );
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
      await stubSignIn(page, 'signedOut');
      await page.goto('/where-we-are/');
      await waitForAccount(page, 'signedOut');
      await expect(page.getByText('No public passages yet.').first()).toBeVisible();
      const publicBoxes = await boxes(page);

      await page.unroute('**/.auth/me');
      await page.unroute('**/api/me');
      await stubSignIn(page, 'crew');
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
    await expect(page.getByRole('region', { name: 'Last known fix' })).toHaveCount(0);
    await expect(page.getByText('Crew: exact positions')).toBeHidden();
    // Only the public passages and the basemap token; never tracks, the latest fix, settings or any crew route.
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
    // its cards: no fix yet, a basemap token (the map itself may fail to start without WebGL; the cards stay), one leg.
    await stubCrewBackend(page, [passage(0)]);

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    await expect(page.getByRole('region', { name: 'Passages', exact: true })).toBeVisible();
    await expect(page.getByRole('region', { name: 'Play the voyage' })).toBeVisible();
    await expect(page.getByRole('radiogroup', { name: 'Playback speed' })).toBeVisible();
    await expect(page.getByRole('slider', { name: 'Voyage time' })).toBeVisible();
    const live = page.getByRole('region', { name: 'Last known fix' });
    await expect(live).toBeVisible();
    await live.getByRole('button', { name: /Collapse/ }).click();
    await expect(live.getByRole('button', { name: /Expand/ })).toHaveAttribute(
      'aria-expanded',
      'false',
    );
  });

  // Needs real fixes behind the API (NashaWeb on the local database with imported legs); CI has no API, so it skips there.
  test('picking a passage row moves the map to that leg, every time', async ({ page }) => {
    await page.setViewportSize({ width: 1360, height: 900 });
    await stubSignIn(page, 'crew');
    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');
    const rows = page.getByRole('region', { name: 'Passages', exact: true }).getByRole('button');
    // CI has no API behind the page, so the card may show its failure instead; the test then skips below.
    await expect(
      rows
        .first()
        .or(page.getByText(/no track for this period yet|could not be loaded|took too long/))
        .first(),
    ).toBeVisible();
    test.skip((await rows.count()) < 3, 'needs at least three legs in the local database');
    const scale = page.locator('.maplibregl-ctrl-scale');
    const view = async () =>
      `${(await scale.textContent()) ?? ''}${await scale.evaluate((node) => (node as HTMLElement).style.width)}`;

    // Fitting is deterministic: the same leg gives the same view, a different leg a different one.
    const seen: string[] = [];
    for (const rowIdx of [0, 2, 0]) {
      await rows.nth(rowIdx).click();
      await expect(rows.nth(rowIdx)).toHaveAttribute('aria-current', 'true');
      // A fit animates; wait for it to land.
      await page.waitForTimeout(1500);
      seen.push(await view());
    }
    expect(seen[2]).toBe(seen[0]);
    expect(seen[1]).not.toBe(seen[0]);
  });
});
