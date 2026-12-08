// The logbook landing page (/logbook/): prototype D's count panels, the Tasks-for filter, the
// sortable All projects list and Recently updated. Everything is fetched after sign-in.
import { useCallback, useEffect, useRef, useState, type MouseEvent } from 'react';
import { FailureNote } from './Dialogs';
import type { FailureView } from './forms';
import { Icon } from './Icons';
import type { ApiResult, LogbookApi, Overview, ProjectSummary, Settings } from './logbook-api';
import { toNumber } from './logbook-api';
import {
  DEFAULT_LIST_STATE,
  LIST_RETURN_KEY,
  STATUS_LABELS,
  TILES,
  assigneeName,
  assigneesOf,
  boatTimeZoneOf,
  createRequestSequence,
  defaultDirection,
  doneCount,
  forWho,
  formatMoney,
  makeContext,
  moneyTotals,
  nextTask,
  parseListReturn,
  parseListState,
  plural,
  projectHref,
  projectTiming,
  recentlyUpdated,
  serializeListState,
  sortOptions,
  taskTiming,
  tileCounts,
  toggleSort,
  visibleProjects,
  type Context,
  type ListState,
  type ShowFilter,
  type SortKey,
  type TileId,
} from './model';
import { Bar, PriorityTag, StatusChip, TimingTag } from './Parts';
import { ProjectFormDialog } from './ProjectForm';
import { logbookApi, readFailure, signInWorked } from './session';
import { agoText, formatDay, formatFullDay } from './time';

type Phase =
  | { kind: 'loading' }
  | { kind: 'failed'; failure: FailureView }
  | { kind: 'ready'; overview: Overview };

// More people than this, and the Tasks-for switch wraps on a phone instead of running off the side.
const SWITCH_ONE_LINE_MAX = 3;

export default function LogbookHome({ api: injected }: { api?: LogbookApi }) {
  const [api] = useState<LogbookApi>(() => injected ?? logbookApi());
  const [requests] = useState(createRequestSequence);
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' });
  const [state, setState] = useState<ListState>(DEFAULT_LIST_STATE);
  const [now, setNow] = useState(() => new Date());
  const [creating, setCreating] = useState(false);
  const restored = useRef(false);

  // Only the latest answer is applied, so a slow earlier load can't overwrite a newer one.
  const fetchOverview = useCallback(() => {
    const isLatest = requests.start();
    void api.overview().then(async (result: ApiResult<Overview>) => {
      if (!result.ok) {
        const failure = await readFailure(result);
        if (isLatest()) {
          setPhase({ kind: 'failed', failure });
        }
        return;
      }
      if (!isLatest()) {
        return;
      }
      signInWorked();
      setNow(new Date());
      setState(parseListState(window.location.search, result.data.settings));
      setPhase({ kind: 'ready', overview: result.data });
    });
  }, [api, requests]);

  useEffect(() => {
    fetchOverview();
  }, [fetchOverview]);

  const load = () => {
    setPhase({ kind: 'loading' });
    fetchOverview();
  };

  // The URL follows the list state, so Back, reload and a shared link all show the same list.
  useEffect(() => {
    if (phase.kind !== 'ready') {
      return;
    }
    const search = serializeListState(state);
    if (search !== window.location.search) {
      window.history.replaceState(window.history.state, '', `${window.location.pathname}${search}`);
    }
  }, [phase, state]);

  // Coming back from a project: scroll to where the list was and focus that project's row again.
  useEffect(() => {
    if (phase.kind !== 'ready' || restored.current) {
      return;
    }
    restored.current = true;
    const saved = parseListReturn(sessionStorage.getItem(LIST_RETURN_KEY));
    if (saved?.search !== window.location.search) {
      return;
    }
    sessionStorage.removeItem(LIST_RETURN_KEY);
    window.scrollTo(0, saved.scrollY);
    document
      .querySelector<HTMLElement>(`[data-project-link="${CSS.escape(saved.projectId)}"]`)
      ?.focus({ preventScroll: true });
  }, [phase]);

  const remember = (projectId: string) => {
    sessionStorage.setItem(
      LIST_RETURN_KEY,
      JSON.stringify({ search: window.location.search, scrollY: window.scrollY, projectId }),
    );
  };

  if (phase.kind !== 'ready') {
    return (
      <div className="lb-root lb-wrap">
        <ListHeading
          settings={null}
          state={state}
          now={now}
          timeZone={boatTimeZoneOf(null)}
          count={0}
          onWho={() => undefined}
        />
        {phase.kind === 'loading' ? (
          <p role="status" className="lb-muted">
            Loading the logbook…
          </p>
        ) : (
          <div className="lb-panel lb-pad">
            <FailureNote failure={phase.failure} onReload={load} />
          </div>
        )}
      </div>
    );
  }

  const { settings } = phase.overview;
  const timeZone = boatTimeZoneOf(settings);
  return (
    <div className="lb-root lb-wrap">
      <ProjectsView
        overview={phase.overview}
        state={state}
        now={now}
        timeZone={timeZone}
        onState={setState}
        onOpen={remember}
        onCreate={() => {
          setCreating(true);
        }}
      />
      {settings.canEdit && creating && (
        <ProjectFormDialog
          api={api}
          settings={settings}
          timeZone={timeZone}
          project={null}
          onSaved={(project) => {
            window.location.assign(projectHref(project.id));
          }}
          onClose={() => {
            setCreating(false);
          }}
          onReload={() => {
            setCreating(false);
            load();
          }}
        />
      )}
    </div>
  );
}

interface HeadingProps {
  settings: Settings | null;
  state: ListState;
  now: Date;
  timeZone: string;
  count: number;
  onWho: (who: string | null) => void;
}

function ListHeading({ settings, state, now, timeZone, count, onWho }: HeadingProps) {
  const people = settings === null ? [] : assigneesOf(settings);
  const options = [{ key: null, name: 'Everyone' }, ...people];
  return (
    <div className="lb-head">
      <div>
        <p className="lb-eyebrow eyebrow">Logbook</p>
        <h1 className="lb-h1 display">Projects</h1>
      </div>
      {settings !== null && (
        <div className="lb-head-right">
          <fieldset
            className={
              people.length > SWITCH_ONE_LINE_MAX ? 'lb-seg lb-big lb-seg-many' : 'lb-seg lb-big'
            }
          >
            <legend>Tasks for</legend>
            {options.map((person) => (
              <label key={person.key ?? 'all'}>
                <input
                  type="radio"
                  name="lb-who"
                  value={person.key ?? ''}
                  checked={state.who === person.key}
                  onChange={() => {
                    onWho(person.key);
                  }}
                />
                {person.name}
              </label>
            ))}
          </fieldset>
          <p className="lb-date">
            {todayLine(now, timeZone)} · {plural(count, 'project')}
          </p>
        </div>
      )}
    </div>
  );
}

// "Tuesday 8 Dec 2026", the boat's date today.
export function todayLine(now: Date, timeZone: string): string {
  const weekday = new Intl.DateTimeFormat('en-US', { weekday: 'long', timeZone }).format(now);
  return `${weekday} ${formatFullDay(now.toISOString(), timeZone)}`;
}

interface ViewProps {
  overview: Overview;
  state: ListState;
  now: Date;
  timeZone: string;
  onState: (state: ListState) => void;
  onOpen?: (projectId: string) => void;
  onCreate?: () => void;
}

// What the landing page draws; money only when settings say so (canSeeMoney, decision #36).
export function ProjectsView({
  overview,
  state,
  now,
  timeZone,
  onState,
  onOpen,
  onCreate,
}: ViewProps) {
  const { settings, projects } = overview;
  const ctx = makeContext(now, timeZone, state.who);
  const list = visibleProjects(projects, state, ctx);
  const money = settings.canSeeMoney;
  const person = assigneeName(settings, state.who);
  const tileLabel = TILES.find((tile) => tile.id === state.tile)?.label ?? null;
  const filtering = person !== null || tileLabel !== null;
  const announcement = filtering
    ? [
        `Showing ${plural(list.length, 'project')}`,
        person === null ? null : `with tasks for ${person}`,
        tileLabel,
      ]
        .filter((part) => part !== null)
        .join(' · ')
    : '';

  const setWho = (who: string | null) => {
    onState({ ...state, who, tile: null, show: state.tile === null ? state.show : 'open' });
  };

  return (
    <>
      <ListHeading
        settings={settings}
        state={state}
        now={now}
        timeZone={timeZone}
        count={projects.length}
        onWho={setWho}
      />
      <Tiles summaries={projects} ctx={ctx} state={state} canSeeMoney={money} onState={onState} />
      <div className="lb-split">
        <section className="lb-panel lb-list" aria-labelledby="lb-list-h">
          <div className="lb-panel-head">
            <h2 id="lb-list-h">All projects</h2>
            <label className="lb-ctl">
              Show{' '}
              <select
                value={state.tile === null ? state.show : 'all'}
                onChange={(event) => {
                  onState({ ...state, show: event.target.value as ShowFilter, tile: null });
                }}
              >
                <option value="open">Open projects</option>
                <option value="all">All projects</option>
                {settings.projectStatuses.map((status) => (
                  <option key={status} value={status}>
                    {STATUS_LABELS[status]}
                  </option>
                ))}
              </select>
            </label>
            <label className="lb-ctl lb-sort-phone">
              Sort{' '}
              <select
                value={state.sort}
                onChange={(event) => {
                  const sort = event.target.value as SortKey;
                  onState({ ...state, sort, dir: defaultDirection(sort) });
                }}
              >
                {sortOptions(money).map((option) => (
                  <option key={option.key} value={option.key}>
                    {option.label}
                  </option>
                ))}
              </select>
            </label>
            {settings.canEdit && (
              <button type="button" className="lb-btn lb-small" onClick={onCreate}>
                <Icon name="plus" /> New project
              </button>
            )}
          </div>
          {/* Announced on its own, so the buttons below aren't inside a live region. */}
          <p className="sr-only" role="status">
            {announcement}
          </p>
          {filtering && (
            <div className="lb-filter-note">
              Showing {list.length}
              {person !== null && (
                <>
                  {' · '}Projects with tasks for <strong>{person}</strong>
                </>
              )}
              {tileLabel !== null && <> · {tileLabel}</>}
              {tileLabel !== null && (
                <button
                  type="button"
                  className="lb-linkbtn"
                  onClick={() => {
                    onState({ ...state, tile: null, show: 'open' });
                  }}
                >
                  Clear panel filter
                </button>
              )}
              {person !== null && (
                <button
                  type="button"
                  className="lb-linkbtn"
                  onClick={() => {
                    setWho(null);
                  }}
                >
                  Show everyone
                </button>
              )}
            </div>
          )}
          <ProjectTable
            list={list}
            settings={settings}
            ctx={ctx}
            now={now}
            state={state}
            person={person}
            onState={onState}
            {...(onOpen === undefined ? {} : { onOpen })}
          />
        </section>
        <Pane
          summaries={projects}
          ctx={ctx}
          now={now}
          {...(onOpen === undefined ? {} : { onOpen })}
        />
      </div>
    </>
  );
}

interface TilesProps {
  summaries: readonly ProjectSummary[];
  ctx: Context;
  state: ListState;
  canSeeMoney: boolean;
  onState: (state: ListState) => void;
}

function Tiles({ summaries, ctx, state, canSeeMoney, onState }: TilesProps) {
  const counts = tileCounts(summaries, ctx);
  const totals = canSeeMoney ? moneyTotals(forWho(summaries, ctx.who)) : null;
  const toggle = (id: TileId) => {
    onState(
      state.tile === id
        ? { ...state, tile: null, show: 'open' }
        : { ...state, tile: id, show: 'all' },
    );
  };
  return (
    <section aria-labelledby="lb-glance-h">
      <h2 id="lb-glance-h" className="sr-only">
        At a glance
      </h2>
      <div className="lb-tiles">
        {counts.map((tile) => (
          <button
            key={tile.id}
            type="button"
            className={tile.alert ? 'lb-tile lb-alert' : 'lb-tile'}
            aria-pressed={state.tile === tile.id}
            onClick={() => {
              toggle(tile.id);
            }}
          >
            <span className="lb-n">{tile.count}</span>
            <span className="lb-l">{tile.label}</span>
            {tile.sub !== '' && <span className="lb-s">{tile.sub}</span>}
          </button>
        ))}
        {canSeeMoney && (
          <div
            className="lb-tile lb-money"
            role="group"
            aria-label="Money, open projects"
            data-money="true"
          >
            <span className="lb-l">
              <Icon name="lock" /> Money · open projects
            </span>
            {totals === null ? (
              <span className="lb-s">No budgets set on open projects yet.</span>
            ) : (
              <>
                <span className="lb-row">
                  <span>
                    <span className="lb-n lb-num">
                      {formatMoney(totals.spent, totals.currency)}
                    </span>{' '}
                    <span className="lb-s">spent</span>
                  </span>
                  <span className="lb-s">
                    of {formatMoney(totals.budget, totals.currency)} budgeted ·{' '}
                    {formatMoney(totals.left, totals.currency)} left
                  </span>
                </span>
                <Bar
                  percent={totals.percentSpent}
                  label={`${String(totals.percentSpent)}% of open budgets spent`}
                />
              </>
            )}
          </div>
        )}
      </div>
    </section>
  );
}

interface TableProps {
  list: readonly ProjectSummary[];
  settings: Settings;
  ctx: Context;
  now: Date;
  state: ListState;
  person: string | null;
  onState: (state: ListState) => void;
  onOpen?: (projectId: string) => void;
}

function ProjectTable({ list, settings, ctx, now, state, person, onState, onOpen }: TableProps) {
  const money = settings.canSeeMoney;
  const columns: { key: SortKey | 'notes'; label: string; cls: string }[] = [
    { key: 'title', label: 'Project', cls: 'title' },
    { key: 'status', label: 'Status', cls: 'status' },
    { key: 'priority', label: 'Priority', cls: 'prio' },
    { key: 'tasks', label: 'Tasks', cls: 'tasks' },
    { key: 'next', label: person === null ? 'Next task' : `Next task (${person})`, cls: 'next' },
    { key: 'due', label: 'Due', cls: 'due' },
    { key: 'notes', label: 'Notes', cls: 'notes' },
    { key: 'updated', label: 'Updated', cls: 'updated' },
    ...(money ? [{ key: 'budget' as const, label: 'Spent of budget', cls: 'money' }] : []),
  ];
  const link = (event: MouseEvent<HTMLAnchorElement>, projectId: string) => {
    if (!event.defaultPrevented) {
      onOpen?.(projectId);
    }
  };

  return (
    <table className="lb-table" aria-labelledby="lb-list-h">
      <thead>
        <tr>
          {columns.map((column) => {
            if (column.key === 'notes') {
              return (
                <th key="notes" scope="col" className="lb-c-notes">
                  {column.label}
                </th>
              );
            }
            const key = column.key;
            const sorted = state.sort === key;
            return (
              <th
                key={key}
                scope="col"
                className={`lb-c-${column.cls}`}
                {...(sorted ? { 'aria-sort': state.dir === 1 ? 'ascending' : 'descending' } : {})}
              >
                <button
                  type="button"
                  onClick={() => {
                    onState(toggleSort(state, key));
                  }}
                >
                  {column.label}
                  <Icon name={sorted ? (state.dir === 1 ? 'up' : 'down') : 'sort'} />
                </button>
              </th>
            );
          })}
        </tr>
      </thead>
      <tbody>
        {list.length === 0 && (
          <tr>
            <td colSpan={columns.length} className="lb-muted">
              No projects match.
            </td>
          </tr>
        )}
        {list.map((summary) => {
          const { project, tasks } = summary;
          const next = nextTask(summary, ctx);
          const projectMoney = money ? project.money : null;
          const hasBudget = projectMoney?.budget !== null && projectMoney?.budget !== undefined;
          const currency = projectMoney?.currency ?? 'USD';
          const budget = toNumber(projectMoney?.budget);
          const cost = toNumber(projectMoney?.actualCost);
          return (
            <tr key={project.id}>
              <td className="lb-c-title">
                <a
                  className="lb-pbtn"
                  href={projectHref(project.id)}
                  data-project-link={project.id}
                  onClick={(event) => {
                    link(event, project.id);
                  }}
                >
                  {project.title}
                </a>
                <span className="lb-cat">{project.category}</span>
                {project.status === 'Blocked' && (
                  <span className="lb-why">
                    <b>Blocked:</b> {project.blockedReason}
                  </span>
                )}
              </td>
              <td className="lb-c-status">
                <StatusChip status={project.status} />
              </td>
              <td className="lb-c-prio">
                <PriorityTag priority={project.priority} />
              </td>
              <td className="lb-c-tasks">
                <span className="lb-tasks-mini">
                  <span>
                    {doneCount(tasks)} of {tasks.length} done
                  </span>
                  <Bar percent={tasks.length === 0 ? 0 : (doneCount(tasks) / tasks.length) * 100} />
                </span>
              </td>
              <td className="lb-c-next">
                {next?.dueDate ? (
                  <span className="lb-next">
                    <span>
                      <span className="lb-phone-only">Next task </span>
                      <span className="lb-num">{formatDay(next.dueDate, ctx.timeZone, now)}</span>
                    </span>
                    <TimingTag timing={taskTiming(next, project, ctx.today, ctx.timeZone)} />
                  </span>
                ) : (
                  <span className="lb-muted">
                    —<span className="sr-only">nothing due</span>
                  </span>
                )}
              </td>
              <td className="lb-c-due">
                {project.dueDate === null ? (
                  <span className="lb-muted">No due date</span>
                ) : (
                  <span className="lb-next">
                    <span>
                      <span className="lb-phone-only">Project due </span>
                      <span className="lb-num">
                        {formatDay(project.dueDate, ctx.timeZone, now)}
                      </span>
                    </span>
                    <TimingTag timing={projectTiming(project, ctx.today, ctx.timeZone)} />
                  </span>
                )}
              </td>
              <td className="lb-c-notes">
                {plural(summary.notesTotal, 'note')}
                {(summary.photoCount ?? 0) > 0 && (
                  <>
                    {' · '}
                    <Icon name="camera" /> {summary.photoCount}
                    <span className="sr-only"> photos</span>
                  </>
                )}
                {(summary.documentCount ?? 0) > 0 && (
                  <>
                    {' · '}
                    <Icon name="doc" /> {summary.documentCount}
                    <span className="sr-only"> documents</span>
                  </>
                )}
              </td>
              <td className="lb-c-updated lb-muted">
                {agoText(summary.lastActivity, ctx.timeZone, now)}
              </td>
              {money && (
                <td className="lb-c-money" data-money="true">
                  {!hasBudget ? (
                    <span className="lb-spend lb-muted">No budget set</span>
                  ) : (
                    <span className="lb-spend">
                      <span className="lb-spend-text">
                        {formatMoney(cost, currency)}{' '}
                        <span className="lb-muted">of {formatMoney(budget, currency)}</span>
                      </span>
                      {budget > 0 && (
                        <Bar
                          percent={(cost / budget) * 100}
                          label={`${String(Math.round((cost / budget) * 100))}% of budget spent`}
                        />
                      )}
                    </span>
                  )}
                </td>
              )}
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

interface PaneProps {
  summaries: readonly ProjectSummary[];
  ctx: Context;
  now: Date;
  onOpen?: (projectId: string) => void;
}

function Pane({ summaries, ctx, now, onOpen }: PaneProps) {
  const recent = recentlyUpdated(summaries, ctx.who);
  return (
    <div className="lb-pane">
      <section className="lb-panel" aria-labelledby="lb-recent-h">
        <div className="lb-panel-head">
          <h2 id="lb-recent-h">Recently updated</h2>
        </div>
        <ul className="lb-recent">
          {recent.length === 0 && <li className="lb-muted">Nothing yet.</li>}
          {recent.map(({ project, lastActivity }) => (
            <li key={project.id}>
              <a
                href={projectHref(project.id)}
                onClick={() => {
                  onOpen?.(project.id);
                }}
              >
                {project.title}
              </a>
              <span className="lb-meta">
                <StatusChip status={project.status} />
                <span>{agoText(lastActivity, ctx.timeZone, now)}</span>
              </span>
              {project.status === 'Blocked' && (
                <span className="lb-why">
                  <b>Blocked:</b> {project.blockedReason}
                </span>
              )}
            </li>
          ))}
        </ul>
      </section>
      <section className="lb-placeholders" aria-label="Coming later">
        <div className="lb-placeholder">
          <span className="lb-block eyebrow">Coming later · P4</span>
          <strong>Maintenance due and overdue</strong>
          <br />
          Arrives with the maintenance log.
        </div>
        <div className="lb-placeholder">
          <span className="lb-block eyebrow">Coming later · T2–T6</span>
          <strong>Boat status</strong>
          <br />
          Batteries, bilge and connection, once the boat reports in.
        </div>
      </section>
    </div>
  );
}
