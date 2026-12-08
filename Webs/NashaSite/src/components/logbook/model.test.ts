import { describe, expect, it } from 'vitest';
import { SAMPLE_NOW, sampleDashboard, sampleDetails, sampleList, sampleSettings } from './fixtures';
import { sectionsOf, summarise, type ProjectSummary, type Section } from './logbook-api';
import {
  DEFAULT_LIST_STATE,
  listHref,
  loadedAnnouncement,
  makeContext,
  moneyTotals,
  nextTask,
  parseListReturn,
  parseListState,
  projectHref,
  projectTiming,
  recentlyUpdated,
  sectionHeading,
  serializeListState,
  shownText,
  sortOptions,
  sortTasks,
  tileCounts,
  timingFor,
  toggleSort,
  totalProjects,
  visibleInSection,
  type ListState,
} from './model';
import { BOAT_TIME_ZONE_FALLBACK as TZ } from './time';

const owner = sampleSettings('owner');
const crew = sampleSettings('crew');
const ownerSummaries: ProjectSummary[] = sampleDetails('owner').map(summarise);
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

describe('count tiles', () => {
  it('count each panel and the overdue tasks from the dashboard', () => {
    const counts = Object.fromEntries(
      tileCounts(sampleDashboard('owner')).map((tile) => [tile.id, tile.count]),
    );
    expect(counts).toEqual({ active: 2, planned: 1, blocked: 2, high: 4, complete: 1, overdue: 1 });
    const overdue = tileCounts(sampleDashboard('owner')).find((tile) => tile.id === 'overdue');
    expect(overdue?.sub).toBe('In 1 project');
    expect(overdue?.section).toBeNull();
  });

  it('stay accurate when most projects are not loaded', () => {
    const dashboard = sampleDashboard('owner', { extraCompleted: 86 });
    const sections = sectionsOf(sampleList('owner', { extraCompleted: 86 }));
    expect(tileCounts(dashboard).find((tile) => tile.id === 'complete')?.count).toBe(87);
    expect(sections.find((section) => section.id === 'Completed')?.items).toHaveLength(10);
    expect(totalProjects(sections)).toBe(92);
  });
});

describe('the sections (decision #44)', () => {
  const sections = sectionsOf(sampleList('owner', { extraCompleted: 86 }));
  const section = (id: Section['id']): Section => {
    const found = sections.find((item) => item.id === id);
    if (found === undefined) {
      throw new Error(`no section ${id}`);
    }
    return found;
  };

  it('puts every project in exactly one section and the totals add up', () => {
    expect(sections.map((item) => item.id)).toEqual([
      'Blocked',
      'Active',
      'HighPriority',
      'Planned',
      'Completed',
    ]);
    expect(sections.map((item) => item.total)).toEqual([2, 2, 0, 1, 87]);
    expect(totalProjects(sections)).toBe(92);
  });

  it('heads a section with the server’s total, not the number loaded', () => {
    expect(sectionHeading(section('Completed'))).toBe('Completed (87)');
    expect(shownText(section('Completed'))).toBe('10 of 87 shown');
    expect(sectionHeading(section('HighPriority'))).toBe('High priority (0)');
  });

  it('announces how many more loaded', () => {
    const before = section('Completed');
    const after = { ...before, items: [...before.items, ...before.items.slice(0, 10)] };
    expect(loadedAnnouncement(before, after)).toBe('10 more loaded in Completed. 20 of 87 shown.');
  });

  it('keeps the server’s order until a sort is chosen', () => {
    const blocked = section('Blocked');
    expect(ids(visibleInSection(blocked, state(), ctx()))).toEqual(ids(blocked.items));
    const sorted = ids(visibleInSection(blocked, state({ sort: 'due' }), ctx()));
    expect(sorted).toEqual(['lifepo4', 'rigging']);
    expect(ids(visibleInSection(blocked, state({ sort: 'title', dir: -1 }), ctx()))).toEqual([
      'rigging',
      'lifepo4',
    ]);
  });

  it('narrows the loaded projects of a section to the person chosen', () => {
    const active = section('Active');
    expect(ids(visibleInSection(active, state(), ctx('u-81c2')))).toEqual(['watermaker', 'bilge']);
    expect(ids(visibleInSection(active, state(), ctx('u-3f9a')))).toEqual(['watermaker', 'bilge']);
    expect(visibleInSection(section('Completed'), state(), ctx('u-3f9a'))).toHaveLength(0);
  });
});

describe('money (decision #36)', () => {
  it('totals open projects for Editor and Owner', () => {
    expect(moneyTotals(sampleDashboard('owner'))).toEqual([
      {
        budget: 6800 + 9500 + 450 + 1200,
        spent: 5420 + 7180 + 389,
        left: 17950 - 12989,
        percentSpent: 72,
        currency: 'USD',
      },
    ]);
  });

  it('has nothing to total for Crew, because the API sends no money', () => {
    expect(moneyTotals(sampleDashboard('crew'))).toEqual([]);
  });

  it('offers the budget sort only to those who see money', () => {
    expect(sortOptions(true).map((option) => option.key)).toContain('budget');
    expect(sortOptions(false).map((option) => option.key)).not.toContain('budget');
  });

  it('ignores a budget sort in the URL for Crew', () => {
    expect(parseListState('?sort=budget', crew).sort).toBeNull();
    expect(parseListState('?sort=budget', owner)).toMatchObject({ sort: 'budget', dir: -1 });
  });
});

describe('recently updated', () => {
  it('lists the dashboard’s newest updates, however few projects are loaded', () => {
    const sections = sectionsOf(sampleList('owner', { extraCompleted: 86 }));
    expect(
      recentlyUpdated(sampleDashboard('owner', { extraCompleted: 86 }), sections, null)
        .slice(0, 2)
        .map((item) => item.project.id),
    ).toEqual(['bilge', 'watermaker']);
  });

  it('narrows to the loaded projects of the person chosen', () => {
    const sections = sectionsOf(sampleList('owner'));
    const recent = recentlyUpdated(sampleDashboard('owner'), sections, 'u-3f9a');
    expect(recent.map((item) => item.project.id)).not.toContain('solar');
    expect(recent[0]?.project.id).toBe('bilge');
  });
});

describe('the assignee filter', () => {
  it('finds a person’s next task', () => {
    expect(nextTask(byId('watermaker'), ctx('u-81c2'))?.name).toBe(
      'Plumb product line to the port tank',
    );
  });
});

describe('list state in the URL', () => {
  it('round-trips every setting', () => {
    const custom = state({ who: 'u-81c2', sort: 'priority', dir: -1 });
    expect(serializeListState(custom)).toBe('?who=u-81c2&sort=priority&dir=-1');
    expect(parseListState(serializeListState(custom), owner)).toEqual(custom);
  });

  it('keeps the plain address for the default list', () => {
    expect(serializeListState(DEFAULT_LIST_STATE)).toBe('');
    expect(parseListState('', owner)).toEqual(DEFAULT_LIST_STATE);
  });

  it('drops anything it doesn’t know, including the old show and tile', () => {
    expect(parseListState('?who=bob&show=Lost&tile=overdue&sort=colour&dir=7', owner)).toEqual(
      DEFAULT_LIST_STATE,
    );
  });

  it('flips direction on the same column and starts a new one at its default', () => {
    expect(toggleSort(state({ sort: 'next' }), 'next').dir).toBe(-1);
    expect(toggleSort(state(), 'updated')).toMatchObject({ sort: 'updated', dir: -1 });
  });

  it('remembers where the list was and how much of each section, and accepts only its own query strings', () => {
    const saved = parseListReturn(
      JSON.stringify({
        search: '?who=u-3f9a',
        scrollY: 420,
        projectId: 'bilge',
        loaded: { Completed: 30, Planned: 'many', Nonsense: 5, Active: 0 },
      }),
    );
    expect(saved).toEqual({
      search: '?who=u-3f9a',
      scrollY: 420,
      projectId: 'bilge',
      loaded: { Completed: 30 },
    });
    expect(listHref(saved)).toBe('/logbook/?who=u-3f9a');
    expect(
      listHref(
        parseListReturn(JSON.stringify({ search: '//evil.example', scrollY: 0, projectId: 'x' })),
      ),
    ).toBe('/logbook/');
    expect(
      parseListReturn(JSON.stringify({ search: '', scrollY: 0, projectId: 'x' }))?.loaded,
    ).toEqual({});
    expect(parseListReturn('not json')).toBeNull();
    expect(listHref(null)).toBe('/logbook/');
    expect(projectHref('a b')).toBe('/logbook/project/?id=a%20b');
  });
});
