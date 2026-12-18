/*
 * Module Name
 *
 *      SubscribedReturn.tsx
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md
 *
 * Abstract
 *
 *      The page Pushover sends the person back to: it takes what is on the
 *      address out of the address bar at once, tells the server, and says what
 *      happened. Nothing is stored from a half finished attempt.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useRef, useState } from 'react';
import { returnFromPushover } from './alerts-api';
import {
  ACCOUNT_PATH,
  parseReturnQuery,
  returnText,
  stateOfFailure,
  stateOfOutcome,
  type ReturnState,
} from './alerts-model';

export function SubscribedReturnView({ state }: { state: ReturnState }) {
  return (
    <div className="rounded-2xl border border-line bg-surface p-8 text-ink shadow-sm">
      <p
        id="subscribed-result"
        role="status"
        aria-live="polite"
        className="text-lg font-semibold"
      >
        {returnText(state)}
      </p>
      <p className="mt-6">
        <a className="font-semibold underline" href={ACCOUNT_PATH}>
          Back to your account
        </a>
      </p>
    </div>
  );
}

export default function SubscribedReturn() {
  const [state, setState] = useState<ReturnState>('working');
  // Pushover's return is single use: a second send (React's development double
  // run) would be refused.
  const started = useRef(false);

  useEffect(() => {
    if (started.current) {
      return;
    }
    started.current = true;
    const request = parseReturnQuery(window.location.search);
    // The key is on the address: take it off before anything else, so it is not
    // left in the browser's history.
    window.history.replaceState(null, '', window.location.pathname);
    void (async () => {
      if (request === null) {
        setState('invalid');
        return;
      }
      const done = await returnFromPushover(request);
      setState(
        done.ok ? stateOfOutcome(done.data.outcome) : stateOfFailure(done.kind),
      );
    })();
  }, []);

  return <SubscribedReturnView state={state} />;
}
