// Pure helpers over our own map types: extents, leg labels and the API response mapped to the map's types.
import type { Schemas } from '../../api/client';
import type { Bounds, TrackCollection, TrackFeature } from './types';

// The extent of every coordinate, or null when there are none. Plain west and east: no antimeridian handling yet.
export function extentOf(tracks: TrackCollection): Bounds | null {
  let west = Infinity;
  let south = Infinity;
  let east = -Infinity;
  let north = -Infinity;
  for (const feature of tracks.features) {
    for (const [lon, lat] of feature.geometry.coordinates) {
      west = Math.min(west, lon);
      east = Math.max(east, lon);
      south = Math.min(south, lat);
      north = Math.max(north, lat);
    }
  }
  return Number.isFinite(west) ? [west, south, east, north] : null;
}

export function extentOfFeature(feature: TrackFeature): Bounds | null {
  return extentOf({ type: 'FeatureCollection', features: [feature] });
}

const METRES_PER_NAUTICAL_MILE = 1852;
const EARTH_RADIUS_M = 6_371_000;
const toRadians = (degrees: number): number => (degrees * Math.PI) / 180;

type LonLat = readonly [lon: number, lat: number];

export function haversineM(from: LonLat, to: LonLat): number {
  const fromLat = toRadians(from[1]);
  const toLat = toRadians(to[1]);
  const half =
    Math.sin(toRadians(to[1] - from[1]) / 2) ** 2 +
    Math.cos(fromLat) * Math.cos(toLat) * Math.sin(toRadians(to[0] - from[0]) / 2) ** 2;
  return 2 * EARTH_RADIUS_M * Math.asin(Math.min(1, Math.sqrt(half)));
}

// Initial bearing from one position to the next, degrees true in [0, 360).
export function bearingDeg(from: LonLat, to: LonLat): number {
  const fromLat = toRadians(from[1]);
  const toLat = toRadians(to[1]);
  const deltaLon = toRadians(to[0] - from[0]);
  const y = Math.sin(deltaLon) * Math.cos(toLat);
  const x =
    Math.cos(fromLat) * Math.sin(toLat) - Math.sin(fromLat) * Math.cos(toLat) * Math.cos(deltaLon);
  return ((((Math.atan2(y, x) * 180) / Math.PI) % 360) + 360) % 360;
}

// Speed over the ground in knots for each step between two points, from the distance and the time between them.
// Zero for a step with no time between its ends (a duplicate time) rather than a division by nothing.
export function segmentSpeedsKn(feature: TrackFeature): number[] {
  const { coordinates } = feature.geometry;
  const { times } = feature.properties;
  const speeds: number[] = [];
  for (let pointIdx = 1; pointIdx < coordinates.length; pointIdx++) {
    const from = coordinates[pointIdx - 1];
    const to = coordinates[pointIdx];
    const seconds =
      (Date.parse(times[pointIdx] ?? '') - Date.parse(times[pointIdx - 1] ?? '')) / 1000;
    speeds.push(
      from !== undefined && to !== undefined && seconds > 0
        ? haversineM(from, to) / seconds / (METRES_PER_NAUTICAL_MILE / 3600)
        : 0,
    );
  }
  return speeds;
}

export function formatDistance(metres: number | undefined): string | null {
  if (metres === undefined || !Number.isFinite(metres) || metres < 0) {
    return null;
  }
  const miles = metres / METRES_PER_NAUTICAL_MILE;
  return miles < 10 ? `${miles.toFixed(1)} nm` : `${Math.round(miles).toString()} nm`;
}

export function isTimeZone(timeZone: string): boolean {
  try {
    new Intl.DateTimeFormat('en-GB', { timeZone });
    return true;
  } catch {
    return false;
  }
}

// "8 Dec 2026, 14:20 EST": always names the zone so nobody reads a time as their own.
export function formatLegTime(iso: string, timeZone: string): string {
  const instant = new Date(iso);
  if (Number.isNaN(instant.getTime())) {
    return '';
  }
  return new Intl.DateTimeFormat('en-GB', {
    timeZone: isTimeZone(timeZone) ? timeZone : 'UTC',
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
    timeZoneName: 'short',
  }).format(instant);
}

// What a leg is called in the list and the popup.
export function legTitle(feature: TrackFeature): string {
  return `Leg ${(feature.properties.legIdx + 1).toString()}`;
}

// One line a screen reader can take in: "Leg 2, from … to …, 41 nm".
export function legSummary(feature: TrackFeature, timeZone: string): string {
  const distance = formatDistance(feature.properties.distanceM);
  const parts = [
    `${legTitle(feature)}, from ${formatLegTime(feature.properties.startedAt, timeZone)} to ${formatLegTime(feature.properties.endedAt, timeZone)}`,
  ];
  if (distance !== null) {
    parts.push(distance);
  }
  return parts.join(', ');
}

type ApiTracks = Schemas['TrackCollectionResponse'];

// The generated types call every double "number | string"; a bad value is dropped, never guessed.
function finite(value: number | string): number | null {
  const number = typeof value === 'number' ? value : Number(value);
  return Number.isFinite(number) ? number : null;
}

export function toTrackCollection(response: ApiTracks): TrackCollection {
  const features: TrackFeature[] = [];
  for (const feature of response.features) {
    const coordinates: [number, number][] = [];
    const times: string[] = [];
    feature.geometry.coordinates.forEach((pair, coordinateIdx) => {
      const lon = finite(pair[0] ?? Number.NaN);
      const lat = finite(pair[1] ?? Number.NaN);
      if (lon !== null && lat !== null) {
        coordinates.push([lon, lat]);
        times.push(feature.properties.times[coordinateIdx] ?? feature.properties.startedAt);
      }
    });
    if (coordinates.length < 2) {
      continue;
    }
    const distance = finite(feature.properties.distanceM);
    features.push({
      type: 'Feature',
      id: feature.id,
      geometry: { type: 'LineString', coordinates },
      properties: {
        startedAt: feature.properties.startedAt,
        endedAt: feature.properties.endedAt,
        times,
        legIdx: finite(feature.properties.legIdx) ?? features.length,
        ...(distance === null ? {} : { distanceM: distance }),
      },
    });
  }
  return { type: 'FeatureCollection', features };
}
