/*
 * Module Name
 *
 *      fit.ts
 *
 * Abstract
 *
 *      Fitting the view to a leg, kept apart from the MapLibre component so it
 *      can be tested with a fake map.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { circleRing, extentOfFeature } from './geo';
import type { Bounds, MapPadding, StayPoint, TrackFeature } from './types';

export const DEFAULT_PADDING: MapPadding = {
  top: 48,
  right: 48,
  bottom: 48,
  left: 48,
};
export const FIT_MAX_ZOOM = 12;
// A Stay fits closer than a leg. The public answer has no radius, so it gets
// a fixed one around the point; a tiny radius is raised to the floor so the map
// never zooms in to a few metres.
export const STAY_FIT_MAX_ZOOM = 15;
export const STAY_FIT_RADIUS_M = 400;
export const STAY_FIT_MIN_RADIUS_M = 150;

// The few map calls a fit needs; MapLibre's Map satisfies it.
export interface FitTarget {
  fitBounds(
    bounds: [[number, number], [number, number]],
    options: { padding: MapPadding; maxZoom: number; animate: boolean },
  ): unknown;
}

export function toLngLatBounds(
  bounds: Bounds,
): [[number, number], [number, number]] {
  return [
    [bounds[0], bounds[1]],
    [bounds[2], bounds[3]],
  ];
}

// Fits the leg with the page's padding (room for the Live card). A leg whose
// points are all one place gives a zero-size box, which MapLibre centres on at
// the max zoom. With animate false (reduced motion) it still moves, just at
// once.
export function fitFeature(
  map: FitTarget,
  feature: TrackFeature,
  padding: MapPadding | undefined,
  animate: boolean,
): boolean {
  const extent = extentOfFeature(feature);
  if (extent === null) {
    return false;
  }
  map.fitBounds(toLngLatBounds(extent), {
    padding: padding ?? DEFAULT_PADDING,
    maxZoom: FIT_MAX_ZOOM,
    animate,
  });
  return true;
}

export function stayBounds(
  stay: Pick<StayPoint, 'lon' | 'lat' | 'radiusM'>,
): Bounds {
  const radiusM = Math.max(
    stay.radiusM ?? STAY_FIT_RADIUS_M,
    STAY_FIT_MIN_RADIUS_M,
  );
  const ring = circleRing(stay.lon, stay.lat, radiusM, 8);
  const lons = ring.map(([lon]) => lon);
  const lats = ring.map(([, lat]) => lat);
  return [
    Math.min(...lons),
    Math.min(...lats),
    Math.max(...lons),
    Math.max(...lats),
  ];
}

export function fitStay(
  map: FitTarget,
  stay: StayPoint,
  padding: MapPadding | undefined,
  animate: boolean,
): void {
  map.fitBounds(toLngLatBounds(stayBounds(stay)), {
    padding: padding ?? DEFAULT_PADDING,
    maxZoom: STAY_FIT_MAX_ZOOM,
    animate,
  });
}

// Not isStyleLoaded(): that is false while any tile is still loading, so a pick
// or a new range made then waited for a 'style.load' that never came again and
// the fit was lost. Our own layer being there is what the effects need.
export function styleHasLayer(
  map: { getLayer(id: string): unknown },
  layerId: string,
): boolean {
  return map.getLayer(layerId) !== undefined;
}
