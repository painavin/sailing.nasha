/*
 * Module Name
 *
 *      ProjectPage.tsx
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/site/site-design.md section 8
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The project detail page (/logbook/project/?id=…): prototype D's
 *      full-width view, fetched after sign-in. Crew read it; Editor and Owner
 *      also edit it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  useCallback,
  useEffect,
  useRef,
  useState,
  useSyncExternalStore,
  type MouseEvent,
  type ReactNode,
  type Ref,
} from 'react';
import { browserStorage } from '../../../lib/roles-cache';
import { FailureNote } from './Dialogs';
import { meterLine, useMeters } from './use-meters';
import type { SeriesRow } from '../../readings/readings-api';
import type { FailureView } from '../data/forms';
import { Icon } from './Icons';
import { SlowNotice } from './SlowNotice';
import type {
  ApiFailure,
  LogbookApi,
  Note,
  Project,
  ProjectDetail,
  Settings,
  Task,
  TaskRequest,
} from '../data/logbook-api';
import { lastActivity, toNumber } from '../data/logbook-api';
import { clearSettingsCache } from '../data/logbook-cache';
import {
  backHrefFor,
  dueByMeterText,
  jobOf,
  kindOf,
  readingText,
  repeatText,
  seriesHref,
  wordsFor,
} from '../data/kind';
import {
  LIST_RETURN_KEY,
  assigneeTone,
  boatTimeZoneOf,
  createRequestSequence,
  doneCount,
  formatMoney,
  parseListReturn,
  projectAssigneeName,
  projectTiming,
  sortTasks,
  taskAssigneeName,
  taskTiming,
} from '../data/model';
import { NOTES_HEADING_ID, NotesLog, noteDomId } from '../notes/NotesLog';
import {
  Bar,
  PriorityTag,
  StatusChip,
  TaskIcon,
  jobTiming,
  TaskStatusTag,
  TimingTag,
  Who,
} from './Parts';
import { DeleteProjectDialog, ProjectFormDialog } from './ProjectForm';
import {
  leaveSignedOutPage,
  logbookApi,
  readFailure,
  cachedSettings,
  rememberSettings,
  sessionState,
  signInWorked,
  confirmSettings,
  writeFailure,
} from '../data/session';
import { DeleteTaskDialog, TaskFormDialog } from './TaskForm';
import { agoText, formatDay, formatStamp, todayOnBoat } from '../data/time';

type Phase =
  | { kind: 'loading' }
  | { kind: 'failed'; failure: FailureView; notFound: boolean }
  | { kind: 'ready'; settings: Settings; detail: ProjectDetail };

type Editing =
  | { kind: 'none' }
  | { kind: 'project' }
  | { kind: 'deleteProject' }
  | { kind: 'task'; task: Task | null }
  | { kind: 'deleteTask'; task: Task };

// Where focus goes once the page has reloaded after a change.
type FocusTarget =
  'heading' | 'tasks' | 'notes' | { note: string } | { id: string } | null;

const TASKS_HEADING_ID = 'lb-d-tasks';

export function cameFromList(referrer: string, origin: string): boolean {
  if (referrer === '') {
    return false;
  }
  const from = new URL(referrer);
  return from.origin === origin && /^\/logbook\/?$/.test(from.pathname);
}

interface Loaded {
  ok: true;
  settings: Settings;
  detail: ProjectDetail;
  notes: Note[] | null;
}

async function fetchProjectPage(
  api: LogbookApi,
  projectId: string,
  withAllNotes: boolean,
): Promise<Loaded | ApiFailure> {
  // The settings hardly ever change, so a fresh copy from this tab's last visit
  // stands in for the request.
  const cached = cachedSettings();
  const [settings, detail, notes] = await Promise.all([
    cached === null ? api.settings() : confirmSettings(api, cached),
    api.getProject(projectId),
    withAllNotes ? api.listNotes(projectId) : Promise.resolve(null),
  ]);
  if (!settings.ok) {
    return settings;
  }
  if (!detail.ok) {
    return detail;
  }
  if (notes !== null && !notes.ok) {
    return notes;
  }
  rememberSettings(settings.data);
  return {
    ok: true,
    settings: settings.data,
    detail: detail.data,
    notes: notes?.data.notes ?? null,
  };
}

const noSubscription = () => () => undefined;

function focusTarget(target: FocusTarget, heading: HTMLElement | null): void {
  if (target === 'heading') {
    heading?.focus();
  } else if (target === 'tasks' || target === 'notes') {
    document
      .getElementById(target === 'tasks' ? TASKS_HEADING_ID : NOTES_HEADING_ID)
      ?.focus();
  } else if (target !== null) {
    document
      .getElementById('id' in target ? target.id : noteDomId(target.note))
      ?.focus();
  }
}

export default function ProjectPage({ api: injected }: { api?: LogbookApi }) {
  const [api] = useState<LogbookApi>(() => injected ?? logbookApi());
  // Leaving the page cancels the reads still on their way.
  useEffect(
    () => () => {
      api.abortReads();
    },
    [api],
  );
  // One sequence for every load of this page, so an older answer arriving late
  // is dropped.
  const [requests] = useState(createRequestSequence);
  // Read after hydration: the built page knows neither the id nor where the
  // list was.
  const search = useSyncExternalStore(
    noSubscription,
    () => window.location.search,
    () => null,
  );
  const savedList = useSyncExternalStore(
    noSubscription,
    () => sessionStorage.getItem(LIST_RETURN_KEY),
    () => null,
  );
  const projectId =
    search === null
      ? null
      : (new URLSearchParams(search).get('id') ?? '').trim();
  const savedSearch = parseListReturn(savedList)?.search ?? null;
  const projectsHref = backHrefFor(savedSearch, 'Project');
  const jobsHref = backHrefFor(savedSearch, 'Maintenance');
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' });
  const [allNotes, setAllNotes] = useState<Note[] | null>(null);
  const [loadingOlder, setLoadingOlder] = useState(false);
  const [reloading, setReloading] = useState(false);
  const [notesFailure, setNotesFailure] = useState<FailureView | null>(null);
  const [editing, setEditing] = useState<Editing>({ kind: 'none' });
  const [now, setNow] = useState(() => new Date());
  // The task being ticked or unticked (one at a time), what went wrong, and
  // what screen readers are told.
  const [togglingTask, setTogglingTask] = useState<string | null>(null);
  const [toggleFailure, setToggleFailure] = useState<FailureView | null>(null);
  const [announcement, setAnnouncement] = useState('');
  const [toggles] = useState(createRequestSequence);
  const headingRef = useRef<HTMLHeadingElement>(null);
  const focusAfterLoad = useRef<FocusTarget>('heading');
  const allNotesShown = useRef(false);
  // Said once the page has reloaded after a change.
  const afterLoad = useRef('');

  const fetchPage = useCallback(
    (id: string, withAllNotes: boolean) => {
      const isLatest = requests.start();
      void fetchProjectPage(api, id, withAllNotes).then(async (result) => {
        if (!result.ok) {
          if (result.kind === 'unauthorized' || result.kind === 'forbidden') {
            clearSettingsCache(browserStorage());
          }
          const failure = await readFailure(result);
          if (isLatest()) {
            setReloading(false);
            setPhase({
              kind: 'failed',
              failure,
              notFound: result.kind === 'notFound',
            });
          }
          return;
        }
        if (!isLatest()) {
          return;
        }
        signInWorked();
        setReloading(false);
        setLoadingOlder(false);
        setNow(new Date());
        setAllNotes(result.notes);
        setPhase({
          kind: 'ready',
          settings: result.settings,
          detail: result.detail,
        });
      });
    },
    [api, requests],
  );

  useEffect(() => {
    if (projectId === null || projectId === '') {
      return;
    }
    fetchPage(projectId, false);
  }, [fetchPage, projectId]);

  useEffect(() => {
    allNotesShown.current = allNotes !== null;
  }, [allNotes]);

  // A page restored from the back/forward cache: check the person is still
  // signed in, then bring the project up to date in place (a project can have
  // been changed from another tab or by someone else).
  useEffect(() => {
    const onPageShow = (event: PageTransitionEvent) => {
      if (!event.persisted || projectId === null || projectId === '') {
        return;
      }
      void sessionState().then((session) => {
        if (session === 'signedOut') {
          setPhase({ kind: 'loading' });
          leaveSignedOutPage();
          return;
        }
        fetchPage(projectId, allNotesShown.current);
      });
    };
    window.addEventListener('pageshow', onPageShow);
    return () => {
      window.removeEventListener('pageshow', onPageShow);
    };
  }, [fetchPage, projectId]);

  // After a load: the heading on first arrival, or what the last change points
  // at.
  useEffect(() => {
    if (phase.kind !== 'ready') {
      return;
    }
    document.title = `${phase.detail.project.title} · Logbook · SV Nasha`;
    const target = focusAfterLoad.current;
    focusAfterLoad.current = null;
    focusTarget(target, headingRef.current);
    if (afterLoad.current !== '') {
      setAnnouncement(afterLoad.current);
      afterLoad.current = '';
    }
  }, [phase]);

  const reload = (focus: FocusTarget = null) => {
    if (projectId === null || projectId === '') {
      return;
    }
    focusAfterLoad.current = focus;
    setEditing({ kind: 'none' });
    setReloading(true);
    fetchPage(projectId, allNotes !== null);
  };

  // The mark is a checkbox. The tick shows at once and is put back if the save
  // is refused; the task's own If-Match and its loaded fields go in the one
  // PUT, and the page reloads after a save.
  const toggleTask = (task: Task) => {
    if (phase.kind !== 'ready' || togglingTask !== null || reloading) {
      return;
    }
    const reopening = task.status === 'Done';
    const next = reopening ? 'ToDo' : 'Done';
    const before = phase.detail;
    const isLatest = toggles.start();
    setTogglingTask(task.id);
    setToggleFailure(null);
    setAnnouncement('');
    setPhase({
      ...phase,
      detail: {
        ...before,
        tasks: before.tasks.map((each) =>
          each.id === task.id ? { ...each, status: next } : each,
        ),
      },
    });
    const body: TaskRequest = {
      name: task.name,
      status: next,
      dueDate: task.dueDate,
      assignedTo: task.assignedTo ?? null,
      notes: task.notes,
    };
    void api
      .updateTask(before.project.id, task.id, task.etag, body)
      .then((result) => {
        if (!isLatest()) {
          return;
        }
        setTogglingTask(null);
        if (result.ok) {
          setAnnouncement(reopening ? 'Task reopened' : 'Task marked done');
          reload();
          return;
        }
        setPhase((current) =>
          current.kind === 'ready' ? { ...current, detail: before } : current,
        );
        const failure = writeFailure(result);
        setToggleFailure(failure);
        if (failure.action === 'reload') {
          reload();
        }
      });
  };

  const showOlder = () => {
    if (projectId === null || projectId === '') {
      return;
    }
    const isLatest = requests.start();
    setLoadingOlder(true);
    setNotesFailure(null);
    void api.listNotes(projectId).then(async (result) => {
      if (result.ok) {
        if (isLatest()) {
          setLoadingOlder(false);
          setAllNotes(result.data.notes);
        }
        return;
      }
      const failure = await readFailure(result);
      if (isLatest()) {
        setLoadingOlder(false);
        setNotesFailure(failure);
      }
    });
  };

  const hideOlder = () => {
    // Drops a list of older notes that is still on its way.
    requests.start();
    setLoadingOlder(false);
    setAllNotes(null);
  };

  // Straight back through history when we came from the list, so the browser
  // restores it as it was.
  const goBack = (event: MouseEvent<HTMLAnchorElement>) => {
    if (
      cameFromList(document.referrer, window.location.origin) &&
      window.history.length > 1
    ) {
      event.preventDefault();
      window.history.back();
    }
  };

  const missing = projectId === '';
  const backHref =
    phase.kind === 'ready' && phase.detail.project.kind === 'Maintenance'
      ? jobsHref
      : projectsHref;
  const meters = useMeters(
    phase.kind === 'ready' && phase.detail.project.kind === 'Maintenance',
  );
  if (phase.kind !== 'ready') {
    const view: Phase = missing
      ? {
          kind: 'failed',
          notFound: true,
          failure: {
            message: 'No project was chosen.',
            action: 'none',
            fieldErrors: {},
          },
        }
      : phase;
    return (
      <div className="lb-root lb-wrap">
        <SlowNotice />
        <a className="lb-back" href={backHref} onClick={goBack}>
          <Icon name="back" /> All projects
        </a>
        <div className="lb-dhead">
          <p className="lb-eyebrow eyebrow">Logbook</p>
          <h1 className="lb-dh1 display" ref={headingRef} tabIndex={-1}>
            {view.kind === 'failed' && view.notFound
              ? 'Project not found'
              : 'Project'}
          </h1>
        </div>
        {view.kind === 'loading' ? (
          <p role="status" className="lb-muted">
            Loading the project…
          </p>
        ) : (
          <div className="lb-panel lb-pad">
            <FailureNote
              failure={view.failure}
              onReload={() => {
                setPhase({ kind: 'loading' });
                reload('heading');
              }}
            />
            <p>
              <a href={backHref}>Back to all projects</a>
            </p>
          </div>
        )}
      </div>
    );
  }

  const { settings, detail } = phase;
  const timeZone = boatTimeZoneOf(settings);
  const project = detail.project;
  return (
    <div className="lb-root lb-wrap">
      <SlowNotice />
      <a className="lb-back" href={backHref} onClick={goBack}>
        <Icon name="back" />{' '}
        {kindOf(project) === 'Maintenance' ? 'All jobs' : 'All projects'}
      </a>
      <p className="sr-only" role="status">
        {reloading ? 'Updating the project…' : ''}
      </p>
      <ProjectView
        settings={settings}
        detail={detail}
        meters={meters.phase === 'ready' ? meters.series : []}
        timeZone={timeZone}
        now={now}
        busy={reloading}
        headingRef={headingRef}
        togglingTask={togglingTask}
        announcement={announcement}
        taskFailure={toggleFailure}
        onToggleTask={toggleTask}
        onEditProject={() => {
          setEditing({ kind: 'project' });
        }}
        onDeleteProject={() => {
          setEditing({ kind: 'deleteProject' });
        }}
        onAddTask={() => {
          setEditing({ kind: 'task', task: null });
        }}
        onEditTask={(task) => {
          setEditing({ kind: 'task', task });
        }}
        onDeleteTask={(task) => {
          setEditing({ kind: 'deleteTask', task });
        }}
        notes={
          <>
            {notesFailure !== null && (
              <FailureNote failure={notesFailure} onReload={showOlder} />
            )}
            <NotesLog
              api={api}
              settings={settings}
              timeZone={timeZone}
              now={now}
              busy={reloading}
              projectId={project.id}
              projectTitle={project.title}
              latestNotes={detail.latestNotes}
              notesTotal={toNumber(detail.notesTotal)}
              allNotes={allNotes}
              loadingOlder={loadingOlder}
              onShowOlder={showOlder}
              onHideOlder={hideOlder}
              onChanged={(noteId) => {
                reload(noteId === null ? 'notes' : { note: noteId });
              }}
              onAttachmentChanged={(focusId) => {
                reload({ id: focusId });
              }}
              onReload={() => {
                reload();
              }}
            />
          </>
        }
      />
      {settings.canEdit && editing.kind === 'project' && (
        <ProjectFormDialog
          api={api}
          settings={settings}
          timeZone={timeZone}
          project={project}
          onSaved={(saved) => {
            const rule = jobOf(saved);
            const repeats =
              rule?.repeatDays != null || rule?.repeatUsage != null;
            const closed =
              saved.status === 'Complete' || saved.status === 'Cancelled';
            if (closed && repeats && project.status !== saved.status) {
              afterLoad.current = 'The next job was added to the series.';
            }
            reload('heading');
          }}
          onClose={() => {
            setEditing({ kind: 'none' });
          }}
          onReload={() => {
            reload();
          }}
        />
      )}
      {settings.canEdit && editing.kind === 'deleteProject' && (
        <DeleteProjectDialog
          api={api}
          project={project}
          onDeleted={() => {
            sessionStorage.removeItem(LIST_RETURN_KEY);
            window.location.assign(backHref);
          }}
          onClose={() => {
            setEditing({ kind: 'none' });
          }}
          onReload={() => {
            reload();
          }}
        />
      )}
      {settings.canEdit && editing.kind === 'task' && (
        <TaskFormDialog
          api={api}
          settings={settings}
          timeZone={timeZone}
          projectId={project.id}
          task={editing.task}
          onSaved={() => {
            reload();
          }}
          onClose={() => {
            setEditing({ kind: 'none' });
          }}
          onReload={() => {
            reload();
          }}
        />
      )}
      {settings.canEdit && editing.kind === 'deleteTask' && (
        <DeleteTaskDialog
          api={api}
          projectId={project.id}
          task={editing.task}
          onDeleted={() => {
            reload('tasks');
          }}
          onClose={() => {
            setEditing({ kind: 'none' });
          }}
          onReload={() => {
            reload();
          }}
        />
      )}
    </div>
  );
}

interface ViewProps {
  settings: Settings;
  detail: ProjectDetail;
  // The counter series of Readings, to name a job's meter.
  meters?: readonly SeriesRow[];
  timeZone: string;
  now: Date;
  // A reload is on its way: edits wait for it, so nobody edits what is about to
  // change.
  busy?: boolean;
  headingRef?: Ref<HTMLHeadingElement>;
  notes?: ReactNode;
  onEditProject?: () => void;
  onDeleteProject?: () => void;
  onAddTask?: () => void;
  onEditTask?: (task: Task) => void;
  onDeleteTask?: (task: Task) => void;
  onToggleTask?: (task: Task) => void;
  // The task whose tick is being saved: every checkbox waits until it is done.
  togglingTask?: string | null;
  announcement?: string;
  taskFailure?: FailureView | null;
}

// What the page draws for one project; edit controls only when settings say so
// (canEdit).
export function ProjectView(props: ViewProps) {
  const {
    settings,
    detail,
    timeZone,
    now,
    headingRef,
    notes,
    busy = false,
  } = props;
  const {
    onEditProject,
    onDeleteProject,
    onAddTask,
    onEditTask,
    onDeleteTask,
  } = props;
  const {
    onToggleTask,
    togglingTask = null,
    announcement = '',
    taskFailure = null,
  } = props;
  const project = detail.project;
  const tasks = sortTasks(detail.tasks);
  const today = todayOnBoat(now, timeZone);
  const done = doneCount(detail.tasks);
  const canEdit = settings.canEdit;
  const kind = kindOf(project);
  const words = wordsFor(kind);
  const job = jobOf(project);
  const timing = jobTiming(
    job,
    project.status !== 'Complete' && project.status !== 'Cancelled',
  );

  return (
    <article aria-labelledby="lb-d-title">
      <div className="lb-dhead">
        <p className="lb-eyebrow eyebrow">{project.category}</p>
        <h1
          className="lb-dh1 display"
          id="lb-d-title"
          tabIndex={-1}
          ref={headingRef}
        >
          {project.title}
        </h1>
        <div className="lb-chips">
          <StatusChip status={project.status} kind={kind} />
          <PriorityTag priority={project.priority} />
          <TimingTag timing={timing} />
        </div>
        <p className="lb-assigned">
          <span className="lb-muted">Assigned to</span>{' '}
          <Who
            name={projectAssigneeName(settings, project)}
            tone={assigneeTone(settings, project.assignedTo ?? null)}
            former={project.assignedToFormer === true}
          />
        </p>
        {project.status === 'Blocked' && (
          <p className="lb-blocked-box">
            <Icon name="paused" />
            <span>
              <b>Blocked because</b>{' '}
              {project.blockedReason ?? 'no reason given'}
            </span>
          </p>
        )}
        {project.description !== null && project.description !== '' && (
          <p className="lb-desc">{project.description}</p>
        )}
        {canEdit && (
          <div className="lb-actions">
            <button
              type="button"
              className="lb-btn lb-small"
              disabled={busy}
              onClick={onEditProject}
            >
              <Icon name="pencil" /> Edit {words.one}
            </button>
            <button
              type="button"
              className="lb-btn lb-small"
              disabled={busy}
              onClick={onDeleteProject}
            >
              <Icon name="trash" /> Delete {words.one}
            </button>
          </div>
        )}
      </div>
      <div className="lb-dgrid">
        <div className="lb-dmain">
          <section className="lb-panel" aria-labelledby={TASKS_HEADING_ID}>
            <div className="lb-panel-head">
              <h2 id={TASKS_HEADING_ID} tabIndex={-1}>
                Tasks
              </h2>
              <span className="lb-count">
                {done} of {detail.tasks.length} done
              </span>
              {canEdit && (
                <button
                  type="button"
                  className="lb-btn lb-small"
                  disabled={busy}
                  onClick={onAddTask}
                >
                  <Icon name="plus" /> Add task
                </button>
              )}
            </div>
            <p className="sr-only" role="status">
              {announcement}
            </p>
            {taskFailure !== null && <FailureNote failure={taskFailure} />}
            <ul className="lb-tasklist">
              {tasks.length === 0 && (
                <li className="lb-muted">No tasks yet.</li>
              )}
              {tasks.map((task) => (
                <li
                  key={task.id}
                  className={task.status === 'Done' ? 'lb-done' : ''}
                >
                  <span className="lb-ti">
                    {canEdit ? (
                      <button
                        type="button"
                        role="checkbox"
                        aria-checked={task.status === 'Done'}
                        aria-disabled={busy || togglingTask !== null}
                        className="lb-check"
                        aria-label={`${task.status === 'Done' ? 'Mark task not done' : 'Mark task done'}: ${task.name}`}
                        onClick={() => {
                          if (!busy && togglingTask === null) {
                            onToggleTask?.(task);
                          }
                        }}
                      >
                        <TaskIcon status={task.status} />
                      </button>
                    ) : (
                      <TaskIcon status={task.status} />
                    )}
                  </span>
                  <span className="lb-tn">{task.name}</span>
                  <span className="lb-tm">
                    <TaskStatusTag status={task.status} />
                    <span>
                      <Icon name="calendar" />{' '}
                      <span className="lb-num">
                        {task.dueDate === null
                          ? 'No due date'
                          : formatDay(task.dueDate, timeZone, now)}
                      </span>
                    </span>
                    <Who
                      name={taskAssigneeName(settings, task)}
                      tone={assigneeTone(settings, task.assignedTo)}
                      former={task.assignedToFormer === true}
                    />
                    <TimingTag
                      timing={taskTiming(task, project, today, timeZone)}
                    />
                  </span>
                  {task.notes !== null && task.notes !== '' && (
                    <span className="lb-tnote">
                      <b>Note:</b> {task.notes}
                    </span>
                  )}
                  {canEdit && (
                    <span className="lb-task-actions">
                      <button
                        type="button"
                        className="lb-linkbtn"
                        disabled={busy}
                        onClick={() => onEditTask?.(task)}
                      >
                        Edit<span className="sr-only"> task: {task.name}</span>
                      </button>
                      <button
                        type="button"
                        className="lb-linkbtn"
                        disabled={busy}
                        onClick={() => onDeleteTask?.(task)}
                      >
                        Delete
                        <span className="sr-only"> task: {task.name}</span>
                      </button>
                    </span>
                  )}
                </li>
              ))}
            </ul>
          </section>
          {notes}
        </div>
        <aside
          className="lb-daside"
          aria-label={job === null ? 'Project details' : 'Job details'}
        >
          <ProjectFacts
            project={project}
            meters={props.meters ?? []}
            settings={settings}
            done={done}
            taskCount={detail.tasks.length}
            timeZone={timeZone}
            now={now}
            today={today}
            lastActivity={lastActivity(detail)}
          />
        </aside>
      </div>
    </article>
  );
}

interface FactsProps {
  project: Project;
  meters: readonly SeriesRow[];
  settings: Settings;
  done: number;
  taskCount: number;
  timeZone: string;
  now: Date;
  today: string;
  lastActivity: string;
}

function ProjectFacts({
  project,
  meters,
  settings,
  done,
  taskCount,
  timeZone,
  now,
  today,
  lastActivity,
}: FactsProps) {
  // The API sends money only to Editor and Owner; the page checks canSeeMoney
  // too.
  const money = settings.canSeeMoney ? project.money : null;
  const job = jobOf(project);
  const open = project.status !== 'Complete' && project.status !== 'Cancelled';
  const rule = job === null ? null : repeatText(job);
  const byMeter = job === null ? null : dueByMeterText(job);
  const meter = meters.find((row) => row.id === job?.meterId) ?? null;
  return (
    <section className="lb-panel" aria-labelledby="lb-d-facts">
      <h2 id="lb-d-facts" className="lb-panel-title">
        Details
      </h2>
      <dl className="lb-facts">
        <div>
          <dt>Created</dt>
          <dd>
            {formatStamp(project.createdAt, timeZone)}
            <span className="lb-help lb-block">Set automatically</span>
          </dd>
        </div>
        <div>
          <dt>Due</dt>
          <dd>
            {project.dueDate === null ? (
              <span className="lb-muted">No due date</span>
            ) : (
              <>
                {formatDay(project.dueDate, timeZone, now)}{' '}
                <TimingTag
                  timing={
                    job === null
                      ? projectTiming(project, today, timeZone)
                      : jobTiming(job, open)
                  }
                />
              </>
            )}
            {byMeter !== null && (
              <span className="lb-help lb-block">{byMeter}</span>
            )}
          </dd>
        </div>
        {job !== null && (
          <>
            <div>
              <dt>Repeats</dt>
              <dd>
                {rule ?? <span className="lb-muted">Does not repeat</span>}
                {meter !== null && (
                  <span className="lb-help lb-block" data-job-meter>
                    Meter: {meterLine(meter, now.getTime())}
                  </span>
                )}
              </dd>
            </div>
            {job.doneReading !== null && (
              <div>
                <dt>Reading when done</dt>
                <dd>{readingText(job.doneReading)}</dd>
              </div>
            )}
            <div>
              <dt>Series</dt>
              <dd>
                <a href={seriesHref(job.seriesId)}>
                  Earlier jobs in this series
                </a>
              </dd>
            </div>
          </>
        )}
        <div>
          <dt>Started</dt>
          <dd>
            {project.startDate === null ? (
              <span className="lb-muted">Not yet</span>
            ) : (
              formatDay(project.startDate, timeZone, now)
            )}
          </dd>
        </div>
        <div>
          <dt>{job === null ? 'Finished' : 'Date done'}</dt>
          <dd>
            {project.completedDate === null ? (
              <span className="lb-muted">Not yet</span>
            ) : (
              formatDay(project.completedDate, timeZone, now)
            )}
          </dd>
        </div>
        <div>
          <dt>Tasks</dt>
          <dd>
            {done} of {taskCount} done
          </dd>
        </div>
        <div>
          <dt>Updated</dt>
          <dd>{agoText(lastActivity, timeZone, now)}</dd>
        </div>
      </dl>
      {money !== null && <MoneyBox money={money} job={job !== null} />}
    </section>
  );
}

function MoneyBox({
  money,
  job,
}: {
  money: NonNullable<Project['money']>;
  job: boolean;
}) {
  const budget = toNumber(money.budget);
  const cost = toNumber(money.spent);
  const currency = money.currency;
  // Without a budget there is nothing to have left (the home tile does the
  // same: "spent without a budget").
  const budgeted = !job && budget > 0;
  return (
    <div className="lb-moneybox" data-money="true">
      <h3>
        <Icon name="lock" /> Money{' '}
        <span className="sr-only">(Editor and Owner only)</span>
      </h3>
      {!job && (
        <div className="lb-row">
          <span>Budget</span>
          <span>
            {money.budget === null ? 'Not set' : formatMoney(budget, currency)}
          </span>
        </div>
      )}
      <div className="lb-row">
        <span>Spent so far</span>
        <span>{formatMoney(cost, currency)}</span>
      </div>
      {budgeted && (
        <div className="lb-row">
          <strong>Remaining</strong>
          <strong>{formatMoney(budget - cost, currency)}</strong>
        </div>
      )}
      {budgeted && (
        <Bar
          percent={(cost / budget) * 100}
          label={`${String(Math.round((cost / budget) * 100))}% spent`}
        />
      )}
    </div>
  );
}
