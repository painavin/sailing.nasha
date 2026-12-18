/*
 * Module Name
 *
 *      zone-draft.ts
 *
 * Abstract
 *
 *      The state behind the zone dialog, as plain functions so it is tested
 *      without a browser or a map: what a click on the map writes into the
 *      fields, what typing does to the marker, and how the radius slider maps
 *      to nautical miles.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { ZoneShape } from '../../map/zone-geo';
import {
  zoneProblem,
  ZONE_DEFAULT_RADIUS_NM,
  ZONE_MAX_RADIUS_NM,
  ZONE_MIN_RADIUS_NM,
  type Zone,
} from './model';

export interface Draft {
  name: string;
  lat: string;
  lon: string;
  radius: string;
}

export const EMPTY_DRAFT: Draft = {
  name: '',
  lat: '',
  lon: '',
  radius: String(ZONE_DEFAULT_RADIUS_NM),
};

export function draftOf(zone: Zone): Draft {
  return {
    name: zone.name,
    lat: String(zone.lat),
    lon: String(zone.lon),
    radius: String(zone.radiusNm),
  };
}

const numberOf = (text: string) =>
  text.trim() === '' ? Number.NaN : Number(text);

export function zoneOf(draft: Draft): Zone {
  return {
    name: draft.name.trim(),
    lat: numberOf(draft.lat),
    lon: numberOf(draft.lon),
    radiusNm: numberOf(draft.radius),
  };
}

// About 11 m: far finer than a zone of 0.1 nm or more needs, and short enough
// to read in the field.
const COORDINATE_DECIMALS = 4;

// A map can show the world more than once; a click on a copy still means the
// longitude between -180 and 180.
export function wrapLongitude(lon: number): number {
  return ((((lon + 180) % 360) + 360) % 360) - 180;
}

export function pickedDraft(draft: Draft, lon: number, lat: number): Draft {
  const round = (value: number) =>
    String(Number(value.toFixed(COORDINATE_DECIMALS)));
  return { ...draft, lon: round(wrapLongitude(lon)), lat: round(lat) };
}

// The circle to draw: only when the fields hold a usable position and radius,
// so half-typed text never moves the marker.
export function shapeOf(draft: Draft): ZoneShape | null {
  const lat = numberOf(draft.lat);
  const lon = numberOf(draft.lon);
  const radiusNm = numberOf(draft.radius);
  const usable =
    Number.isFinite(lat) &&
    Number.isFinite(lon) &&
    Number.isFinite(radiusNm) &&
    lat >= -90 &&
    lat <= 90 &&
    lon >= -180 &&
    lon <= 180 &&
    radiusNm >= ZONE_MIN_RADIUS_NM &&
    radiusNm <= ZONE_MAX_RADIUS_NM;
  return usable ? { lon, lat, radiusNm } : null;
}

// Where the marker sits even while the radius is still being typed.
export function centreOf(draft: Draft): { lon: number; lat: number } | null {
  const lat = numberOf(draft.lat);
  const lon = numberOf(draft.lon);
  return Number.isFinite(lat) &&
    Number.isFinite(lon) &&
    lat >= -90 &&
    lat <= 90 &&
    lon >= -180 &&
    lon <= 180
    ? { lon, lat }
    : null;
}

export function problemOf(
  draft: Draft,
  others: readonly Zone[],
): string | null {
  return zoneProblem(zoneOf(draft), others);
}

// The slider is logarithmic: 0.1 to 500 nm in even steps would put a 25 nm zone
// in a sliver at the left. 100 steps of about 9 % each, so every arrow-key step
// changes the radius once it is rounded for display.
export const SLIDER_MAX = 100;
const SPAN = Math.log(ZONE_MAX_RADIUS_NM / ZONE_MIN_RADIUS_NM);

export function sliderToRadius(position: number): number {
  const clamped = Math.min(SLIDER_MAX, Math.max(0, position));
  const raw = ZONE_MIN_RADIUS_NM * Math.exp((clamped / SLIDER_MAX) * SPAN);
  const rounded =
    raw < 1
      ? Math.round(raw * 100) / 100
      : raw < 10
        ? Math.round(raw * 10) / 10
        : Math.round(raw);
  return Math.min(ZONE_MAX_RADIUS_NM, Math.max(ZONE_MIN_RADIUS_NM, rounded));
}

// A radius that is not a number in range parks the slider at its nearest end.
export function radiusToSlider(radius: string): number {
  const nm = numberOf(radius);
  if (!Number.isFinite(nm) || nm <= ZONE_MIN_RADIUS_NM) {
    return 0;
  }
  return Math.min(
    SLIDER_MAX,
    Math.round((Math.log(nm / ZONE_MIN_RADIUS_NM) / SPAN) * SLIDER_MAX),
  );
}

export function radiusText(nm: number): string {
  return `${String(nm)} ${nm === 1 ? 'nautical mile' : 'nautical miles'}`;
}
