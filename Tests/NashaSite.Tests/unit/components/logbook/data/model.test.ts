/*
 * Module Name
 *
 *      model.test.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *
 * Abstract
 *
 *      Tests: project statuses; timing.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  SAMPLE_NOW,
  sampleDashboard,
  sampleAllNotes,
  sampleDetails,
  sampleSettings,
  sampleViewPage,
} from './fixtures';
import {
  paneOf,
  summarise,
  type Pane,
  type ProjectSummary,
} from '@site/components/logbook/data/logbook-api';
import {
  DEFAULT_LIST_STATE,
  forWho,
  listHref,
  loadedAnnouncement,
  makeContext,
  moneyTotals,
  visibleNote,
  nextTask,
  parseListReturn,
  parseListState,
  projectHref,
  projectTiming,
  parseView,
  recentlyUpdated,
  serializeListState,
  shownText,
  sortOptions,
  sortTasks,
  STATUS_LABELS,
  tileCounts,
  timingFor,
  toggleSort,
  viewLabel,
  viewOf,
  visibleInPane,
  type ListState,
} from '@site/components/logbook/data/model';
import { BOAT_TIME_ZONE_FALLBACK as TZ } from '@site/components/logbook/data/time';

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
const ids = (list: readonly ProjectSummary[]) =>
  list.map((summary) => summary.project.id);
const state = (changes: Partial<ListState> = {}): ListState => ({
  ...DEFAULT_LIST_STATE,
  ...changes,
});

describe('project statuses', () => {
  it('has Active and no Testing or InProgress, and labels every status the settings offer', () => {
    expect(sampleSettings('owner').projectStatuses).toEqual([
      'Planned',
      'Active',
      'Blocked',
      'Complete',
      'Cancelled',
    ]);
    expect(Object.values(STATUS_LABELS)).toEqual([
      'Planned',
      'Active',
      'Blocked',
      'Complete',
      'Cancelled',
    ]);
  });
});

describe('timing', () => {
  it('flags overdue, today and soon from the boat’s date', () => {
    expect(timingFor('2026-12-05T17:00:00Z', '2026-12-08', TZ)).toEqual({
      kind: 'overdue',
      text: 'Overdue 3 days',
    });
    expect(timingFor('2026-12-07T17:00:00Z', '2026-12-08', TZ)?.text).toBe(
      'Overdue 1 day',
    );
    expect(timingFor('2026-12-08T17:00:00Z', '2026-12-08', TZ)?.kind).toBe(
      'today',
    );
    expect(timingFor('2026-12-09T17:00:00Z', '2026-12-08', TZ)?.text).toBe(
      'Due tomorrow',
    );
    expect(timingFor('2026-12-15T17:00:00Z', '2026-12-08', TZ)?.text).toBe(
      'Due in 7 days',
    );
    expect(timingFor('2026-12-16T17:00:00Z', '2026-12-08', TZ)).toBeNull();
    expect(timingFor(null, '2026-12-08', TZ)).toBeNull();
  });

  it('never flags a finished project', () => {
    const faucet = ownerSummaries.find((s) => s.project.id === 'faucet');
    expect(faucet).toBeDefined();
    if (faucet !== undefined) {
      expect(
        projectTiming(
          { ...faucet.project, dueDate: '2026-11-01T17:00:00Z' },
          '2026-12-08',
          TZ,
        ),
      ).toBeNull();
    }
  });

  it('orders tasks in progress, blocked, to do, then done', () => {
    const watermaker = ownerSummaries[0];
    expect(
      sortTasks(watermaker?.tasks ?? []).map((task) => task.status),
    ).toEqual(['InProgress', 'ToDo', 'Done']);
  });
});

describe('count tiles', () => {
  it('count each panel and the overdue tasks from the dashboard', () => {
    const counts = Object.fromEntries(
      tileCounts(sampleDashboard('owner')).map((tile) => [tile.id, tile.count]),
    );
    expect(counts).toEqual({
      active: 2,
      planned: 1,
      blocked: 2,
      high: 4,
      overdue: 1,
      complete: 1,
      cancelled: 0,
    });
    const overdue = tileCounts(sampleDashboard('owner')).find(
      (tile) => tile.id === 'overdue',
    );
    expect(overdue?.sub).toBe('In 1 project');
  });

  it('come in a fixed order, Cancelled last and muted, never an alert', () => {
    const tiles = tileCounts(sampleDashboard('owner', { extraCancelled: 3 }));
    expect(tiles.map((tile) => tile.id)).toEqual([
      'active',
      'planned',
      'blocked',
      'high',
      'overdue',
      'complete',
      'cancelled',
    ]);
    const cancelled = tiles.at(-1);
    expect(cancelled).toMatchObject({
      label: 'Cancelled',
      count: 3,
      alert: false,
      muted: true,
    });
    expect(tiles.filter((tile) => tile.muted)).toHaveLength(1);
  });

  it('stay accurate when most projects are not loaded', () => {
    const dashboard = sampleDashboard('owner', { extraCompleted: 86 });
    const pane = paneOf(
      sampleViewPage('owner', 'Completed', { extraCompleted: 86 }),
    );
    expect(
      tileCounts(dashboard).find((tile) => tile.id === 'complete')?.count,
    ).toBe(87);
    expect(pane.items).toHaveLength(10);
    expect(pane.total).toBe(87);
  });

  it('agree with the total of the list each one picks', () => {
    const dashboard = sampleDashboard('owner', {
      extraCompleted: 86,
      extraCancelled: 3,
    });
    for (const tile of tileCounts(dashboard).filter(
      (item) => item.id !== 'overdue',
    )) {
      const view = viewOf({ tile: tile.id });
      expect(
        sampleViewPage('owner', view, { extraCompleted: 86, extraCancelled: 3 })
          .total,
      ).toBe(tile.count);
    }
    // Overdue tasks counts tasks; its list holds their projects, which the
    // tile's sub-line counts.
    const overdue = sampleViewPage('owner', 'Overdue');
    expect(
      tileCounts(dashboard).find((tile) => tile.id === 'overdue')?.sub,
    ).toBe(`In ${String(overdue.total)} project`);
  });
});

describe('the one list pane', () => {
  const pane = (view: Parameters<typeof sampleViewPage>[1], extra = 86): Pane =>
    paneOf(sampleViewPage('owner', view, { extraCompleted: extra }));

  it('asks the server for the tile’s set, else the open projects', () => {
    expect(viewOf(state())).toBe('Open');
    expect(viewLabel(state())).toBe('Open projects');
    expect(viewOf(state({ tile: 'high' }))).toBe('HighPriority');
    expect(viewOf(state({ tile: 'overdue' }))).toBe('Overdue');
    expect(viewOf(state({ tile: 'complete' }))).toBe('Completed');
    expect(viewOf(state({ tile: 'cancelled' }))).toBe('Cancelled');
    expect(viewLabel(state({ tile: 'blocked' }))).toBe('Blocked');
    expect(viewLabel(state({ tile: 'cancelled' }))).toBe('Cancelled');
  });

  it('opens with Blocked, Active and High priority work, then the first page of Planned', () => {
    const open = pane('Open');
    expect(open.total).toBe(5);
    expect(open.nextCursor).toBeNull();
    expect(ids(open.items)).toEqual([
      'lifepo4',
      'rigging',
      'bilge',
      'watermaker',
      'solar',
    ]);
  });

  it('shows the server’s total, not the number loaded', () => {
    const completed = pane('Completed');
    expect(shownText(completed)).toBe('10 of 87 shown');
    expect(completed.items).toHaveLength(10);
  });

  it('announces how many more loaded', () => {
    const before = pane('Completed');
    const after = {
      ...before,
      items: [...before.items, ...before.items.slice(0, 10)],
    };
    expect(loadedAnnouncement(before, after, 'Completed')).toBe(
      '10 more loaded in Completed. 20 of 87 shown.',
    );
  });

  it('keeps the server’s order until a sort is chosen', () => {
    const blocked = pane('Blocked');
    expect(ids(visibleInPane(blocked, state(), ctx()))).toEqual(
      ids(blocked.items),
    );
    expect(ids(visibleInPane(blocked, state({ sort: 'due' }), ctx()))).toEqual([
      'lifepo4',
      'rigging',
    ]);
    expect(
      ids(visibleInPane(blocked, state({ sort: 'title', dir: -1 }), ctx())),
    ).toEqual(['rigging', 'lifepo4']);
  });

  it('narrows the loaded projects to the person chosen', () => {
    const active = pane('Active');
    expect(ids(visibleInPane(active, state(), ctx('u-81c2')))).toEqual([
      'bilge',
      'watermaker',
    ]);
    expect(
      visibleInPane(pane('Completed'), state(), ctx('u-3f9a')),
    ).toHaveLength(0);
  });

  it('lists every open High project under High priority, whatever its status', () => {
    expect(ids(pane('HighPriority').items).sort()).toEqual(
      ['bilge', 'lifepo4', 'rigging', 'watermaker'].sort(),
    );
    expect(pane('Overdue').items.map((item) => item.project.id)).toEqual([
      'bilge',
    ]);
  });
});

describe('money', () => {
  it('totals open projects for Editor and Owner', () => {
    expect(moneyTotals(sampleDashboard('owner'))).toEqual([
      {
        budget: 6800 + 9500 + 450 + 1200,
        spent: 5420 + 7180 + 389,
        left: 17950 - 12989,
        percentSpent: 72,
        spentWithoutBudget: 0,
        currency: 'USD',
        completed: {
          budget: 0,
          spent: 0,
          left: 0,
          percentSpent: 0,
          spentWithoutBudget: 0,
        },
      },
    ]);
  });

  it('leaves what was spent without a budget out of left', () => {
    const dashboard = {
      ...sampleDashboard('owner'),
      money: [
        {
          currency: 'USD',
          budget: 2500,
          spent: 850,
          projectCount: 1,
          spentWithoutBudget: 4135,
        },
      ],
    };
    expect(moneyTotals(dashboard)).toEqual([
      {
        budget: 2500,
        spent: 850,
        left: 1650,
        percentSpent: 34,
        spentWithoutBudget: 4135,
        currency: 'USD',
        completed: {
          budget: 0,
          spent: 0,
          left: 0,
          percentSpent: 0,
          spentWithoutBudget: 0,
        },
      },
    ]);
  });

  it('totals completed projects apart from open ones', () => {
    const dashboard = {
      ...sampleDashboard('owner'),
      money: [
        {
          currency: 'EUR',
          budget: 0,
          spent: 0,
          projectCount: 0,
          spentWithoutBudget: 0,
          completedBudget: 1000,
          completedSpent: 1250,
          completedProjectCount: 1,
          completedSpentWithoutBudget: 75,
        },
      ],
    };
    const [total] = moneyTotals(dashboard);
    expect(total?.completed).toEqual({
      budget: 1000,
      spent: 1250,
      left: -250,
      percentSpent: 125,
      spentWithoutBudget: 75,
    });
    expect(total?.budget).toBe(0);
  });

  it('has nothing to total for Crew, because the API sends no money', () => {
    expect(moneyTotals(sampleDashboard('crew'))).toEqual([]);
  });

  it('offers the budget sort only to those who see money', () => {
    expect(sortOptions(true).map((option) => option.key)).toContain('budget');
    expect(sortOptions(false).map((option) => option.key)).not.toContain(
      'budget',
    );
  });

  it('ignores a budget sort in the URL for Crew', () => {
    expect(parseListState('?sort=budget', crew).sort).toBeNull();
    expect(parseListState('?sort=budget', owner)).toMatchObject({
      sort: 'budget',
      dir: -1,
    });
  });
});

describe('recently updated', () => {
  it('lists the dashboard’s newest updates, however few projects are loaded', () => {
    const pane = paneOf(
      sampleViewPage('owner', 'Completed', { extraCompleted: 86 }),
    );
    expect(
      recentlyUpdated(
        sampleDashboard('owner', { extraCompleted: 86 }),
        pane,
        null,
      )
        .slice(0, 2)
        .map((item) => item.project.id),
    ).toEqual(['bilge', 'watermaker']);
  });

  it('narrows to the loaded projects of the person chosen', () => {
    const pane = paneOf(sampleViewPage('owner', 'All'));
    const recent = recentlyUpdated(sampleDashboard('owner'), pane, 'u-3f9a');
    expect(recent.map((item) => item.project.id)).not.toContain('solar');
    expect(recent[0]?.project.id).toBe('bilge');
  });
});

describe('the assignee filter', () => {
  it('keeps a project assigned to the person or with a task for them', () => {
    const summaries = sampleDetails('owner').map(summarise);
    const ids = (who: string) =>
      forWho(summaries, who).map((summary) => summary.project.id);
    // Watermaker is assigned to Sam but has tasks for Alex and Sam; bilge has
    // tasks for Alex only.
    const sam = summaries.filter(
      (summary) => summary.project.assignedTo === 'u-81c2',
    );
    expect(sam.length).toBeGreaterThan(0);
    for (const summary of sam) {
      expect(ids('u-81c2')).toContain(summary.project.id);
    }
    const first = summaries[0];
    if (first === undefined) {
      throw new Error('no sample projects');
    }
    const bare = { ...first, tasks: [] };
    expect(
      forWho(
        [{ ...bare, project: { ...bare.project, assignedTo: 'u-90d1' } }],
        'u-90d1',
      ),
    ).toHaveLength(1);
    expect(
      forWho(
        [{ ...bare, project: { ...bare.project, assignedTo: null } }],
        'u-90d1',
      ),
    ).toHaveLength(0);
  });

  it('finds a person’s next task', () => {
    expect(nextTask(byId('watermaker'), ctx('u-81c2'))?.name).toBe(
      'Plumb product line to the port tank',
    );
  });
});

describe('list state in the URL', () => {
  it('round-trips every setting', () => {
    const custom = state({
      who: 'u-81c2',
      tile: 'blocked',
      sort: 'priority',
      dir: -1,
    });
    expect(serializeListState(custom)).toBe(
      '?who=u-81c2&tile=blocked&sort=priority&dir=-1',
    );
    expect(parseListState(serializeListState(custom), owner)).toEqual(custom);
  });

  it('round-trips a tile', () => {
    const custom = state({ tile: 'high' });
    expect(serializeListState(custom)).toBe('?tile=high');
    expect(parseListState('?tile=high', owner)).toEqual(custom);
  });

  it('keeps the plain address for the default list', () => {
    expect(serializeListState(DEFAULT_LIST_STATE)).toBe('');
    expect(parseListState('', owner)).toEqual(DEFAULT_LIST_STATE);
  });

  it('drops anything it doesn’t know', () => {
    expect(
      parseListState('?who=bob&show=Lost&tile=nope&sort=colour&dir=7', owner),
    ).toEqual(DEFAULT_LIST_STATE);
  });

  it('writes only the tile, never the retired show parameter', () => {
    expect(serializeListState(state({ tile: 'cancelled' }))).toBe(
      '?tile=cancelled',
    );
    expect(
      serializeListState(state({ tile: 'overdue', who: 'u-81c2' })),
    ).not.toContain('show');
  });

  it('reads the view before the settings arrive', () => {
    expect(parseView('?tile=complete')).toEqual({ tile: 'complete' });
    expect(parseView('?tile=cancelled')).toEqual({ tile: 'cancelled' });
    expect(parseView('?show=bogus&tile=bogus')).toEqual({ tile: null });
  });

  // Links and saved list-returns written before logbook section 6 carry
  // show=<status>.
  it.each([
    ['?show=Planned', 'planned'],
    ['?show=Blocked', 'blocked'],
    ['?show=Complete', 'complete'],
    ['?show=Cancelled', 'cancelled'],
    ['?show=Active', 'active'],
    ['?show=InProgress', 'active'],
    ['?show=Testing', 'active'],
    ['?show=open', null],
    ['?show=all', null],
    ['?show=Nonsense', null],
    ['?show=toString', null],
    ['?show=', null],
    ['?show=complete', null],
    ['?tile=high&show=Cancelled', 'high'],
    ['?tile=nonsense&show=Planned', 'planned'],
  ] as const)('maps the old link %s to the %s tile', (search, tile) => {
    expect(parseView(search)).toEqual({ tile });
    expect(parseListState(search, owner).tile).toBe(tile);
    expect(serializeListState(parseListState(search, owner))).toBe(
      tile === null ? '' : `?tile=${tile}`,
    );
  });

  it('flips direction on the same column and starts a new one at its default', () => {
    expect(toggleSort(state({ sort: 'next' }), 'next').dir).toBe(-1);
    expect(toggleSort(state(), 'updated')).toMatchObject({
      sort: 'updated',
      dir: -1,
    });
  });

  it('remembers where the list was and how many were loaded, and accepts only its own query strings', () => {
    const saved = parseListReturn(
      JSON.stringify({
        search: '?who=u-3f9a',
        scrollY: 420,
        projectId: 'bilge',
        loaded: 30,
      }),
    );
    expect(saved).toEqual({
      search: '?who=u-3f9a',
      scrollY: 420,
      projectId: 'bilge',
      loaded: 30,
    });
    expect(listHref(saved)).toBe('/logbook/?who=u-3f9a');
    expect(
      listHref(
        parseListReturn(
          JSON.stringify({
            search: '//evil.example',
            scrollY: 0,
            projectId: 'x',
          }),
        ),
      ),
    ).toBe('/logbook/');
    for (const loaded of [undefined, 'many', -3, 1.5]) {
      expect(
        parseListReturn(
          JSON.stringify({ search: '', scrollY: 0, projectId: 'x', loaded }),
        )?.loaded,
      ).toBe(0);
    }
    expect(parseListReturn('not json')).toBeNull();
    expect(listHref(null)).toBe('/logbook/');
    expect(projectHref('a b')).toBe('/logbook/project/?id=a%20b');
  });
});

describe('a note’s cost', () => {
  const owned = sampleDetails('owner')[0]?.latestNotes[0];

  it('is kept for those who see money and dropped for everyone else', () => {
    expect(owned?.cost).toBe(4800);
    if (owned !== undefined) {
      expect(visibleNote(owned, true).cost).toBe(4800);
      expect(visibleNote(owned, false).cost).toBeNull();
    }
  });

  it('is absent from Crew’s sample notes, and the project total adds up to the notes’ costs', () => {
    expect(
      sampleDetails('crew')[0]?.latestNotes.every(
        (note) => note.cost === null || note.cost === undefined,
      ),
    ).toBe(true);
    const costs = sampleAllNotes('owner').reduce(
      (sum, note) => sum + Number(note.cost ?? 0),
      0,
    );
    expect(costs).toBe(Number(sampleDetails('owner')[0]?.project.money?.spent));
  });
});
