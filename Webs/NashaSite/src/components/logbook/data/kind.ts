/*
 * Module Name
 *
 *      kind.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 5
 *      docs/architecture/logbook/maintenance.md section 7
 *
 * Abstract
 *
 *      The Projects and Maintenance views share one page; this holds what
 *      differs by kind: the words, the URL, and a job's repeat rule and
 *      readings.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { toNumber, type Project, type ProjectStatus } from './logbook-api';
import type { ProjectKind } from './logbook-api';

export interface KindWords {
  one: string;
  many: string;
  all: string;
  add: string;
  overdue: string;
  search: string;
  back: string;
}

const PROJECT_WORDS: KindWords = {
  one: 'project',
  many: 'projects',
  all: 'All projects',
  add: 'New project',
  overdue: 'Overdue tasks',
  search: 'Search projects, tasks and notes',
  back: 'All projects',
};

const JOB_WORDS: KindWords = {
  one: 'job',
  many: 'jobs',
  all: 'All jobs',
  add: 'Add a job',
  overdue: 'Overdue',
  search: 'Search jobs, tasks and notes',
  back: 'All jobs',
};

export function wordsFor(kind: ProjectKind): KindWords {
  return kind === 'Maintenance' ? JOB_WORDS : PROJECT_WORDS;
}

// The stored name stays Cancelled; a job calls it Skipped.
export function statusLabel(status: ProjectStatus, kind: ProjectKind): string {
  return status === 'Cancelled' && kind === 'Maintenance' ? 'Skipped' : status;
}

export function kindOf(project: Project): ProjectKind {
  return project.kind ?? 'Project';
}

// ---- the URL: ?kind=maintenance&series=<id> ----

export interface ListScope {
  kind: ProjectKind;
  // One series of jobs (view All); null for the kind's usual lists.
  series: string | null;
}

export const PROJECT_SCOPE: ListScope = { kind: 'Project', series: null };
export const JOBS_HREF = '/logbook/?kind=maintenance';

export function scopeFromSearch(search: string): ListScope {
  const query = new URLSearchParams(search);
  if (query.get('kind') !== 'maintenance') {
    return PROJECT_SCOPE;
  }
  const series = (query.get('series') ?? '').trim();
  return { kind: 'Maintenance', series: series === '' ? null : series };
}

export function scopeParams(scope: ListScope): URLSearchParams {
  const query = new URLSearchParams();
  if (scope.kind === 'Maintenance') {
    query.set('kind', 'maintenance');
    if (scope.series !== null) {
      query.set('series', scope.series);
    }
  }
  return query;
}

export function seriesHref(seriesId: string): string {
  return `${JOBS_HREF}&series=${encodeURIComponent(seriesId)}`;
}

// Back from a job goes to the jobs list, not the projects list a stale return
// note may name.
export function backHrefFor(saved: string | null, kind: ProjectKind): string {
  const wantsJobs = kind === 'Maintenance';
  const savedJobs = saved?.includes('kind=maintenance') === true;
  return saved !== null && wantsJobs === savedJobs
    ? `/logbook/${saved}`
    : wantsJobs
      ? JOBS_HREF
      : '/logbook/';
}

// ---- a job's repeat rule and readings ----

export interface Job {
  seriesId: string;
  repeatDays: number | null;
  remindDays: number | null;
  meterId: string | null;
  repeatUsage: number | null;
  remindUsage: number | null;
  dueReading: number | null;
  doneReading: number | null;
  renewal: boolean;
  currentReading: number | null;
  overdue: boolean;
  dueSoon: boolean;
}

function numberOrNull(
  value: number | string | null | undefined,
): number | null {
  return value === null || value === undefined ? null : toNumber(value);
}

export function jobOf(project: Project): Job | null {
  const raw = project.maintenance;
  if (raw === null || raw === undefined) {
    return null;
  }
  return {
    seriesId: raw.seriesId,
    repeatDays: numberOrNull(raw.repeatDays),
    remindDays: numberOrNull(raw.remindDays),
    meterId: raw.meterId ?? null,
    repeatUsage: numberOrNull(raw.repeatUsage),
    remindUsage: numberOrNull(raw.remindUsage),
    dueReading: numberOrNull(raw.dueReading),
    doneReading: numberOrNull(raw.doneReading),
    renewal: raw.renewal === true,
    currentReading: numberOrNull(raw.currentReading),
    overdue: raw.overdue === true,
    dueSoon: raw.dueSoon === true,
  };
}

// Whole numbers plain, otherwise up to two decimals: "4370.5", "250".
export function readingText(value: number): string {
  return new Intl.NumberFormat('en-US', {
    maximumFractionDigits: 2,
    useGrouping: false,
  }).format(value);
}

// "Every 365 days or every 250", or null with no rule.
export function repeatText(job: Job): string | null {
  const parts: string[] = [];
  if (job.repeatDays !== null) {
    parts.push(`every ${String(job.repeatDays)} days`);
  }
  if (job.repeatUsage !== null) {
    parts.push(`every ${readingText(job.repeatUsage)}`);
  }
  if (parts.length === 0) {
    return null;
  }
  const text = parts.join(' or ');
  return text.charAt(0).toUpperCase() + text.slice(1);
}

// "Due at 4370.5, 250 to go" / "20 past" / "no reading yet".
export function dueByMeterText(job: Job): string | null {
  if (job.meterId === null || job.dueReading === null) {
    return null;
  }
  const due = `Due at ${readingText(job.dueReading)}`;
  if (job.currentReading === null) {
    return `${due}, no reading yet`;
  }
  const left = job.dueReading - job.currentReading;
  return left >= 0
    ? `${due}, ${readingText(left)} to go`
    : `${due}, ${readingText(-left)} past`;
}
