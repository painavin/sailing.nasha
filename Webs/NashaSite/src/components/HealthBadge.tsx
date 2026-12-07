import { useEffect, useState } from 'react';
import {
  apiStatusLabel,
  fetchApiStatus,
  HEALTH_TIMEOUT_MS,
  type ApiStatus,
} from '../lib/health-status';

const dotColour: Record<ApiStatus, string> = {
  checking: 'bg-slate-400',
  ok: 'bg-emerald-600',
  offline: 'bg-red-600',
};

export default function HealthBadge() {
  const [status, setStatus] = useState<ApiStatus>('checking');

  useEffect(() => {
    const unmounted = new AbortController();
    const signal = AbortSignal.any([unmounted.signal, AbortSignal.timeout(HEALTH_TIMEOUT_MS)]);
    void fetchApiStatus((input, init) => fetch(input, init), signal).then((next) => {
      if (!unmounted.signal.aborted) {
        setStatus(next);
      }
    });
    return () => {
      unmounted.abort();
    };
  }, []);

  return (
    <p
      role="status"
      className="inline-flex items-center gap-2 rounded-full border border-current/30 px-3 py-1 text-sm font-medium"
    >
      <span aria-hidden="true" className={`size-2.5 rounded-full ${dotColour[status]}`} />
      {apiStatusLabel(status)}
    </p>
  );
}
