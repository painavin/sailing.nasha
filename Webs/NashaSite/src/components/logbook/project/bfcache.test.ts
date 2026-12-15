// What keeps the logbook pages in the browser's back/forward cache (docs/architecture/site/site-design.md section 8): no unload handlers or
// other blockers, and a pageshow handler on both pages that re-checks the session and revalidates.
import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';

const SRC = join(import.meta.dirname, '..', '..', '..');
const read = (file: string) => readFileSync(join(import.meta.dirname, file), 'utf8');

function sourceFiles(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
    const path = join(dir, entry.name);
    if (entry.isDirectory()) {
      return sourceFiles(path);
    }
    return /\.(tsx?|astro)$/.test(entry.name) && !entry.name.includes('.test.') ? [path] : [];
  });
}

describe('back/forward cache', () => {
  it.each(['LogbookHome.tsx', 'ProjectPage.tsx'])(
    'handles a persisted pageshow in %s by checking the session and revalidating',
    (file) => {
      const source = read(file);
      expect(source).toContain("window.addEventListener('pageshow'");
      expect(source).toContain('event.persisted');
      expect(source).toContain('sessionState()');
      expect(source).toContain('leaveSignedOutPage()');
      expect(source).toContain("window.removeEventListener('pageshow'");
    },
  );

  it('has nothing in the site that blocks it', () => {
    const blockers =
      /['"`](?:unload|beforeunload)['"`]|new WebSocket|indexedDB|new EventSource|setInterval/;
    const offenders = sourceFiles(SRC).filter((file) => blockers.test(readFileSync(file, 'utf8')));

    expect(offenders).toEqual([]);
  });
});
