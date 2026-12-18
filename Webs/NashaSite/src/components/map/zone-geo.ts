/*
 * Module Name
 *
 *      zone-geo.ts
 *
 * Abstract
 *
 *      The privacy-zone preview circle: a great-circle ring around a centre,
 *      kept apart from MapLibre so it is testable.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Bounds } from './types';

const EARTH_RADIUS_M = 6_371_008.8;
const METRES_PER_NM = 1852;
// Web Mercator stops here; a circle over a pole is drawn clamped to it.
const MAX_MERCATOR_LAT = 85.0511;
export const ZONE_RING_STEPS = 96;

const toRad = (deg: number) => (deg * Math.PI) / 180;
const toDeg = (rad: number) => (rad * 180) / Math.PI;

// Longitudes are not wrapped, so a circle over the antimeridian is one
// continuous ring (lon beyond 180 is drawn on the neighbouring world copy);
// wrapping would tear it across the map.
export function zoneRing(
  lon: number,
  lat: number,
  radiusNm: number,
  steps = ZONE_RING_STEPS,
): [number, number][] {
  const angular = (radiusNm * METRES_PER_NM) / EARTH_RADIUS_M;
  const lat1 = toRad(lat);
  const ring: [number, number][] = [];
  for (let stepIdx = 0; stepIdx <= steps; stepIdx++) {
    const bearing = (stepIdx / steps) * 2 * Math.PI;
    const lat2 = Math.asin(
      Math.sin(lat1) * Math.cos(angular) +
        Math.cos(lat1) * Math.sin(angular) * Math.cos(bearing),
    );
    const lonShift = Math.atan2(
      Math.sin(bearing) * Math.sin(angular) * Math.cos(lat1),
      Math.cos(angular) - Math.sin(lat1) * Math.sin(lat2),
    );
    ring.push([
      lon + toDeg(lonShift),
      Math.max(-MAX_MERCATOR_LAT, Math.min(MAX_MERCATOR_LAT, toDeg(lat2))),
    ]);
  }
  return ring;
}

export function ringBounds(
  ring: readonly (readonly [number, number])[],
): Bounds {
  let west = Infinity;
  let south = Infinity;
  let east = -Infinity;
  let north = -Infinity;
  for (const [lon, lat] of ring) {
    west = Math.min(west, lon);
    east = Math.max(east, lon);
    south = Math.min(south, lat);
    north = Math.max(north, lat);
  }
  return [west, south, east, north];
}

export interface ZoneShape {
  lon: number;
  lat: number;
  radiusNm: number;
}

export interface ZoneGeoJson {
  type: 'FeatureCollection';
  features: (
    | {
        type: 'Feature';
        geometry: { type: 'Polygon'; coordinates: number[][][] };
        properties: object;
      }
    | {
        type: 'Feature';
        geometry: { type: 'Point'; coordinates: number[] };
        properties: object;
      }
  )[];
}

// The circle and its centre as one source; a centre with no usable radius is
// just the point, and none is empty.
export function zoneGeoJson(
  centre: { lon: number; lat: number } | null,
  radiusNm: number | null,
): ZoneGeoJson {
  if (centre === null) {
    return { type: 'FeatureCollection', features: [] };
  }
  const point: ZoneGeoJson['features'][number] = {
    type: 'Feature',
    geometry: { type: 'Point', coordinates: [centre.lon, centre.lat] },
    properties: {},
  };
  if (radiusNm === null) {
    return { type: 'FeatureCollection', features: [point] };
  }
  return {
    type: 'FeatureCollection',
    features: [
      {
        type: 'Feature',
        geometry: {
          type: 'Polygon',
          coordinates: [zoneRing(centre.lon, centre.lat, radiusNm)],
        },
        properties: {},
      },
      point,
    ],
  };
}

export function zoneBounds(zone: ZoneShape): Bounds {
  return ringBounds(zoneRing(zone.lon, zone.lat, zone.radiusNm));
}

// True when the whole box lies inside the view, so a change needs no refit.
export function boundsInside(inner: Bounds, outer: Bounds): boolean {
  return (
    inner[0] >= outer[0] &&
    inner[1] >= outer[1] &&
    inner[2] <= outer[2] &&
    inner[3] <= outer[3]
  );
}
