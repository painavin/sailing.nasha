/*
 * Module Name
 *
 *      latest-api.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *
 * Abstract
 *
 *      The "newest GPS fix" call over the generated client. Crew and up; exact
 *      position, so it is fetched after sign-in and never cached or built into
 *      a page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Client } from 'openapi-fetch';
import type { paths } from '../../api/schema';
import { settle, type ApiResult } from '../logbook/data/logbook-api';

export interface LatestGpsFix {
  // ISO 8601, UTC.
  time: string;
  lon: number;
  lat: number;
}

export async function fetchLatest(
  client: Client<paths>,
): Promise<ApiResult<LatestGpsFix>> {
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
