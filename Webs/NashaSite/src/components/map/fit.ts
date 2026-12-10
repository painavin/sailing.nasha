// Fitting the view to a leg, kept apart from the MapLibre component so it can be tested with a fake map.
import { extentOfFeature } from './geo';
import type { Bounds, MapPadding, TrackFeature } from './types';

export const DEFAULT_PADDING: MapPadding = { top: 48, right: 48, bottom: 48, left: 48 };
export const FIT_MAX_ZOOM = 12;

// The few map calls a fit needs; MapLibre's Map satisfies it.
export interface FitTarget {
  fitBounds(
    bounds: [[number, number], [number, number]],
    options: { padding: MapPadding; maxZoom: number; animate: boolean },
  ): unknown;
}

export function toLngLatBounds(bounds: Bounds): [[number, number], [number, number]] {
  return [
    [bounds[0], bounds[1]],
    [bounds[2], bounds[3]],
  ];
}

// Fits the leg with the page's padding (room for the Live card). A leg whose points are all one place gives a zero-size
// box, which MapLibre centres on at the max zoom. With animate false (reduced motion) it still moves, just at once.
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

// Not isStyleLoaded(): that is false while any tile is still loading, so a pick or a new range made then waited for a
// 'style.load' that never came again and the fit was lost. Our own layer being there is what the effects need.
export function styleHasLayer(map: { getLayer(id: string): unknown }, layerId: string): boolean {
  return map.getLayer(layerId) !== undefined;
}
