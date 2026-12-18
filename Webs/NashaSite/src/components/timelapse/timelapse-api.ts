/*
 * Module Name
 *
 *      timelapse-api.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *
 * Abstract
 *
 *      The two timelapse calls over the generated client, mapped to the map's
 *      own types.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Anyone may call them: the server picks the source from the caller's role (the
// delayed public passages, or the exact Legs for crew), so this file has no
// role logic and no way to ask for a source. Crew answers are exact positions,
// fetched after sign-in and never built into a page.
import type { Client } from 'openapi-fetch';
import type { paths } from '../../api/schema';
import { settle, type ApiResult } from '../logbook/data/logbook-api';
import type { TrackCollection, TrackFeature } from '../map/types';

const METRES_PER_NAUTICAL_MILE = 1852;

export interface TimelapseYear {
  year: number;
  // "public" or "crew", as the server decided; the page only labels it.
  source: string;
  // The zone the times are shown in: the boat's for crew, UTC for the public.
  timeZone: string;
  privacyRulesOff: boolean;
  sailingSeconds: number;
  distanceNm: number;
  tracks: TrackCollection;
}

export async function fetchTimelapseYears(
  client: Client<paths>,
): Promise<ApiResult<number[]>> {
  const result = await settle(() => client.GET('/api/timelapse/years'));
  if (!result.ok) {
    return result;
  }
  // The generated types call every number "number | string"; a bad value is
  // dropped, never guessed.
  const years = result.data.years
    .map(Number)
    .filter((year) => Number.isInteger(year));
  return { ok: true, data: years.sort((a, b) => b - a) };
}

export async function fetchTimelapseYear(
  client: Client<paths>,
  year: number,
): Promise<ApiResult<TimelapseYear>> {
  const result = await settle(() =>
    client.GET('/api/timelapse/years/{year}', { params: { path: { year } } }),
  );
  if (!result.ok) {
    return result;
  }
  const features: TrackFeature[] = [];
  result.data.legs.forEach((leg, legIdx) => {
    const coordinates: [number, number][] = [];
    const times: string[] = [];
    result.data.geometry.coordinates[legIdx]?.forEach((pair, pointIdx) => {
      const lon = Number(pair[0]);
      const lat = Number(pair[1]);
      const time = leg.times[pointIdx];
      if (Number.isFinite(lon) && Number.isFinite(lat) && time !== undefined) {
        coordinates.push([lon, lat]);
        times.push(time);
      }
    });
    if (coordinates.length < 2) {
      return;
    }
    const distanceNm = Number(leg.distanceNm);
    features.push({
      type: 'Feature',
      id: leg.id,
      geometry: { type: 'LineString', coordinates },
      properties: {
        startedAt: leg.startedAt,
        endedAt: leg.endedAt,
        times,
        legIdx: features.length,
        ...(Number.isFinite(distanceNm)
          ? { distanceM: distanceNm * METRES_PER_NAUTICAL_MILE }
          : {}),
      },
    });
  });
  return {
    ok: true,
    data: {
      year: Number(result.data.year),
      source: result.data.source,
      timeZone: result.data.timeZone,
      privacyRulesOff: result.data.privacyRulesOff,
      sailingSeconds: Number(result.data.sailingSeconds),
      distanceNm: Number(result.data.distanceNm),
      tracks: { type: 'FeatureCollection', features },
    },
  };
}
