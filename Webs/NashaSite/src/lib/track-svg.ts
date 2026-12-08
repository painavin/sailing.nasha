import type { GeoPoint } from './boat-data';
import { boundsOf } from './geo';

export interface TrackViewBox {
  readonly width: number;
  readonly height: number;
  readonly padding: number;
}

// Equirectangular with cos(latitude) on longitude: fine for a teaser one season across, not a map.
export function trackToSvgPath(points: readonly GeoPoint[], box: TrackViewBox): string {
  if (points.length === 0) {
    return '';
  }
  const bounds = boundsOf(points);
  const midLat = (bounds.north + bounds.south) / 2;
  const lonScale = Math.cos((midLat * Math.PI) / 180);
  const spanX = Math.max((bounds.east - bounds.west) * lonScale, Number.EPSILON);
  const spanY = Math.max(bounds.north - bounds.south, Number.EPSILON);
  const innerWidth = box.width - 2 * box.padding;
  const innerHeight = box.height - 2 * box.padding;
  const scale = Math.min(innerWidth / spanX, innerHeight / spanY);
  const offsetX = box.padding + (innerWidth - spanX * scale) / 2;
  const offsetY = box.padding + (innerHeight - spanY * scale) / 2;

  return points
    .map((point, pointIdx) => {
      const x = offsetX + (point.lon - bounds.west) * lonScale * scale;
      const y = offsetY + (bounds.north - point.lat) * scale;
      return `${pointIdx === 0 ? 'M' : 'L'}${x.toFixed(1)} ${y.toFixed(1)}`;
    })
    .join(' ');
}
