// The "newest fix" call over the generated client (decision #37). Crew and up; exact position (S6), so it is fetched
// after sign-in and never cached or built into a page.
import type { Client } from 'openapi-fetch';
import type { paths } from '../../api/schema';
import { settle, type ApiResult } from '../logbook/data/logbook-api';

export interface LatestFix {
  // ISO 8601, UTC.
  time: string;
  lon: number;
  lat: number;
}

// The window the page opens on: the latest fix back this many days.
export const DEFAULT_WINDOW_DAYS = 30;
// The server's `until` is exclusive, so the window runs a little past the newest fix to include it.
const UNTIL_MARGIN_MS = 60_000;

export async function fetchLatest(client: Client<paths>): Promise<ApiResult<LatestFix>> {
  const result = await settle(() => client.GET('/api/tracking/latest'));
  if (!result.ok) {
    return result;
  }
  const lat = Number(result.data.latitude);
  const lon = Number(result.data.longitude);
  return Number.isFinite(lat) && Number.isFinite(lon)
    ? { ok: true, data: { time: result.data.time, lon, lat } }
    : { ok: false, kind: 'failed', status: 200, problem: null };
}

// The explicit range if the address gave one, else the latest fix back 30 days; with no fix at all, the server's default.
export function windowFor(
  explicit: { from?: string; until?: string; maxGapHours?: string },
  latest: LatestFix | null,
): { from?: string; until?: string; maxGapHours?: string } {
  if (explicit.from !== undefined || explicit.until !== undefined || latest === null) {
    return explicit;
  }
  const newest = Date.parse(latest.time);
  return {
    ...explicit,
    from: new Date(newest - DEFAULT_WINDOW_DAYS * 86_400_000).toISOString(),
    until: new Date(newest + UNTIL_MARGIN_MS).toISOString(),
  };
}
