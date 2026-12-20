/*
 * Module Name
 *
 *      process-api.ts
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.7
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *
 * Abstract
 *
 *      The Process positions button's two calls, over the generated client.
 *      Owner only on the server.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { api } from '../../../api/client';
import type { Schemas } from '../../../api/client';
import { parseProblem, settle } from '../../logbook/data/logbook-api';
import type { ApiResult } from '../../logbook/data/logbook-api';

export type ProcessRun = Schemas['ProcessRunResponse'];
export type ProcessLast = Schemas['ProcessLastResponse'];
export type ProcessQueued = Schemas['ProcessQueuedResponse'];
export type ProcessFailure = Schemas['ProcessFailureResponse'];

export type ProcessOutcome =
  // 202: the request is queued; nothing has run yet.
  | { ok: true; queued: ProcessQueued }
  // A reprocess would make hidden passages visible again: the server's words,
  // with the count, to show before asking again.
  | { ok: false; kind: 'confirmHidden'; message: string }
  | { ok: false; kind: 'confirm' | 'unauthorized' | 'forbidden' | 'failed' };

export function loadLastRun(): Promise<ApiResult<ProcessLast>> {
  return settle(() => api.GET('/api/tracking/process/last'));
}

// Queues the work and answers at once; the run itself happens in the
// background.
export async function requestProcessing(
  reprocess: boolean,
  confirm: boolean,
  confirmHidden = false,
): Promise<ProcessOutcome> {
  let result;
  try {
    result = await api.POST('/api/tracking/process', {
      body: { reprocess, confirm, confirmHidden },
    });
  } catch {
    // No answer is reported, never swallowed: the page says the request may not
    // have been queued.
    return { ok: false, kind: 'failed' };
  }
  const { response, data, error } = result;
  if (response.ok && data) {
    return { ok: true, queued: data };
  }
  switch (response.status) {
    case 400: {
      const errors = parseProblem(error)?.errors ?? {};
      const hidden = errors.confirmHidden?.[0];
      if (hidden !== undefined) {
        return { ok: false, kind: 'confirmHidden', message: hidden };
      }
      return {
        ok: false,
        kind: errors.confirm === undefined ? 'failed' : 'confirm',
      };
    }
    case 401:
      return { ok: false, kind: 'unauthorized' };
    case 403:
      return { ok: false, kind: 'forbidden' };
    default:
      return { ok: false, kind: 'failed' };
  }
}

// The card has shown a Reprocess failure: clear it on the server so no other
// browser shows it again. `at` says which failure was shown.
export async function acknowledgeFailure(at: string): Promise<boolean> {
  try {
    const { response } = await api.POST(
      '/api/tracking/process/failure/acknowledge',
      {
        body: { at },
      },
    );
    return response.ok;
  } catch {
    return false;
  }
}
