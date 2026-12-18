/*
 * Module Name
 *
 *      PushoverControls.tsx
 *
 * Abstract
 *
 *      Pushover alarms for one person: the status, and the Subscribe or
 *      Unsubscribe button that sends the browser to Pushover's own page. Used
 *      on the account page and on the Owner's "Who is alerted" card.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The server never sends the key, only whether there is one.
import { useCallback, useEffect, useRef, useState } from 'react';
import { button } from '../admin/settings/ui';
import {
  beginPushover,
  loadPushoverStatus,
  type PushoverKind,
  type PushoverStatus,
} from './alerts-api';
import {
  isPushoverAddress,
  NOT_SUBSCRIBED,
  problemText,
  subscribedSince,
} from './alerts-model';

export type StatusState =
  | { kind: 'loading' }
  | { kind: 'failed' }
  | { kind: 'ready'; status: PushoverStatus };

export interface PushoverViewProps {
  idPrefix: string;
  state: StatusState;
  busy: boolean;
  error: string | null;
  onBegin: (kind: PushoverKind) => void;
}

export const EXPLANATION =
  'Pushover will ask you to sign in and confirm. Alarms ring every phone on your Pushover account. You can leave any time.';

function statusText(state: StatusState): string {
  switch (state.kind) {
    case 'loading':
      return 'Checking your subscription…';
    case 'failed':
      return 'Could not check your subscription. Try again in a moment.';
    case 'ready':
      return state.status.subscribed
        ? subscribedSince(state.status.since)
        : NOT_SUBSCRIBED;
  }
}

export function PushoverControlsView({
  idPrefix,
  state,
  busy,
  error,
  onBegin,
}: PushoverViewProps) {
  const subscribed = state.kind === 'ready' && state.status.subscribed;
  return (
    <div className="flex flex-col gap-2" aria-busy={busy}>
      <p
        id={`${idPrefix}-status`}
        role="status"
        aria-live="polite"
        className="font-semibold"
      >
        {statusText(state)}
      </p>
      <p id={`${idPrefix}-explain`} className="text-sm text-ink-muted">
        {EXPLANATION}
      </p>
      <div className="flex flex-wrap gap-2">
        {state.kind === 'ready' ? (
          <button
            type="button"
            className={button}
            disabled={busy}
            aria-describedby={`${idPrefix}-explain`}
            onClick={() => {
              onBegin(subscribed ? 'unsubscribe' : 'subscribe');
            }}
          >
            {subscribed ? 'Unsubscribe' : 'Subscribe'}
          </button>
        ) : null}
      </div>
      {error === null ? null : (
        <p
          role="alert"
          className="text-sm font-semibold text-red-800 dark:text-red-300"
        >
          {error}
        </p>
      )}
    </div>
  );
}

export function PushoverControls({ idPrefix }: { idPrefix: string }) {
  const [state, setState] = useState<StatusState>({ kind: 'loading' });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const alive = useRef(true);

  useEffect(() => {
    alive.current = true;
    void (async () => {
      const loaded = await loadPushoverStatus();
      if (alive.current) {
        setState(
          loaded.ok
            ? { kind: 'ready', status: loaded.data }
            : { kind: 'failed' },
        );
      }
    })();
    return () => {
      alive.current = false;
    };
  }, []);

  const begin = useCallback((kind: PushoverKind) => {
    setBusy(true);
    setError(null);
    void (async () => {
      const started = await beginPushover(kind);
      if (!alive.current) {
        return;
      }
      if (started.ok && isPushoverAddress(started.data.url)) {
        // The page goes away; the person comes back through
        // /alerts/subscribed/.
        window.location.assign(started.data.url);
        return;
      }
      setBusy(false);
      setError(
        started.ok
          ? 'Pushover’s address was not what we expected, so nothing was started.'
          : problemText(
              started.problem?.detail,
              'Could not start. Try again in a moment.',
            ),
      );
    })();
  }, []);

  return (
    <PushoverControlsView
      idPrefix={idPrefix}
      state={state}
      busy={busy}
      error={error}
      onBegin={begin}
    />
  );
}
