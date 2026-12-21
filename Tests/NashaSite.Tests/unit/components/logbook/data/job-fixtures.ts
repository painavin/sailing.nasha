/*
 * Module Name
 *
 *      job-fixtures.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 5
 *      docs/architecture/logbook/maintenance.md section 7
 *
 * Abstract
 *
 *      Sample Maintenance jobs for tests and the e2e API mock only, around
 *      the same fixed "today" as the project fixtures (8 December 2026).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Schemas } from '@site/api/client';
import type {
  Pane,
  Project,
  ProjectView,
  Settings,
} from '@site/components/logbook/data/logbook-api';
import { paneOf } from '@site/components/logbook/data/logbook-api';
import type { SeriesRow } from '@site/components/readings/readings-api';
import { sampleSettings } from './fixtures';

const day = (date: string) => `${date}T17:00:00Z`;

// The Readings counter the sample jobs follow.
export const METER_ID = 'm-aaaaaaaa';

export const METER_ROWS: SeriesRow[] = [
  {
    id: METER_ID,
    name: 'Port engine hours',
    kind: 'Counter',
    unit: 'h',
    category: 'Engines',
    value: 4300,
    at: '2026-12-05T12:00:00Z',
    source: 'Manual',
    audience: 'Crew',
  },
  {
    id: 'm-bbbbbbbb',
    name: 'Generator hours',
    kind: 'Counter',
    unit: 'h',
    category: 'Power',
    value: 310.5,
    at: '2026-12-07T12:00:00Z',
    source: 'Manual',
    audience: 'Crew',
  },
];

export function jobSettings(role: 'owner' | 'crew'): Settings {
  return {
    ...sampleSettings(role),
    maintenanceRemindDays: 14,
  };
}

interface JobSeed {
  id: string;
  title: string;
  category: string;
  status: Project['status'];
  due: string;
  done?: string;
  series: string;
  overdue?: boolean;
  dueSoon?: boolean;
  repeatDays?: number;
  meterId?: string;
  repeatUsage?: number;
  dueReading?: number;
  doneReading?: number;
  currentReading?: number;
}

const SEEDS: JobSeed[] = [
  {
    id: 'oil',
    title: 'Port engine oil and filter',
    category: 'Engines',
    status: 'Planned',
    due: '2026-12-01',
    series: 's-oil',
    overdue: true,
    repeatDays: 365,
    meterId: METER_ID,
    repeatUsage: 250,
    dueReading: 4370.5,
    currentReading: 4300,
  },
  {
    id: 'raft',
    title: 'Life raft service',
    category: 'Safety',
    status: 'Active',
    due: '2026-12-15',
    series: 's-raft',
    dueSoon: true,
    repeatDays: 1095,
  },
  {
    id: 'oil-old',
    title: 'Port engine oil and filter',
    category: 'Engines',
    status: 'Complete',
    due: '2026-03-12',
    done: '2026-03-10',
    series: 's-oil',
    repeatDays: 365,
    meterId: METER_ID,
    repeatUsage: 250,
    dueReading: 4120,
    doneReading: 4120.5,
    currentReading: 4300,
  },
  {
    id: 'anodes',
    title: 'Replace the anodes',
    category: 'Engines',
    status: 'Cancelled',
    due: '2026-06-01',
    series: 's-anodes',
  },
];

function jobOf(seed: JobSeed, role: 'owner' | 'crew'): Project {
  return {
    id: seed.id,
    vesselId: 'nasha',
    title: seed.title,
    description: null,
    category: seed.category,
    priority: 'Normal',
    status: seed.status,
    blockedReason: null,
    startDate: null,
    completedDate: seed.done === undefined ? null : day(seed.done),
    dueDate: day(seed.due),
    money:
      role === 'owner' ? { budget: null, spent: 120, currency: 'USD' } : null,
    assignedTo: null,
    assignedToName: null,
    createdAt: '2026-11-01T14:00:00Z',
    updatedAt: '2026-12-01T15:00:00Z',
    etag: `"job-${seed.id}"`,
    kind: 'Maintenance',
    maintenance: {
      seriesId: seed.series,
      ...(seed.repeatDays === undefined ? {} : { repeatDays: seed.repeatDays }),
      ...(seed.meterId === undefined ? {} : { meterId: seed.meterId }),
      ...(seed.repeatUsage === undefined
        ? {}
        : { repeatUsage: seed.repeatUsage }),
      ...(seed.dueReading === undefined ? {} : { dueReading: seed.dueReading }),
      ...(seed.doneReading === undefined
        ? {}
        : { doneReading: seed.doneReading }),
      ...(seed.currentReading === undefined
        ? {}
        : { currentReading: seed.currentReading }),
      overdue: seed.overdue === true,
      dueSoon: seed.dueSoon === true,
      counts: {},
    } as NonNullable<Project['maintenance']>,
  };
}

export function sampleJobs(role: 'owner' | 'crew'): Project[] {
  return SEEDS.map((seed) => jobOf(seed, role));
}

const isOpen = (job: Project) =>
  job.status !== 'Complete' && job.status !== 'Cancelled';

function overdueOf(job: Project): boolean {
  return (
    isOpen(job) &&
    (job.maintenance as { overdue?: boolean } | null | undefined)?.overdue ===
      true
  );
}

export function jobsIn(
  role: 'owner' | 'crew',
  view: ProjectView,
  series: string | null = null,
  source: Project[] = sampleJobs(role),
): Project[] {
  const all = source.filter(
    (job) =>
      series === null ||
      (job.maintenance as { seriesId: string } | null | undefined)?.seriesId ===
        series,
  );
  switch (view) {
    case 'All':
      return all;
    case 'Open':
      return all.filter(isOpen);
    case 'Overdue':
      return all.filter(overdueOf);
    case 'Completed':
      return all.filter((job) => job.status === 'Complete');
    case 'Cancelled':
    case 'Active':
    case 'Planned':
    case 'Blocked':
      return all.filter((job) => job.status === view);
    case 'HighPriority':
      return [];
  }
}

export function jobPane(
  role: 'owner' | 'crew',
  view: ProjectView,
  series: string | null = null,
  source: Project[] = sampleJobs(role),
): Pane {
  const items = jobsIn(role, view, series, source).map((project) => ({
    project,
    tasks: [],
    tasksTotal: 0,
    noteCount: 1,
    photoCount: 0,
    documentCount: 0,
  }));
  return paneOf({ view, items, total: items.length, nextCursor: null });
}

export function jobDashboard(
  role: 'owner' | 'crew',
  source: Project[] = sampleJobs(role),
): Schemas['DashboardResponse'] {
  const panel = (name: Schemas['DashboardPanel'], projects: Project[]) => ({
    panel: name,
    total: projects.length,
    projects,
  });
  const views = (view: ProjectView) => jobsIn(role, view, null, source);
  return {
    panels: [
      panel('Active', views('Active')),
      panel('Planned', views('Planned')),
      panel('Blocked', views('Blocked')),
      panel('HighPriority', []),
      panel('Completed', views('Completed')),
      panel('OverdueTasks', views('Overdue')),
      panel('RecentlyUpdated', views('All')),
      panel('Cancelled', views('Cancelled')),
    ],
    overdueTaskCount: views('Overdue').length,
    money: null,
  };
}

export function jobById(id: string, role: 'owner' | 'crew' = 'owner'): Project {
  const found = sampleJobs(role).find((job) => job.id === id);
  if (found === undefined) {
    throw new Error(`no sample job ${id}`);
  }
  return found;
}
