/*
 * Module Name
 *
 *      readings-card.test.ts
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 7
 *
 * Abstract
 *
 *      The On board today card is drawn in the browser from GET /api/readings,
 *      so the built Stats page holds only its heading and loading line: no
 *      value, no tile, no sample data and none of the removed power block. Run
 *      after `pnpm build`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { builtPages, servedPath } from './dist-pages';

const stats = builtPages().find((page) => servedPath(page.name) === '/stats/');

describe('the readings card in the built Stats page', () => {
  it('has the card with its heading and the loading line only', () => {
    const html = stats?.html ?? '';

    expect(html).toContain('data-readings-card');
    expect(html).toContain('On board today');
    expect(html).toContain('Loading the readings');
  });

  it('holds no tile, no value, no category heading and no menu', () => {
    const html = stats?.html ?? '';

    expect(html).not.toContain('data-series');
    expect(html).not.toContain('data-category');
    expect(html).not.toContain('Add a reading for');
    expect(html).not.toMatch(/Correct the latest/);
    expect(html).not.toContain('Add a meter');
  });

  it('no longer carries the power and solar placeholder', () => {
    const html = stats?.html ?? '';

    expect(html).not.toContain('Sample data');
    expect(html).not.toContain('Solar today');
    expect(html).not.toContain('kilowatt');
    expect(html.match(/id="power-heading"/g)).toBeNull();
  });

  it('appears on the Stats page and nowhere else', () => {
    const others = builtPages().filter(
      (page) => servedPath(page.name) !== '/stats/',
    );

    expect(
      others.filter((page) => page.html.includes('data-readings-card')),
    ).toEqual([]);
  });
});
