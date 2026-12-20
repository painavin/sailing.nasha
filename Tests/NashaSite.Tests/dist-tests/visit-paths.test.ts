/*
 * Module Name
 *
 *      visit-paths.test.ts
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *      docs/architecture/common/visit-telemetry.md section 7
 *
 * Abstract
 *
 *      Every built page is on the visit allow-list (VisitPaths.Pages), and
 *      the list names no page that is not built, so the permanent visit
 *      totals never go stale.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Run after `pnpm build`.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { builtPages, servedPath } from './dist-pages';

const VISIT_PATHS_FILE = join(
  import.meta.dirname,
  '..',
  '..',
  '..',
  'Libs',
  'NashaLib',
  'Common',
  'Visits',
  'VisitPaths.cs',
);

function allowList(): string[] {
  const source: string = readFileSync(VISIT_PATHS_FILE, 'utf8');
  const block: string =
    /Pages \{ get; \} =\s*\[([\s\S]*?)\];/.exec(source)?.[1] ?? '';
  return [...block.matchAll(/"(\/[^"]*)"/g)].map((match) => match[1] ?? '');
}

// The 404 page is shown at whatever address was missing, so a visit to it is
// "(other)" on purpose.
const NOT_A_PAGE = new Set(['/404.html']);

const built: string[] = builtPages()
  .map((page) => servedPath(page.name))
  .filter((path) => !NOT_A_PAGE.has(path));

describe('visit allow-list', () => {
  it('reads the list from VisitPaths.cs', () => {
    expect(allowList().length).toBeGreaterThan(0);
  });

  it('covers every built page', () => {
    const listed = new Set<string>(allowList());
    const missing: string[] = built.filter((path) => !listed.has(path));
    expect(
      missing,
      `Add these pages to VisitPaths.Pages in ` +
        `Libs/NashaLib/Common/Visits/VisitPaths.cs (and to the tests): ${missing.join(', ')}`,
    ).toEqual([]);
  });

  it('lists no page that is not built', () => {
    const served = new Set<string>(built);
    const stale: string[] = allowList().filter((path) => !served.has(path));
    expect(
      stale,
      `Remove these from VisitPaths.Pages in ` +
        `Libs/NashaLib/Common/Visits/VisitPaths.cs: ${stale.join(', ')}`,
    ).toEqual([]);
  });
});
