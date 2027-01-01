/*
 * Module Name
 *
 *      LogbookHome.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/logbook/logbook.md section 7
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The logbook landing page (/logbook/): prototype D's count tiles, the
 *      Tasks-for filter and one list pane whose contents the selected tile
 *      picks, loading more on request or as the page is scrolled, and Recently
 *      updated.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Everything is fetched after sign-in.
import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
  useSyncExternalStore,
  type MouseEvent,
} from 'react';
import {
  browserStorage,
  ROLES_CHECKED_ATTRIBUTE,
  readRolesCache,
} from '../../../lib/roles-cache';
import { TABS_CHANGED_EVENT } from '../../../lib/site-tabs';
import { FailureNote } from './Dialogs';
import type { FailureView } from '../data/forms';
import { Icon } from './Icons';
import { SlowNotice } from './SlowNotice';
import type {
  LogbookApi,
  Overview,
  Pane,
  Project,
  ProjectKind,
  ProjectSummary,
  ProjectView,
  Settings,
} from '../data/logbook-api';
import { mergePane, toNumber } from '../data/logbook-api';
import {
  JOBS_HREF,
  PROJECT_SCOPE,
  dueByMeterText,
  jobOf,
  scopeFromSearch,
  wordsFor,
  type ListScope,
} from '../data/kind';
import {
  clearSettingsCache,
  invalidateSnapshot,
  readSnapshot,
  restoreLimit,
  sameOverview,
  snapshotPresent,
  writeSnapshot,
} from '../data/logbook-cache';
import {
  DEFAULT_LIST_STATE,
  LIST_RETURN_KEY,
  TILES,
  assigneeName,
  assigneeTone,
  assigneesOf,
  boatTimeZoneOf,
  createRequestSequence,
  defaultDirection,
  doneCount,
  formatMoney,
  hasMoney,
  nextRenewals,
  renewalDueText,
  isOpen,
  loadedAnnouncement,
  makeContext,
  moneyTotals,
  sectionSpent,
  nextTask,
  parseListReturn,
  parseListState,
  parseView,
  plural,
  projectAssigneeName,
  projectHref,
  projectTiming,
  recentlyUpdated,
  serializeListState,
  shownText,
  sortOptions,
  taskTiming,
  tileCounts,
  toggleSort,
  viewLabel,
  viewOf,
  visibleInPane,
  type Context,
  type ListState,
  type MoneySection,
  type MoneyTotals,
  type RecentProject,
  type SortKey,
  type TileId,
} from '../data/model';
import {
  Bar,
  PriorityTag,
  StatusChip,
  TimingTag,
  Who,
  jobTiming,
} from './Parts';
import { AddReadingButton } from './AddReadingButton';
import { ProjectFormDialog } from './ProjectForm';
import { SearchBox, SearchNote } from './LogbookSearch';
import { useLogbookSearch } from './use-logbook-search';
import {
  leaveSignedOutPage,
  logbookApi,
  readFailure,
  cachedSettings,
  rememberAnswer,
  sessionState,
  signInWorked,
  withConfirmedSettings,
} from '../data/session';
import { agoText, formatDay, formatFullDay } from '../data/time';

type Phase =
  | { kind: 'loading' }
  | { kind: 'failed'; failure: FailureView }
  | { kind: 'ready'; overview: Overview };

// A different view of the list (a tile was chosen): loading it, or why it
// failed.
export type PaneFetch =
  | { kind: 'idle' }
  | { kind: 'loading' }
  | { kind: 'failed'; failure: FailureView };

// What the pane's "Load more" is doing: loading now, or why the last try
// failed.
export interface MoreStatus {
  loading: boolean;
  failure: FailureView | null;
}

const IDLE: MoreStatus = { loading: false, failure: null };
const FETCH_IDLE: PaneFetch = { kind: 'idle' };

// More people than this, and the Tasks-for switch wraps on a phone instead of
// running off the side.
const SWITCH_ONE_LINE_MAX = 3;

const LIST_HEADING_ID = 'lb-list-h';

// After a render, put the page back where it was or focus what just loaded.
interface PendingFocus {
  scrollY: number | null;
  projectIds: string[];
  fallbackHeading: boolean;
}

const noSubscription = () => () => undefined;

// The Projects and Maintenance buttons: one page, a kind input. Each kind (and
// each series) is its own mount, so nothing of one is drawn for the other.
export default function LogbookHome({ api: injected }: { api?: LogbookApi }) {
  const [api] = useState<LogbookApi>(() => injected ?? logbookApi());
  const search = useSyncExternalStore(
    noSubscription,
    () => window.location.search,
    () => null,
  );
  const [chosen, setChosen] = useState<ListScope | null>(null);
  const scope = chosen ?? (search === null ? null : scopeFromSearch(search));
  if (scope === null) {
    return <LoadingShell />;
  }
  return (
    <ScopedHome
      key={`${scope.kind}:${scope.series ?? ''}`}
      api={api}
      scope={scope}
      onKind={(kind) => {
        const next: ListScope =
          kind === 'Maintenance' ? { kind, series: null } : PROJECT_SCOPE;
        window.history.replaceState(
          window.history.state,
          '',
          kind === 'Maintenance' ? JOBS_HREF : '/logbook/',
        );
        setChosen(next);
      }}
    />
  );
}

function LoadingShell() {
  return (
    <div className="lb-root lb-wrap">
      <SlowNotice />
      <ListHeading
        settings={null}
        state={DEFAULT_LIST_STATE}
        now={new Date()}
        timeZone={boatTimeZoneOf(null)}
        count={0}
        onWho={() => undefined}
      />
      <p role="status" className="lb-muted">
        Loading the logbook…
      </p>
    </div>
  );
}

function ScopedHome({
  api,
  scope,
  onKind,
}: {
  api: LogbookApi;
  scope: ListScope;
  onKind: (kind: ProjectKind) => void;
}) {
  const { kind, series } = scope;
  // Jobs and a series list are not remembered between visits.
  const snapshots = kind === 'Project';
  const [requests] = useState(createRequestSequence);
  const [paneRequests] = useState(createRequestSequence);
  const [moreRequests] = useState(createRequestSequence);
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' });
  const [state, setState] = useState<ListState>(DEFAULT_LIST_STATE);
  const [now, setNow] = useState(() => new Date());
  const [creating, setCreating] = useState(false);
  const [paneFetch, setPaneFetch] = useState<PaneFetch>(FETCH_IDLE);
  const [more, setMore] = useState<MoreStatus>(IDLE);
  const [announcement, setAnnouncement] = useState('');
  const restored = useRef(false);
  const loadingMore = useRef(false);
  // Bumped by every reload and every change of view, so a "load more" on its
  // way meanwhile is dropped.
  const generation = useRef(0);
  const pane = useRef<Pane | null>(null);
  const current = useRef<ListState>(DEFAULT_LIST_STATE);
  // The view the pane shows, or is being loaded with.
  const shownView = useRef<ProjectView>('Open');
  const pending = useRef<PendingFocus | null>(null);
  // What is drawn, for the quiet refresh and the snapshot.
  const shown = useRef<Overview | null>(null);
  // How many projects the last visit had loaded, so the first request asks for
  // that many at once.
  const wanted = useRef(0);
  // Set once an answer from the API (not a remembered one) has been drawn.
  const live = useRef(false);
  // Counts the person's own changes to the pane (more loaded, another view), so
  // a refresh that was already on its way never overwrites them.
  const paneEdits = useRef(0);

  // Leaving the page (or the island unmounting) cancels the reads still on
  // their way.
  useEffect(
    () => () => {
      api.abortReads();
    },
    [api],
  );

  // What the handlers read: the pane and state as last drawn.
  useEffect(() => {
    pane.current = phase.kind === 'ready' ? phase.overview.pane : null;
    shown.current = phase.kind === 'ready' ? phase.overview : null;
  }, [phase]);
  useEffect(() => {
    current.current = state;
  }, [state]);

  // A series is listed whole (view All) unless a tile narrows it.
  const viewFor = useCallback(
    (picked: Pick<ListState, 'tile'>): ProjectView =>
      series !== null && picked.tile === null ? 'All' : viewOf(picked),
    [series],
  );

  // Puts a newer answer in place of the one on screen. A person who has since
  // chosen another view, or loaded more, keeps their list: only the counts and
  // settings change then.
  const applyQuietly = useCallback(
    (
      onScreen: Overview,
      data: Overview,
      view: ProjectView,
      editsBefore: number,
    ) => {
      const sameList =
        shownView.current === view && paneEdits.current === editsBefore;
      const next: Overview = sameList
        ? data
        : { ...onScreen, settings: data.settings, dashboard: data.dashboard };
      if (sameOverview(onScreen, next)) {
        return;
      }
      if (sameList) {
        setAnnouncement('List updated');
      }
      setPhase({ kind: 'ready', overview: next });
    },
    [],
  );

  // Only the latest answer is applied, so a slow earlier load can't overwrite a
  // newer one. With `quiet`, and a list already on screen, the answer replaces
  // it in place: nothing blanks, scroll and focus stay.
  const fetchOverview = useCallback(
    (options: { quiet?: boolean; scrollY?: number } = {}) => {
      const isLatest = requests.start();
      const storage = browserStorage();
      const quietStart = options.quiet === true && shown.current !== null;
      const loadedBefore = pane.current?.items.length ?? 0;
      const editsBefore = paneEdits.current;
      if (!quietStart) {
        generation.current += 1;
        loadingMore.current = false;
      }
      // The URL already says which tile was chosen, so its list is fetched with
      // the rest.
      const view = quietStart
        ? shownView.current
        : viewFor(parseView(window.location.search));
      shownView.current = view;
      const target = Math.max(wanted.current, loadedBefore);
      void (async () => {
        const cached = cachedSettings();
        const limit = restoreLimit(target);
        const asked = await api.overview(view, {
          kind,
          series,
          ...(cached === null ? {} : { settings: cached }),
          ...(limit === undefined ? {} : { limit }),
        });
        // Remembered settings are drawn only once they are confirmed against
        // the roles.
        const first =
          asked.ok && cached !== null
            ? await withConfirmedSettings(api, cached, asked.data)
            : asked;
        if (!first.ok) {
          // Cancelled because the page went: nothing to show, nothing to
          // forget.
          if (first.aborted === true) {
            return;
          }
          // A refused or failed refresh never leaves the remembered copy to be
          // drawn again.
          invalidateSnapshot(storage);
          clearSettingsCache(storage);
          const failure = await readFailure(first);
          if (isLatest()) {
            setPhase({ kind: 'failed', failure });
          }
          return;
        }
        // The first request is capped by the API; what was loaded beyond that
        // comes in as few calls as it can.
        let data = first.data;
        let incomplete = false;
        if (target > data.pane.items.length && data.pane.nextCursor !== null) {
          const more = await api.loadUpTo(data.pane, target, { kind, series });
          if (more.ok) {
            data = { ...data, pane: more.data };
          } else {
            incomplete = true;
          }
        }
        if (!isLatest()) {
          return;
        }
        signInWorked();
        rememberAnswer(snapshots ? view : null, data);
        const onScreen = shown.current;
        setNow(new Date());
        live.current = true;
        wanted.current = 0;
        if (options.quiet === true && onScreen !== null) {
          applyQuietly(onScreen, data, view, editsBefore);
          return;
        }
        setMore(IDLE);
        setPaneFetch(FETCH_IDLE);
        setAnnouncement(
          incomplete
            ? 'Some of the projects you had open could not be loaded again.'
            : '',
        );
        if (options.scrollY !== undefined) {
          pending.current = {
            scrollY: options.scrollY,
            projectIds: [],
            fallbackHeading: false,
          };
        }
        setState(parseListState(window.location.search, data.settings));
        setPhase({ kind: 'ready', overview: data });
      })();
    },
    [api, requests, applyQuietly, kind, series, snapshots, viewFor],
  );

  // Draws what was remembered the moment the page is up, then asks for the real
  // answer. Anything that can edit or see money waits for the header's sign-in
  // check first, so a role that has been taken away never sees the old, wider
  // copy (the server decides anyway; this only avoids a flash).
  useLayoutEffect(() => {
    const storage = browserStorage();
    const view = viewFor(parseView(window.location.search));
    // Before draw(): a drawn snapshot makes the fetch quiet, and a quiet fetch
    // asks for the view shown.
    shownView.current = view;
    const saved = parseListReturn(sessionStorage.getItem(LIST_RETURN_KEY));
    wanted.current =
      saved?.search === window.location.search ? saved.loaded : 0;
    const draw = () => {
      const snapshot = snapshots
        ? readSnapshot(storage, Date.now(), view)
        : null;
      if (snapshot !== null && !live.current) {
        shown.current = snapshot;
        pane.current = snapshot.pane;
        setState(parseListState(window.location.search, snapshot.settings));
        setPhase({ kind: 'ready', overview: snapshot });
      }
    };
    let timer: number | undefined;
    const remembered = snapshots
      ? readSnapshot(storage, Date.now(), view)
      : null;
    const checked = document.documentElement.hasAttribute(
      ROLES_CHECKED_ATTRIBUTE,
    );
    const onChecked = () => {
      // The header stores the roles right after this event, so look once it
      // has.
      timer = window.setTimeout(draw, 0);
    };
    if (remembered !== null) {
      if (
        checked ||
        !(remembered.settings.canEdit || remembered.settings.canSeeMoney)
      ) {
        draw();
      } else {
        document.addEventListener(TABS_CHANGED_EVENT, onChecked, {
          once: true,
        });
      }
    }
    fetchOverview({ quiet: true });
    return () => {
      document.removeEventListener(TABS_CHANGED_EVENT, onChecked);
      window.clearTimeout(timer);
    };
  }, [fetchOverview, snapshots, viewFor]);

  // A page restored from the back/forward cache is exactly as it was left:
  // check the person is still signed in, then bring the list up to date in
  // place. A list known to be stale (a change dropped its snapshot) is blanked
  // first rather than shown, and put back where it was.
  useEffect(() => {
    const onPageShow = (event: PageTransitionEvent) => {
      if (!event.persisted) {
        return;
      }
      const storage = browserStorage();
      const signedInBefore = readRolesCache(storage, Date.now()) !== null;
      const stale = snapshots && !snapshotPresent(storage);
      const scrollY = window.scrollY;
      if (!signedInBefore || stale) {
        wanted.current = pane.current?.items.length ?? 0;
        setPhase({ kind: 'loading' });
      }
      void sessionState().then((session) => {
        if (session === 'signedOut') {
          setPhase({ kind: 'loading' });
          leaveSignedOutPage();
          return;
        }
        fetchOverview(!signedInBefore || stale ? { scrollY } : { quiet: true });
      });
    };
    window.addEventListener('pageshow', onPageShow);
    return () => {
      window.removeEventListener('pageshow', onPageShow);
    };
  }, [fetchOverview, snapshots]);

  const load = () => {
    setPhase({ kind: 'loading' });
    fetchOverview();
  };

  // A tile picked a different set: fetch its first page; the tiles stay as they
  // are.
  const showView = useCallback(
    (view: ProjectView) => {
      shownView.current = view;
      paneEdits.current += 1;
      generation.current += 1;
      loadingMore.current = false;
      const isLatest = paneRequests.start();
      setPaneFetch({ kind: 'loading' });
      setMore(IDLE);
      setAnnouncement('');
      void api.loadPane({ view, kind, series }).then(async (result) => {
        if (!result.ok) {
          const failure = await readFailure(result);
          if (isLatest()) {
            setPaneFetch({ kind: 'failed', failure });
          }
          return;
        }
        if (!isLatest()) {
          return;
        }
        setPaneFetch(FETCH_IDLE);
        setPhase((previous) =>
          previous.kind === 'ready'
            ? {
                kind: 'ready',
                overview: { ...previous.overview, pane: result.data },
              }
            : previous,
        );
      });
    },
    [api, paneRequests, kind, series],
  );

  const changeState = useCallback(
    (next: ListState) => {
      setState(next);
      const view = viewFor(next);
      if (view !== shownView.current) {
        showView(view);
      }
    },
    [showView, viewFor],
  );

  // One more page. A button press also moves focus to the first new row; the
  // scroll trigger never moves focus. Only the latest answer counts.
  const loadMore = useCallback(
    (via: 'button' | 'scroll') => {
      const before = pane.current;
      const cursor = before?.nextCursor ?? null;
      if (before === null || cursor === null || loadingMore.current) {
        return;
      }
      loadingMore.current = true;
      setMore({ loading: true, failure: null });
      const isLatest = moreRequests.start();
      const startedIn = generation.current;
      void api
        .loadPane({ view: before.view, kind, series, cursor })
        .then(async (result) => {
          if (startedIn !== generation.current) {
            return;
          }
          loadingMore.current = false;
          if (!isLatest()) {
            return;
          }
          if (!result.ok) {
            const failure = await readFailure(result);
            setMore({ loading: false, failure });
            return;
          }
          const merged = mergePane(before, result.data);
          const added = merged.items
            .slice(before.items.length)
            .map((item) => item.project.id);
          if (via === 'button') {
            pending.current = {
              scrollY: null,
              projectIds: added,
              fallbackHeading: true,
            };
          }
          paneEdits.current += 1;
          setAnnouncement(
            loadedAnnouncement(
              before,
              merged,
              viewLabel(current.current, kind),
            ),
          );
          setMore(IDLE);
          setPhase((previous) =>
            previous.kind === 'ready'
              ? {
                  kind: 'ready',
                  overview: {
                    ...previous.overview,
                    pane: mergePane(previous.overview.pane, result.data),
                  },
                }
              : previous,
          );
        });
    },
    [api, moreRequests, kind, series],
  );

  // Runs after the loaded rows are in the page.
  const applyPending = useCallback(() => {
    const wanted = pending.current;
    if (wanted === null) {
      return;
    }
    pending.current = null;
    if (wanted.scrollY !== null) {
      window.scrollTo(0, wanted.scrollY);
    }
    for (const projectId of wanted.projectIds) {
      const row = document.querySelector<HTMLElement>(
        `[data-project-link="${CSS.escape(projectId)}"]`,
      );
      if (row !== null) {
        row.focus({ preventScroll: wanted.scrollY !== null });
        return;
      }
    }
    if (wanted.fallbackHeading) {
      document.getElementById(LIST_HEADING_ID)?.focus();
    }
  }, []);

  // The URL follows the list state, so Back, reload and a shared link all show
  // the same list.
  useEffect(() => {
    if (phase.kind !== 'ready') {
      return;
    }
    const search = serializeListState(state, scope);
    if (search !== window.location.search) {
      window.history.replaceState(
        window.history.state,
        '',
        `${window.location.pathname}${search}`,
      );
    }
  }, [phase, state, scope]);

  // Coming back from a project: the list is already as long as it was (one
  // request, or the snapshot), so scroll to where it was and focus that
  // project's row again.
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
    pending.current = {
      scrollY: saved.scrollY,
      projectIds: [saved.projectId],
      fallbackHeading: false,
    };
  }, [phase]);

  useEffect(() => {
    applyPending();
  }, [phase, applyPending]);

  const remember = (projectId: string) => {
    // The list as loaded so far, so Back draws it all at once.
    if (shown.current !== null && snapshots) {
      writeSnapshot(
        browserStorage(),
        Date.now(),
        shownView.current,
        shown.current,
      );
    }
    sessionStorage.setItem(
      LIST_RETURN_KEY,
      JSON.stringify({
        search: window.location.search,
        scrollY: window.scrollY,
        projectId,
        loaded: pane.current?.items.length ?? 0,
      }),
    );
  };

  if (phase.kind !== 'ready') {
    return (
      <div className="lb-root lb-wrap">
        <SlowNotice />
        <ListHeading
          settings={null}
          state={state}
          now={now}
          timeZone={boatTimeZoneOf(null)}
          count={0}
          onWho={() => undefined}
          kind={kind}
          onKind={onKind}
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
      <SlowNotice />
      <ProjectsView
        overview={phase.overview}
        searchApi={api}
        state={state}
        now={now}
        timeZone={timeZone}
        fetch={paneFetch}
        more={more}
        announcement={announcement}
        kind={kind}
        series={series}
        onKind={onKind}
        onState={changeState}
        onMore={loadMore}
        onRetry={() => {
          showView(shownView.current);
        }}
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
          kind={kind}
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

const SECTIONS: readonly { id: ProjectKind; label: string }[] = [
  { id: 'Project', label: 'Projects' },
  { id: 'Maintenance', label: 'Maintenance' },
];

interface HeadingProps {
  kind?: ProjectKind;
  onKind?: (kind: ProjectKind) => void;
  settings: Settings | null;
  state: ListState;
  now: Date;
  timeZone: string;
  count: number;
  onWho: (who: string | null) => void;
  // A reading was added from the Maintenance page.
  onReading?: () => void;
}

function ListHeading({
  kind = 'Project',
  onKind = () => undefined,
  settings,
  state,
  now,
  timeZone,
  count,
  onWho,
  onReading,
}: HeadingProps) {
  const people = settings === null ? [] : assigneesOf(settings);
  const options = [{ key: null, name: 'Everyone' }, ...people];
  return (
    <div className="lb-head">
      <div>
        <h1 className="sr-only">Logbook</h1>
        <fieldset className="lb-seg lb-big lb-seg-tabs">
          <legend>Logbook</legend>
          {SECTIONS.map((entry) => (
            <label key={entry.id}>
              <input
                type="radio"
                name="lb-section"
                value={entry.id}
                checked={kind === entry.id}
                onChange={() => {
                  onKind(entry.id);
                }}
              />
              {entry.label}
            </label>
          ))}
          <a href="/logbook/inventory/">Inventory</a>
        </fieldset>
        {kind === 'Maintenance' && settings?.canEdit === true && (
          <AddReadingButton
            timeZone={timeZone}
            {...(onReading === undefined ? {} : { onSaved: onReading })}
          />
        )}
      </div>
      {settings !== null && (
        <div className="lb-head-right">
          <p className="lb-date">
            {todayLine(now, timeZone)} · {plural(count, wordsFor(kind).one)}
          </p>
          <fieldset
            className={
              people.length > SWITCH_ONE_LINE_MAX
                ? 'lb-seg lb-big lb-seg-many'
                : 'lb-seg lb-big'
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
        </div>
      )}
    </div>
  );
}

// "Tuesday 8 Dec 2026", the boat's date today.
export function todayLine(now: Date, timeZone: string): string {
  const weekday = new Intl.DateTimeFormat('en-US', {
    weekday: 'long',
    timeZone,
  }).format(now);
  return `${weekday} ${formatFullDay(now.toISOString(), timeZone)}`;
}

interface ViewProps {
  kind?: ProjectKind;
  // One series of jobs is listed, not the kind's usual views.
  series?: string | null;
  onKind?: (kind: ProjectKind) => void;
  overview: Overview;
  state: ListState;
  now: Date;
  timeZone: string;
  // A different view being fetched, or why it failed.
  fetch?: PaneFetch;
  // Loading more of the pane now, or why the last try failed.
  more?: MoreStatus;
  // The polite "N more loaded" message.
  announcement?: string;
  onState: (state: ListState) => void;
  onMore?: (via: 'button' | 'scroll') => void;
  onRetry?: () => void;
  onOpen?: (projectId: string) => void;
  onCreate?: () => void;
  // The box searching the logbook is drawn only when this is given.
  searchApi?: Pick<LogbookApi, 'search' | 'loadPane'>;
}

// What the landing page draws; money only when settings say so (canSeeMoney,
// security section 1).
export function ProjectsView({
  kind = 'Project',
  series = null,
  onKind = () => undefined,
  overview,
  state,
  now,
  timeZone,
  fetch = FETCH_IDLE,
  more = IDLE,
  announcement = '',
  onState,
  onMore,
  onRetry,
  onOpen,
  onCreate,
  searchApi,
}: ViewProps) {
  const { settings, pane, dashboard } = overview;
  const search = useLogbookSearch(searchApi, state.tile, kind);
  const words = wordsFor(kind);
  const jobs = kind === 'Maintenance';
  const searching = search.state.kind !== 'idle';
  const found = search.state.kind === 'done' ? search.state.hits : null;
  const ctx = makeContext(now, timeZone, state.who);
  const money = settings.canSeeMoney && !jobs;
  const idle = fetch.kind === 'idle';
  const list = idle ? visibleInPane(pane, state, ctx) : [];
  const person = assigneeName(settings, state.who);
  const tileLabel =
    TILES.find((tile) => tile.id === state.tile) === undefined
      ? null
      : viewLabel(state, kind);
  const filtering = person !== null || tileLabel !== null;
  const shown = person === null ? pane.total : list.length;
  const filterAnnouncement =
    filtering && idle
      ? [
          `Showing ${plural(shown, words.one)}`,
          person === null ? null : `assigned to, or with tasks for, ${person}`,
          tileLabel,
        ]
          .filter((part) => part !== null)
          .join(' · ')
      : '';

  // Choosing a person clears the tile, as in prototype D.
  const setWho = (who: string | null) => {
    onState({ ...state, who, tile: null });
  };

  return (
    <>
      <ListHeading
        kind={kind}
        onKind={onKind}
        settings={settings}
        state={state}
        now={now}
        timeZone={timeZone}
        count={pane.total}
        onWho={setWho}
        {...(onRetry === undefined ? {} : { onReading: onRetry })}
      />
      <Tiles overview={overview} state={state} kind={kind} onState={onState} />
      {series !== null && (
        <p className="lb-filter-note">
          Showing one series of jobs, every time it came due.{' '}
          <a href={JOBS_HREF}>Show all jobs</a>
        </p>
      )}
      <div className="lb-split">
        <section className="lb-panel lb-list" aria-labelledby={LIST_HEADING_ID}>
          <div className="lb-panel-head">
            <h2 id={LIST_HEADING_ID} tabIndex={-1}>
              {words.all}
            </h2>
            {!searching && (
              <label className="lb-ctl lb-sort-phone">
                Sort{' '}
                <select
                  value={state.sort ?? ''}
                  onChange={(event) => {
                    const sort =
                      event.target.value === ''
                        ? null
                        : (event.target.value as SortKey);
                    onState({ ...state, sort, dir: defaultDirection(sort) });
                  }}
                >
                  <option value="">Default order</option>
                  {sortOptions(money, kind).map((option) => (
                    <option key={option.key} value={option.key}>
                      {option.label}
                    </option>
                  ))}
                </select>
              </label>
            )}
            {!searching && state.sort !== null && (
              <button
                type="button"
                className="lb-linkbtn"
                onClick={() => {
                  onState({ ...state, sort: null, dir: 1 });
                }}
              >
                Back to default order
              </button>
            )}
            {searchApi !== undefined && (
              <SearchBox search={search} kind={kind} />
            )}
            {settings.canEdit && (
              <button
                type="button"
                className="lb-btn lb-small"
                onClick={onCreate}
              >
                <Icon name="plus" /> {words.add}
              </button>
            )}
          </div>
          {/* Announced on its own, so the buttons below aren't inside a live
              region. */}
          <p className="sr-only" role="status">
            {announcement === '' ? filterAnnouncement : announcement}
          </p>
          {!searching && filtering && (
            <div className="lb-filter-note">
              {!idle
                ? 'Loading'
                : person === null
                  ? `Showing ${String(pane.total)}`
                  : `Showing ${String(list.length)} of the ${String(pane.items.length)} loaded`}
              {person !== null && (
                <>
                  {' · '}
                  {jobs ? 'Jobs' : 'Projects'} assigned to, or with tasks for,{' '}
                  <strong>{person}</strong>
                </>
              )}
              {tileLabel !== null && <> · {tileLabel}</>}
              {person !== null && idle && pane.nextCursor !== null && (
                <> · More may be on the next pages</>
              )}
              {tileLabel !== null && (
                <button
                  type="button"
                  className="lb-linkbtn"
                  onClick={() => {
                    onState({ ...state, tile: null });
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
          {!searching && fetch.kind === 'failed' && (
            <div className="lb-pad">
              <FailureNote
                failure={fetch.failure}
                onReload={onRetry ?? (() => undefined)}
              />
            </div>
          )}
          {searching && <SearchNote state={search.state} kind={kind} />}
          {found !== null && found.items.length > 0 && (
            <ProjectTable
              list={found.items}
              settings={settings}
              kind={kind}
              ctx={ctx}
              now={now}
              state={state}
              person={null}
              empty=""
              matches={found.matches}
              onState={onState}
              {...(onOpen === undefined ? {} : { onOpen })}
            />
          )}
          {!searching && (
            <ProjectTable
              list={list}
              settings={settings}
              kind={kind}
              ctx={ctx}
              now={now}
              state={state}
              person={person}
              empty={
                fetch.kind === 'loading'
                  ? `Loading ${words.many}…`
                  : fetch.kind === 'failed'
                    ? `The ${words.many} could not be loaded.`
                    : pane.total === 0
                      ? jobs && state.tile === null && series === null
                        ? `No jobs yet.${settings.canEdit ? ' Use “Add a job” to add the first.' : ''}`
                        : `No ${words.many} match.`
                      : `No loaded ${words.many} match.`
              }
              onState={onState}
              {...(onOpen === undefined ? {} : { onOpen })}
            />
          )}
          {!searching &&
            idle &&
            pane.nextCursor !== null &&
            onMore !== undefined && (
              <MoreControl
                pane={pane}
                label={viewLabel(state, kind)}
                noun={words.many}
                status={more}
                auto={person === null}
                onMore={onMore}
              />
            )}
        </section>
        <Pane
          recent={recentlyUpdated(dashboard, pane, state.who)}
          renewals={jobs ? nextRenewals(dashboard) : []}
          totals={money ? moneyTotals(dashboard) : null}
          kind={kind}
          ctx={ctx}
          now={now}
          {...(onOpen === undefined ? {} : { onOpen })}
        />
      </div>
    </>
  );
}

interface MoreProps {
  pane: Pane;
  label: string;
  noun: string;
  status: MoreStatus;
  // Load as the end of the list scrolls into view. Off while Tasks for narrows
  // the list, so a short filtered list doesn't keep loading page after page.
  auto: boolean;
  onMore: (via: 'button' | 'scroll') => void;
}

// A visible Load more button (keyboard and screen readers), plus an unseen
// marker that loads the next page when scrolled into view. Neither moves focus
// unless the person pressed the button.
function MoreControl({ pane, label, noun, status, auto, onMore }: MoreProps) {
  const marker = useRef<HTMLDivElement>(null);
  const loaded = pane.items.length;
  const failed = status.failure !== null;
  useEffect(() => {
    const node = marker.current;
    if (
      !auto ||
      node === null ||
      status.loading ||
      failed ||
      typeof IntersectionObserver === 'undefined'
    ) {
      return;
    }
    const observer = new IntersectionObserver(
      (entries) => {
        if (entries.some((entry) => entry.isIntersecting)) {
          onMore('scroll');
        }
      },
      { rootMargin: '0px 0px 240px 0px' },
    );
    observer.observe(node);
    return () => {
      observer.disconnect();
    };
  }, [auto, loaded, status.loading, failed, onMore]);

  return (
    <div className="lb-more">
      <p className="lb-muted">{shownText(pane)}</p>
      <button
        type="button"
        className="lb-btn lb-small"
        disabled={status.loading}
        aria-disabled={status.loading}
        onClick={() => {
          onMore('button');
        }}
      >
        {status.loading ? 'Loading…' : 'Load more'}
        <span className="sr-only">
          {' '}
          {noun} in {label}
        </span>
      </button>
      {status.failure !== null && (
        <FailureNote
          failure={status.failure}
          onReload={() => {
            onMore('button');
          }}
        />
      )}
      <div ref={marker} className="lb-sentinel" aria-hidden="true" />
    </div>
  );
}

interface TilesProps {
  kind: ProjectKind;
  overview: Overview;
  state: ListState;
  onState: (state: ListState) => void;
}

// The counts are the whole vessel's, from the dashboard, never from the rows
// loaded.
function Tiles({ overview, state, kind, onState }: TilesProps) {
  const counts = tileCounts(overview.dashboard, kind);
  const toggle = (id: TileId) => {
    onState({ ...state, tile: state.tile === id ? null : id });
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
            className={
              tile.alert
                ? 'lb-tile lb-alert'
                : tile.muted
                  ? 'lb-tile lb-muted'
                  : 'lb-tile'
            }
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
      </div>
    </section>
  );
}

interface TableProps {
  list: readonly ProjectSummary[];
  settings: Settings;
  kind: ProjectKind;
  ctx: Context;
  now: Date;
  state: ListState;
  person: string | null;
  empty: string;
  // Search results: project id → where the words were found. Sorting is off,
  // the server's order stands.
  matches?: ReadonlyMap<string, string>;
  onState: (state: ListState) => void;
  onOpen?: (projectId: string) => void;
}

function ProjectTable({
  list,
  settings,
  kind,
  ctx,
  now,
  state,
  person,
  empty,
  matches,
  onState,
  onOpen,
}: TableProps) {
  const jobs = kind === 'Maintenance';
  const money = settings.canSeeMoney && !jobs;
  const columns: { key: SortKey | 'notes'; label: string; cls: string }[] = [
    { key: 'title', label: jobs ? 'Job' : 'Project', cls: 'title' },
    { key: 'status', label: 'Status', cls: 'status' },
    { key: 'priority', label: 'Priority', cls: 'prio' },
    { key: 'tasks', label: 'Tasks', cls: 'tasks' },
    ...(jobs
      ? []
      : [
          {
            key: 'next' as const,
            label: person === null ? 'Next task' : `Next task (${person})`,
            cls: 'next',
          },
        ]),
    { key: 'due', label: 'Due', cls: 'due' },
    { key: 'notes', label: 'Notes', cls: 'notes' },
    { key: 'updated', label: 'Updated', cls: 'updated' },
    ...(money
      ? [{ key: 'budget' as const, label: 'Spent of budget', cls: 'money' }]
      : []),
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
            if (matches !== undefined || column.key === 'notes') {
              return (
                <th
                  key={column.key}
                  scope="col"
                  className={`lb-c-${column.cls}`}
                >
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
                {...(sorted
                  ? {
                      'aria-sort': state.dir === 1 ? 'ascending' : 'descending',
                    }
                  : {})}
              >
                <button
                  type="button"
                  onClick={() => {
                    onState(toggleSort(state, key));
                  }}
                >
                  {column.label}
                  <Icon
                    name={sorted ? (state.dir === 1 ? 'up' : 'down') : 'sort'}
                  />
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
              {empty}
            </td>
          </tr>
        )}
        {list.map((summary) => {
          const { project, tasks } = summary;
          const job = jobs ? jobOf(project) : null;
          const next = nextTask(summary, ctx);
          const projectMoney = money ? project.money : null;
          const hasBudget =
            projectMoney?.budget !== null && projectMoney?.budget !== undefined;
          const currency = projectMoney?.currency ?? 'USD';
          const budget = toNumber(projectMoney?.budget);
          const cost = toNumber(projectMoney?.spent);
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
                {matches?.has(project.id) === true && (
                  <span className="lb-match">
                    Matched in {matches.get(project.id)}
                  </span>
                )}
                {project.assignedTo !== null && (
                  <span className="lb-owner">
                    <Who
                      name={projectAssigneeName(settings, project)}
                      tone={assigneeTone(settings, project.assignedTo)}
                      former={project.assignedToFormer === true}
                    />
                  </span>
                )}
                {project.status === 'Blocked' && (
                  <span className="lb-why">
                    <b>Blocked:</b> {project.blockedReason}
                  </span>
                )}
              </td>
              <td className="lb-c-status">
                <StatusChip status={project.status} kind={kind} />
              </td>
              <td className="lb-c-prio">
                <PriorityTag priority={project.priority} />
              </td>
              <td className="lb-c-tasks">
                <span className="lb-tasks-mini">
                  <span>
                    {doneCount(tasks)} of {tasks.length} done
                  </span>
                  <Bar
                    percent={
                      tasks.length === 0
                        ? 0
                        : (doneCount(tasks) / tasks.length) * 100
                    }
                  />
                </span>
              </td>
              {!jobs && (
                <td className="lb-c-next">
                  {next?.dueDate ? (
                    <span className="lb-next">
                      <span>
                        <span className="lb-phone-only">Next task </span>
                        <span className="lb-num">
                          {formatDay(next.dueDate, ctx.timeZone, now)}
                        </span>
                      </span>
                      <TimingTag
                        timing={taskTiming(
                          next,
                          project,
                          ctx.today,
                          ctx.timeZone,
                        )}
                      />
                    </span>
                  ) : (
                    <span className="lb-muted">
                      —<span className="sr-only">nothing due</span>
                    </span>
                  )}
                </td>
              )}
              <td className="lb-c-due">
                {project.dueDate === null ? (
                  <span className="lb-muted">No due date</span>
                ) : (
                  <span className="lb-next">
                    <span>
                      <span className="lb-phone-only">
                        {jobs ? 'Job' : 'Project'} due{' '}
                      </span>
                      <span className="lb-num">
                        {formatDay(project.dueDate, ctx.timeZone, now)}
                      </span>
                    </span>
                    <TimingTag
                      timing={
                        job === null
                          ? projectTiming(project, ctx.today, ctx.timeZone)
                          : jobTiming(job, isOpen(project))
                      }
                    />
                  </span>
                )}
                {job !== null && dueByMeterText(job) !== null && (
                  <span className="lb-cat">{dueByMeterText(job)}</span>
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
                        <span className="lb-muted">
                          of {formatMoney(budget, currency)}
                        </span>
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

interface MoneySectionViewProps {
  section: MoneySection;
  currency: string;
  // "open" or "completed": the bar's label reads "N% of open budgets spent".
  barWord: string;
}

// One section's lines: budgeted (spent, of budget, left, bar), spent without a
// budget, and the total when both show. Spending past the budget reads
// "$50 over budget" in every section.
function MoneySectionLines({
  section,
  currency,
  barWord,
}: MoneySectionViewProps) {
  return (
    <>
      {section.budget > 0 && (
        <>
          <span className="lb-row">
            <span>
              <span className="lb-n lb-num">
                {formatMoney(section.spent, currency)}
              </span>{' '}
              <span className="lb-s">spent</span>
            </span>
            <span className="lb-s">
              of {formatMoney(section.budget, currency)} budgeted ·{' '}
              {section.left < 0
                ? `${formatMoney(-section.left, currency)} over budget`
                : `${formatMoney(section.left, currency)} left`}
            </span>
          </span>
          <Bar
            percent={section.percentSpent}
            label={`${String(section.percentSpent)}% of ${barWord} budgets spent`}
          />
        </>
      )}
      {section.spentWithoutBudget > 0 && (
        <>
          <span className="lb-row">
            <span>
              <span className="lb-n lb-num">
                {formatMoney(section.spentWithoutBudget, currency)}
              </span>{' '}
              <span className="lb-s">spent without a budget</span>
            </span>
          </span>
          <Bar percent={100} />
        </>
      )}
      {section.budget > 0 && section.spentWithoutBudget > 0 && (
        <span className="lb-row">
          <span>
            <span className="lb-n lb-num">
              {formatMoney(sectionSpent(section), currency)}
            </span>{' '}
            <span className="lb-s">spent total</span>
          </span>
        </span>
      )}
    </>
  );
}

// The money card: per currency, an open section, a completed section and, when
// both have spending, a grand total over the two.
function MoneyCard({ totals }: { totals: readonly MoneyTotals[] }) {
  const several = totals.length > 1;
  const shown = totals.filter(
    (total) => hasMoney(total) || hasMoney(total.completed),
  );
  return (
    <section
      className="lb-panel lb-money"
      role="group"
      aria-label="Money"
      data-money="true"
    >
      <div className="lb-panel-head">
        <h2>
          <Icon name="lock" /> Money
        </h2>
      </div>
      <div className="lb-money-body">
        {shown.length === 0 ? (
          <p className="lb-muted">No budgets set on projects yet.</p>
        ) : (
          shown.map((total) => {
            const suffix = several ? ` · ${total.currency}` : '';
            const open = hasMoney(total);
            const done = hasMoney(total.completed);
            return (
              <span key={total.currency} className="lb-money-row">
                {open && (
                  <span
                    className="lb-money-section"
                    role="group"
                    aria-labelledby={`lb-money-open-${total.currency}`}
                  >
                    <h3
                      id={`lb-money-open-${total.currency}`}
                      className="lb-count"
                    >
                      {`Open projects${suffix}`}
                    </h3>
                    <MoneySectionLines
                      section={total}
                      currency={total.currency}
                      barWord="open"
                    />
                  </span>
                )}
                {done && (
                  <span
                    className="lb-money-section lb-money-done"
                    role="group"
                    aria-labelledby={`lb-money-done-${total.currency}`}
                  >
                    <h3
                      id={`lb-money-done-${total.currency}`}
                      className="lb-count"
                    >
                      {`Completed projects${suffix}`}
                    </h3>
                    <MoneySectionLines
                      section={total.completed}
                      currency={total.currency}
                      barWord="completed"
                    />
                  </span>
                )}
                {open &&
                  done &&
                  sectionSpent(total) > 0 &&
                  sectionSpent(total.completed) > 0 && (
                    <span className="lb-row lb-money-grand">
                      <span>
                        <span className="lb-n lb-num">
                          {formatMoney(
                            sectionSpent(total) + sectionSpent(total.completed),
                            total.currency,
                          )}
                        </span>{' '}
                        <span className="lb-s">{`Spent in total${suffix}`}</span>
                      </span>
                    </span>
                  )}
              </span>
            );
          })
        )}
      </div>
    </section>
  );
}

interface PaneProps {
  kind: ProjectKind;
  recent: readonly RecentProject[];
  // The next open renewals, for the Maintenance view; none draws no card.
  renewals: readonly Project[];
  // Null when the settings hide money (Crew): the panel isn't drawn at all.
  totals: readonly MoneyTotals[] | null;
  ctx: Context;
  now: Date;
  onOpen?: (projectId: string) => void;
}

function Pane({ kind, recent, renewals, totals, ctx, now, onOpen }: PaneProps) {
  return (
    <div className="lb-pane">
      {renewals.length > 0 && (
        <section className="lb-panel" aria-labelledby="lb-renewals-h">
          <div className="lb-panel-head">
            <h2 id="lb-renewals-h">Renewals due</h2>
          </div>
          <ul className="lb-recent">
            {renewals.map((renewal) => (
              <li key={renewal.id}>
                <a
                  href={projectHref(renewal.id)}
                  onClick={() => {
                    onOpen?.(renewal.id);
                  }}
                >
                  {renewal.title}
                </a>
                <span className="lb-meta">
                  {renewalDueText(renewal, now, ctx.timeZone)}
                </span>
              </li>
            ))}
          </ul>
        </section>
      )}
      {totals !== null && <MoneyCard totals={totals} />}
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
                <StatusChip status={project.status} kind={kind} />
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
    </div>
  );
}
