/*
 * Module Name
 *
 *      SettingsApp.tsx
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *
 * Abstract
 *
 *      The Owner's settings page (built to Prototype C): A's sidebar and
 *      search, a Home entry, independent pane scrolling on desktop and an
 *      iOS-style drill-in list with a sticky Back on a phone. Docs: settings.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useCallback, useEffect, useRef, useState } from 'react';
import {
  Control,
  ComingSoon,
  NoticeLine,
  Switch,
  StatusLine,
  idOf,
} from './controls';
import { Icon } from './icons';
import {
  GROUPS,
  groupBy,
  isComingSoon,
  isEditable,
  companionText,
  isStacked,
  listedRows,
  navOrder,
  nextNavId,
  searchSettings,
  type CategoryView,
  type SettingView,
} from './model';
import { DEFAULT_PREFS, loadPrefs, savePrefs, type AdminPrefs } from './prefs';
import { button } from './ui';
import { useSettings, type SettingsModel } from './use-settings';

type Page = string; // 'home' or a category id

const CATEGORY_ICONS: Record<string, string> = {
  general: 'boat',
  public: 'shield',
  map: 'map',
  projects: 'wrench',
  media: 'photo',
  people: 'people',
  alerts: 'bell',
  advanced: 'sliders',
  about: 'info',
};

const iconOf = (category: string) => CATEGORY_ICONS[category] ?? 'info';
const isPhone = () => window.matchMedia('(max-width: 767px)').matches;
const reducedMotion = () =>
  window.matchMedia('(prefers-reduced-motion: reduce)').matches;
const navId = (id: string) => `settings-nav-${id}`;
const rowId = (key: string) =>
  `settings-row-${key.replace(/[^A-Za-z0-9]/g, '-')}`;

// A switch shown inside another setting's row: its own label, its own saved
// value and its own status line.
function Companion({
  setting,
  model,
}: {
  setting: SettingView;
  model: SettingsModel;
}) {
  return (
    <div className="w-full text-sm">
      <div className="flex items-center justify-between gap-3">
        <span id={idOf(setting.key, 'label')}>{companionText(setting)}</span>
        <Control setting={setting} model={model} />
      </div>
      <p id={idOf(setting.key, 'help')} className="sr-only">
        {setting.help}
      </p>
      <StatusLine setting={setting} model={model} />
    </div>
  );
}

export function Row({
  setting,
  model,
  flash,
}: {
  setting: SettingView;
  model: SettingsModel;
  flash: boolean;
}) {
  const stacked = isStacked(setting);
  const inlineOnPhone =
    ['bool', 'text'].includes(setting.type) &&
    !stacked &&
    setting.kind !== 'value';
  const wideToggle = setting.type === 'bool';
  // A read-only fact is a label and a value on one line at every width, like a
  // table row.
  const inlineFact = setting.kind === 'fact' && !stacked;
  const status = model.status[setting.key];
  // Settings shown inside this row, under its control (a missing one is simply
  // not drawn).
  const companions = (setting.companions ?? []).flatMap((key) => {
    const found = model.settings.find((candidate) => candidate.key === key);
    return found === undefined ? [] : [found];
  });
  const canReset =
    isEditable(setting) && !setting.isDefault && status?.state !== 'saving';
  return (
    <div
      id={rowId(setting.key)}
      tabIndex={-1}
      className={`px-4 py-3 outline-none ${flash ? 'bg-nasha-mist text-nasha-navy ring-3 ring-accent ring-inset' : ''} ${
        stacked
          ? 'flex flex-col gap-3'
          : inlineFact
            ? 'flex flex-row items-start justify-between gap-3 sm:gap-6'
            : `flex gap-3 sm:flex-row sm:items-start sm:justify-between sm:gap-6 ${
                wideToggle || inlineOnPhone
                  ? 'flex-row items-center justify-between'
                  : 'flex-col'
              }`
      }`}
    >
      <div className="min-w-0 flex-1">
        <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
          <span id={idOf(setting.key, 'label')} className="font-semibold">
            {setting.label}
          </span>
          {isComingSoon(setting) ? <ComingSoon /> : null}
          {setting.publishes ? (
            <span className="rounded-full bg-nasha-navy px-2 py-0.5 text-xs font-semibold text-white dark:bg-nasha-teal dark:text-nasha-night">
              Public
            </span>
          ) : null}
          {setting.provisional && setting.kind === 'value' ? (
            <span className="rounded-full border border-ink-muted/50 px-2 py-0.5 text-xs font-semibold text-ink-muted">
              Placeholder value
            </span>
          ) : null}
        </div>
        <p
          id={idOf(setting.key, 'help')}
          className={`text-sm ${flash ? 'text-nasha-dusk' : 'text-ink-muted'}`}
        >
          {setting.help}
        </p>
        <NoticeLine setting={setting} />
        <StatusLine setting={setting} model={model} />
        {canReset ? (
          <button
            type="button"
            className="mt-1 text-sm font-semibold text-accent underline underline-offset-2"
            onClick={() => {
              model.reset(setting);
            }}
          >
            Reset to default
            <span className="sr-only"> for {setting.label}</span>
          </button>
        ) : null}
      </div>
      <div
        className={
          stacked
            ? 'w-full'
            : inlineFact
              ? 'max-w-[60%] min-w-0 pt-0.5 text-right'
              : 'shrink-0 sm:pt-0.5'
        }
      >
        <Control setting={setting} model={model} />
        {companions.length > 0 ? (
          <div className="mt-2 w-full space-y-2">
            {companions.map((companion) => (
              <Companion
                key={companion.key}
                setting={companion}
                model={model}
              />
            ))}
          </div>
        ) : null}
      </div>
    </div>
  );
}

function Sections({
  rows,
  model,
  flashKey,
  prefix,
}: {
  rows: SettingView[];
  model: SettingsModel;
  flashKey: string | null;
  prefix: string;
}) {
  return (
    <>
      {groupBy(rows, (row) => row.section).map(([section, list]) => (
        <section
          key={section}
          aria-labelledby={`${prefix}-${section}`}
          className="mt-6 first:mt-0"
        >
          <h3
            id={`${prefix}-${section}`}
            className="mb-1.5 px-4 text-xs font-bold tracking-wide text-ink-muted uppercase"
          >
            {section}
          </h3>
          <div className="divide-y divide-line overflow-hidden rounded-xl border border-line bg-surface">
            {list.map((row) => (
              <Row
                key={row.key}
                setting={row}
                model={model}
                flash={flashKey === row.key}
              />
            ))}
          </div>
        </section>
      ))}
    </>
  );
}

function Display({
  prefs,
  onChange,
}: {
  prefs: AdminPrefs;
  onChange: (next: AdminPrefs) => void;
}) {
  return (
    <section aria-labelledby="settings-display" className="mt-8">
      <h3
        id="settings-display"
        className="mb-1.5 px-4 text-xs font-bold tracking-wide text-ink-muted uppercase"
      >
        This browser
      </h3>
      <div className="overflow-hidden rounded-xl border border-line bg-surface">
        <div className="flex items-center justify-between gap-6 px-4 py-3">
          <div>
            <span id="settings-remember-label" className="font-semibold">
              Remember my place in each category
            </span>
            <p id="settings-remember-help" className="text-sm text-ink-muted">
              Return to where you were when you switch back. Off: the pane
              starts at the top. Kept in this browser only.
            </p>
          </div>
          <Switch
            checked={prefs.rememberPlace}
            labelledBy="settings-remember-label"
            describedBy="settings-remember-help"
            onChange={(next) => {
              onChange({ ...prefs, rememberPlace: next });
            }}
          />
        </div>
      </div>
    </section>
  );
}

export default function SettingsApp() {
  const model = useSettings();
  const [page, setPage] = useState<Page>('home');
  const [drilled, setDrilled] = useState(false); // phone: a page instead of the list
  const [query, setQuery] = useState('');
  const [flashKey, setFlashKey] = useState<string | null>(null);
  const [focusHeading, setFocusHeading] = useState(0);
  // Read on the client only: the first render is the loading state, so nothing
  // here is in the server's markup.
  const [prefs, setPrefs] = useState<AdminPrefs>(() =>
    typeof window === 'undefined'
      ? DEFAULT_PREFS
      : loadPrefs(window.localStorage),
  );
  const paneRef = useRef<HTMLElement>(null);
  const headingRef = useRef<HTMLHeadingElement>(null);
  const places = useRef(new Map<string, number>());
  const searching = query.trim() !== '';
  const showPane = drilled || searching;
  const results = searchSettings(model.settings, query, model.categories);
  const order = navOrder(model.categories);
  const category = model.categories.find((candidate) => candidate.id === page);

  // Switching pages: back to the top, or to the remembered place when the
  // browser preference says so.
  useEffect(() => {
    const pane = paneRef.current;
    if (pane) {
      pane.scrollTop = prefs.rememberPlace
        ? (places.current.get(page) ?? 0)
        : 0;
    }
    if (isPhone()) {
      window.scrollTo(0, 0);
    }
    // Only a change of page or search counts, not a change of preference.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [page, searching]);

  useEffect(() => {
    if (focusHeading > 0) {
      headingRef.current?.focus({ preventScroll: true });
    }
  }, [focusHeading]);

  useEffect(() => {
    if (flashKey === null) {
      return undefined;
    }
    const row = document.getElementById(rowId(flashKey));
    row?.scrollIntoView({
      block: 'center',
      behavior: reducedMotion() ? 'auto' : 'smooth',
    });
    row?.focus({ preventScroll: true });
    const timer = window.setTimeout(() => {
      setFlashKey(null);
    }, 2500);
    return () => {
      window.clearTimeout(timer);
    };
  }, [flashKey, page]);

  const go = useCallback(
    (next: Page) => {
      if (paneRef.current) {
        places.current.set(page, paneRef.current.scrollTop);
      }
      setPage(next);
    },
    [page],
  );

  // From the sidebar on desktop focus stays on the item pressed; on a phone the
  // list goes away, so focus the heading.
  const openFromNav = (id: Page) => {
    go(id);
    setDrilled(true);
    if (isPhone()) {
      setFocusHeading((count) => count + 1);
    }
  };
  const openFromPane = (id: Page) => {
    setQuery('');
    go(id);
    setDrilled(true);
    setFocusHeading((count) => count + 1);
  };
  const jump = (setting: SettingView) => {
    setQuery('');
    go(setting.category);
    setDrilled(true);
    setFlashKey(setting.key);
  };
  const back = () => {
    setDrilled(false);
    window.setTimeout(() => {
      document.getElementById(navId(page))?.focus();
    }, 0);
  };
  const changePrefs = (next: AdminPrefs) => {
    setPrefs(next);
    savePrefs(window.localStorage, next);
  };

  const navButton = (id: Page, label: string, icon: string) => {
    const on = page === id;
    return (
      <li key={id}>
        <button
          id={navId(id)}
          type="button"
          aria-current={on ? 'page' : undefined}
          tabIndex={on ? 0 : -1}
          onClick={() => {
            openFromNav(id);
          }}
          onKeyDown={(event) => {
            const next = nextNavId(order, page, event.key);
            if (next !== null) {
              event.preventDefault();
              go(next);
              document.getElementById(navId(next))?.focus();
            }
          }}
          className={`flex w-full items-center gap-3 rounded-lg px-2 py-1.5 text-left text-sm font-semibold ${
            on
              ? 'md:bg-accent md:text-page'
              : 'text-ink hover:bg-surface md:hover:bg-surface'
          }`}
        >
          <span
            className={`inline-flex size-7 items-center justify-center rounded-md ${
              on
                ? 'bg-accent text-page md:bg-page md:text-accent'
                : 'bg-accent text-page'
            }`}
          >
            <Icon name={icon} size={16} />
          </span>
          <span className="flex-1">{label}</span>
          <span className="text-ink-muted md:hidden">
            <Icon name="chevron" size={16} />
          </span>
        </button>
      </li>
    );
  };

  if (model.load === 'loading') {
    return (
      <p role="status" className="mx-auto max-w-6xl px-5 py-16 text-ink-muted">
        Loading settings…
      </p>
    );
  }
  if (model.load !== 'ready') {
    return (
      <div className="mx-auto max-w-2xl px-5 py-16">
        <h2 className="text-2xl font-bold">Settings</h2>
        <p
          role="alert"
          className="mt-3 font-semibold text-red-800 dark:text-red-300"
        >
          {model.load === 'unauthorized'
            ? 'You are signed out. Sign in as the owner to change settings.'
            : model.load === 'forbidden'
              ? 'Only the owner can change settings.'
              : 'The settings could not be loaded. Nothing was changed.'}
          {model.loadMessage ? ` ${model.loadMessage}` : ''}
        </p>
        <button
          type="button"
          className={`${button} mt-4`}
          onClick={model.reload}
        >
          Try again
        </button>
      </div>
    );
  }

  const heading = searching
    ? `Results for “${query.trim()}”`
    : page === 'home'
      ? 'Home'
      : (category?.label ?? '');
  const rowsOf = (id: string) =>
    listedRows(model.settings).filter((row) => row.category === id);

  return (
    <div className="mx-auto max-w-6xl px-5 pt-4 pb-6 md:pb-4">
      {/* Desktop: the box is the space under the sticky header; only the
          category list and the pane scroll, each inside itself. */}
      <div className="relative mt-4 grid rounded-2xl border border-line bg-page md:mt-0 md:h-[calc(100dvh-var(--header-h,112px)-2rem)] md:min-h-[26rem] md:grid-cols-[17.5rem_1fr] md:grid-rows-[auto_minmax(0,1fr)] md:overflow-hidden">
        <div
          className={`${drilled && !searching ? 'hidden md:block' : 'block'} border-line p-3 md:col-start-1 md:row-start-1 md:border-r md:pb-0`}
        >
          <form
            role="search"
            onSubmit={(event) => {
              event.preventDefault();
            }}
          >
            <label htmlFor="settings-search" className="sr-only">
              Search settings
            </label>
            <div className="relative">
              <span className="pointer-events-none absolute top-1/2 left-3 -translate-y-1/2 text-ink-muted">
                <Icon name="search" size={16} />
              </span>
              <input
                id="settings-search"
                type="search"
                value={query}
                autoComplete="off"
                placeholder="Search"
                onChange={(event) => {
                  setQuery(event.target.value);
                }}
                onKeyDown={(event) => {
                  if (event.key === 'Escape' && query !== '') {
                    event.preventDefault();
                    setQuery('');
                  }
                }}
                className="w-full rounded-lg border border-ink-muted/60 bg-surface py-2 pr-9 pl-9 text-sm text-ink placeholder:text-ink-muted [&::-webkit-search-cancel-button]:hidden"
              />
              {query !== '' ? (
                <button
                  type="button"
                  aria-label="Clear search"
                  onClick={() => {
                    setQuery('');
                  }}
                  className="absolute top-1/2 right-1.5 inline-flex size-7 -translate-y-1/2 items-center justify-center rounded-full text-ink-muted hover:bg-page"
                >
                  <Icon name="x" size={14} />
                </button>
              ) : null}
            </div>
            <p role="status" className="sr-only">
              {searching ? `${String(results.length)} settings found` : ''}
            </p>
          </form>
        </div>

        <nav
          aria-label="Settings categories"
          className={`${showPane ? 'hidden md:block' : 'block'} border-line px-3 pt-2 pb-4 md:col-start-1 md:row-start-2 md:min-h-0 md:overflow-y-auto md:overscroll-contain md:border-r`}
        >
          <ul className="rounded-xl bg-surface p-1 md:bg-transparent md:p-0">
            {navButton('home', 'Home', 'home')}
          </ul>
          {GROUPS.map((group) => {
            const inGroup = model.categories.filter(
              (candidate: CategoryView) => candidate.group === group,
            );
            return inGroup.length === 0 ? null : (
              <div key={group} className="mt-3">
                <h2 className="px-2 pb-1 text-xs font-bold tracking-wide text-ink-muted uppercase">
                  {group}
                </h2>
                <ul className="rounded-xl bg-surface p-1 md:bg-transparent md:p-0">
                  {inGroup.map((item) =>
                    navButton(item.id, item.label, iconOf(item.id)),
                  )}
                </ul>
              </div>
            );
          })}
        </nav>

        <section
          id="settings-pane"
          ref={paneRef}
          aria-label={heading}
          className={`${showPane ? 'block' : 'hidden md:block'} relative bg-page/60 px-4 pb-6 md:col-start-2 md:row-span-2 md:row-start-1 md:min-h-0 md:overflow-y-auto md:overscroll-contain md:p-8`}
        >
          <div className="sticky top-[var(--header-h,112px)] z-10 -mx-4 mb-2 bg-page px-4 py-2 md:hidden">
            <button
              type="button"
              onClick={
                searching
                  ? () => {
                      setQuery('');
                    }
                  : back
              }
              className="inline-flex items-center gap-1 rounded-md py-1 pr-2 text-sm font-semibold text-accent"
            >
              <Icon name="back" size={18} />{' '}
              {searching ? 'Clear search' : 'Settings'}
            </button>
          </div>

          {searching ? (
            <>
              <h2
                ref={headingRef}
                tabIndex={-1}
                className="mb-4 text-2xl font-bold outline-none"
              >
                {heading}
              </h2>
              {results.length === 0 ? (
                <p className="text-ink-muted">
                  No settings match. Try a shorter word, like “link” or “alarm”.
                </p>
              ) : null}
              {groupBy(results, (row) => row.category).map(([id, list]) => {
                const label =
                  model.categories.find((candidate) => candidate.id === id)
                    ?.label ?? id;
                return (
                  <section
                    key={id}
                    className="mt-6 first:mt-0"
                    aria-labelledby={`settings-res-${id}`}
                  >
                    <h3
                      id={`settings-res-${id}`}
                      className="mb-1.5 flex items-center justify-between px-4 text-xs font-bold tracking-wide text-ink-muted uppercase"
                    >
                      {label}
                      <button
                        type="button"
                        onClick={() => {
                          const [first] = list;
                          if (first) {
                            jump(first);
                          }
                        }}
                        className="font-semibold text-accent normal-case underline underline-offset-2"
                      >
                        Show in {label}
                      </button>
                    </h3>
                    <div className="divide-y divide-line overflow-hidden rounded-xl border border-line bg-surface">
                      {list.map((row) => (
                        <Row
                          key={row.key}
                          setting={row}
                          model={model}
                          flash={false}
                        />
                      ))}
                    </div>
                  </section>
                );
              })}
            </>
          ) : page === 'home' ? (
            <>
              <h2
                ref={headingRef}
                tabIndex={-1}
                className="text-2xl font-bold outline-none"
              >
                Home
              </h2>
              <p className="mt-1 mb-6 text-ink-muted">
                Everything you can set for the boat and the site, in one place.
              </p>
              <ul className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
                {model.categories.map((item) => (
                  <li key={item.id}>
                    <button
                      type="button"
                      onClick={() => {
                        openFromPane(item.id);
                      }}
                      className="flex h-full w-full items-start gap-4 rounded-xl border border-line bg-surface p-4 text-left hover:border-accent"
                    >
                      <span className="inline-flex size-11 shrink-0 items-center justify-center rounded-lg bg-accent text-page">
                        <Icon name={iconOf(item.id)} size={24} />
                      </span>
                      <span>
                        <span className="block font-semibold">
                          {item.label}
                        </span>
                        <span className="block text-sm text-ink-muted">
                          {item.blurb}
                        </span>
                        <span className="mt-1 block text-xs font-semibold text-ink-muted">
                          {rowsOf(item.id).length}{' '}
                          {rowsOf(item.id).length === 1
                            ? 'setting'
                            : 'settings'}{' '}
                          · {item.group}
                        </span>
                      </span>
                    </button>
                  </li>
                ))}
              </ul>
              <h3 className="mt-8 mb-2 text-lg font-bold">Recently changed</h3>
              {model.changes.length === 0 ? (
                <p className="text-sm text-ink-muted">
                  Nothing has been changed yet.
                </p>
              ) : (
                <ul className="flex flex-col gap-1.5">
                  {model.changes.map((entry) => (
                    <li key={`${entry.key}-${entry.at}`}>
                      <button
                        type="button"
                        onClick={() => {
                          const target = model.settings.find(
                            (row) => row.key === entry.key,
                          );
                          if (target) {
                            jump(target);
                          }
                        }}
                        className="flex w-full items-center gap-4 rounded-xl border border-line bg-surface p-3 text-left hover:border-accent"
                      >
                        <span className="inline-flex size-9 shrink-0 items-center justify-center rounded-lg bg-page text-accent">
                          <Icon name="clock" size={18} />
                        </span>
                        <span className="min-w-0 flex-1">
                          <span className="block font-semibold">
                            {entry.label}
                          </span>
                          <span className="block truncate text-sm text-ink-muted">
                            {entry.summary}
                          </span>
                        </span>
                        <time
                          dateTime={entry.at}
                          className="shrink-0 text-sm text-ink-muted"
                        >
                          {new Date(entry.at).toLocaleString(undefined, {
                            dateStyle: 'medium',
                            timeStyle: 'short',
                          })}
                        </time>
                      </button>
                    </li>
                  ))}
                </ul>
              )}
              <Display prefs={prefs} onChange={changePrefs} />
            </>
          ) : (
            <>
              <h2
                ref={headingRef}
                tabIndex={-1}
                className="text-2xl font-bold outline-none"
              >
                {category?.label}
              </h2>
              <p className="mt-1 mb-6 text-ink-muted">
                {category?.blurb} · {rowsOf(page).length}{' '}
                {rowsOf(page).length === 1 ? 'setting' : 'settings'}
              </p>
              <Sections
                rows={rowsOf(page)}
                model={model}
                flashKey={flashKey}
                prefix="settings-sec"
              />
            </>
          )}
        </section>
      </div>
    </div>
  );
}
