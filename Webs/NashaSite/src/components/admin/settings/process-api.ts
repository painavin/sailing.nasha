// The Process positions button's two calls (docs/guides/passage-log.md), over the generated client. Owner only on the server.
import { api } from '../../../api/client';
import type { Schemas } from '../../../api/client';
import { parseProblem, settle } from '../../logbook/data/logbook-api';
import type { ApiResult } from '../../logbook/data/logbook-api';

export type ProcessRun = Schemas['ProcessRunResponse'];
export type ProcessLast = Schemas['ProcessLastResponse'];

export type ProcessOutcome =
  | { ok: true; run: ProcessRun }
  // A run is already going (409).
  | { ok: false; kind: 'busy' }
  // A rebuild would make hidden passages visible again (S5): the server's words, with the count, to show before asking again.
  | { ok: false; kind: 'confirmHidden'; message: string }
  | { ok: false; kind: 'confirm' | 'unauthorized' | 'forbidden' | 'failed' };

export function loadLastRun(): Promise<ApiResult<ProcessLast>> {
  return settle(() => api.GET('/api/tracking/process/last'));
}

export async function runProcessing(
  rebuild: boolean,
  confirm: boolean,
  confirmHidden = false,
): Promise<ProcessOutcome> {
  let result;
  try {
    result = await api.POST('/api/tracking/process', {
      body: { rebuild, confirm, confirmHidden },
    });
  } catch {
    // No answer is reported, never swallowed: the page says the run may not have finished.
    return { ok: false, kind: 'failed' };
  }
  const { response, data, error } = result;
  if (response.ok && data) {
    return { ok: true, run: data };
  }
  switch (response.status) {
    case 409:
      return { ok: false, kind: 'busy' };
    case 400: {
      const errors = parseProblem(error)?.errors ?? {};
      const hidden = errors.confirmHidden?.[0];
      if (hidden !== undefined) {
        return { ok: false, kind: 'confirmHidden', message: hidden };
      }
      return { ok: false, kind: errors.confirm === undefined ? 'failed' : 'confirm' };
    }
    case 401:
      return { ok: false, kind: 'unauthorized' };
    case 403:
      return { ok: false, kind: 'forbidden' };
    default:
      return { ok: false, kind: 'failed' };
  }
}
