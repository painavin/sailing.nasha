/*
 * Module Name
 *
 *      model.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 8
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/logbook/logbook.md section 5
 *
 * Abstract
 *
 *      The landing page's rules, kept out of the islands so Vitest can test
 *      them: the count tiles, the one list pane and its view, the assignee
 *      filter, sorting, overdue, and the list state kept in the URL (prototype
 *      D, site-design section 8 and logbook section 6).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  toNumber,
  type Attachment,
  type Dashboard,
  type Note,
  type Pane,
  type Project,
  type ProjectKind,
  type ProjectPriority,
  type ProjectStatus,
  type ProjectSummary,
  type ProjectView,
  type Settings,
  type TaskSummary,
  type TaskStatus,
} from './logbook-api';
import {
  PROJECT_SCOPE,
  scopeParams,
  statusLabel,
  wordsFor,
  type ListScope,
} from './kind';
import {
  BOAT_TIME_ZONE_FALLBACK,
  boatDay,
  daysBetween,
  formatDay,
  todayOnBoat,
} from './time';

export const STATUS_LABELS: Record<ProjectStatus, string> = {
  Planned: 'Planned',
  Active: 'Active',
  Blocked: 'Blocked',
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

const PRIORITY_RANK: Record<ProjectPriority, number> = {
  High: 0,
  Normal: 1,
  Low: 2,
};
const TASK_ORDER: Record<TaskStatus, number> = {
  InProgress: 0,
  Blocked: 1,
  ToDo: 2,
  Done: 3,
};
const STATUS_ORDER: ProjectStatus[] = [
  'Planned',
  'Active',
  'Blocked',
  'Complete',
  'Cancelled',
];

// How soon "Due in N days" shows; later dates show no tag.
const SOON_DAYS = 7;

export function isOpen(project: Project): boolean {
  return project.status !== 'Complete' && project.status !== 'Cancelled';
}

export function isActive(project: Project): boolean {
  return project.status === 'Active';
}

export interface Timing {
  kind: 'overdue' | 'today' | 'soon';
  text: string;
}

export function plural(count: number, one: string, many = `${one}s`): string {
  return `${String(count)} ${count === 1 ? one : many}`;
}

// Same rule and look for tasks and projects: overdue, due today, or due within
// a week.
export function timingFor(
  dueIso: string | null,
  today: string,
  timeZone: string,
): Timing | null {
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
    return {
      kind: 'soon',
      text: days === 1 ? 'Due tomorrow' : `Due in ${String(days)} days`,
    };
  }
  return null;
}

export function projectTiming(
  project: Project,
  today: string,
  timeZone: string,
): Timing | null {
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

export const TILE_IDS = [
  'active',
  'planned',
  'blocked',
  'high',
  'overdue',
  'complete',
  'cancelled',
] as const;
export type TileId = (typeof TILE_IDS)[number];

export interface ListState {
  // An assignee key from settings, or null for everyone. It narrows the
  // projects already loaded.
  who: string | null;
  // The count tile that picks the list; null is the default, open projects.
  tile: TileId | null;
  // Null keeps the server's order; a key sorts the loaded projects.
  sort: SortKey | null;
  dir: 1 | -1;
}

export const DEFAULT_LIST_STATE: ListState = {
  who: null,
  tile: null,
  sort: null,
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

// Sorting by money is offered only to those who may see it.
// A job has no budget and no "next task" column.
export function sortOptions(
  canSeeMoney: boolean,
  kind: ProjectKind = 'Project',
): SortOption[] {
  const jobs = kind === 'Maintenance';
  return SORT_OPTIONS.filter(
    (option) =>
      !(option.money === true && (!canSeeMoney || jobs)) &&
      !(option.key === 'next' && jobs),
  ).map((option) =>
    jobs && option.key === 'title' ? { ...option, label: 'Job' } : option,
  );
}

function sortOption(key: SortKey): SortOption {
  return (
    SORT_OPTIONS.find((option) => option.key === key) ?? {
      key: 'next',
      label: 'Next task',
    }
  );
}

export function defaultDirection(key: SortKey | null): 1 | -1 {
  return key !== null && sortOption(key).descending === true ? -1 : 1;
}

function isOneOf<T extends string>(
  values: readonly T[],
  value: string | null,
): value is T {
  return value !== null && (values as readonly string[]).includes(value);
}

// Links written before logbook section 6 carried `show=<status>`; each maps to
// the tile that holds that status. `show=open`, `show=all` and anything else is
// the default list.
const OLD_SHOW_TILES: Readonly<Record<string, TileId>> = {
  Planned: 'planned',
  Blocked: 'blocked',
  Complete: 'complete',
  Cancelled: 'cancelled',
  Active: 'active',
  // The retired status words still open the Active tile.
  InProgress: 'active',
  Testing: 'active',
};

// The tile the URL names (`tile` wins over an old `show`); anything unknown is
// the default.
export function parseView(search: string): Pick<ListState, 'tile'> {
  const query = new URLSearchParams(search);
  const tileValue = query.get('tile');
  if (isOneOf(TILE_IDS, tileValue)) {
    return { tile: tileValue };
  }
  const showValue = query.get('show');
  return {
    tile:
      showValue !== null && Object.hasOwn(OLD_SHOW_TILES, showValue)
        ? (OLD_SHOW_TILES[showValue] ?? null)
        : null,
  };
}

// Anything unknown in the URL falls back to the default, so an old or edited
// link still opens.
export function parseListState(search: string, settings: Settings): ListState {
  const query = new URLSearchParams(search);
  const whoKey = query.get('who');
  const who = assigneesOf(settings).some((person) => person.key === whoKey)
    ? whoKey
    : null;
  const sortValue = query.get('sort');
  let sort: SortKey | null = isOneOf(SORT_KEYS, sortValue) ? sortValue : null;
  if (
    sort !== null &&
    !settings.canSeeMoney &&
    sortOption(sort).money === true
  ) {
    sort = null;
  }
  const dirValue = query.get('dir');
  const dir: 1 | -1 =
    dirValue === '-1' ? -1 : dirValue === '1' ? 1 : defaultDirection(sort);
  return { who, ...parseView(search), sort, dir: sort === null ? 1 : dir };
}

// Only what differs from the default goes in the URL, so the plain address
// stays plain.
export function serializeListState(
  state: ListState,
  scope: ListScope = PROJECT_SCOPE,
): string {
  const query = scopeParams(scope);
  if (state.who !== null) {
    query.set('who', state.who);
  }
  if (state.tile !== null) {
    query.set('tile', state.tile);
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

export function makeContext(
  now: Date,
  timeZone: string,
  who: string | null,
): Context {
  return { today: todayOnBoat(now, timeZone), timeZone, who };
}

function isMine(task: TaskSummary, who: string | null): boolean {
  return who === null || task.assignedTo === who;
}

// The assignee filter keeps projects assigned to that person or with at least
// one task for them.
export function forWho(
  summaries: readonly ProjectSummary[],
  who: string | null,
): ProjectSummary[] {
  return who === null
    ? [...summaries]
    : summaries.filter(
        (summary) =>
          summary.project.assignedTo === who ||
          summary.tasks.some((task) => task.assignedTo === who),
      );
}

export function openTasksFor(
  summary: ProjectSummary,
  who: string | null,
): TaskSummary[] {
  return summary.tasks.filter(
    (task) => task.status !== 'Done' && isMine(task, who),
  );
}

// The earliest open task with a due date, for the person chosen (if any).
export function nextTask(
  summary: ProjectSummary,
  ctx: Context,
): TaskSummary | null {
  if (!isOpen(summary.project)) {
    return null;
  }
  const dated = openTasksFor(summary, ctx.who).filter(
    (task) => task.dueDate !== null,
  );
  dated.sort((left, right) =>
    boatDay(left.dueDate ?? '', ctx.timeZone).localeCompare(
      boatDay(right.dueDate ?? '', ctx.timeZone),
    ),
  );
  return dated[0] ?? null;
}

export function overdueTasks(
  summary: ProjectSummary,
  ctx: Context,
): TaskSummary[] {
  return summary.tasks.filter(
    (task) =>
      isMine(task, ctx.who) &&
      taskTiming(task, summary.project, ctx.today, ctx.timeZone)?.kind ===
        'overdue',
  );
}

// ---- the one list pane ----

// What the server is asked for: the tile's set, else the open projects.
export function viewOf(state: Pick<ListState, 'tile'>): ProjectView {
  return TILES.find((item) => item.id === state.tile)?.view ?? 'Open';
}

// What the pane is called in announcements.
export function viewLabel(
  state: Pick<ListState, 'tile'>,
  kind: ProjectKind = 'Project',
): string {
  const tile = TILES.find((item) => item.id === state.tile);
  if (tile === undefined) {
    return `Open ${wordsFor(kind).many}`;
  }
  return tile.id === 'cancelled' ? statusLabel('Cancelled', kind) : tile.label;
}

// "10 of 87 shown" under a pane that has more to load; the total is the
// server's, never the number loaded.
export function shownText(pane: Pane): string {
  return `${String(pane.items.length)} of ${String(pane.total)} shown`;
}

// What the live region says after a load: "10 more loaded in Completed. 20 of
// 87 shown."
export function loadedAnnouncement(
  before: Pane,
  after: Pane,
  label: string,
): string {
  const added = after.items.length - before.items.length;
  return `${String(added)} more loaded in ${label}. ${shownText(after)}.`;
}

// The loaded projects the person's filter leaves, in the chosen order (the
// server's when none).
export function visibleInPane(
  pane: Pane,
  state: ListState,
  ctx: Context,
): ProjectSummary[] {
  const list = forWho(pane.items, ctx.who);
  const key = state.sort;
  if (key === null) {
    return list;
  }
  return list.sort(
    (left, right) =>
      compare(sortValue(left, key, ctx), sortValue(right, key, ctx)) *
        state.dir ||
      PRIORITY_RANK[left.project.priority] -
        PRIORITY_RANK[right.project.priority] ||
      left.project.title.localeCompare(right.project.title),
  );
}

// ---- the at-a-glance tiles, from the dashboard's accurate counts ----

export interface TileDefinition {
  id: TileId;
  label: string;
  sub?: string;
  alert?: boolean;
  // Closed work that isn't a result: drawn quieter than the rest.
  muted?: boolean;
  panel: Dashboard['panels'][number]['panel'];
  // The view of the list this tile picks: its set, with the count the dashboard
  // sends for the panel.
  view: ProjectView;
}

export const TILES: readonly TileDefinition[] = [
  {
    id: 'active',
    label: 'Active',
    panel: 'Active',
    view: 'Active',
  },
  { id: 'planned', label: 'Planned', panel: 'Planned', view: 'Planned' },
  {
    id: 'blocked',
    label: 'Blocked',
    sub: 'Parts or other reasons',
    panel: 'Blocked',
    view: 'Blocked',
  },
  {
    id: 'high',
    label: 'High priority',
    sub: 'Still open',
    panel: 'HighPriority',
    view: 'HighPriority',
  },
  {
    id: 'overdue',
    label: 'Overdue tasks',
    alert: true,
    panel: 'OverdueTasks',
    view: 'Overdue',
  },
  { id: 'complete', label: 'Completed', panel: 'Completed', view: 'Completed' },
  {
    id: 'cancelled',
    label: 'Cancelled',
    muted: true,
    panel: 'Cancelled',
    view: 'Cancelled',
  },
];

export interface TileCount {
  id: TileId;
  label: string;
  count: number;
  sub: string;
  alert: boolean;
  muted: boolean;
}

// The Projects page's card: the next open renewals, from the dashboard.
export function nextRenewals(dashboard: Dashboard): Project[] {
  return dashboard.nextRenewals ?? [];
}

// "12 Mar · in 5 days", "today" or "3 days overdue" for a renewal's due date.
export function renewalDueText(
  project: Project,
  now: Date,
  timeZone: string,
): string {
  const today = todayOnBoat(now, timeZone);
  if (project.dueDate === null) {
    return 'No due date';
  }
  const days = daysBetween(today, boatDay(project.dueDate, timeZone));
  const when =
    days === 0
      ? 'today'
      : days > 0
        ? `in ${plural(days, 'day')}`
        : `${plural(-days, 'day')} overdue`;
  return `${formatDay(project.dueDate, timeZone, now)} · ${when}`;
}

// Counts for the whole vessel, whoever Tasks for names: the server can't narrow
// them to a person. A tile's count is the total of the list it picks, except
// Overdue tasks, which counts tasks (the list holds their projects).
export function tileCounts(
  dashboard: Dashboard,
  kind: ProjectKind = 'Project',
): TileCount[] {
  const words = wordsFor(kind);
  return TILES.map((tile) => {
    const total = toNumber(
      dashboard.panels.find((panel) => panel.panel === tile.panel)?.total,
    );
    // For jobs the Overdue panel lists the overdue jobs themselves.
    if (kind === 'Maintenance' && tile.id === 'overdue') {
      return {
        id: tile.id,
        label: words.overdue,
        count: total,
        sub: '',
        alert: true,
        muted: false,
      };
    }
    if (kind === 'Maintenance' && tile.id === 'cancelled') {
      return {
        id: tile.id,
        label: statusLabel('Cancelled', kind),
        count: total,
        sub: '',
        alert: false,
        muted: true,
      };
    }
    return tile.id === 'overdue'
      ? {
          id: tile.id,
          label: tile.label,
          count: toNumber(dashboard.overdueTaskCount),
          sub: `In ${plural(total, 'project')}`,
          alert: true,
          muted: false,
        }
      : {
          id: tile.id,
          label: tile.label,
          count: total,
          sub: tile.sub ?? '',
          alert: tile.alert === true,
          muted: tile.muted === true,
        };
  });
}

// One section of the money card: budgeted projects (budget, spent, left)
// and spending on projects without a budget, which stays out of spent and left.
export interface MoneySection {
  budget: number;
  spent: number;
  left: number;
  percentSpent: number;
  spentWithoutBudget: number;
}

// Open projects are the top-level figures; Complete projects are `completed`.
// Cancelled projects are in neither (the server leaves them out).
export interface MoneyTotals extends MoneySection {
  currency: string;
  completed: MoneySection;
}

function moneySection(
  budgetValue: number | string | undefined,
  spentValue: number | string | undefined,
  withoutBudgetValue: number | string | undefined,
): MoneySection {
  const budget = toNumber(budgetValue);
  const spent = toNumber(spentValue);
  return {
    budget,
    spent,
    left: budget - spent,
    percentSpent: budget > 0 ? Math.round((spent / budget) * 100) : 0,
    spentWithoutBudget: toNumber(withoutBudgetValue),
  };
}

// A section has something to draw when it has a budget or unbudgeted spending.
export function hasMoney(section: MoneySection): boolean {
  return section.budget > 0 || section.spentWithoutBudget > 0;
}

// Everything spent in a section, budgeted and not.
export function sectionSpent(section: MoneySection): number {
  return section.spent + section.spentWithoutBudget;
}

// One row per currency, from the dashboard (null for Crew: the API sends no
// money).
export function moneyTotals(dashboard: Dashboard): MoneyTotals[] {
  return (dashboard.money ?? []).map((entry) => ({
    ...moneySection(entry.budget, entry.spent, entry.spentWithoutBudget),
    currency: entry.currency,
    completed: moneySection(
      entry.completedBudget,
      entry.completedSpent,
      entry.completedSpentWithoutBudget,
    ),
  }));
}

export function formatMoney(
  amount: number,
  currency: string,
  maximumFractionDigits = 0,
): string {
  return new Intl.NumberFormat('en-US', {
    style: 'currency',
    currency,
    maximumFractionDigits,
  }).format(amount);
}

function sortValue(
  summary: ProjectSummary,
  key: SortKey,
  ctx: Context,
): string | number {
  const { project } = summary;
  switch (key) {
    case 'next': {
      const dueDate = nextTask(summary, ctx)?.dueDate ?? null;
      return dueDate === null ? '9999' : boatDay(dueDate, ctx.timeZone);
    }
    case 'due':
      return project.dueDate === null
        ? '9999'
        : boatDay(project.dueDate, ctx.timeZone);
    case 'title':
      return project.title.toLocaleLowerCase('en-US');
    case 'status':
      return STATUS_ORDER.indexOf(project.status);
    case 'priority':
      return PRIORITY_RANK[project.priority];
    case 'tasks':
      return summary.tasks.length === 0
        ? 0
        : doneCount(summary.tasks) / summary.tasks.length;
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

// The dashboard's newest-updated projects, which are right across the whole
// vessel; with Tasks for chosen only the loaded projects can be narrowed to the
// person, so it comes from those.
export function recentlyUpdated(
  dashboard: Dashboard,
  pane: Pane,
  who: string | null,
): RecentProject[] {
  const fromList =
    who === null
      ? (
          dashboard.panels.find((panel) => panel.panel === 'RecentlyUpdated')
            ?.projects ?? []
        ).map((project) => ({ project, lastActivity: project.updatedAt }))
      : forWho(pane.items, who)
          .map((summary) => ({
            project: summary.project,
            lastActivity: summary.lastActivity,
          }))
          .sort(
            (left, right) =>
              Date.parse(right.lastActivity) - Date.parse(left.lastActivity),
          );
  return fromList.slice(0, RECENT_COUNT);
}

// ---- people: from the settings, never hard-coded (the people list from
// sign-ins, through the API) ----

export interface Assignee {
  // Opaque: compare it, never show it or read meaning into it.
  key: string;
  name: string;
}

// The one place the settings' people are read, so a change in the response's
// shape is one line here.
export function assigneesOf(settings: Settings): Assignee[] {
  return settings.assignees.map((person) => ({
    key: person.key,
    name: person.name,
  }));
}

export const UNKNOWN_MEMBER = 'Unknown member';

export function assigneeTone(settings: Settings, key: string | null): number {
  return Math.max(
    0,
    assigneesOf(settings).findIndex((person) => person.key === key),
  );
}

// A key no longer in the list (someone whose role was removed) shows the name
// the API sent, if any.
export function assigneeName(
  settings: Settings,
  key: string | null,
  sentName: string | null = null,
): string | null {
  if (key === null) {
    return null;
  }
  return (
    assigneesOf(settings).find((person) => person.key === key)?.name ??
    sentName ??
    UNKNOWN_MEMBER
  );
}

// The project's assignee, with the API's name for someone no longer in the
// list.
export function projectAssigneeName(
  settings: Settings,
  project: Project,
): string | null {
  return assigneeName(
    settings,
    project.assignedTo,
    project.assignedToName !== null && project.assignedToName !== ''
      ? project.assignedToName
      : null,
  );
}

// The task's own copy of its assignee's name (assignedToName), for someone no
// longer in the list.
export function taskAssigneeName(
  settings: Settings,
  task: TaskSummary,
): string | null {
  return assigneeName(
    settings,
    task.assignedTo,
    task.assignedToName !== null && task.assignedToName !== ''
      ? task.assignedToName
      : null,
  );
}

// ---- the boat's time zone ----

function isTimeZone(value: string): boolean {
  try {
    new Intl.DateTimeFormat('en-US', { timeZone: value });
    return true;
  } catch {
    return false;
  }
}

// From the settings; before they load, or if the zone isn't a real one, the
// fallback.
export function boatTimeZoneOf(settings: Settings | null): string {
  const sent = settings?.boatTimeZone ?? '';
  return sent !== '' && isTimeZone(sent) ? sent : BOAT_TIME_ZONE_FALLBACK;
}

// ---- money attachments ----

// The API leaves receipts and invoices out for Crew; the page drops them too,
// as it does `money`.
export function visibleAttachments(
  note: Note,
  canSeeMoney: boolean,
): Attachment[] {
  return canSeeMoney
    ? note.attachments
    : note.attachments.filter((item) => !item.isMoney);
}

export function visibleNote(note: Note, canSeeMoney: boolean): Note {
  // A note's cost is Money-area data too.
  return {
    ...note,
    cost: canSeeMoney ? (note.cost ?? null) : null,
    attachments: visibleAttachments(note, canSeeMoney),
  };
}

// ---- only the latest answer counts ----

export interface RequestSequence {
  // Starts a request; the returned check is true only while no later request
  // has started.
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
  // How many projects of the pane were loaded, so coming back reloads as far as
  // the person had got.
  loaded: number;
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
    const { search, scrollY, projectId, loaded } = value as Record<
      string,
      unknown
    >;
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

// Only a whole number comes back from storage, however it was written.
function parseLoaded(value: unknown): number {
  return typeof value === 'number' && Number.isInteger(value) && value > 0
    ? value
    : 0;
}

export function listHref(saved: ListReturn | null): string {
  return `${LIST_PATH}${saved?.search ?? ''}`;
}
