// The public passages call over the generated client (decision #37): anonymous, the stored and held-back legs only
// (docs/guides/public-passages.md). Mapped to the map's own types; it names no route other than this one.
import type { Client } from 'openapi-fetch';
import type { paths } from '../../api/schema';
import { settle, type ApiResult } from '../logbook/data/logbook-api';
import type { TrackCollection, TrackFeature } from '../map/types';

const METRES_PER_NAUTICAL_MILE = 1852;

// privacyRulesOff: the Owner has switched the delay and the hidden places off, so the page must not claim them.
export type PublicPassages = TrackCollection & { privacyRulesOff: boolean };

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
        ...(Number.isFinite(distanceNm)
          ? { distanceM: distanceNm * METRES_PER_NAUTICAL_MILE }
          : {}),
      },
    });
  });
  return {
    ok: true,
    data: {
      type: 'FeatureCollection',
      features,
      // The page treats anything but true (a stub or an older answer may omit it) as the rules being on.
      privacyRulesOff: result.data.privacyRulesOff,
    },
  };
}
