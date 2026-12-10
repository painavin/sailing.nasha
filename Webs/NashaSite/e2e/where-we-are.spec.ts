import { expect, test, type Page } from '@playwright/test';
import { expectNoBlockingAxeViolations, stubSignIn, waitForAccount } from './support';

// Crew and public view use the same grid: every card has the same box in both, at every width. Only contents differ.
const WIDTHS = [1360, 1024, 820, 390] as const;

// One selector per card, matching the crew card or its public stand-in; whichever is shown.
const CARDS = {
  season: 'section[aria-labelledby=season-heading]',
  map: '[class*="min-h-[340px]"]',
  passage: 'section[aria-labelledby=passages-heading], section[aria-labelledby=passages-public]',
  play: 'section[aria-labelledby=play-heading], section[aria-labelledby=play-public]',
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

test.describe('Where we are: crew and public share one layout', () => {
  for (const width of WIDTHS) {
    test(`every card has the same box in both views at ${width.toString()} px`, async ({
      page,
    }) => {
      await page.setViewportSize({ width, height: 900 });

      await stubSignIn(page, 'signedOut');
      await page.goto('/where-we-are/');
      await waitForAccount(page, 'signedOut');
      await expect(
        page.getByText('Past passages appear here once they are public').first(),
      ).toBeVisible();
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

  test('the public view has no track, position or Live card, and fetches none', async ({
    page,
  }) => {
    const requests: string[] = [];
    page.on('request', (request) => requests.push(new URL(request.url()).pathname));
    await stubSignIn(page, 'signedOut');

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'signedOut');

    await expect(page.getByRole('region', { name: 'Last known fix' })).toHaveCount(0);
    await expect(page.getByText('Crew: exact positions')).toBeHidden();
    expect(requests.filter((path) => path.startsWith('/api/tracking/'))).toEqual([]);
    expect(requests.filter((path) => path.startsWith('/api/basemap/'))).toEqual([]);
  });

  test('the public view has no blocking accessibility violations', async ({ page }) => {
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

    await page.goto('/where-we-are/');
    await waitForAccount(page, 'crew');

    await expect(page.getByRole('region', { name: 'Passages' })).toBeVisible();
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
    const rows = page.getByRole('region', { name: 'Passages' }).getByRole('button');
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
