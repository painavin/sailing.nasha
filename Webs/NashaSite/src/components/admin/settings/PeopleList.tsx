/*
 * Module Name
 *
 *      PeopleList.tsx
 *
 * Abstract
 *
 *      "Who has which role": a summary, the four working roles as groups and
 *      Guests collapsed, with a name search and "Show 10 more" (admin settings
 *      guide, the people list).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { toNumber } from '../../logbook/data/logbook-api';
import {
  GROUP_ORDER,
  MAX_SEARCH,
  PAGE_SIZE,
  SEARCH_DELAY_MS,
  alsoText,
  appendPage,
  cleanSearch,
  guestsToggleText,
  isGroupRole,
  matchText,
  parsePeopleList,
  remainingOf,
  roleLabel,
  shownText,
  showMoreLabel,
  summaryText,
  type GroupRole,
  type PeopleGroupPage,
  type PeopleList,
} from './people-list';
import { listPeople } from './settings-api';
import { button, field } from './ui';

const SR_ONLY = 'sr-only';

export interface PeopleListViewProps {
  list: PeopleList;
  // What the box holds now, and the settled search the list answers.
  text: string;
  searching: boolean;
  guestsOpen: boolean;
  busyRole: string | null;
  error: string | null;
  announcement: string;
  idPrefix: string;
  onText: (text: string) => void;
  onToggleGuests: () => void;
  onMore: (group: PeopleGroupPage) => void;
}

function RowList(props: {
  group: PeopleGroupPage;
  role: GroupRole;
  listId: string;
}) {
  const { group, role, listId } = props;
  return (
    <ul
      id={listId}
      className="divide-y divide-line rounded-md border border-line"
    >
      {group.people.map((person, rowIdx) => {
        const also = alsoText(person.roles, role);
        return (
          <li
            key={`${person.name}-${String(rowIdx)}`}
            data-row={`${role}-${String(rowIdx)}`}
            tabIndex={-1}
            className="flex flex-wrap items-center justify-between gap-2 px-3 py-2 text-sm outline-none focus-visible:ring-2 focus-visible:ring-accent"
          >
            <span className="font-semibold">{person.name}</span>
            {also ? <span className="text-ink-muted">{also}</span> : null}
          </li>
        );
      })}
    </ul>
  );
}

function Group(
  props: PeopleListViewProps & { group: PeopleGroupPage; role: GroupRole },
) {
  const {
    group,
    role,
    searching,
    guestsOpen,
    busyRole,
    idPrefix,
    onToggleGuests,
    onMore,
  } = props;
  const total = toNumber(group.total);
  const matching = toNumber(group.matching);
  const headingId = `${idPrefix}-${role}-heading`;
  const listId = `${idPrefix}-${role}-list`;
  const isGuests = role === 'guest';
  // A search opens every group that has a match, Guests included; otherwise
  // only Guests are folded away.
  const open = !isGuests || searching || guestsOpen;
  const remaining = remainingOf(group);
  const busy = busyRole === role;
  const title = searching
    ? `${roleLabel(role, total)} (${String(matching)} of ${String(total)})`
    : `${roleLabel(role, total)} (${String(total)})`;

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2">
      <h4 id={headingId} className="text-sm font-bold">
        {isGuests && !searching ? (
          <button
            type="button"
            aria-expanded={guestsOpen}
            aria-controls={listId}
            onClick={onToggleGuests}
            className={`${button} font-bold`}
          >
            {guestsToggleText(total, guestsOpen)}
          </button>
        ) : (
          title
        )}
      </h4>
      {open ? (
        <div aria-busy={busy}>
          {group.people.length === 0 && !busy ? (
            <p id={listId} className="text-sm text-ink-muted">
              {isGuests && !group.included ? 'Loading.' : 'Nobody yet'}
            </p>
          ) : (
            <RowList group={group} role={role} listId={listId} />
          )}
          {group.people.length > 0 || busy ? (
            <div className="mt-2 flex flex-wrap items-center gap-3">
              <span className="text-xs text-ink-muted">
                {shownText(
                  group.people.length,
                  searching ? matching : total,
                  role,
                )}
              </span>
              {remaining > 0 && group.next ? (
                <button
                  type="button"
                  disabled={busy}
                  onClick={() => {
                    onMore(group);
                  }}
                  className={button}
                >
                  {showMoreLabel(remaining)}
                  <span className={SR_ONLY}>
                    {' '}
                    {roleLabel(role, 2).toLowerCase()}
                  </span>
                </button>
              ) : null}
            </div>
          ) : null}
        </div>
      ) : null}
    </section>
  );
}

export function PeopleListView(props: PeopleListViewProps) {
  const { list, text, searching, error, announcement, idPrefix, onText } =
    props;
  const inputId = `${idPrefix}-search`;
  const total = toNumber(list.total);
  const groups = GROUP_ORDER.flatMap((role) => {
    const group = list.groups.find((candidate) => candidate.role === role);
    if (!group) {
      return [];
    }
    // No Guests group when there are none; while searching only the groups with
    // a match.
    const hidden =
      (role === 'guest' && toNumber(group.total) === 0) ||
      (searching && toNumber(group.matching) === 0);
    return hidden ? [] : [{ role, group }];
  });

  return (
    <div className="flex w-full flex-col gap-3">
      <p className="text-sm font-semibold">{summaryText(list)}</p>
      <div className="flex flex-col gap-1">
        <label htmlFor={inputId} className="text-sm font-semibold">
          Search people by name
        </label>
        <input
          id={inputId}
          type="search"
          value={text}
          maxLength={MAX_SEARCH}
          autoComplete="off"
          onChange={(event) => {
            onText(event.target.value);
          }}
          className={`${field} w-full sm:w-72`}
        />
        {searching ? (
          <p data-people-count className="text-xs text-ink-muted">
            {matchText(toNumber(list.matching), total)}
          </p>
        ) : null}
      </div>
      <p role="status" aria-live="polite" className={SR_ONLY}>
        {announcement}
      </p>
      {error ? (
        <p
          role="alert"
          className="text-sm font-semibold text-red-700 dark:text-red-300"
        >
          {error}
        </p>
      ) : null}
      <div
        role="region"
        aria-label="People by role"
        tabIndex={0}
        className="flex max-h-[28rem] flex-col gap-4 overflow-y-auto pr-1"
      >
        {total === 0 ? (
          <p className="text-sm text-ink-muted">Nobody has signed in yet.</p>
        ) : null}
        {total > 0 && groups.length === 0 ? (
          <p className="text-sm text-ink-muted">Nobody matches that search.</p>
        ) : null}
        {groups.map(({ role, group }) => (
          <Group key={role} {...props} group={group} role={role} />
        ))}
      </div>
    </div>
  );
}

interface Shown {
  list: PeopleList;
  // The answer to the search that is on ('' for the first load).
  searched: string;
}

// Keeps the search, the folded Guests and the pages already fetched; the server
// does the filtering and the counting.
export function PeopleListCtl({ value }: { value: unknown }) {
  const first = useMemo(() => parsePeopleList(value), [value]);
  const idPrefix = useId().replace(/:/g, '');
  const [shown, setShown] = useState<Shown | null>(
    first ? { list: first, searched: '' } : null,
  );
  const [text, setText] = useState('');
  const [guestsOpen, setGuestsOpen] = useState(false);
  const [busyRole, setBusyRole] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [announcement, setAnnouncement] = useState('');
  const requestNo = useRef(0);
  const focusRow = useRef<string | null>(null);
  const root = useRef<HTMLDivElement>(null);
  const settled = cleanSearch(text);
  const baseline = useRef(first);

  // The first load is what the settings call carried; it is kept to come back
  // to when the search is cleared.
  useEffect(() => {
    baseline.current = first;
  }, [first]);

  // Waits for a pause in typing, then asks the server for the matches (every
  // group, Guests included).
  useEffect(() => {
    if (settled === (shown?.searched ?? '')) {
      return undefined;
    }
    const timer = setTimeout(() => {
      const ticket = ++requestNo.current;
      if (settled === '') {
        if (baseline.current) {
          setShown({ list: baseline.current, searched: '' });
        }
        setGuestsOpen(false);
        setError(null);
        setAnnouncement('Search cleared');
        return;
      }
      setBusyRole('search');
      void listPeople({ q: settled, take: String(PAGE_SIZE) }).then(
        (result) => {
          if (ticket !== requestNo.current) {
            return;
          }
          setBusyRole(null);
          if (!result.ok) {
            setError(
              `The search couldn't be run (status ${String(result.status)}). Try again.`,
            );
            return;
          }
          setError(null);
          setShown({ list: result.data, searched: settled });
          setAnnouncement(
            matchText(
              toNumber(result.data.matching),
              toNumber(result.data.total),
            ),
          );
        },
      );
    }, SEARCH_DELAY_MS);
    return () => {
      clearTimeout(timer);
    };
  }, [settled, shown?.searched]);

  // After "Show 10 more", focus moves to the first new row so a keyboard user
  // carries on from there.
  useEffect(() => {
    if (focusRow.current) {
      root.current
        ?.querySelector<HTMLElement>(`[data-row="${focusRow.current}"]`)
        ?.focus();
      focusRow.current = null;
    }
  }, [shown]);

  if (!shown) {
    return <p className="text-sm text-ink-muted">Nobody has signed in yet.</p>;
  }

  const fetchGroup = (
    group: PeopleGroupPage,
    after: string | undefined,
    append: boolean,
  ) => {
    const role = group.role;
    if (!isGroupRole(role)) {
      return;
    }
    const ticket = ++requestNo.current;
    const searchNow = shown.searched;
    setBusyRole(role);
    void listPeople({
      role,
      take: String(PAGE_SIZE),
      ...(searchNow ? { q: searchNow } : {}),
      ...(after ? { after } : {}),
    }).then((result) => {
      if (ticket !== requestNo.current) {
        return;
      }
      setBusyRole(null);
      const page = result.ok
        ? result.data.groups.find((candidate) => candidate.role === role)
        : undefined;
      if (!result.ok || !page) {
        setError(
          `The ${roleLabel(role, 2).toLowerCase()} couldn't be loaded${result.ok ? '' : ` (status ${String(result.status)})`}. Try again.`,
        );
        return;
      }
      setError(null);
      setShown((current) => {
        if (!current) {
          return current;
        }
        const groups = current.list.groups.map((candidate) =>
          candidate.role === role
            ? append
              ? appendPage(candidate, page)
              : page
            : candidate,
        );
        return { ...current, list: { ...current.list, groups } };
      });
      if (append) {
        focusRow.current = `${role}-${String(group.people.length)}`;
      }
      const count = (append ? group.people.length : 0) + page.people.length;
      setAnnouncement(
        shownText(
          count,
          toNumber(searchNow ? page.matching : page.total),
          role,
        ),
      );
    });
  };

  return (
    <div ref={root} className="w-full">
      <PeopleListView
        list={shown.list}
        text={text}
        searching={shown.searched !== ''}
        guestsOpen={guestsOpen}
        busyRole={busyRole}
        error={error}
        announcement={announcement}
        idPrefix={idPrefix}
        onText={setText}
        onToggleGuests={() => {
          const guests = shown.list.groups.find(
            (candidate) => candidate.role === 'guest',
          );
          setGuestsOpen(!guestsOpen);
          if (!guestsOpen && guests && !guests.included) {
            fetchGroup(guests, undefined, false);
          }
        }}
        onMore={(group) => {
          fetchGroup(group, group.next ?? undefined, true);
        }}
      />
    </div>
  );
}
