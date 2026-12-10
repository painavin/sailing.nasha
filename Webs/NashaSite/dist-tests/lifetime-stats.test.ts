// L9: the lifetime counters are fetched in the browser, so a built page holds only dashes for them and no sample label.
// Run after `pnpm build`.
import { describe, expect, it } from 'vitest';
import { builtPages, servedPath } from './dist-pages';

const pages = builtPages();
const STATS_PAGES = ['/', '/stats/'];

// The section of the page that holds the stats bar.
function statsSection(html: string): string {
  return /<section[^>]*data-lifetime-stats[\s\S]*?<\/section>/.exec(html)?.[0] ?? '';
}

describe('the lifetime stats bar in built pages', () => {
  it.each(STATS_PAGES)('%s has the bar with six counters, all dashes and aria-busy', (path) => {
    const page = pages.find((candidate) => servedPath(candidate.name) === path);
    const section = statsSection(page?.html ?? '');

    expect(section, `${path} has the stats bar`).not.toBe('');
    const values = [...section.matchAll(/<span data-stat-value[^>]*>([^<]*)<\/span>/g)].map(
      (match) => match[1],
    );
    expect(values).toEqual(['—', '—', '—', '—', '—', '—']);
    expect(section).toMatch(/<dl[^>]*aria-busy="true"/);
    expect(section).toMatch(/role="status"/);
  });

  it.each(STATS_PAGES)('%s does not label the real counters as sample data', (path) => {
    const page = pages.find((candidate) => servedPath(candidate.name) === path);

    expect(statsSection(page?.html ?? '')).not.toContain('Sample data');
  });

  it('keeps the labels on the parts that are still placeholders (the Stats page)', () => {
    const page = pages.find((candidate) => servedPath(candidate.name) === '/stats/');

    expect(page?.html.match(/Sample data/g)?.length).toBeGreaterThanOrEqual(2);
  });

  it('has no page with a number in a counter value', () => {
    for (const page of pages) {
      const values = [...page.html.matchAll(/<span data-stat-value[^>]*>([^<]*)<\/span>/g)].map(
        (match) => match[1] ?? '',
      );
      expect(
        values.filter((value) => /\d/.test(value)),
        page.name,
      ).toEqual([]);
    }
  });
});
