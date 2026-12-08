import { describe, expect, it } from 'vitest';
import { SAMPLE_NOW, sampleDetails, sampleSettings } from './fixtures';
import { summarise, type ProjectSummary } from './logbook-api';
import {
  DEFAULT_LIST_STATE,
  listHref,
  makeContext,
  moneyTotals,
  nextTask,
  parseListReturn,
  parseListState,
  projectHref,
  projectTiming,
  recentlyUpdated,
  serializeListState,
  sortOptions,
  sortTasks,
  tileCounts,
  timingFor,
  toggleSort,
  visibleProjects,
  type ListState,
} from './model';
import { BOAT_TIME_ZONE_FALLBACK as TZ } from './time';

const owner = sampleSettings('owner');
const crew = sampleSettings('crew');
const ownerSummaries: ProjectSummary[] = sampleDetails('owner').map(summarise);
const crewSummaries: ProjectSummary[] = sampleDetails('crew').map(summarise);
const ctx = (who: string | null = null) => makeContext(SAMPLE_NOW, TZ, who);
const byId = (id: string): ProjectSummary => {
  const found = ownerSummaries.find((summary) => summary.project.id === id);
  if (found === undefined) {
    throw new Error(`no sample project ${id}`);
  }
  return found;
};
const ids = (list: readonly ProjectSummary[]) => list.map((summary) => summary.project.id);
const state = (changes: Partial<ListState> = {}): ListState => ({
  ...DEFAULT_LIST_STATE,
  ...changes,
});

describe('timing', () => {
  it('flags overdue, today and soon from the boat’s date', () => {
    expect(timingFor('2026-12-05T17:00:00Z', '2026-12-08', TZ)).toEqual({
      kind: 'overdue',
      text: 'Overdue 3 days',
    });
    expect(timingFor('2026-12-07T17:00:00Z', '2026-12-08', TZ)?.text).toBe('Overdue 1 day');
    expect(timingFor('2026-12-08T17:00:00Z', '2026-12-08', TZ)?.kind).toBe('today');
    expect(timingFor('2026-12-09T17:00:00Z', '2026-12-08', TZ)?.text).toBe('Due tomorrow');
    expect(timingFor('2026-12-15T17:00:00Z', '2026-12-08', TZ)?.text).toBe('Due in 7 days');
    expect(timingFor('2026-12-16T17:00:00Z', '2026-12-08', TZ)).toBeNull();
    expect(timingFor(null, '2026-12-08', TZ)).toBeNull();
  });

  it('never flags a finished project', () => {
    const faucet = ownerSummaries.find((s) => s.project.id === 'faucet');
    expect(faucet).toBeDefined();
    if (faucet !== undefined) {
      expect(
        projectTiming({ ...faucet.project, dueDate: '2026-11-01T17:00:00Z' }, '2026-12-08', TZ),
      ).toBeNull();
    }
  });

  it('orders tasks in progress, blocked, to do, then done', () => {
    const watermaker = ownerSummaries[0];
    expect(sortTasks(watermaker?.tasks ?? []).map((task) => task.status)).toEqual([
      'InProgress',
      'ToDo',
      'Done',
    ]);
  });
});

describe('count panels', () => {
  it('counts each panel and the overdue tasks', () => {
    const counts = Object.fromEntries(
      tileCounts(ownerSummaries, ctx()).map((tile) => [tile.id, tile.count]),
    );
    expect(counts).toEqual({ active: 2, planned: 1, blocked: 2, high: 4, complete: 1, overdue: 1 });
    const overdue = tileCounts(ownerSummaries, ctx()).find((tile) => tile.id === 'overdue');
    expect(overdue?.sub).toBe('In 1 project');
  });

  it('narrows to the person chosen in Tasks for', () => {
    const counts = Object.fromEntries(
      tileCounts(ownerSummaries, ctx('u-81c2')).map((tile) => [tile.id, tile.count]),
    );
    // Sam Example has tasks on the watermaker, the bilge pump (overdue), solar and the faucet.
    expect(counts).toEqual({ active: 2, planned: 1, blocked: 0, high: 2, complete: 1, overdue: 1 });
  });
});

describe('money (decision #36)', () => {
  it('totals open projects for Editor and Owner', () => {
    expect(moneyTotals(ownerSummaries)).toEqual({
      budget: 6800 + 9500 + 450 + 1200,
      spent: 5420 + 7180 + 389,
      left: 17950 - 12989,
      percentSpent: 72,
      currency: 'USD',
    });
  });

  it('has nothing to total for Crew, because the API sends no money', () => {
    expect(moneyTotals(crewSummaries)).toBeNull();
  });

  it('offers the budget sort only to those who see money', () => {
    expect(sortOptions(true).map((option) => option.key)).toContain('budget');
    expect(sortOptions(false).map((option) => option.key)).not.toContain('budget');
  });

  it('ignores a budget sort in the URL for Crew', () => {
    expect(parseListState('?sort=budget', crew).sort).toBe('next');
    expect(parseListState('?sort=budget', owner)).toMatchObject({ sort: 'budget', dir: -1 });
  });
});

describe('the list', () => {
  it('shows open projects by default, soonest next task first', () => {
    expect(ids(visibleProjects(ownerSummaries, state(), ctx()))).toEqual([
      'bilge',
      'watermaker',
      'solar',
      'lifepo4',
      'rigging',
    ]);
  });

  it('keeps projects with a task for the person chosen', () => {
    expect(
      ids(visibleProjects(ownerSummaries, state({ show: 'all' }), ctx('u-3f9a'))),
    ).not.toContain('solar');
    expect(nextTask(byId('watermaker'), ctx('u-81c2'))?.name).toBe(
      'Plumb product line to the port tank',
    );
  });

  it('filters by a panel, a status, or everything', () => {
    expect(
      ids(visibleProjects(ownerSummaries, state({ tile: 'blocked', show: 'all' }), ctx())),
    ).toEqual(['lifepo4', 'rigging']);
    expect(ids(visibleProjects(ownerSummaries, state({ show: 'Complete' }), ctx()))).toEqual([
      'faucet',
    ]);
    expect(visibleProjects(ownerSummaries, state({ show: 'all' }), ctx())).toHaveLength(6);
  });

  it('sorts by due date with overdue first, and by title both ways', () => {
    const byDue = ids(visibleProjects(ownerSummaries, state({ sort: 'due' }), ctx()));
    expect(byDue.slice(0, 2)).toEqual(['lifepo4', 'bilge']);
    const byTitle = ids(
      visibleProjects(ownerSummaries, state({ sort: 'title', show: 'all' }), ctx()),
    );
    const reversed = ids(
      visibleProjects(ownerSummaries, state({ sort: 'title', dir: -1, show: 'all' }), ctx()),
    );
    expect(byTitle[0]).toBe('faucet');
    expect(reversed).toEqual([...byTitle].reverse());
  });

  it('lists the most recently touched projects', () => {
    expect(ids(recentlyUpdated(ownerSummaries, null)).slice(0, 2)).toEqual(['bilge', 'watermaker']);
  });
});

describe('list state in the URL', () => {
  it('round-trips every setting', () => {
    const custom = state({ who: 'u-81c2', show: 'Blocked', sort: 'priority', dir: -1 });
    expect(serializeListState(custom)).toBe('?who=u-81c2&show=Blocked&sort=priority&dir=-1');
    expect(parseListState(serializeListState(custom), owner)).toEqual(custom);
  });

  it('keeps the plain address for the default list', () => {
    expect(serializeListState(DEFAULT_LIST_STATE)).toBe('');
    expect(parseListState('', owner)).toEqual(DEFAULT_LIST_STATE);
  });

  it('drops anything it doesn’t know', () => {
    expect(parseListState('?who=bob&show=Lost&tile=nope&sort=colour&dir=7', owner)).toEqual(
      DEFAULT_LIST_STATE,
    );
  });

  it('shows everything under a panel filter', () => {
    expect(parseListState('?tile=overdue&show=open', owner)).toMatchObject({
      tile: 'overdue',
      show: 'all',
    });
    expect(serializeListState(state({ tile: 'overdue', show: 'all' }))).toBe('?tile=overdue');
  });

  it('flips direction on the same column and starts a new one at its default', () => {
    expect(toggleSort(state(), 'next').dir).toBe(-1);
    expect(toggleSort(state(), 'updated')).toMatchObject({ sort: 'updated', dir: -1 });
  });

  it('remembers where the list was, and accepts only its own query strings', () => {
    const saved = parseListReturn(
      JSON.stringify({ search: '?who=u-3f9a', scrollY: 420, projectId: 'bilge' }),
    );
    expect(saved).toEqual({ search: '?who=u-3f9a', scrollY: 420, projectId: 'bilge' });
    expect(listHref(saved)).toBe('/logbook/?who=u-3f9a');
    expect(
      listHref(
        parseListReturn(JSON.stringify({ search: '//evil.example', scrollY: 0, projectId: 'x' })),
      ),
    ).toBe('/logbook/');
    expect(parseListReturn('not json')).toBeNull();
    expect(listHref(null)).toBe('/logbook/');
    expect(projectHref('a b')).toBe('/logbook/project/?id=a%20b');
  });
});
