import { HEALTH_PATH, type HealthResponse } from '../api/health';

export type ApiStatus = 'checking' | 'ok' | 'offline';

export const HEALTH_TIMEOUT_MS = 5000;

export type FetchLike = (input: string, init?: RequestInit) => Promise<Response>;

function isHealthy(body: unknown): body is HealthResponse {
  return (
    typeof body === 'object' && body !== null && (body as { status?: unknown }).status === 'ok'
  );
}

// Never throws: any failure (network, HTTP error, bad JSON, wrong shape) reads as offline.
export async function fetchApiStatus(fetchFn: FetchLike, signal?: AbortSignal): Promise<ApiStatus> {
  try {
    const response = await fetchFn(HEALTH_PATH, {
      headers: { Accept: 'application/json' },
      ...(signal ? { signal } : {}),
    });
    if (!response.ok) {
      return 'offline';
    }
    const body: unknown = await response.json();
    return isHealthy(body) ? 'ok' : 'offline';
  } catch {
    return 'offline';
  }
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
