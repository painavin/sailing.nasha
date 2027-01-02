/*
 * Module Name
 *
 *      views.test.tsx
 *
 * Abstract
 *
 *      Tests: landing page; people and dates from the settings.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { ComponentProps } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import {
  MORE_PEOPLE,
  SAMPLE_NOW,
  SAMPLE_PEOPLE,
  sampleDashboard,
  sampleDetails,
  sampleSettings,
  sampleViewPage,
} from '../data/fixtures';
import LogbookHome, {
  ProjectsView,
  todayLine,
} from '@site/components/logbook/project/LogbookHome';
import {
  paneOf,
  type LogbookApi,
  type Overview,
  type ProjectView as View,
} from '@site/components/logbook/data/logbook-api';
import {
  DEFAULT_LIST_STATE,
  viewOf,
  type ListState,
} from '@site/components/logbook/data/model';
import { NotesLog } from '@site/components/logbook/notes/NotesLog';
import ProjectPage, {
  ProjectView,
  cameFromList,
} from '@site/components/logbook/project/ProjectPage';
import { BOAT_TIME_ZONE_FALLBACK as TZ } from '@site/components/logbook/data/time';

type Role = 'owner' | 'crew';

function overviewOf(
  role: Role,
  people: readonly { key: string; name: string }[] = SAMPLE_PEOPLE,
  extraCompleted = 0,
  view: View = 'Open',
  extraCancelled = 0,
): Overview {
  return {
    settings: sampleSettings(role, people),
    pane: paneOf(
      sampleViewPage(role, view, { extraCompleted, extraCancelled }),
    ),
    dashboard: sampleDashboard(role, { extraCompleted, extraCancelled }),
  };
}

function landing(
  role: Role,
  who: string | null = null,
  people: readonly { key: string; name: string }[] = SAMPLE_PEOPLE,
  more: Partial<ComponentProps<typeof ProjectsView>> = {},
  extraCompleted = 0,
  listState: Partial<ListState> = {},
  extraCancelled = 0,
): string {
  const state = { ...DEFAULT_LIST_STATE, who, ...listState };
  return renderToStaticMarkup(
    <ProjectsView
      overview={overviewOf(
        role,
        people,
        extraCompleted,
        viewOf(state),
        extraCancelled,
      )}
      state={state}
      now={SAMPLE_NOW}
      timeZone={TZ}
      onState={() => undefined}
      {...more}
    />,
  );
}

// `data` is whose answer the API gave: Crew settings over Owner-shaped data
// checks the page's own guard.
function detail(
  role: Role,
  projectId = 'watermaker',
  data: Role = role,
): string {
  const settings = sampleSettings(role);
  const found = sampleDetails(data).find(
    (item) => item.project.id === projectId,
  );
  if (found === undefined) {
    throw new Error(`no sample project ${projectId}`);
  }
  const notes = (
    <NotesLog
      api={{} as LogbookApi}
      settings={settings}
      timeZone={TZ}
      now={SAMPLE_NOW}
      projectId={found.project.id}
      projectTitle={found.project.title}
      latestNotes={found.latestNotes}
      notesTotal={Number(found.notesTotal)}
      allNotes={null}
      loadingOlder={false}
      onShowOlder={() => undefined}
      onHideOlder={() => undefined}
      onChanged={() => undefined}
      onAttachmentChanged={() => undefined}
      onReload={() => undefined}
    />
  );
  return renderToStaticMarkup(
    <ProjectView
      settings={settings}
      detail={found}
      timeZone={TZ}
      now={SAMPLE_NOW}
      notes={notes}
    />,
  );
}

const count = (html: string, pattern: RegExp) =>
  html.match(pattern)?.length ?? 0;

describe('landing page', () => {
  it('shows Editor and Owner the money panel, column and sort', () => {
    const html = landing('owner');
    expect(html).toContain('aria-label="Money"');
    // Money is its own panel in the side pane, directly above Recently updated.
    expect(html.indexOf('lb-panel lb-money')).toBeGreaterThan(
      html.indexOf('lb-pane'),
    );
    expect(html.indexOf('lb-panel lb-money')).toBeLessThan(
      html.indexOf('lb-recent-h'),
    );
    expect(html.slice(0, html.indexOf('lb-split'))).not.toContain('data-money');
    expect(html).toContain('Spent of budget');
    expect(html).toContain('<option value="budget">Budget</option>');
    expect(html).toContain('New project');
  });

  function moneyTile(
    budget: number,
    spentWithoutBudget: number,
    completed: {
      budget: number;
      spent: number;
      spentWithoutBudget: number;
    } = { budget: 0, spent: 0, spentWithoutBudget: 0 },
  ): string {
    const overview = overviewOf('owner');
    const state = { ...DEFAULT_LIST_STATE };
    const html = renderToStaticMarkup(
      <ProjectsView
        overview={{
          ...overview,
          dashboard: {
            ...overview.dashboard,
            money: [
              {
                currency: 'USD',
                budget,
                spent: budget > 0 ? 850 : 0,
                projectCount: budget > 0 ? 1 : 0,
                spentWithoutBudget,
                completedBudget: completed.budget,
                completedSpent: completed.spent,
                completedSpentWithoutBudget: completed.spentWithoutBudget,
              },
            ],
          },
        }}
        state={state}
        now={SAMPLE_NOW}
        timeZone={TZ}
        onState={() => undefined}
      />,
    );
    return html.slice(html.indexOf('lb-panel lb-money'));
  }

  it('shows the money tile with unbudgeted spending and the total', () => {
    const tile = moneyTile(2500, 4135);
    expect(tile).toContain('$850');
    expect(tile).toContain('of $2,500');
    expect(tile).toContain('$1,650');
    expect(tile).toContain('$4,135');
    expect(tile).toContain('spent without a budget');
    expect(tile).toContain('$4,985');
    expect(tile).toContain('spent total');
    expect(tile).not.toContain('-$');
    // the budgeted bar and the full bar that separates the total
    expect(count(tile, /class="lb-bar"/g)).toBe(2);
  });

  it('hides the total when only one of the two lines shows', () => {
    const budgeted = moneyTile(2500, 0);
    expect(budgeted).not.toContain('spent total');
    expect(count(budgeted, /class="lb-bar"/g)).toBe(1);
    const unbudgeted = moneyTile(0, 4135);
    expect(unbudgeted).toContain('spent without a budget');
    expect(unbudgeted).not.toContain('spent total');
    expect(count(unbudgeted, /class="lb-bar"/g)).toBe(1);
  });

  it('draws only the open section when nothing is completed', () => {
    const tile = moneyTile(2500, 4135);
    expect(tile).toContain('Open projects');
    expect(tile).not.toContain('Completed projects');
    expect(tile).not.toContain('lb-money-done');
    expect(tile).not.toContain('Spent in total');
  });

  it('draws a completed section and a grand total when both have spending', () => {
    const tile = moneyTile(2500, 0, {
      budget: 1000,
      spent: 1250,
      spentWithoutBudget: 75,
    });
    expect(tile).toContain('Open projects');
    expect(tile).toContain('Completed projects');
    expect(tile).toContain('% of open budgets spent');
    expect(tile).toContain('125% of completed budgets spent');
    // completed: its own spent total; grand total: 850 + 1250 + 75
    expect(tile).toContain('$1,325');
    expect(tile).toContain('$2,175');
    expect(tile).toContain('Spent in total');
    // a rule above the completed section, as above the total
    expect(tile).toContain('lb-money-done');
    expect(tile).toContain('$250 over budget');
    expect(tile).not.toContain('-$250');
    expect(tile.indexOf('Spent in total')).toBeGreaterThan(
      tile.indexOf('Completed projects'),
    );
  });

  it('hides the grand total when a drawn section has nothing spent yet', () => {
    // the completed section has a budget and no spending
    const tile = moneyTile(2500, 0, {
      budget: 1000,
      spent: 0,
      spentWithoutBudget: 0,
    });
    expect(tile).toContain('Open projects');
    expect(tile).toContain('Completed projects');
    expect(tile).not.toContain('Spent in total');
  });

  it('draws only the completed section when nothing is open', () => {
    const tile = moneyTile(0, 0, {
      budget: 0,
      spent: 0,
      spentWithoutBudget: 90,
    });
    expect(tile).not.toContain('Open projects');
    expect(tile).toContain('Completed projects');
    expect(tile).toContain('spent without a budget');
    expect(tile).not.toContain('Spent in total');
  });

  it('gives Crew no money anywhere and no edit controls', () => {
    const html = landing('crew');
    expect(html).not.toContain('data-money');
    expect(html).not.toMatch(/budget|\$\d/i);
    expect(html).not.toContain('New project');
  });

  it('draws the Tasks for switch from the settings’ assignees', () => {
    const html = landing('crew', 'u-81c2');
    expect(html).toContain('<legend>Tasks for</legend>');
    expect(count(html, /name="lb-who"/g)).toBe(3);
    expect(html).toContain('checked="" value="u-81c2"');
    expect(html).toContain(
      'Projects assigned to, or with tasks for, <strong>Sam Example</strong>',
    );
    expect(html).toContain('Show everyone');
    expect(html).toContain('Next task (Sam Example)');
  });

  it('draws the overdue panel as an alert tile', () => {
    expect(landing('crew')).toContain('class="lb-tile lb-alert"');
  });

  it('marks the sorted column for screen readers, and none while the server’s order stands', () => {
    expect(count(landing('owner'), /aria-sort=/g)).toBe(0);
    const html = landing('owner', null, SAMPLE_PEOPLE, {}, 0, { sort: 'next' });
    expect(count(html, /aria-sort="ascending"/g)).toBe(1);
    expect(html).toContain('Back to default order');
  });

  it('draws the search box, labelled, only when the page can search', () => {
    const unused = () =>
      Promise.reject(new Error('not called while rendering'));
    const search = { search: unused, loadPane: unused };
    const withBox = landing('crew', null, SAMPLE_PEOPLE, { searchApi: search });
    expect(withBox).toContain('role="search"');
    expect(withBox).toContain('for="lb-search-q"');
    expect(withBox).toContain('Search projects, tasks and notes');
    expect(landing('crew')).not.toContain('role="search"');
  });

  it('draws one list: no stacked sections, one table, one All projects heading', () => {
    const html = landing('crew', null, SAMPLE_PEOPLE, {}, 86);
    expect(count(html, /<table/g)).toBe(1);
    expect(count(html, />All projects</g)).toBeGreaterThanOrEqual(1);
    expect(html).not.toContain('lb-count');
    expect(html).not.toContain('lb-sections');
  });

  it('draws every tile as a pressable button with the whole-vessel count, and the pressed one', () => {
    const html = landing('owner', null, SAMPLE_PEOPLE, {}, 86);
    expect(count(html, /class="lb-tile[^"]*" aria-pressed="false"/g)).toBe(7);
    expect(html).toMatch(
      /<span class="lb-n">87<\/span><span class="lb-l">Completed/,
    );
    const pressed = landing('owner', null, SAMPLE_PEOPLE, {}, 86, {
      tile: 'complete',
    });
    expect(count(pressed, /class="lb-tile[^"]*" aria-pressed="true"/g)).toBe(1);
    expect(pressed).toMatch(
      /aria-pressed="true"><span class="lb-n">87<\/span>/,
    );
    expect(pressed).toContain('Clear panel filter');
    expect(pressed).toContain('Showing 87');
  });

  it('has no Show select: the tiles pick the list, and open projects are the default', () => {
    const html = landing('crew');
    expect(html).not.toMatch(/>Show(\s|<)/);
    expect(html).not.toContain('<option value="open"');
    expect(html).not.toContain('Clear panel filter');
    expect(html).toContain('Sort');
  });

  it('draws the Cancelled tile last, muted and pressable, with the whole-vessel count', () => {
    const html = landing('owner', null, SAMPLE_PEOPLE, {}, 0, {}, 3);
    const labels = [...html.matchAll(/<span class="lb-l">([^<]+)</g)].map(
      (match) => match[1],
    );
    expect(labels).toEqual([
      'Active',
      'Planned',
      'Blocked',
      'High priority',
      'Overdue tasks',
      'Completed',
      'Cancelled',
    ]);
    expect(html).toMatch(
      /class="lb-tile lb-muted" aria-pressed="false"><span class="lb-n">3<\/span><span class="lb-l">Cancelled/,
    );
    const pressed = landing(
      'owner',
      null,
      SAMPLE_PEOPLE,
      {},
      0,
      { tile: 'cancelled' },
      3,
    );
    expect(pressed).toMatch(/aria-pressed="true"><span class="lb-n">3<\/span>/);
    expect(pressed).toContain('Showing 3');
    expect(pressed).toContain('Cancelled');
    expect(pressed).toContain('Clear panel filter');
  });

  it('shows only what is loaded of the pane, with the server’s total below', () => {
    const html = landing(
      'crew',
      null,
      SAMPLE_PEOPLE,
      { onMore: () => undefined },
      86,
      {
        tile: 'complete',
      },
    );
    // The first page of ten: the galley faucet and nine old jobs.
    expect(count(html, /Old job \d+/g)).toBe(9);
    expect(html).toContain('Galley faucet leak');
    expect(html).toContain('87 projects');
    expect(html).toContain('10 of 87 shown');
  });

  it('offers Load more, and the page-end marker, only where there is more', () => {
    const html = landing(
      'crew',
      null,
      SAMPLE_PEOPLE,
      { onMore: () => undefined },
      86,
      {
        tile: 'complete',
      },
    );
    expect(count(html, /class="lb-more"/g)).toBe(1);
    expect(html).toContain('10 of 87 shown');
    expect(html).toMatch(
      />Load more<span class="sr-only"> projects in Completed<\/span>/,
    );
    expect(html).toContain('class="lb-sentinel" aria-hidden="true"');
    expect(
      landing('crew', null, SAMPLE_PEOPLE, { onMore: () => undefined }),
    ).not.toContain('Load more');
  });

  it('says a load is on its way, and why one failed, next to the button', () => {
    const view = { tile: 'complete' as const };
    const loading = landing(
      'crew',
      null,
      SAMPLE_PEOPLE,
      { onMore: () => undefined, more: { loading: true, failure: null } },
      86,
      view,
    );
    expect(loading).toMatch(/<button[^>]*disabled=""[^>]*>Loading…/);
    const failed = landing(
      'crew',
      null,
      SAMPLE_PEOPLE,
      {
        onMore: () => undefined,
        more: {
          loading: false,
          failure: {
            message: 'Could not load.',
            action: 'reload',
            fieldErrors: {},
          },
        },
      },
      86,
      view,
    );
    expect(failed).toContain('role="alert"');
    expect(failed).toContain('Could not load.');
  });

  it('says a different view is loading, and why it failed, in place of the rows', () => {
    const loading = landing(
      'crew',
      null,
      SAMPLE_PEOPLE,
      { fetch: { kind: 'loading' } },
      0,
      {
        tile: 'blocked',
      },
    );
    expect(loading).toContain('Loading projects…');
    expect(loading).not.toContain('data-project-link');
    expect(loading).not.toContain('Load more');
    const failed = landing(
      'crew',
      null,
      SAMPLE_PEOPLE,
      {
        fetch: {
          kind: 'failed',
          failure: {
            message: 'Could not load.',
            action: 'reload',
            fieldErrors: {},
          },
        },
      },
      0,
      { tile: 'blocked' },
    );
    expect(failed).toContain('Could not load.');
    expect(failed).toContain('The projects could not be loaded.');
  });

  it('announces the loaded count politely, outside the buttons', () => {
    const html = landing(
      'crew',
      null,
      SAMPLE_PEOPLE,
      { announcement: '10 more loaded in Completed. 20 of 87 shown.' },
      86,
    );
    expect(html).toContain(
      '<p class="sr-only" role="status">10 more loaded in Completed. 20 of 87 shown.</p>',
    );
  });

  it('announces what a tile or person narrowed the list to', () => {
    const html = landing('crew', 'u-81c2', SAMPLE_PEOPLE, {}, 0, {
      tile: 'high',
    });
    expect(html).toContain(
      '<p class="sr-only" role="status">Showing 2 projects · assigned to, or with tasks for, Sam Example · High priority</p>',
    );
  });

  it('says honestly that Tasks for narrows only what is loaded', () => {
    const html = landing(
      'crew',
      'u-81c2',
      SAMPLE_PEOPLE,
      { onMore: () => undefined },
      86,
      {
        tile: 'complete',
      },
    );
    expect(html).toContain('of the 10 loaded');
    expect(html).toContain('More may be on the next pages');
    expect(html).toContain('10 of 87 shown');
  });

  it('shows status as words as well as colour', () => {
    const html = landing('crew');
    expect(html).toContain('lb-st-blocked');
    expect(html).toMatch(/lb-st-blocked"><svg[^>]*>.*?<\/svg>Blocked</);
    expect(html).toContain('<b>Blocked:</b> Waiting for the Lynx Smart BMS');
  });

  it('builds with one h1, a loading message and no logbook data', () => {
    const html = renderToStaticMarkup(<LogbookHome api={{} as LogbookApi} />);
    expect(count(html, /<h1[\s>]/g)).toBe(1);
    expect(html).toContain('Loading the logbook…');
    expect(html).not.toContain('Watermaker');
  });
});

describe('people and dates from the settings', () => {
  it('draws the Tasks for switch for any number of people, wrapping on a phone past three', () => {
    const many = landing('crew', 'u-5be3', [...SAMPLE_PEOPLE, ...MORE_PEOPLE]);
    expect(count(many, /name="lb-who"/g)).toBe(6);
    expect(many).toContain('lb-seg lb-big lb-seg-many');
    expect(many).toContain('checked="" value="u-5be3"');
    expect(many).toContain('Next task (Casey Demo)');
    expect(landing('crew')).not.toContain('lb-seg-many');
  });

  it('writes today’s date in the time zone it is given', () => {
    const lateEvening = new Date('2026-12-09T03:00:00Z');
    expect(todayLine(lateEvening, 'America/New_York')).toBe(
      'Tuesday 8 Dec 2026',
    );
    expect(todayLine(lateEvening, 'Europe/London')).toBe(
      'Wednesday 9 Dec 2026',
    );
  });
});

describe('project page', () => {
  it('shows who the project is assigned to, and an Editor or Owner a checkbox for each task', () => {
    const owner = detail('owner');
    expect(owner).toContain('Assigned to');
    expect(owner).toContain('Sam Example');
    expect(count(owner, /role="checkbox"/g)).toBeGreaterThan(0);
    expect(owner).toMatch(/aria-label="Mark task done: [^"]+"/);
    expect(owner).toMatch(/aria-label="Mark task not done: [^"]+"/);
    expect(owner).toMatch(/aria-checked="true"/);
  });

  it('gives Crew the name, with no checkbox and no edit controls', () => {
    const crew = detail('crew');
    expect(crew).toContain('Sam Example');
    expect(crew).not.toContain('role="checkbox"');
    expect(crew).not.toContain('Mark task');
  });

  it('drops money for Crew even when the API sends it', () => {
    const html = detail('crew', 'watermaker', 'owner');
    expect(html).not.toContain('data-money');
    expect(html).not.toContain('Receipt');
    expect(html).not.toMatch(/\$\d/);
    expect(html).toContain('Watermaker install guide.pdf');
  });

  it('shows a budget of 0 as $0, not as no budget', () => {
    const html = renderToStaticMarkup(
      <ProjectsView
        overview={overviewOf('owner')}
        state={DEFAULT_LIST_STATE}
        now={SAMPLE_NOW}
        timeZone={TZ}
        onState={() => undefined}
      />,
    );
    // The rigging inspection has a budget of 1,200 and costs of 0; the solar
    // arch has no money set.
    expect(html).toContain('$0 <span class="lb-muted">of $1,200</span>');
    expect(html).toContain('No budget set');
  });

  it('names an assignee the directory lacks as “Unknown member”', () => {
    const settings = sampleSettings('crew');
    const found = sampleDetails('crew')[0];
    if (found !== undefined) {
      const gone = {
        ...found,
        tasks: found.tasks.map((task) => ({ ...task, assignedTo: 'u-gone' })),
      };
      const html = renderToStaticMarkup(
        <ProjectView
          settings={settings}
          detail={gone}
          timeZone={TZ}
          now={SAMPLE_NOW}
        />,
      );
      expect(html).toContain('Unknown member');
    }
  });

  it('holds edits while a reload is on its way', () => {
    const settings = sampleSettings('owner');
    const found = sampleDetails('owner')[0];
    if (found !== undefined) {
      const html = renderToStaticMarkup(
        <ProjectView
          settings={settings}
          detail={found}
          timeZone={TZ}
          now={SAMPLE_NOW}
          busy
        />,
      );
      expect(html).toMatch(
        /<button type="button" class="lb-btn lb-small" disabled="">/,
      );
    }
  });

  it('gives Crew the tasks and notes, but no money and no edit controls', () => {
    const html = detail('crew');
    expect(html).toContain('Tee feed water off the starboard sea chest');
    expect(html).toContain('Feed line run to the sea chest.');
    expect(html).not.toContain('data-money');
    expect(html).not.toContain('Receipt');
    expect(html).not.toMatch(
      />\s*(Edit|Delete|Add note|Add task|Edit project)\b/,
    );
  });

  it('gives Editor and Owner money and Edit and Delete on every note', () => {
    const html = detail('owner');
    expect(html).toContain('data-money="true"');
    expect(html).toContain('$6,800');
    expect(html).toContain(
      'Money<span class="sr-only"> (Editor and Owner only)</span>',
    );
    expect(count(html, /Edit<span class="sr-only"> note from/g)).toBe(5);
    expect(count(html, /Delete<span class="sr-only"> note from/g)).toBe(5);
    expect(html).toContain('Add note');
    expect(html).toContain('Edit project');
    expect(html).toContain('Delete project');
  });

  it('shows the latest notes, newest first, with the rest behind a button', () => {
    const html = detail('crew');
    expect(html).toContain('7 entries, newest first');
    expect(html).toContain('Show 2 older notes');
    expect(html.indexOf('Feed line run')).toBeLessThan(
      html.indexOf('Membrane housing dry-fitted'),
    );
    expect(html).toContain(
      'aria-label="Note by Alex Sample, 7 Dec 2026, 17:40"',
    );
    expect(html).toContain('Edited 3 Dec 2026, 05:00');
  });

  it('shows the Blocked-because box and the four dates with overdue flags', () => {
    const html = detail('crew', 'lifepo4');
    expect(html).toContain(
      '<b>Blocked because</b> Waiting for the Lynx Smart BMS; ships 15 Dec.',
    );
    for (const label of ['Created', 'Due', 'Started', 'Finished']) {
      expect(html).toContain(`<dt>${label}</dt>`);
    }
    expect(html).toContain('Overdue 3 days');
    expect(html).toContain('Set automatically');
  });

  it('renders attachments: photo tiles below the text and PDF rows', () => {
    const html = detail('crew').replaceAll('<!-- -->', '');
    expect(count(html, /class="lb-thumb"/g)).toBe(2);
    expect(html).toContain('Open photo 1 of 2: Starboard sea chest.jpg');
    expect(html).toContain('Watermaker install guide.pdf');
    expect(html).toContain('PDF · 6.8 MB');
    // Crew are never told a hidden attachment exists.
    expect(html).not.toContain('Receipt');
    expect(html).not.toContain('Money');
  });

  it('builds with one h1 and no project data', () => {
    const html = renderToStaticMarkup(<ProjectPage api={{} as LogbookApi} />);
    expect(count(html, /<h1[\s>]/g)).toBe(1);
    expect(html).toContain('Loading the project…');
  });

  it('goes back through history only when it came from the list', () => {
    const origin = 'https://www.svnasha.com';
    expect(cameFromList(`${origin}/logbook/?who=u-3f9a`, origin)).toBe(true);
    expect(cameFromList(`${origin}/logbook`, origin)).toBe(true);
    expect(cameFromList(`${origin}/logbook/project/?id=x`, origin)).toBe(false);
    expect(cameFromList('https://elsewhere.example/logbook/', origin)).toBe(
      false,
    );
    expect(cameFromList('', origin)).toBe(false);
  });
});
