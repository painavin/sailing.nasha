import { describe, expect, it } from 'vitest';
import type { Client } from 'openapi-fetch';
import type { paths } from '../api/schema';
import { fetchLifetimeStats, LIFETIME_FAILED, PENDING_NOTE } from './lifetime-stats';
import { showFailure, showStats, type StatsRoot, type TextTarget } from './lifetime-stats-view';

const body = {
  milesSailed: 321.5,
  passages: 7,
  nightsOnPassage: 0,
  daysSailed: 0,
  nightsAtAnchor: 0,
  nightsOnMooring: 0,
  nightsInMarina: 0,
  countriesVisited: 0,
  since: '2025-01-01T00:00:00Z',
  sources: {
    milesSailed: 'stored-legs-2',
    passages: 'stored-legs-2',
    nightsOnPassage: 'stored-legs-3',
    daysSailed: 'stored-legs-4',
    nightsAtAnchor: 'pending',
    nightsOnMooring: 'pending',
    nightsInMarina: 'pending',
    countriesVisited: 'pending',
  },
};

// A client whose GET answers with the given status and JSON; only the one call is used.
function clientAnswering(status: number, payload: unknown): Client<paths> {
  const response = new Response(JSON.stringify(payload), {
    status,
    headers: { 'Content-Type': status === 200 ? 'application/json' : 'application/problem+json' },
  });
  return {
    GET: () =>
      Promise.resolve(status === 200 ? { data: payload, response } : { error: payload, response }),
  } as unknown as Client<paths>;
}

describe('fetchLifetimeStats', () => {
  it('maps the public response to the counters and lists the pending ones', async () => {
    const result = await fetchLifetimeStats(clientAnswering(200, body));

    expect(result).toEqual({
      ok: true,
      data: {
        milesSailedNm: 321.5,
        passages: 7,
        daysSailed: 0,
        nightsOnPassage: 0,
        nightsAtAnchor: 0,
        nightsOnMooring: 0,
        nightsInMarina: 0,
        countriesVisited: 0,
        pending: ['countriesVisited', 'nightsAtAnchor', 'nightsInMarina', 'nightsOnMooring'],
      },
    });
  });

  it('keeps the stored night and country counts and lists none as pending', async () => {
    const stored = {
      ...body,
      nightsAtAnchor: 41,
      nightsOnMooring: 3,
      nightsInMarina: 12,
      countriesVisited: 3,
      sources: {
        ...body.sources,
        nightsAtAnchor: 'stored-stays-2',
        nightsOnMooring: 'stored-stays-2',
        nightsInMarina: 'stored-stays-2',
        countriesVisited: 'stored-countries-1',
      },
    };

    const result = await fetchLifetimeStats(clientAnswering(200, stored));

    expect(result.ok && result.data).toMatchObject({
      nightsAtAnchor: 41,
      nightsOnMooring: 3,
      nightsInMarina: 12,
      countriesVisited: 3,
      pending: [],
    });
  });

  it('reads numbers the generated types allow as text', async () => {
    const result = await fetchLifetimeStats(clientAnswering(200, { ...body, milesSailed: '12.5' }));

    expect(result.ok && result.data.milesSailedNm).toBe(12.5);
  });

  it('reports a failed call instead of inventing numbers', async () => {
    const result = await fetchLifetimeStats(clientAnswering(500, { title: 'Server error' }));

    expect(result.ok).toBe(false);
  });
});

function target(): TextTarget {
  return { textContent: '—' };
}

function fakeRoot() {
  const counters = Array.from({ length: 8 }, () => ({
    value: target(),
    unitShort: target(),
    unitSpoken: target(),
  }));
  const state = { busy: true };
  const root: StatsRoot = {
    counters,
    status: { textContent: '' },
    note: { textContent: '' },
    setBusy: (busy) => {
      state.busy = busy;
    },
  };
  return { root, counters, state };
}

describe('the stats bar', () => {
  it('fills the numbers, notes what is pending, and stops being busy', async () => {
    const { root, counters, state } = fakeRoot();
    const result = await fetchLifetimeStats(clientAnswering(200, body));

    if (!result.ok) {
      throw new Error('expected the stats');
    }
    showStats(root, result.data);

    expect(counters.map((counter) => counter.value.textContent)).toEqual([
      '322',
      '7',
      '0',
      '0',
      '0',
      '0',
      '0',
      '0',
    ]);
    expect(counters[0]?.unitSpoken.textContent).toBe('nautical miles');
    expect(root.note.textContent).toBe(PENDING_NOTE);
    expect(root.status.textContent).toBe('');
    expect(state.busy).toBe(false);
  });

  it('says nothing about pending when every counter is measured', () => {
    const { root } = fakeRoot();

    showStats(root, {
      milesSailedNm: 1,
      passages: 2,
      daysSailed: 2,
      nightsOnPassage: 1,
      nightsAtAnchor: 1,
      nightsOnMooring: 3,
      nightsInMarina: 4,
      countriesVisited: 5,
      pending: [],
    });

    expect(root.note.textContent).toBe('');
  });

  it('on failure says so in plain words, keeps the dashes and stops being busy', () => {
    const { root, counters, state } = fakeRoot();

    showFailure(root);

    expect(root.status.textContent).toBe(LIFETIME_FAILED);
    expect(LIFETIME_FAILED).toBe('The numbers could not be loaded.');
    expect(counters.map((counter) => counter.value.textContent)).toEqual([
      '—',
      '—',
      '—',
      '—',
      '—',
      '—',
      '—',
      '—',
    ]);
    expect(state.busy).toBe(false);
  });
});
