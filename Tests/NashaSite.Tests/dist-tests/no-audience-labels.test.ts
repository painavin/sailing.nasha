/*
 * Module Name
 *
 *      no-audience-labels.test.ts
 *
 * Abstract
 *
 *      The built pages never tell a visitor which audience view they have
 *      (Navin, 2026-12-12); the badges were drawn in the browser. Run after
 *      `pnpm build`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { builtPages, servedPath } from './dist-pages';

const AUDIENCE_WORDING =
  /Crew: exact|exact positions|Public: |Crew · last|No public passages/;

describe('audience wording in built pages', () => {
  it.each(['/where-we-are/', '/stats/'])(
    '%s names no audience view',
    (path) => {
      const page = builtPages().find(
        (candidate) => servedPath(candidate.name) === path,
      );

      expect(page, `${path} is built`).toBeDefined();
      expect(page?.html ?? '').not.toMatch(AUDIENCE_WORDING);
    },
  );
});
