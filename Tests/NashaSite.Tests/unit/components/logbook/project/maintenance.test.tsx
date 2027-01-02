/*
 * Module Name
 *
 *      maintenance.test.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 5
 *      docs/architecture/logbook/maintenance.md section 7
 *
 * Abstract
 *
 *      Tests: the Maintenance view of the logbook: wording by kind, the kind
 *      sent on every call, the job form, the chips and the job page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import createClient from 'openapi-fetch';
import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { paths } from '@site/api/schema';
import { SAMPLE_NOW, sampleSettings } from '../data/fixtures';
import {
  jobById,
  jobDashboard,
  jobPane,
  jobSettings,
  METER_ROWS,
} from '../data/job-fixtures';
import type { MeterState } from '@site/components/logbook/project/use-meters';
import {
  completingRenewal,
  emptyProjectForm,
  renewalDateFor,
  projectFormFrom,
  projectRequestFrom,
  validateProject,
} from '@site/components/logbook/data/forms';
import {
  backHrefFor,
  dueByMeterText,
  jobOf,
  readingText,
  repeatText,
  scopeFromSearch,
  seriesHref,
  statusLabel,
  wordsFor,
} from '@site/components/logbook/data/kind';
import {
  createLogbookApi,
  type LogbookApi,
  type Overview,
  type Project,
} from '@site/components/logbook/data/logbook-api';
import {
  DEFAULT_LIST_STATE,
  renewalDueText,
  serializeListState,
  sortOptions,
  tileCounts,
  viewLabel,
} from '@site/components/logbook/data/model';
import {
  resultsLine,
  scopeOf,
  viewMemberIds,
} from '@site/components/logbook/data/search';
import { BOAT_TIME_ZONE_FALLBACK as TZ } from '@site/components/logbook/data/time';
import { ProjectsView } from '@site/components/logbook/project/LogbookHome';
import { ProjectFormDialog } from '@site/components/logbook/project/ProjectForm';
import { ProjectView } from '@site/components/logbook/project/ProjectPage';
import { StatusChip } from '@site/components/logbook/project/Parts';

function fakeApi() {
  const searches: string[] = [];
  const fetch = (request: Request): Promise<Response> => {
    searches.push(new URL(request.url).search);
    return Promise.resolve(
      new Response(
        JSON.stringify({ sections: [], pane: jobPane('owner', 'Open') }),
        { status: 200, headers: { 'Content-Type': 'application/json' } },
      ),
    );
  };
  const client = createClient<paths>({ baseUrl: 'http://nasha.test', fetch });
  return { api: createLogbookApi(client, 'nasha'), searches };
}

function jobsOverview(role: 'owner' | 'crew' = 'owner'): Overview {
  return {
    settings: jobSettings(role),
    pane: jobPane(role, 'Open'),
    dashboard: jobDashboard(role),
  };
}

function jobsView(overview: Overview = jobsOverview(), empty = false): string {
  return renderToStaticMarkup(
    <ProjectsView
      kind="Maintenance"
      overview={
        empty
          ? { ...overview, pane: jobPane('owner', 'HighPriority') }
          : overview
      }
      state={DEFAULT_LIST_STATE}
      now={SAMPLE_NOW}
      timeZone={TZ}
      onState={() => undefined}
      onCreate={() => undefined}
      searchApi={{} as Pick<LogbookApi, 'search' | 'loadPane'>}
    />,
  );
}

describe('the words by kind', () => {
  it('calls Cancelled Skipped and All projects All jobs only for jobs', () => {
    expect(statusLabel('Cancelled', 'Maintenance')).toBe('Skipped');
    expect(statusLabel('Cancelled', 'Project')).toBe('Cancelled');
    expect(statusLabel('Complete', 'Maintenance')).toBe('Complete');
    expect(wordsFor('Maintenance').all).toBe('All jobs');
    expect(wordsFor('Maintenance').add).toBe('Add a job');
    expect(wordsFor('Project').all).toBe('All projects');
    expect(wordsFor('Project').add).toBe('New project');
  });

  it('words the tiles: Skipped, and Overdue counting the overdue jobs', () => {
    const tiles = tileCounts(jobDashboard('owner'), 'Maintenance');
    const overdue = tiles.find((tile) => tile.id === 'overdue');
    expect(overdue).toMatchObject({ label: 'Overdue', count: 1, sub: '' });
    expect(tiles.find((tile) => tile.id === 'cancelled')?.label).toBe(
      'Skipped',
    );
    expect(viewLabel({ tile: 'cancelled' }, 'Maintenance')).toBe('Skipped');
    expect(viewLabel({ tile: null }, 'Maintenance')).toBe('Open jobs');
    const projects = tileCounts(jobDashboard('owner'));
    expect(projects.find((tile) => tile.id === 'overdue')?.label).toBe(
      'Overdue tasks',
    );
  });

  it('words a search by kind', () => {
    const scope = scopeOf('cancelled', 'Maintenance');
    expect(scope?.name).toBe('Skipped jobs');
    expect(scopeOf('overdue', 'Maintenance')?.name).toBe('overdue jobs');
    const hits = {
      items: [],
      matches: new Map<string, string>(),
      total: 0,
      truncated: false,
      fetched: 0,
    };
    expect(resultsLine(hits, 'oil', null, 'Maintenance')).toBe(
      'No jobs match “oil”.',
    );
  });

  it('keeps the job sort options free of budget and next task', () => {
    const keys = sortOptions(true, 'Maintenance').map((option) => option.key);
    expect(keys).not.toContain('budget');
    expect(keys).not.toContain('next');
    expect(sortOptions(true).map((option) => option.key)).toContain('budget');
  });
});

describe('the address', () => {
  it('names the kind and the series, and nothing for projects', () => {
    expect(scopeFromSearch('')).toEqual({ kind: 'Project', series: null });
    expect(scopeFromSearch('?kind=maintenance&series=s-oil')).toEqual({
      kind: 'Maintenance',
      series: 's-oil',
    });
    expect(scopeFromSearch('?series=s-oil').kind).toBe('Project');
    const scope = { kind: 'Maintenance' as const, series: 's-oil' };
    expect(serializeListState(DEFAULT_LIST_STATE, scope)).toBe(
      '?kind=maintenance&series=s-oil',
    );
    expect(serializeListState(DEFAULT_LIST_STATE)).toBe('');
    expect(seriesHref('a b')).toBe('/logbook/?kind=maintenance&series=a%20b');
  });

  it('goes back to the list of the same kind', () => {
    expect(backHrefFor('?tile=planned', 'Project')).toBe(
      '/logbook/?tile=planned',
    );
    expect(backHrefFor('?tile=planned', 'Maintenance')).toBe(
      '/logbook/?kind=maintenance',
    );
    expect(backHrefFor('?kind=maintenance&tile=planned', 'Maintenance')).toBe(
      '/logbook/?kind=maintenance&tile=planned',
    );
    expect(backHrefFor(null, 'Project')).toBe('/logbook/');
  });
});

describe('the kind on every call', () => {
  it('sends kind=Maintenance on the list, the dashboard, the search and the member list', async () => {
    const { api, searches } = fakeApi();
    await api.loadPane({ view: 'Open', kind: 'Maintenance' });
    await api.dashboard('Maintenance');
    await api.search('oil', 'Maintenance');
    await viewMemberIds(api, 'Completed', 'Maintenance');
    await api.loadPane({
      view: 'All',
      kind: 'Maintenance',
      series: 's-oil',
      cursor: 'c1',
    });
    expect(searches).toEqual([
      '?view=Open&kind=Maintenance',
      '?kind=Maintenance',
      '?q=oil&kind=Maintenance',
      '?view=Completed&limit=100&kind=Maintenance',
      '?view=All&cursor=c1&kind=Maintenance&series=s-oil',
    ]);
  });

  it('sends the kind on the overview, the first call and the dashboard', async () => {
    const { api, searches } = fakeApi();
    await api.overview('Open', {
      kind: 'Maintenance',
      settings: jobSettings('owner'),
    });
    expect(searches.sort()).toEqual([
      '?kind=Maintenance',
      '?view=Open&kind=Maintenance',
    ]);
  });

  it('loads up to a size with the same kind', async () => {
    const { api, searches } = fakeApi();
    const first = { ...jobPane('owner', 'Open'), nextCursor: 'c1' };
    await api.loadUpTo(first, 5, { kind: 'Maintenance', series: null });
    expect(searches[0]).toContain('kind=Maintenance');
  });

  it('sends nothing extra for projects', async () => {
    const { api, searches } = fakeApi();
    await api.loadPane({ view: 'Open' });
    await api.loadPane({ view: 'Open', kind: 'Project' });
    await api.search('oil');
    expect(searches).toEqual(['?view=Open', '?view=Open', '?q=oil']);
  });
});

describe('the Maintenance list', () => {
  it('draws the jobs page with the job words and chips', () => {
    const html = jobsView();
    expect(html).toContain('All jobs');
    expect(html).toContain('Add a job');
    expect(html).toContain('Search jobs, tasks and notes');
    expect(html).toContain('Skipped');
    expect(html).toContain('Overdue');
    expect(html).toContain('Due soon');
    expect(html).toContain('Port engine oil and filter');
    expect(html).toContain('Due at 4370.5, 70.5 to go');
    expect(html).not.toContain('New project');
    expect(html).not.toContain('Spent of budget');
    expect(html).not.toContain('Next task');
    // The one Money card, with the Series grouping only jobs have.
    expect(html).toContain('aria-label="Money"');
    expect(html).toContain('<option value="Series">Series</option>');
  });

  it('draws no Money card for Crew', () => {
    const html = jobsView(jobsOverview('crew'));
    expect(html).not.toContain('aria-label="Money"');
    expect(html).not.toContain('data-money');
  });

  it('says there are no jobs yet, and offers the first to an editor', () => {
    expect(jobsView(jobsOverview(), true)).toContain(
      'No jobs yet. Use “Add a job” to add the first.',
    );
    const crew = { ...jobsOverview('crew') };
    expect(
      jobsView({ ...crew, pane: jobPane('crew', 'HighPriority') }),
    ).toContain('No jobs yet.');
    expect(
      jobsView({ ...crew, pane: jobPane('crew', 'HighPriority') }),
    ).not.toContain('Add a job');
  });

  it('offers Add reading to an editor on the Maintenance page only', () => {
    expect(jobsView()).toContain('data-add-reading');
    expect(jobsView()).toContain('Add reading');
    expect(jobsView(jobsOverview('crew'))).not.toContain('data-add-reading');
    expect(
      renderToStaticMarkup(
        <ProjectsView
          overview={{ ...jobsOverview(), settings: sampleSettings('owner') }}
          state={DEFAULT_LIST_STATE}
          now={SAMPLE_NOW}
          timeZone={TZ}
          onState={() => undefined}
        />,
      ),
    ).not.toContain('data-add-reading');
  });

  it('shows Skipped on a cancelled job and Cancelled on a project', () => {
    expect(
      renderToStaticMarkup(
        <StatusChip status="Cancelled" kind="Maintenance" />,
      ),
    ).toContain('Skipped');
    expect(renderToStaticMarkup(<StatusChip status="Cancelled" />)).toContain(
      'Cancelled',
    );
  });

  it('keeps the projects page as it was', () => {
    const html = renderToStaticMarkup(
      <ProjectsView
        overview={{ ...jobsOverview(), settings: sampleSettings('owner') }}
        state={DEFAULT_LIST_STATE}
        now={SAMPLE_NOW}
        timeZone={TZ}
        onState={() => undefined}
      />,
    );
    expect(html).toContain('All projects');
    expect(html).toContain('New project');
    expect(html).toContain('Spent of budget');
  });
});

describe('the job form', () => {
  beforeEach(() => {
    vi.stubGlobal('sessionStorage', {
      getItem: () => null,
      setItem: () => undefined,
      removeItem: () => undefined,
    });
  });
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const settings = jobSettings('owner');
  const job = jobById('oil');
  const api = {} as LogbookApi;
  const dialog = (
    kind: 'Project' | 'Maintenance',
    project = null as typeof job | null,
    meters: MeterState = { phase: 'ready', series: METER_ROWS },
  ) =>
    renderToStaticMarkup(
      <ProjectFormDialog
        api={api}
        settings={settings}
        timeZone={TZ}
        project={project}
        kind={kind}
        meters={meters}
        onSaved={() => undefined}
        onClose={() => undefined}
        onReload={() => undefined}
      />,
    );

  it('shows the repeat rule and the meter in place of the budget', () => {
    const html = dialog('Maintenance');
    expect(html).toContain('New job');
    expect(html).toContain('Repeat every (days)');
    expect(html).toContain('Remind me before (days)');
    expect(html).not.toContain('Empty uses the default');
    // The reminder starts at the default.
    expect(html).toMatch(/id="pf-remindDays"[^>]*value="14"/);
    expect(html).toContain('Repeat by a meter');
    expect(html).toContain('More details');
    expect(html).toContain('Port engine hours (h)');
    expect(html).toContain('Generator hours (h)');
    expect(html).toContain('Skipped');
    expect(html).toContain('Date done');
    expect(html).not.toContain('Budget (USD)');
    expect(dialog('Project')).toContain('Budget (USD)');
    expect(dialog('Project')).not.toContain('Repeat every');
  });

  it('keeps the extra fields in closed groups until they hold a value', () => {
    const fresh = dialog('Maintenance');
    expect(fresh).toContain('aria-expanded="false"');
    expect(fresh).not.toContain('aria-expanded="true"');
    // An existing job with a meter opens the meter group.
    const html = dialog('Maintenance', job);
    expect(html).toMatch(
      /aria-expanded="true"[^>]*aria-controls="pf-meter-group"/,
    );
    expect(html).toMatch(/aria-expanded="false"[^>]*aria-controls="pf-more"/);
    // Projects keep Budget and the same More details group.
    expect(dialog('Project')).toContain('More details');
    expect(dialog('Project')).not.toContain('Repeat by a meter');
  });

  it('prefills the reminder of an edited job that has none', () => {
    const bare = {
      ...job,
      maintenance: {
        ...(job.maintenance ?? { seriesId: 'series-1' }),
        remindDays: null,
      },
    };
    expect(dialog('Maintenance', bare)).toMatch(
      /id="pf-remindDays"[^>]*value="14"/,
    );
  });

  it('offers the counters of Readings and says how old the latest is', () => {
    const html = dialog('Maintenance', job);
    expect(html).toContain('value="m-aaaaaaaa"');
    expect(html).toContain('value="m-bbbbbbbb"');
    // The chosen meter's latest and age sit under the choice.
    expect(html).toContain('Port engine hours, now 4,300 h (');
    expect(html).not.toContain('data-no-meters');
  });

  it('shows no meter fields at all when Readings has none', () => {
    const html = dialog('Maintenance', null, { phase: 'ready', series: [] });
    expect(html).not.toContain('Repeat by a meter');
    expect(html).not.toContain('No meters yet');
    expect(html).not.toContain('Due at reading');
  });

  it('draws no meter choice or hint while the meters load or fail', () => {
    for (const phase of ['loading', 'failed'] as const) {
      const html = dialog('Maintenance', null, { phase });
      expect(html).not.toContain('Repeat by a meter');
      expect(html).not.toContain('Due at reading');
    }
  });

  it('shows the reading box only when a meter job is Complete', () => {
    const done = { ...job, status: 'Complete' as const };
    expect(dialog('Maintenance', job)).not.toContain('Meter reading when done');
    expect(dialog('Maintenance', done)).toContain('Meter reading when done');
    expect(dialog('Maintenance', job)).toContain('Edit job');
  });

  it('fills the form from the job and sends it back on create and update', () => {
    const form = projectFormFrom(job, TZ);
    expect(form).toMatchObject({
      repeatDays: '365',
      meterId: 'm-aaaaaaaa',
      repeatUsage: '250',
      dueReading: '4370.5',
      doneReading: '',
    });
    const create = projectRequestFrom(
      { ...emptyProjectForm(settings), title: 'Raft', repeatDays: '1095' },
      { timeZone: TZ, canSeeMoney: true, original: null, kind: 'Maintenance' },
    );
    expect(create.kind).toBe('Maintenance');
    expect(create.maintenance).toMatchObject({
      repeatDays: 1095,
      remindDays: null,
      meterId: null,
    });
    const update = projectRequestFrom(form, {
      timeZone: TZ,
      canSeeMoney: true,
      original: job,
      kind: 'Maintenance',
    });
    expect(update.kind).toBeUndefined();
    expect(update.maintenance).toMatchObject({ repeatUsage: 250 });
    const plain = projectRequestFrom(emptyProjectForm(settings), {
      timeZone: TZ,
      canSeeMoney: true,
      original: null,
    });
    expect(plain.kind).toBeUndefined();
    expect(plain.maintenance).toBeUndefined();
  });

  it('sends the date done as completedDate and the reading only when Complete', () => {
    const form = {
      ...projectFormFrom(job, TZ),
      status: 'Complete' as const,
      completedDate: '2026-12-08',
      doneReading: '4301.5',
    };
    const body = projectRequestFrom(form, {
      timeZone: TZ,
      canSeeMoney: true,
      original: job,
      kind: 'Maintenance',
    });
    expect(body.completedDate).toContain('2026-12-08');
    expect(body.maintenance?.doneReading).toBe(4301.5);
    const open = projectRequestFrom(
      { ...form, status: 'Active' },
      { timeZone: TZ, canSeeMoney: true, original: job, kind: 'Maintenance' },
    );
    expect(open.maintenance?.doneReading).toBeNull();
  });

  it('checks the limits and the reading before sending', () => {
    const base = { ...projectFormFrom(job, TZ) };
    const check = (change: Partial<typeof base>) =>
      validateProject({ ...base, ...change }, true, null, 'Maintenance');
    expect(check({})).toEqual({});
    expect(check({ repeatDays: '0' }).repeatDays).toBeDefined();
    expect(check({ repeatDays: '3650' }).repeatDays).toBeUndefined();
    expect(check({ repeatDays: '3651' }).repeatDays).toBeDefined();
    expect(check({ repeatDays: '1.5' }).repeatDays).toBeDefined();
    expect(check({ remindDays: '366' }).remindDays).toBeDefined();
    expect(check({ repeatUsage: '1000001' }).repeatUsage).toBeDefined();
    expect(check({ repeatUsage: '250.5' }).repeatUsage).toBeDefined();
    expect(check({ remindUsage: '25.5' }).remindUsage).toBeDefined();
    expect(check({ repeatUsage: '250' }).repeatUsage).toBeUndefined();
    expect(check({ dueReading: '-1' }).dueReading).toBeDefined();
    expect(check({ dueReading: '4370.55' }).dueReading).toBeUndefined();
    expect(check({ dueReading: '4370.555' }).dueReading).toBeDefined();
    expect(
      check({ status: 'Complete', doneReading: '4301.123' }).doneReading,
    ).toBeDefined();
    expect(check({ meterId: '' }).meterId).toBeDefined();
    // Any usage field needs a meter, as the server requires.
    const noUsage = {
      meterId: '',
      repeatUsage: '',
      remindUsage: '',
      dueReading: '',
      doneReading: '',
    };
    expect(check(noUsage).meterId).toBeUndefined();
    for (const field of [
      'repeatUsage',
      'remindUsage',
      'dueReading',
      'doneReading',
    ]) {
      expect(check({ ...noUsage, [field]: '10' }).meterId).toBeDefined();
      expect(
        check({ ...noUsage, [field]: '10', meterId: 'm-aaaaaaaa' }).meterId,
      ).toBeUndefined();
    }
    expect(check({ status: 'Complete' }).doneReading).toBeDefined();
    expect(
      check({ status: 'Complete', doneReading: '4301' }).doneReading,
    ).toBeUndefined();
    expect(
      validateProject({ ...base, repeatDays: '0' }, true, null, 'Project'),
    ).toEqual({});
  });
});

describe('the job page', () => {
  const settings = jobSettings('owner');
  const oil = jobById('oil');
  const raft = jobById('raft');
  const page = (project: typeof oil) =>
    renderToStaticMarkup(
      <ProjectView
        settings={settings}
        detail={{ project, tasks: [], latestNotes: [], notesTotal: 0 }}
        meters={METER_ROWS}
        timeZone={TZ}
        now={SAMPLE_NOW}
      />,
    );

  it('shows the rule, the chip, the meter and the series link', () => {
    const html = page(oil);
    expect(html).toContain('Edit job');
    expect(html).toContain('Delete job');
    expect(html).toContain('Overdue');
    expect(html).toContain('Every 365 days or every 250');
    expect(html).toContain('Due at 4370.5, 70.5 to go');
    expect(html).toContain('Meter: Port engine hours, now 4,300 h (');
    expect(html).toContain('Earlier jobs in this series');
    expect(html).toContain('kind=maintenance&amp;series=s-oil');
    expect(html).toContain('Job details');
    expect(html).not.toContain('Budget');
    expect(page(raft)).toContain('Due soon');
  });
});

describe('a job’s rule and readings', () => {
  it('words the rule, the readings and the wait for a first reading', () => {
    const read = (id: string) => {
      const found = jobOf(jobById(id));
      if (found === null) {
        throw new Error(`no job ${id}`);
      }
      return found;
    };
    const oil = read('oil');
    const raft = read('raft');
    expect(repeatText(raft)).toBe('Every 1095 days');
    expect(repeatText({ ...raft, repeatDays: null })).toBeNull();
    expect(readingText(250)).toBe('250');
    expect(readingText(4370.5)).toBe('4370.5');
    expect(dueByMeterText(oil)).toBe('Due at 4370.5, 70.5 to go');
    expect(dueByMeterText({ ...oil, currentReading: 4380 })).toBe(
      'Due at 4370.5, 9.5 past',
    );
    expect(dueByMeterText({ ...oil, currentReading: 4370.5 })).toBe(
      'Due at 4370.5, 0 to go',
    );
    expect(dueByMeterText({ ...oil, currentReading: null })).toBe(
      'Due at 4370.5, no reading yet',
    );
    expect(dueByMeterText(raft)).toBeNull();
  });
});

describe('renewals', () => {
  beforeEach(() => {
    vi.stubGlobal('sessionStorage', {
      getItem: () => null,
      setItem: () => undefined,
      removeItem: () => undefined,
    });
  });
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const settings = jobSettings('owner');
  const renewalJob = {
    ...jobById('raft'),
    maintenance: {
      ...jobById('raft').maintenance,
      renewal: true,
    },
  } as Project;

  function renewalsView(kind: 'Project' | 'Maintenance'): string {
    const dashboard = {
      ...jobDashboard('owner'),
      nextRenewals: [renewalJob],
    };
    return renderToStaticMarkup(
      <ProjectsView
        kind={kind}
        overview={{ ...jobsOverview(), dashboard }}
        state={DEFAULT_LIST_STATE}
        now={SAMPLE_NOW}
        timeZone={TZ}
        onState={() => undefined}
        onCreate={() => undefined}
        searchApi={{} as Pick<LogbookApi, 'search' | 'loadPane'>}
      />,
    );
  }

  it('draws the next renewals above the rest on the Maintenance view', () => {
    const html = renewalsView('Maintenance');
    expect(html).toContain('Renewals due');
    expect(html).toContain('Life raft service');
    expect(html.indexOf('Renewals due')).toBeLessThan(
      html.indexOf('Recently updated'),
    );
  });

  it('draws no renewals card on the Projects view', () => {
    expect(renewalsView('Project')).not.toContain('Renewals due');
  });

  it('words the due date of a renewal in days on the boat calendar', () => {
    const text = renewalDueText(renewalJob, SAMPLE_NOW, TZ);
    expect(text).toMatch(/in \d+ days?|today|overdue/);
  });

  it('has the renewal checkbox in the repeat rule', () => {
    const html = renderToStaticMarkup(
      <ProjectFormDialog
        api={fakeApi().api}
        settings={settings}
        timeZone={TZ}
        project={renewalJob}
        kind="Maintenance"
        meters={{ phase: 'ready', series: METER_ROWS }}
        onSaved={() => undefined}
        onClose={() => undefined}
        onReload={() => undefined}
      />,
    );
    expect(html).toContain(
      'This is a renewal (the next one counts from the due date)',
    );
    expect(html).not.toContain('Not renewing');
  });

  it('pre-fills the new date as the due date plus the repeat days', () => {
    const form = {
      ...emptyProjectForm(settings),
      dueDate: '2026-12-15',
      repeatDays: '1095',
    };
    expect(renewalDateFor(form)).toBe('2029-12-14');
    expect(renewalDateFor({ ...form, repeatDays: '' })).toBe('');
    expect(
      renewalDateFor({ ...form, dueDate: '', completedDate: '2026-12-20' }),
    ).toBe('2029-12-19');
  });

  it('sends the flag, and the new date or Not renewing only on completion', () => {
    const base = {
      ...projectFormFrom(renewalJob, TZ),
      status: 'Complete' as const,
      completedDate: '2026-12-20',
      renewedTo: '2029-12-14',
    };
    const options = {
      timeZone: TZ,
      canSeeMoney: true,
      original: renewalJob,
      kind: 'Maintenance' as const,
    };
    expect(completingRenewal(base, renewalJob)).toBe(true);
    const renewed = projectRequestFrom(base, options).maintenance;
    expect(renewed?.renewal).toBe(true);
    expect(renewed?.renewedTo).toContain('2029-12-14');
    expect(renewed?.notRenewing).toBeUndefined();
    const not = projectRequestFrom({ ...base, notRenewing: true }, options);
    expect(not.maintenance?.notRenewing).toBe(true);
    expect(not.maintenance?.renewedTo).toBeUndefined();
    const skipped = projectRequestFrom(
      { ...base, status: 'Cancelled' },
      options,
    ).maintenance;
    expect(skipped?.renewedTo).toBeUndefined();
    expect(skipped?.notRenewing).toBeUndefined();
    expect(completingRenewal({ ...base, renewal: false }, renewalJob)).toBe(
      false,
    );
  });
});
