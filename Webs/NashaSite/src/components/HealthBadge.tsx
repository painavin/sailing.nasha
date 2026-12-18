/*
 * Module Name
 *
 *      HealthBadge.tsx
 *
 * Abstract
 *
 *      Exports HealthBadge.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useState } from 'react';
import { apiInFlight } from '../api/in-flight';
import {
  FIRST_CHECK_DELAY_MS,
  IDLE_WAIT_MAX_MS,
  startHealthKeepAlive,
} from '../lib/health-keepalive';
import {
  apiStatusLabel,
  fetchApiStatus,
  type ApiStatus,
} from '../lib/health-status';

const dotColour: Record<ApiStatus, string> = {
  checking: 'bg-slate-400',
  ok: 'bg-emerald-600',
  offline: 'bg-red-600',
};

function wantsLessData(): boolean {
  const connection = (
    navigator as Navigator & { connection?: { saveData?: boolean } }
  ).connection;
  return (
    connection?.saveData === true ||
    matchMedia('(prefers-reduced-data: reduce)').matches
  );
}

export default function HealthBadge() {
  const [status, setStatus] = useState<ApiStatus>('checking');

  useEffect(
    () =>
      startHealthKeepAlive({
        check: (signal) =>
          fetchApiStatus((input, init) => fetch(input, init), { signal }),
        onStatus: setStatus,
        doc: document,
        win: window,
        saveData: wantsLessData,
        firstCheckDelayMs: FIRST_CHECK_DELAY_MS,
        waitForIdle: (signal) =>
          apiInFlight.whenIdle({ signal, maxWaitMs: IDLE_WAIT_MAX_MS }),
      }),
    [],
  );

  return (
    <p
      role="status"
      className="inline-flex items-center gap-2 rounded-full border border-current/30 px-3 py-1 text-sm font-medium"
    >
      <span
        aria-hidden="true"
        className={`size-2.5 rounded-full ${dotColour[status]}`}
      />
      {apiStatusLabel(status)}
    </p>
  );
}
