/*
 * Module Name
 *
 *      search.test.ts
 *
 * Abstract
 *
 *      Tests: searchQueryOf; matchedText.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { sampleViewPage } from './fixtures';
import type { ApiFailure } from '@site/components/logbook/data/logbook-api';
import {
  SEARCH_MAX_LENGTH,
  hitsOf,
  matchedText,
  resultsLine,
  narrow,
  scopeOf,
  searchFailureText,
  viewMemberIds,
  searchQueryOf,
} from '@site/components/logbook/data/search';

function response(count: number, truncated = false, total = count) {
  const items = sampleViewPage('crew', 'Open').items.slice(0, count);
  return {
    results: items.map((item, resultIdx) => ({
      item,
      matchedIn:
        resultIdx === 0
          ? (['Note', 'Project'] as const).slice()
          : (['Task'] as const).slice(),
    })),
    total,
    truncated,
  };
}

function failure(status: number, kind: ApiFailure['kind']): ApiFailure {
  return { ok: false, kind, status, problem: null };
}

describe('searchQueryOf', () => {
  it('trims, and gives null for nothing to search for', () => {
    expect(searchQueryOf('  winch  ')).toBe('winch');
    expect(searchQueryOf('   ')).toBeNull();
    expect(searchQueryOf('')).toBeNull();
  });

  it('stops at the length the server allows', () => {
    expect(searchQueryOf('a'.repeat(SEARCH_MAX_LENGTH + 20))).toHaveLength(
      SEARCH_MAX_LENGTH,
    );
  });
});

describe('matchedText', () => {
  it('lists the places in a fixed order whatever order they arrive in', () => {
    expect(matchedText(['Note', 'Project'])).toBe('the project and its notes');
    expect(matchedText(['Note', 'Task', 'Project'])).toBe(
      'the project, its tasks and its notes',
    );
    expect(matchedText(['Task'])).toBe('its tasks');
    expect(matchedText([])).toBe('');
    expect(matchedText(['Project', 'Note'], 'Maintenance')).toBe(
      'the job and its notes',
    );
  });
});

describe('hitsOf and resultsLine', () => {
  it('keeps the server order and says where each project matched', () => {
    const hits = hitsOf(response(2));
    expect(hits.items).toHaveLength(2);
    expect(hits.matches.get(hits.items[0]?.project.id ?? '')).toBe(
      'the project and its notes',
    );
    expect(hits.matches.get(hits.items[1]?.project.id ?? '')).toBe('its tasks');
    expect(resultsLine(hits, 'winch')).toBe('2 of all projects match “winch”.');
  });

  it('says so when nothing matches', () => {
    expect(resultsLine(hitsOf(response(0)), 'zzz')).toBe(
      'No projects match “zzz”.',
    );
  });

  it('says the list was cut when the server truncated it', () => {
    const line = resultsLine(hitsOf(response(2, true, 900)), 'a');
    expect(line).toContain('Showing the first 2 of 900');
  });

  it('says the scope: the tile’s projects, or all projects with no tile', () => {
    const hits = hitsOf(response(2));
    expect(resultsLine(hits, 'x', scopeOf('active'))).toBe(
      '2 of the Active projects match “x”.',
    );
    expect(resultsLine(hits, 'x', scopeOf('overdue'))).toBe(
      '2 of the projects with overdue tasks match “x”.',
    );
    expect(resultsLine(narrow(hits, new Set()), 'x', scopeOf('blocked'))).toBe(
      'No Blocked projects match “x”.',
    );
  });

  it('says how the cut-off and the scope go together', () => {
    const cut = hitsOf(response(2, true, 900));
    const inTile = narrow(cut, new Set([cut.items[0]?.project.id ?? '']));
    expect(resultsLine(inTile, 'x', scopeOf('active'))).toContain(
      'Showing 1 of the Active projects that match “x”, from the first 2 of 900 matches in all projects',
    );
    expect(
      resultsLine(narrow(cut, new Set()), 'x', scopeOf('active')),
    ).toContain('No Active projects match “x” in the first 2 found');
  });

  it('reads the total when it arrives as a string', () => {
    expect(hitsOf({ ...response(1), total: '1' }).total).toBe(1);
  });
});

describe('searchFailureText', () => {
  it('has its own words for too many searches and for a role that may not search', () => {
    expect(searchFailureText(failure(429, 'failed'))).toContain(
      'Wait a minute',
    );
    expect(searchFailureText(failure(403, 'forbidden'))).toContain(
      'can’t search',
    );
  });

  it('leaves other failures to the usual message', () => {
    expect(searchFailureText(failure(500, 'failed'))).toBeNull();
  });
});

describe('narrow', () => {
  it('keeps only the projects in the set, with their matched text and the server order', () => {
    const hits = hitsOf(response(3));
    const second = hits.items[1]?.project.id ?? '';
    const third = hits.items[2]?.project.id ?? '';

    const narrowed = narrow(hits, new Set([third, second, 'unrelated']));

    expect(narrowed.items.map((item) => item.project.id)).toEqual([
      second,
      third,
    ]);
    expect([...narrowed.matches.keys()]).toEqual([second, third]);
    expect(narrowed.fetched).toBe(3);
  });
});

describe('scopeOf', () => {
  it('is the tile’s own view, and null with no tile', () => {
    expect(scopeOf(null)).toBeNull();
    expect(scopeOf('active')).toEqual({
      view: 'Active',
      name: 'Active projects',
    });
    expect(scopeOf('high')?.name).toBe('High priority projects');
    expect(scopeOf('overdue')?.view).toBe('Overdue');
  });
});

describe('viewMemberIds', () => {
  it('follows the cursors of the tile’s view until the end', async () => {
    const pages = new Map([
      [
        null,
        {
          items: [{ project: { id: 'a' } }, { project: { id: 'b' } }],
          nextCursor: 'c1',
        },
      ],
      ['c1', { items: [{ project: { id: 'c' } }], nextCursor: null }],
    ]);
    const asked: (string | null)[] = [];
    const api = {
      loadPane: (query: { view: string; cursor?: string | null }) => {
        asked.push(query.cursor ?? null);
        return Promise.resolve({
          ok: true as const,
          data: pages.get(query.cursor ?? null),
        });
      },
    };

    const result = await viewMemberIds(api as never, 'Active');

    expect(asked).toEqual([null, 'c1']);
    expect(result.ok && [...result.data]).toEqual(['a', 'b', 'c']);
  });

  it('passes a failed page on', async () => {
    const api = { loadPane: () => Promise.resolve(failure(500, 'failed')) };
    const result = await viewMemberIds(api, 'Active');
    expect(result.ok).toBe(false);
  });
});
