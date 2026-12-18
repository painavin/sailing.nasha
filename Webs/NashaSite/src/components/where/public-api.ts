/*
 * Module Name
 *
 *      public-api.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/tracking/gps-fix-serving.md section 5
 *
 * Abstract
 *
 *      The public passages call over the generated client: anonymous, the
 *      stored and held-back legs only. Mapped to the map's own types; it names
 *      no route other than this one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Client } from 'openapi-fetch';
import type { paths } from '../../api/schema';
import { settle, type ApiResult } from '../logbook/data/logbook-api';
import { titleOf } from '../map/leg-title';
import { placeOf, stayKindOf, stayLabel } from '../map/stay-kind';
import type { StayPoint, TrackCollection, TrackFeature } from '../map/types';

const METRES_PER_NAUTICAL_MILE = 1852;

// privacyRulesOff: the Owner has switched the delay and the hidden places off,
// so the page must not claim them. Stays: what the server chose to send; the
// public answer has no radius, so none is drawn or guessed.
export type PublicPassages = TrackCollection & {
  privacyRulesOff: boolean;
  stays: StayPoint[];
};

export async function fetchPublicPassages(
  client: Client<paths>,
): Promise<ApiResult<PublicPassages>> {
  const result = await settle(() => client.GET('/api/public/passages'));
  if (!result.ok) {
    return result;
  }
  const features: TrackFeature[] = [];
  result.data.features.forEach((feature) => {
    const coordinates: [number, number][] = [];
    const times: string[] = [];
    feature.geometry.coordinates.forEach((pair, pointIdx) => {
      const lon = Number(pair[0]);
      const lat = Number(pair[1]);
      const time = feature.properties.times[pointIdx];
      if (Number.isFinite(lon) && Number.isFinite(lat) && time !== undefined) {
        coordinates.push([lon, lat]);
        times.push(time);
      }
    });
    if (coordinates.length < 2) {
      return;
    }
    const distanceNm = Number(feature.properties.distanceNm);
    const title = titleOf(feature.properties.title);
    features.push({
      type: 'Feature',
      id: feature.id,
      geometry: { type: 'LineString', coordinates },
      properties: {
        startedAt: feature.properties.startedAt,
        endedAt: feature.properties.endedAt,
        times,
        // The list is oldest first: the order is the passage's number.
        legIdx: features.length,
        ...(title === undefined ? {} : { title }),
        ...(Number.isFinite(distanceNm)
          ? { distanceM: distanceNm * METRES_PER_NAUTICAL_MILE }
          : {}),
      },
    });
  });
  const stays: StayPoint[] = [];
  (result.data.stays ?? []).forEach((stay) => {
    const lon = Number(stay.longitude);
    const lat = Number(stay.latitude);
    if (Number.isFinite(lon) && Number.isFinite(lat)) {
      const kind = stayKindOf(stay.kind);
      const place = placeOf(stay.place);
      stays.push({
        id: stay.id,
        lon,
        lat,
        kind,
        label: stayLabel(kind, false, place),
        ...(place === undefined ? {} : { place }),
        startedAt: stay.startedAt,
        endedAt: stay.endedAt,
      });
    }
  });
  return {
    ok: true,
    data: {
      type: 'FeatureCollection',
      features,
      stays: stays.sort(
        (first, second) =>
          Date.parse(first.startedAt) - Date.parse(second.startedAt),
      ),
      // The page treats anything but true (a stub or an older answer may omit
      // it) as the rules being on.
      privacyRulesOff: result.data.privacyRulesOff,
    },
  };
}
