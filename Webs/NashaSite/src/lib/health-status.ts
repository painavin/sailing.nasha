/*
 * Module Name
 *
 *      health-status.ts
 *
 * Abstract
 *
 *      Exports ApiStatus, HEALTH_TIMEOUT_MS, HEALTH_ATTEMPTS,
 *      HEALTH_RETRY_DELAY_MS.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { HEALTH_PATH, type HealthResponse } from '../api/health';

export type ApiStatus = 'checking' | 'ok' | 'offline';

// A cold Flex Consumption start can take well over 5 s while the logbook's own
// calls queue behind it.
export const HEALTH_TIMEOUT_MS = 15000;
export const HEALTH_ATTEMPTS = 3;
export const HEALTH_RETRY_DELAY_MS = 3000;

export type FetchLike = (
  input: string,
  init?: RequestInit,
) => Promise<Response>;

export interface HealthCheckOptions {
  // Aborting (the badge unmounting) stops the check and stops retrying.
  signal?: AbortSignal;
  timeoutMs?: number;
  attempts?: number;
  retryDelayMs?: number;
}

function isHealthy(body: unknown): body is HealthResponse {
  return (
    typeof body === 'object' &&
    body !== null &&
    (body as { status?: unknown }).status === 'ok'
  );
}

async function checkOnce(
  fetchFn: FetchLike,
  timeoutMs: number,
  signal: AbortSignal | undefined,
): Promise<boolean> {
  try {
    const attemptSignal = AbortSignal.any([
      AbortSignal.timeout(timeoutMs),
      ...(signal ? [signal] : []),
    ]);
    const response = await fetchFn(HEALTH_PATH, {
      headers: { Accept: 'application/json' },
      signal: attemptSignal,
    });
    return response.ok && isHealthy(await response.json());
  } catch {
    return false;
  }
}

function pause(
  delayMs: number,
  signal: AbortSignal | undefined,
): Promise<void> {
  return new Promise((resolve) => {
    const timer = setTimeout(resolve, delayMs);
    signal?.addEventListener(
      'abort',
      () => {
        clearTimeout(timer);
        resolve();
      },
      { once: true },
    );
  });
}

// Never throws. Offline only after every attempt fails: one slow cold start
// must not read as a down API.
export async function fetchApiStatus(
  fetchFn: FetchLike,
  options: HealthCheckOptions = {},
): Promise<ApiStatus> {
  const {
    signal,
    timeoutMs = HEALTH_TIMEOUT_MS,
    attempts = HEALTH_ATTEMPTS,
  } = options;
  const retryDelayMs = options.retryDelayMs ?? HEALTH_RETRY_DELAY_MS;
  for (let attemptIdx = 0; attemptIdx < attempts; attemptIdx++) {
    if (signal?.aborted) {
      return 'offline';
    }
    if (await checkOnce(fetchFn, timeoutMs, signal)) {
      return 'ok';
    }
    if (attemptIdx < attempts - 1) {
      await pause(retryDelayMs, signal);
    }
  }
  return 'offline';
}

export function apiStatusLabel(status: ApiStatus): string {
  switch (status) {
    case 'checking':
      return 'API: checking…';
    case 'ok':
      return 'API: ok';
    case 'offline':
      return 'API: offline';
  }
}
