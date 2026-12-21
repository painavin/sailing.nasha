/*
 * Module Name
 *
 *      geo.ts
 *
 * Abstract
 *
 *      Exports haversineKm, GeoBounds, boundsOf.
 *
 * Author
 *
 *      Navin Pai
 *
 */
/** A WGS 84 position in decimal degrees. */
export interface GeoPoint {
  readonly lat: number;
  readonly lon: number;
}

const EARTH_RADIUS_KM = 6371.0088;

function toRadians(degrees: number): number {
  return (degrees * Math.PI) / 180;
}

/** Great-circle distance in kilometres. */
export function haversineKm(from: GeoPoint, to: GeoPoint): number {
  const dLat = toRadians(to.lat - from.lat);
  const dLon = toRadians(to.lon - from.lon);
  const a =
    Math.sin(dLat / 2) ** 2 +
    Math.cos(toRadians(from.lat)) *
      Math.cos(toRadians(to.lat)) *
      Math.sin(dLon / 2) ** 2;
  return 2 * EARTH_RADIUS_KM * Math.asin(Math.min(1, Math.sqrt(a)));
}

export interface GeoBounds {
  readonly south: number;
  readonly west: number;
  readonly north: number;
  readonly east: number;
}

// Doesn't handle tracks that cross the antimeridian; the server's simplified
// tracks will need that.
export function boundsOf(points: readonly GeoPoint[]): GeoBounds {
  if (points.length === 0) {
    throw new RangeError('boundsOf needs at least one point');
  }
  const lats = points.map((point) => point.lat);
  const lons = points.map((point) => point.lon);
  return {
    south: Math.min(...lats),
    west: Math.min(...lons),
    north: Math.max(...lats),
    east: Math.max(...lons),
  };
}
