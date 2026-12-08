// The landing page's rules, kept out of the islands so Vitest can test them: counts, the assignee
// filter, sorting, overdue, and the list state kept in the URL (prototype D, decision #41).
import {
  toNumber,
  type Attachment,
  type Note,
  type Project,
  type ProjectPriority,
  type ProjectStatus,
  type ProjectSummary,
  type Settings,
  type TaskSummary,
  type TaskStatus,
} from './logbook-api';
import { BOAT_TIME_ZONE_FALLBACK, boatDay, daysBetween, todayOnBoat } from './time';

export const STATUS_LABELS: Record<ProjectStatus, string> = {
  Planned: 'Planned',
  InProgress: 'In progress',
  Blocked: 'Blocked',
  Testing: 'Testing',
  Complete: 'Complete',
  Cancelled: 'Cancelled',
};

export const TASK_STATUS_LABELS: Record<TaskStatus, string> = {
  ToDo: 'To do',
  InProgress: 'In progress',
  Blocked: 'Blocked',
  Done: 'Done',
};

export const PRIORITY_LABELS: Record<ProjectPriority, string> = {
  High: 'High',
  Normal: 'Normal',
  Low: 'Low',
};

const PRIORITY_RANK: Record<ProjectPriority, number> = { High: 0, Normal: 1, Low: 2 };
const TASK_ORDER: Record<TaskStatus, number> = { InProgress: 0, Blocked: 1, ToDo: 2, Done: 3 };
const STATUS_ORDER: ProjectStatus[] = [
  'Planned',
  'InProgress',
  'Blocked',
  'Testing',
  'Complete',
  'Cancelled',
];

// How soon "Due in N days" shows; later dates show no tag.
const SOON_DAYS = 7;

export function isOpen(project: Project): boolean {
  return project.status !== 'Complete' && project.status !== 'Cancelled';
}

export function isActive(project: Project): boolean {
  return project.status === 'InProgress' || project.status === 'Testing';
}

export interface Timing {
  kind: 'overdue' | 'today' | 'soon';
  text: string;
}

export function plural(count: number, one: string, many = `${one}s`): string {
  return `${String(count)} ${count === 1 ? one : many}`;
}

// Same rule and look for tasks and projects: overdue, due today, or due within a week.
export function timingFor(dueIso: string | null, today: string, timeZone: string): Timing | null {
  if (dueIso === null) {
    return null;
  }
  const days = daysBetween(today, boatDay(dueIso, timeZone));
  if (days < 0) {
    return { kind: 'overdue', text: `Overdue ${plural(-days, 'day')}` };
  }
  if (days === 0) {
    return { kind: 'today', text: 'Due today' };
  }
  if (days <= SOON_DAYS) {
    return { kind: 'soon', text: days === 1 ? 'Due tomorrow' : `Due in ${String(days)} days` };
  }
  return null;
}

export function projectTiming(project: Project, today: string, timeZone: string): Timing | null {
  return isOpen(project) ? timingFor(project.dueDate, today, timeZone) : null;
}

export function taskTiming(
  task: TaskSummary,
  project: Project,
  today: string,
  timeZone: string,
): Timing | null {
  return task.status === 'Done' || !isOpen(project)
    ? null
    : timingFor(task.dueDate, today, timeZone);
}

export function sortTasks<T extends TaskSummary>(tasks: readonly T[]): T[] {
  return [...tasks].sort(
    (left, right) =>
      TASK_ORDER[left.status] - TASK_ORDER[right.status] ||
      (left.dueDate ?? '9999').localeCompare(right.dueDate ?? '9999'),
  );
}

export function doneCount(tasks: readonly TaskSummary[]): number {
  return tasks.filter((task) => task.status === 'Done').length;
}

// ---- the list state, mirrored in the URL so Back and reload keep it ----

export const SORT_KEYS = [
  'next',
  'due',
  'title',
  'status',
  'priority',
  'tasks',
  'updated',
  'budget',
] as const;
export type SortKey = (typeof SORT_KEYS)[number];

export const TILE_IDS = ['active', 'planned', 'blocked', 'high', 'complete', 'overdue'] as const;
export type TileId = (typeof TILE_IDS)[number];

export type ShowFilter = 'open' | 'all' | ProjectStatus;

export interface ListState {
  // An assignee key from settings, or null for everyone.
  who: string | null;
  show: ShowFilter;
  tile: TileId | null;
  sort: SortKey;
  dir: 1 | -1;
}

export const DEFAULT_LIST_STATE: ListState = {
  who: null,
  show: 'open',
  tile: null,
  sort: 'next',
  dir: 1,
};

export interface SortOption {
  key: SortKey;
  label: string;
  descending?: boolean;
  money?: boolean;
}

export const SORT_OPTIONS: readonly SortOption[] = [
  { key: 'next', label: 'Next task' },
  { key: 'due', label: 'Due' },
  { key: 'title', label: 'Project' },
  { key: 'status', label: 'Status' },
  { key: 'priority', label: 'Priority' },
  { key: 'tasks', label: 'Tasks' },
  { key: 'updated', label: 'Updated', descending: true },
  { key: 'budget', label: 'Budget', descending: true, money: true },
];

// Decision #36: sorting by money is offered only to those who may see it.
export function sortOptions(canSeeMoney: boolean): SortOption[] {
  return SORT_OPTIONS.filter((option) => canSeeMoney || option.money !== true);
}

function sortOption(key: SortKey): SortOption {
  return SORT_OPTIONS.find((option) => option.key === key) ?? { key: 'next', label: 'Next task' };
}

export function defaultDirection(key: SortKey): 1 | -1 {
  return sortOption(key).descending === true ? -1 : 1;
}

function isOneOf<T extends string>(values: readonly T[], value: string | null): value is T {
  return value !== null && (values as readonly string[]).includes(value);
}

// Anything unknown in the URL falls back to the default, so an old or edited link still opens.
export function parseListState(search: string, settings: Settings): ListState {
  const query = new URLSearchParams(search);
  const whoKey = query.get('who');
  const who = assigneesOf(settings).some((person) => person.key === whoKey) ? whoKey : null;
  const showValue = query.get('show');
  const show: ShowFilter =
    showValue === 'all' || isOneOf(settings.projectStatuses, showValue) ? showValue : 'open';
  const tileValue = query.get('tile');
  const tile = isOneOf(TILE_IDS, tileValue) ? tileValue : null;
  const sortValue = query.get('sort');
  let sort: SortKey = isOneOf(SORT_KEYS, sortValue) ? sortValue : 'next';
  if (!settings.canSeeMoney && sortOption(sort).money === true) {
    sort = 'next';
  }
  const dirValue = query.get('dir');
  const dir: 1 | -1 = dirValue === '-1' ? -1 : dirValue === '1' ? 1 : defaultDirection(sort);
  return { who, show: tile === null ? show : 'all', tile, sort, dir };
}

// Only what differs from the default goes in the URL, so the plain address stays plain.
export function serializeListState(state: ListState): string {
  const query = new URLSearchParams();
  if (state.who !== null) {
    query.set('who', state.who);
  }
  if (state.tile !== null) {
    query.set('tile', state.tile);
  } else if (state.show !== 'open') {
    query.set('show', state.show);
  }
  if (state.sort !== 'next') {
    query.set('sort', state.sort);
  }
  if (state.dir !== defaultDirection(state.sort)) {
    query.set('dir', String(state.dir));
  }
  const text = query.toString();
  return text === '' ? '' : `?${text}`;
}

export function toggleSort(state: ListState, key: SortKey): ListState {
  return state.sort === key
    ? { ...state, dir: state.dir === 1 ? -1 : 1 }
    : { ...state, sort: key, dir: defaultDirection(key) };
}

// ---- filtering and counting ----

export interface Context {
  today: string;
  timeZone: string;
  who: string | null;
}

export function makeContext(now: Date, timeZone: string, who: string | null): Context {
  return { today: todayOnBoat(now, timeZone), timeZone, who };
}

function isMine(task: TaskSummary, who: string | null): boolean {
  return who === null || task.assignedTo === who;
}

// The assignee filter keeps projects with at least one task for that person.
export function forWho(summaries: readonly ProjectSummary[], who: string | null): ProjectSummary[] {
  return who === null
    ? [...summaries]
    : summaries.filter((summary) => summary.tasks.some((task) => task.assignedTo === who));
}

export function openTasksFor(summary: ProjectSummary, who: string | null): TaskSummary[] {
  return summary.tasks.filter((task) => task.status !== 'Done' && isMine(task, who));
}

// The earliest open task with a due date, for the person chosen (if any).
export function nextTask(summary: ProjectSummary, ctx: Context): TaskSummary | null {
  if (!isOpen(summary.project)) {
    return null;
  }
  const dated = openTasksFor(summary, ctx.who).filter((task) => task.dueDate !== null);
  dated.sort((left, right) =>
    boatDay(left.dueDate ?? '', ctx.timeZone).localeCompare(
      boatDay(right.dueDate ?? '', ctx.timeZone),
    ),
  );
  return dated[0] ?? null;
}

export function overdueTasks(summary: ProjectSummary, ctx: Context): TaskSummary[] {
  return summary.tasks.filter(
    (task) =>
      isMine(task, ctx.who) &&
      taskTiming(task, summary.project, ctx.today, ctx.timeZone)?.kind === 'overdue',
  );
}

export interface TileDefinition {
  id: TileId;
  label: string;
  sub?: string;
  alert?: boolean;
  test: (summary: ProjectSummary, ctx: Context) => boolean;
}

export const TILES: readonly TileDefinition[] = [
  {
    id: 'active',
    label: 'Active',
    sub: 'In progress or testing',
    test: (summary) => isActive(summary.project),
  },
  { id: 'planned', label: 'Planned', test: (summary) => summary.project.status === 'Planned' },
  {
    id: 'blocked',
    label: 'Blocked',
    sub: 'Parts or other reasons',
    test: (summary) => summary.project.status === 'Blocked',
  },
  {
    id: 'high',
    label: 'High priority',
    sub: 'Still open',
    test: (summary) => isOpen(summary.project) && summary.project.priority === 'High',
  },
  {
    id: 'complete',
    label: 'Completed',
    test: (summary) => summary.project.status === 'Complete',
  },
  {
    id: 'overdue',
    label: 'Overdue tasks',
    alert: true,
    test: (summary, ctx) => overdueTasks(summary, ctx).length > 0,
  },
];

export interface TileCount {
  id: TileId;
  label: string;
  count: number;
  sub: string;
  alert: boolean;
}

export function tileCounts(summaries: readonly ProjectSummary[], ctx: Context): TileCount[] {
  const pool = forWho(summaries, ctx.who);
  return TILES.map((tile) => {
    const matching = pool.filter((summary) => tile.test(summary, ctx));
    if (tile.id === 'overdue') {
      const tasks = matching.reduce((sum, summary) => sum + overdueTasks(summary, ctx).length, 0);
      return {
        id: tile.id,
        label: tile.label,
        count: tasks,
        sub: `In ${plural(matching.length, 'project')}`,
        alert: true,
      };
    }
    return {
      id: tile.id,
      label: tile.label,
      count: matching.length,
      sub: tile.sub ?? '',
      alert: tile.alert === true,
    };
  });
}

export interface MoneyTotals {
  budget: number;
  spent: number;
  left: number;
  percentSpent: number;
  currency: string;
}

// Open projects only; null when nothing carries money (Crew always get null from the API).
export function moneyTotals(summaries: readonly ProjectSummary[]): MoneyTotals | null {
  const withMoney = summaries.filter(
    (summary) => isOpen(summary.project) && summary.project.money !== null,
  );
  if (withMoney.length === 0) {
    return null;
  }
  const budget = withMoney.reduce((sum, s) => sum + toNumber(s.project.money?.budget), 0);
  const spent = withMoney.reduce((sum, s) => sum + toNumber(s.project.money?.actualCost), 0);
  return {
    budget,
    spent,
    left: budget - spent,
    percentSpent: budget > 0 ? Math.round((spent / budget) * 100) : 0,
    currency: withMoney[0]?.project.money?.currency ?? 'USD',
  };
}

export function formatMoney(amount: number, currency: string): string {
  return new Intl.NumberFormat('en-US', {
    style: 'currency',
    currency,
    maximumFractionDigits: 0,
  }).format(amount);
}

function sortValue(summary: ProjectSummary, key: SortKey, ctx: Context): string | number {
  const { project } = summary;
  switch (key) {
    case 'next': {
      const dueDate = nextTask(summary, ctx)?.dueDate ?? null;
      return dueDate === null ? '9999' : boatDay(dueDate, ctx.timeZone);
    }
    case 'due':
      return project.dueDate === null ? '9999' : boatDay(project.dueDate, ctx.timeZone);
    case 'title':
      return project.title.toLocaleLowerCase('en-US');
    case 'status':
      return STATUS_ORDER.indexOf(project.status);
    case 'priority':
      return PRIORITY_RANK[project.priority];
    case 'tasks':
      return summary.tasks.length === 0 ? 0 : doneCount(summary.tasks) / summary.tasks.length;
    case 'updated':
      return Date.parse(summary.lastActivity);
    case 'budget':
      return toNumber(project.money?.budget);
  }
}

function compare(left: string | number, right: string | number): number {
  if (typeof left === 'number' && typeof right === 'number') {
    return left - right;
  }
  return String(left).localeCompare(String(right));
}

// Ties fall back to priority, then title, so the order never depends on the API's.
export function visibleProjects(
  summaries: readonly ProjectSummary[],
  state: ListState,
  ctx: Context,
): ProjectSummary[] {
  let list = forWho(summaries, ctx.who);
  const tile = TILES.find((item) => item.id === state.tile);
  if (tile !== undefined) {
    list = list.filter((summary) => tile.test(summary, ctx));
  } else if (state.show === 'open') {
    list = list.filter((summary) => isOpen(summary.project));
  } else if (state.show !== 'all') {
    list = list.filter((summary) => summary.project.status === state.show);
  }
  const key = state.sort;
  return list.sort(
    (left, right) =>
      compare(sortValue(left, key, ctx), sortValue(right, key, ctx)) * state.dir ||
      PRIORITY_RANK[left.project.priority] - PRIORITY_RANK[right.project.priority] ||
      left.project.title.localeCompare(right.project.title),
  );
}

// How many projects "Recently updated" lists.
const RECENT_COUNT = 5;

export function recentlyUpdated(
  summaries: readonly ProjectSummary[],
  who: string | null,
): ProjectSummary[] {
  return forWho(summaries, who)
    .sort((left, right) => Date.parse(right.lastActivity) - Date.parse(left.lastActivity))
    .slice(0, RECENT_COUNT);
}

// ---- people: from the settings, never hard-coded (the people list from sign-ins, through the API) ----

export interface Assignee {
  // Opaque: compare it, never show it or read meaning into it.
  key: string;
  name: string;
}

// The one place the settings' people are read, so a change in the response's shape is one line here.
export function assigneesOf(settings: Settings): Assignee[] {
  return settings.assignees.map((person) => ({ key: person.key, name: person.name }));
}

export const FORMER_MEMBER = 'Former member';

export function assigneeTone(settings: Settings, key: string | null): number {
  return Math.max(
    0,
    assigneesOf(settings).findIndex((person) => person.key === key),
  );
}

// A key no longer in the list (someone whose role was removed) shows the name the API sent, if any.
export function assigneeName(
  settings: Settings,
  key: string | null,
  sentName: string | null = null,
): string | null {
  if (key === null) {
    return null;
  }
  return (
    assigneesOf(settings).find((person) => person.key === key)?.name ?? sentName ?? FORMER_MEMBER
  );
}

// The task's own copy of its assignee's name (assignedToName), for someone no longer in the list.
export function taskAssigneeName(settings: Settings, task: TaskSummary): string | null {
  return assigneeName(
    settings,
    task.assignedTo,
    task.assignedToName !== null && task.assignedToName !== '' ? task.assignedToName : null,
  );
}

// ---- the boat's time zone (Q3) ----

function isTimeZone(value: string): boolean {
  try {
    new Intl.DateTimeFormat('en-US', { timeZone: value });
    return true;
  } catch {
    return false;
  }
}

// From the settings; before they load, or if the zone isn't a real one, the fallback.
export function boatTimeZoneOf(settings: Settings | null): string {
  const sent = settings?.boatTimeZone ?? '';
  return sent !== '' && isTimeZone(sent) ? sent : BOAT_TIME_ZONE_FALLBACK;
}

// ---- money attachments (decisions #36, #40) ----

// The API leaves receipts and invoices out for Crew; the page drops them too, as it does `money`.
export function visibleAttachments(note: Note, canSeeMoney: boolean): Attachment[] {
  return canSeeMoney ? note.attachments : note.attachments.filter((item) => !item.isMoney);
}

export function visibleNote(note: Note, canSeeMoney: boolean): Note {
  return { ...note, attachments: visibleAttachments(note, canSeeMoney) };
}

// ---- only the latest answer counts ----

export interface RequestSequence {
  // Starts a request; the returned check is true only while no later request has started.
  start: () => () => boolean;
}

export function createRequestSequence(): RequestSequence {
  let latest = 0;
  return {
    start: () => {
      latest += 1;
      const mine = latest;
      return () => mine === latest;
    },
  };
}

// ---- moving between the list and a project, keeping the list as it was ----

export const LIST_PATH = '/logbook/';
export const PROJECT_PATH = '/logbook/project/';
export const LIST_RETURN_KEY = 'nasha-logbook-list';

export interface ListReturn {
  search: string;
  scrollY: number;
  projectId: string;
}

export function projectHref(projectId: string): string {
  return `${PROJECT_PATH}?id=${encodeURIComponent(projectId)}`;
}

export function parseListReturn(raw: string | null): ListReturn | null {
  if (raw === null) {
    return null;
  }
  try {
    const value: unknown = JSON.parse(raw);
    if (typeof value !== 'object' || value === null) {
      return null;
    }
    const { search, scrollY, projectId } = value as Record<string, unknown>;
    if (
      typeof search !== 'string' ||
      typeof scrollY !== 'number' ||
      typeof projectId !== 'string'
    ) {
      return null;
    }
    // Only our own query strings come back, never a path or another origin.
    return { search: search.startsWith('?') ? search : '', scrollY, projectId };
  } catch {
    return null;
  }
}

export function listHref(saved: ListReturn | null): string {
  return `${LIST_PATH}${saved?.search ?? ''}`;
}
