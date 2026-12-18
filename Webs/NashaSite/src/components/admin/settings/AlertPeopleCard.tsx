/*
 * Module Name
 *
 *      AlertPeopleCard.tsx
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md
 *
 * Abstract
 *
 *      The "Who is alerted" card: the people on the alert list in the order
 *      they are alerted, their channels, and the Pushover application token.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// A change to the list is saved as the setting, so it asks for the alarm
// confirmation and is audited.
import { useCallback, useEffect, useRef, useState } from 'react';
import {
  checkSubscribers,
  clearAlertEmail,
  listAlertPeople,
  loadPushoverToken,
  removeSubscriber,
  savePushoverToken,
  setAlertEmail,
  type AlertPerson,
  type PushoverTokenStatus,
  type SubscriberChecks,
} from '../../alerts/alerts-api';
import { problemText } from '../../alerts/alerts-model';
import { PushoverControls } from '../../alerts/PushoverControls';
import {
  addable,
  addId,
  checkLine,
  EMAIL_SHAPE,
  emailText,
  idsOf,
  listed,
  moveId,
  pushoverText,
  reachText,
  removeId,
  TOKEN_SHAPE,
  tokenText,
} from './alert-people';
import { ConfirmPanel } from './ConfirmPanel';
import type { SettingView } from './model';
import type { SettingsModel } from './use-settings';
import { button, field } from './ui';

type PeopleState =
  | { kind: 'loading' }
  | { kind: 'failed' }
  | { kind: 'ready'; people: AlertPerson[] };

const REMOVE_SUBSCRIBER_QUESTION =
  'Remove their Pushover subscription from this site? Alarms stop ringing their phone. This does not unsubscribe them at Pushover; they can do that themselves.';

function PersonCard(props: {
  person: AlertPerson;
  index: number;
  count: number;
  onMove: (direction: -1 | 1) => void;
  onRemoveFromList: () => void;
  onChanged: () => void;
}) {
  const { person, index, count } = props;
  const [email, setEmail] = useState('');
  const [notice, setNotice] = useState<string | null>(null);
  const [asking, setAsking] = useState(false);
  const [busy, setBusy] = useState(false);
  const reach = reachText(person);
  const idBase = `alert-person-${person.personId}`;

  const run = async (
    work: () => Promise<{
      ok: boolean;
      problemDetail?: string | null | undefined;
    }>,
  ) => {
    setBusy(true);
    setNotice(null);
    const done = await work();
    setBusy(false);
    if (done.ok) {
      props.onChanged();
    } else {
      setNotice(
        problemText(
          done.problemDetail,
          'That did not work. Try again in a moment.',
        ),
      );
    }
  };

  const saveEmail = (event: { preventDefault: () => void }) => {
    event.preventDefault();
    const trimmed = email.trim();
    if (!EMAIL_SHAPE.test(trimmed)) {
      setNotice('Enter an email address like name@example.com.');
      return;
    }
    void run(async () => {
      const saved = await setAlertEmail(person.personId, trimmed);
      if (saved.ok) {
        setEmail('');
      }
      return {
        ok: saved.ok,
        problemDetail: saved.ok ? null : saved.problem?.detail,
      };
    });
  };

  return (
    <li
      className="rounded-md border border-line p-3"
      aria-labelledby={`${idBase}-name`}
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span id={`${idBase}-name`} className="font-semibold">
          {index + 1}. <span translate="no">{person.name}</span>
        </span>
        <div className="flex flex-wrap gap-2">
          <button
            type="button"
            className={button}
            disabled={index === 0}
            onClick={() => {
              props.onMove(-1);
            }}
          >
            Move up<span className="sr-only"> {person.name}</span>
          </button>
          <button
            type="button"
            className={button}
            disabled={index === count - 1}
            onClick={() => {
              props.onMove(1);
            }}
          >
            Move down<span className="sr-only"> {person.name}</span>
          </button>
          <button
            type="button"
            className={button}
            onClick={props.onRemoveFromList}
          >
            Remove from list<span className="sr-only"> {person.name}</span>
          </button>
        </div>
      </div>
      <ul className="mt-2 text-sm text-ink-muted">
        <li>Pushover: {pushoverText(person)}</li>
        <li>
          Email: <span translate="no">{emailText(person)}</span>
        </li>
      </ul>
      {reach === null ? null : (
        <p className="mt-1 text-sm font-semibold text-red-800 dark:text-red-300">
          {reach}
        </p>
      )}
      <div className="mt-2 flex flex-wrap items-end gap-2">
        {person.pushover.subscribed ? (
          <button
            type="button"
            className={button}
            disabled={busy || asking}
            onClick={() => {
              setAsking(true);
            }}
          >
            Remove subscriber<span className="sr-only"> {person.name}</span>
          </button>
        ) : null}
        {person.email === null ? null : (
          <button
            type="button"
            className={button}
            disabled={busy}
            onClick={() => {
              void run(async () => {
                const cleared = await clearAlertEmail(person.personId);
                return {
                  ok: cleared.ok,
                  problemDetail: cleared.ok ? null : cleared.problem?.detail,
                };
              });
            }}
          >
            Remove email<span className="sr-only"> for {person.name}</span>
          </button>
        )}
      </div>
      <form
        className="mt-2 flex flex-wrap items-end gap-2"
        onSubmit={saveEmail}
      >
        <label className="text-sm" htmlFor={`${idBase}-email`}>
          {person.email === null ? 'Add an email' : 'Replace the email'}
          <span className="sr-only"> for {person.name}</span>
        </label>
        <input
          id={`${idBase}-email`}
          type="email"
          autoComplete="off"
          value={email}
          maxLength={254}
          disabled={busy}
          onChange={(event) => {
            setEmail(event.target.value);
          }}
          className={`${field} w-64`}
        />
        <button
          type="submit"
          className={button}
          disabled={busy || email.trim() === ''}
        >
          Save email<span className="sr-only"> for {person.name}</span>
        </button>
      </form>
      {asking ? (
        <ConfirmPanel
          message={REMOVE_SUBSCRIBER_QUESTION}
          confirmLabel="Remove subscriber"
          onConfirm={() => {
            setAsking(false);
            void run(async () => {
              const removed = await removeSubscriber(person.personId);
              return {
                ok: removed.ok,
                problemDetail: removed.ok ? null : removed.problem?.detail,
              };
            });
          }}
          onCancel={() => {
            setAsking(false);
          }}
        />
      ) : null}
      <p
        role="status"
        aria-live="polite"
        className="mt-1 text-sm font-semibold text-red-800 dark:text-red-300"
      >
        {notice}
      </p>
    </li>
  );
}

function TokenForm() {
  const [status, setStatus] = useState<PushoverTokenStatus | null>(null);
  const [failed, setFailed] = useState(false);
  const [token, setToken] = useState('');
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<{ text: string; good: boolean } | null>(
    null,
  );

  useEffect(() => {
    let alive = true;
    void loadPushoverToken().then((loaded) => {
      if (alive) {
        setFailed(!loaded.ok);
        setStatus(loaded.ok ? loaded.data : null);
      }
    });
    return () => {
      alive = false;
    };
  }, []);

  const save = (event: { preventDefault: () => void }) => {
    event.preventDefault();
    if (!TOKEN_SHAPE.test(token)) {
      setNotice({
        text: 'A Pushover token is 30 letters and digits.',
        good: false,
      });
      return;
    }
    setBusy(true);
    setNotice(null);
    void (async () => {
      const saved = await savePushoverToken(token);
      setBusy(false);
      if (saved.ok) {
        // Cleared at once: the page never keeps the token.
        setToken('');
        setStatus(saved.data);
        setNotice({ text: 'Saved.', good: true });
      } else {
        setNotice({
          text: problemText(
            saved.problem?.detail,
            'Not saved. Try again in a moment.',
          ),
          good: false,
        });
      }
    })();
  };

  return (
    <section aria-labelledby="alert-token-heading">
      <h4 id="alert-token-heading" className="font-semibold">
        Pushover application token
      </h4>
      <p className="text-sm text-ink-muted">
        The token Pushover gave this site’s alarm app. It is only ever sent to
        the server and is never shown again.
      </p>
      <p id="alert-token-status" className="mt-1 text-sm font-semibold">
        {failed
          ? 'Could not check the token.'
          : status === null
            ? 'Checking…'
            : tokenText(status.set, status.updatedAt)}
      </p>
      <form className="mt-2 flex flex-wrap items-end gap-2" onSubmit={save}>
        <label className="text-sm" htmlFor="alert-token-input">
          New token
        </label>
        <input
          id="alert-token-input"
          type="password"
          autoComplete="new-password"
          spellCheck={false}
          maxLength={30}
          value={token}
          disabled={busy}
          aria-describedby="alert-token-status"
          onChange={(event) => {
            setToken(event.target.value);
          }}
          className={`${field} w-72`}
        />
        <button
          type="submit"
          className={button}
          disabled={busy || token === ''}
        >
          Save token
        </button>
      </form>
      <p
        role="status"
        aria-live="polite"
        className={`mt-1 text-sm font-semibold ${notice?.good === true ? 'text-emerald-800 dark:text-emerald-300' : 'text-red-800 dark:text-red-300'}`}
      >
        {notice?.text}
      </p>
    </section>
  );
}

export function AlertPeopleCard({
  setting,
  model,
}: {
  setting: SettingView;
  model: SettingsModel;
}) {
  const ids = idsOf(setting.value);
  const idsKey = ids.join(',');
  const [state, setState] = useState<PeopleState>({ kind: 'loading' });
  const [reads, setReads] = useState(0);
  const [adding, setAdding] = useState('');
  const [checks, setChecks] = useState<SubscriberChecks | null>(null);
  const [checking, setChecking] = useState(false);
  const [checkFailed, setCheckFailed] = useState<string | null>(null);
  const alive = useRef(true);

  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  // Read again after a change here, and after the list itself changed (a save,
  // a reload).
  useEffect(() => {
    let stale = false;
    void listAlertPeople().then((loaded) => {
      if (!stale) {
        setState(
          loaded.ok
            ? { kind: 'ready', people: loaded.data.people }
            : { kind: 'failed' },
        );
      }
    });
    return () => {
      stale = true;
    };
  }, [reads, idsKey]);

  const refresh = useCallback(() => {
    setReads((count) => count + 1);
  }, []);

  const runCheck = () => {
    setChecking(true);
    setCheckFailed(null);
    void (async () => {
      const done = await checkSubscribers();
      if (!alive.current) {
        return;
      }
      setChecking(false);
      if (done.ok) {
        setChecks(done.data);
        refresh();
      } else {
        setChecks(null);
        setCheckFailed(
          problemText(
            done.problem?.detail,
            'Could not check. Try again in a moment.',
          ),
        );
      }
    })();
  };

  const people = state.kind === 'ready' ? state.people : [];
  const onList = listed(people, ids);
  const canAdd = addable(people, ids);
  const full = ids.length >= Number(setting.maxItems);
  const changing = model.status[setting.key]?.state === 'saving';

  return (
    <div className="flex w-full flex-col gap-6">
      <section aria-labelledby="alert-list-heading">
        <h4 id="alert-list-heading" className="font-semibold">
          On the alert list, in the order they are alerted
        </h4>
        {state.kind === 'failed' ? (
          <p
            role="alert"
            className="text-sm font-semibold text-red-800 dark:text-red-300"
          >
            Could not load the people. Reload the page to try again.
          </p>
        ) : null}
        {state.kind === 'loading' ? (
          <p className="text-sm text-ink-muted">Loading…</p>
        ) : null}
        {state.kind === 'ready' && onList.length === 0 ? (
          <p className="text-sm text-ink-muted">
            Nobody yet. Add someone who has subscribed.
          </p>
        ) : null}
        <ol className="mt-2 flex flex-col gap-3">
          {onList.map((person, index) => (
            <PersonCard
              key={person.personId}
              person={person}
              index={index}
              count={onList.length}
              onMove={(direction) => {
                model.save(setting, moveId(ids, person.personId, direction));
              }}
              onRemoveFromList={() => {
                model.save(setting, removeId(ids, person.personId));
              }}
              onChanged={refresh}
            />
          ))}
        </ol>
        <form
          className="mt-3 flex flex-wrap items-end gap-2"
          onSubmit={(event) => {
            event.preventDefault();
            if (adding !== '') {
              model.save(setting, addId(ids, adding));
              setAdding('');
            }
          }}
        >
          <label className="text-sm" htmlFor="alert-add-person">
            Add to the alert list
          </label>
          <select
            id="alert-add-person"
            value={adding}
            disabled={changing || full || canAdd.length === 0}
            onChange={(event) => {
              setAdding(event.target.value);
            }}
            className={`${field} w-64`}
          >
            <option value="">
              {canAdd.length === 0
                ? 'Nobody else has subscribed'
                : 'Choose a person'}
            </option>
            {canAdd.map((person) => (
              <option key={person.personId} value={person.personId}>
                {person.name}
              </option>
            ))}
          </select>
          <button
            type="submit"
            className={button}
            disabled={adding === '' || changing || full}
          >
            Add
          </button>
        </form>
        {full ? (
          <p className="mt-1 text-sm text-ink-muted">The list is full.</p>
        ) : null}
      </section>

      <section aria-labelledby="alert-own-heading">
        <h4 id="alert-own-heading" className="font-semibold">
          Your own Pushover alarms
        </h4>
        <PushoverControls idPrefix="alert-own-pushover" />
      </section>

      <section aria-labelledby="alert-check-heading">
        <h4 id="alert-check-heading" className="font-semibold">
          Check subscribers
        </h4>
        <p className="text-sm text-ink-muted">
          Asks Pushover whether each stored subscription still works, without
          sending anything. One that no longer works is removed.
        </p>
        <button
          type="button"
          className={`${button} mt-2`}
          disabled={checking}
          onClick={runCheck}
        >
          {checking ? 'Checking…' : 'Check subscribers'}
        </button>
        <div role="status" aria-live="polite" className="mt-2 text-sm">
          {checkFailed === null ? null : (
            <p className="font-semibold text-red-800 dark:text-red-300">
              {checkFailed}
            </p>
          )}
          {checks === null ? null : checks.people.length === 0 ? (
            <p>Nobody has subscribed yet.</p>
          ) : (
            <ul>
              {checks.people.map((result) => (
                <li key={result.personId}>
                  {checkLine(result.name, result.status, result.detail)}
                </li>
              ))}
            </ul>
          )}
        </div>
      </section>

      <TokenForm />
    </div>
  );
}
