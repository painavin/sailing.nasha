// The landing page's rules, kept out of the islands so Vitest can test them: the sections and their
// counts, the assignee filter, sorting, overdue, and the list state kept in the URL (prototype D,
// decisions #41 and #44).
import {
  toNumber,
  type Attachment,
  type Dashboard,
  type Note,
  type Project,
  type ProjectPriority,
  type ProjectStatus,
  type ProjectSummary,
  type Section,
  type SectionId,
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

export interface ListState {
  // An assignee key from settings, or null for everyone. It narrows the projects already loaded (decision #44).
  who: string | null;
  // Null keeps each section in the order the server sent; a key sorts the loaded projects of every section.
  sort: SortKey | null;
  dir: 1 | -1;
}

export const DEFAULT_LIST_STATE: ListState = { who: null, sort: null, dir: 1 };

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

export function defaultDirection(key: SortKey | null): 1 | -1 {
  return key !== null && sortOption(key).descending === true ? -1 : 1;
}

function isOneOf<T extends string>(values: readonly T[], value: string | null): value is T {
  return value !== null && (values as readonly string[]).includes(value);
}

// Anything unknown in the URL falls back to the default, so an old or edited link (with the old `show`
// and `tile`) still opens.
export function parseListState(search: string, settings: Settings): ListState {
  const query = new URLSearchParams(search);
  const whoKey = query.get('who');
  const who = assigneesOf(settings).some((person) => person.key === whoKey) ? whoKey : null;
  const sortValue = query.get('sort');
  let sort: SortKey | null = isOneOf(SORT_KEYS, sortValue) ? sortValue : null;
  if (sort !== null && !settings.canSeeMoney && sortOption(sort).money === true) {
    sort = null;
  }
  const dirValue = query.get('dir');
  const dir: 1 | -1 = dirValue === '-1' ? -1 : dirValue === '1' ? 1 : defaultDirection(sort);
  return { who, sort, dir: sort === null ? 1 : dir };
}

// Only what differs from the default goes in the URL, so the plain address stays plain.
export function serializeListState(state: ListState): string {
  const query = new URLSearchParams();
  if (state.who !== null) {
    query.set('who', state.who);
  }
  if (state.sort !== null) {
    query.set('sort', state.sort);
    if (state.dir !== defaultDirection(state.sort)) {
      query.set('dir', String(state.dir));
    }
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

// ---- the sections (decision #44) ----

export const SECTION_IDS: readonly SectionId[] = [
  'Blocked',
  'Active',
  'HighPriority',
  'Planned',
  'Completed',
];

export const SECTION_LABELS: Record<SectionId, { label: string; hint: string }> = {
  Blocked: { label: 'Blocked', hint: 'Waiting for parts or something else' },
  Active: { label: 'Active', hint: 'In progress or testing' },
  HighPriority: { label: 'High priority', hint: 'Planned, high priority' },
  Planned: { label: 'Planned', hint: 'Planned, not high priority' },
  Completed: { label: 'Completed', hint: 'Complete and cancelled' },
};

// "Completed (87)": the server's total, which is right however few are loaded.
export function sectionHeading(section: Section): string {
  return `${SECTION_LABELS[section.id].label} (${String(section.total)})`;
}

export function totalProjects(sections: readonly Section[]): number {
  return sections.reduce((sum, section) => sum + section.total, 0);
}

export function loadedSummaries(sections: readonly Section[]): ProjectSummary[] {
  return sections.flatMap((section) => section.items);
}

// "10 of 87 shown" under a section that has more to load.
export function shownText(section: Section): string {
  return `${String(section.items.length)} of ${String(section.total)} shown`;
}

// What the live region says after a load: "10 more loaded in Completed. 20 of 87 shown."
export function loadedAnnouncement(before: Section, after: Section): string {
  const added = after.items.length - before.items.length;
  return `${String(added)} more loaded in ${SECTION_LABELS[after.id].label}. ${shownText(after)}.`;
}

// The sections the person's filter leaves, and how many projects of each it hides.
export function visibleInSection(
  section: Section,
  state: ListState,
  ctx: Context,
): ProjectSummary[] {
  const list = forWho(section.items, ctx.who);
  const key = state.sort;
  if (key === null) {
    return list;
  }
  return list.sort(
    (left, right) =>
      compare(sortValue(left, key, ctx), sortValue(right, key, ctx)) * state.dir ||
      PRIORITY_RANK[left.project.priority] - PRIORITY_RANK[right.project.priority] ||
      left.project.title.localeCompare(right.project.title),
  );
}

// ---- the at-a-glance tiles, from the dashboard's accurate counts ----

export interface TileDefinition {
  id: string;
  label: string;
  sub?: string;
  alert?: boolean;
  panel: Dashboard['panels'][number]['panel'];
  // The section its count jumps to; none for overdue tasks.
  section: SectionId | null;
}

export const TILES: readonly TileDefinition[] = [
  {
    id: 'active',
    label: 'Active',
    sub: 'In progress or testing',
    panel: 'Active',
    section: 'Active',
  },
  { id: 'planned', label: 'Planned', panel: 'Planned', section: 'Planned' },
  {
    id: 'blocked',
    label: 'Blocked',
    sub: 'Parts or other reasons',
    panel: 'Blocked',
    section: 'Blocked',
  },
  {
    id: 'high',
    label: 'High priority',
    sub: 'Still open',
    panel: 'HighPriority',
    section: 'HighPriority',
  },
  { id: 'complete', label: 'Completed', panel: 'Completed', section: 'Completed' },
  { id: 'overdue', label: 'Overdue tasks', alert: true, panel: 'OverdueTasks', section: null },
];

export interface TileCount {
  id: string;
  label: string;
  count: number;
  sub: string;
  alert: boolean;
  section: SectionId | null;
}

// Counts for the whole vessel, whoever Tasks for names: the server can't narrow them to a person.
export function tileCounts(dashboard: Dashboard): TileCount[] {
  return TILES.map((tile) => {
    const total = toNumber(dashboard.panels.find((panel) => panel.panel === tile.panel)?.total);
    return tile.id === 'overdue'
      ? {
          id: tile.id,
          label: tile.label,
          count: toNumber(dashboard.overdueTaskCount),
          sub: `In ${plural(total, 'project')}`,
          alert: true,
          section: null,
        }
      : {
          id: tile.id,
          label: tile.label,
          count: total,
          sub: tile.sub ?? '',
          alert: tile.alert === true,
          section: tile.section,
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

// One row per currency, from the dashboard (null for Crew: the API sends no money).
export function moneyTotals(dashboard: Dashboard): MoneyTotals[] {
  return (dashboard.money ?? []).map((entry) => {
    const budget = toNumber(entry.budget);
    const spent = toNumber(entry.actualCost);
    return {
      budget,
      spent,
      left: budget - spent,
      percentSpent: budget > 0 ? Math.round((spent / budget) * 100) : 0,
      currency: entry.currency,
    };
  });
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

// How many projects "Recently updated" lists.
const RECENT_COUNT = 5;

export interface RecentProject {
  project: Project;
  lastActivity: string;
}

// The dashboard's newest-updated projects, which are right across every section; with Tasks for chosen only
// the loaded projects can be narrowed to the person, so it comes from those.
export function recentlyUpdated(
  dashboard: Dashboard,
  sections: readonly Section[],
  who: string | null,
): RecentProject[] {
  const fromList =
    who === null
      ? (dashboard.panels.find((panel) => panel.panel === 'RecentlyUpdated')?.projects ?? []).map(
          (project) => ({ project, lastActivity: project.updatedAt }),
        )
      : forWho(loadedSummaries(sections), who)
          .map((summary) => ({ project: summary.project, lastActivity: summary.lastActivity }))
          .sort((left, right) => Date.parse(right.lastActivity) - Date.parse(left.lastActivity));
  return fromList.slice(0, RECENT_COUNT);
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
  // How many of each section were loaded, so coming back reloads as far as the person had got.
  loaded: Partial<Record<SectionId, number>>;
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
    const { search, scrollY, projectId, loaded } = value as Record<string, unknown>;
    if (
      typeof search !== 'string' ||
      typeof scrollY !== 'number' ||
      typeof projectId !== 'string'
    ) {
      return null;
    }
    // Only our own query strings come back, never a path or another origin.
    return {
      search: search.startsWith('?') ? search : '',
      scrollY,
      projectId,
      loaded: parseLoaded(loaded),
    };
  } catch {
    return null;
  }
}

// Only known sections and whole numbers come back from storage, however it was written.
function parseLoaded(value: unknown): Partial<Record<SectionId, number>> {
  const loaded: Partial<Record<SectionId, number>> = {};
  if (typeof value === 'object' && value !== null) {
    const entries = value as Record<string, unknown>;
    for (const id of SECTION_IDS) {
      const count = entries[id];
      if (typeof count === 'number' && Number.isInteger(count) && count > 0) {
        loaded[id] = count;
      }
    }
  }
  return loaded;
}

export function listHref(saved: ListReturn | null): string {
  return `${LIST_PATH}${saved?.search ?? ''}`;
}
