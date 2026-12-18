/*
 * Module Name
 *
 *      lifetime-stats.test.ts
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 6
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *
 * Abstract
 *
 *      The lifetime counters are fetched in the browser, so a built page holds
 *      only dashes for them and no sample label. Run after `pnpm build`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { builtPages, servedPath } from './dist-pages';

const pages = builtPages();
const STATS_PAGES = ['/', '/stats/'];

// The section of the page that holds the stats bar.
function statsSection(html: string): string {
  return (
    /<section[^>]*data-lifetime-stats[\s\S]*?<\/section>/.exec(html)?.[0] ?? ''
  );
}

describe('the lifetime stats bar in built pages', () => {
  it.each(STATS_PAGES)(
    '%s has the bar with eight counters, all dashes and aria-busy',
    (path) => {
      const page = pages.find(
        (candidate) => servedPath(candidate.name) === path,
      );
      const section = statsSection(page?.html ?? '');

      expect(section, `${path} has the stats bar`).not.toBe('');
      const values = [
        ...section.matchAll(/<span data-stat-value[^>]*>([^<]*)<\/span>/g),
      ].map((match) => match[1]);
      expect(values).toEqual(Array.from({ length: 8 }, () => '—'));
      expect(section).toMatch(/<dl[^>]*aria-busy="true"/);
      expect(section).toMatch(/role="status"/);
    },
  );

  it.each(STATS_PAGES)(
    '%s does not label the real counters as sample data',
    (path) => {
      const page = pages.find(
        (candidate) => servedPath(candidate.name) === path,
      );

      expect(statsSection(page?.html ?? '')).not.toContain('Sample data');
    },
  );

  it('keeps the label on the part that is still a placeholder (the Stats page: power today)', () => {
    const page = pages.find(
      (candidate) => servedPath(candidate.name) === '/stats/',
    );

    expect(page?.html.match(/Sample data/g)?.length).toBeGreaterThanOrEqual(1);
  });

  // The season timelapse is fetched in the browser, as the caller's role
  // allows; the built page holds only its shell.
  it('builds the season timelapse card as an empty shell with no track in it', () => {
    const page = pages.find(
      (candidate) => servedPath(candidate.name) === '/stats/',
    );
    const html = page?.html ?? '';

    expect(html).toContain('Season timelapse');
    expect(html).not.toMatch(
      /MultiLineString|Crew: exact positions|Public: past passages/,
    );
    expect(html).not.toContain('GPS fix at the played point');
    // The boat's zone says roughly where she is: it is not in the built page or
    // in the timelapse's own script.
    expect(html).not.toContain('America/New_York');
    const script = readdirSync(
      join(
        import.meta.dirname,
        '..',
        '..',
        '..',
        'Webs',
        'NashaSite',
        'dist',
        '_astro',
      ),
    )
      .filter(
        (name) => name.startsWith('SeasonTimelapse') && name.endsWith('.js'),
      )
      .map((name) =>
        readFileSync(
          join(
            import.meta.dirname,
            '..',
            '..',
            '..',
            'Webs',
            'NashaSite',
            'dist',
            '_astro',
            name,
          ),
          'utf8',
        ),
      )
      .join('');
    expect(script).toContain('Season timelapse');
    expect(script).not.toContain('America/New_York');
  });

  it('has no page with a number in a counter value', () => {
    for (const page of pages) {
      const values = [
        ...page.html.matchAll(/<span data-stat-value[^>]*>([^<]*)<\/span>/g),
      ].map((match) => match[1] ?? '');
      expect(
        values.filter((value) => /\d/.test(value)),
        page.name,
      ).toEqual([]);
    }
  });
});
