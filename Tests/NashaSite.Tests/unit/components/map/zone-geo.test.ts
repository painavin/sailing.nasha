/*
 * Module Name
 *
 *      zone-geo.test.ts
 *
 * Abstract
 *
 *      Tests: zoneRing; zoneGeoJson and bounds.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  boundsInside,
  ringBounds,
  zoneBounds,
  zoneGeoJson,
  zoneRing,
} from '@site/components/map/zone-geo';

// Made-up positions in open ocean, never a real place.
const haversineNm = (
  lon1: number,
  lat1: number,
  lon2: number,
  lat2: number,
) => {
  const rad = (deg: number) => (deg * Math.PI) / 180;
  const a =
    Math.sin(rad(lat2 - lat1) / 2) ** 2 +
    Math.cos(rad(lat1)) *
      Math.cos(rad(lat2)) *
      Math.sin(rad(lon2 - lon1) / 2) ** 2;
  return (2 * 6_371_008.8 * Math.asin(Math.sqrt(a))) / 1852;
};

describe('zoneRing', () => {
  it('is a closed ring whose every vertex is the radius from the centre', () => {
    const ring = zoneRing(20, 10, 25);
    expect(ring).toHaveLength(97);
    expect(ring[0]).toEqual(ring[96]);
    for (const [lon, lat] of ring) {
      expect(haversineNm(20, 10, lon, lat)).toBeCloseTo(25, 3);
    }
  });

  it('keeps the radius at a high latitude, where it is wider in longitude', () => {
    const ring = zoneRing(20, 80, 50);
    for (const [lon, lat] of ring) {
      expect(haversineNm(20, 80, lon, lat)).toBeCloseTo(50, 3);
    }
    const [west, , east] = ringBounds(ring);
    const [equatorWest, , equatorEast] = ringBounds(zoneRing(20, 0, 50));
    expect(east - west).toBeGreaterThan(4 * (equatorEast - equatorWest));
  });

  it('crosses the antimeridian as one continuous ring', () => {
    const ring = zoneRing(179.9, 10, 30);
    for (const [pointIdx, [lon]] of ring.entries()) {
      const before = ring[pointIdx - 1];
      if (before !== undefined) {
        expect(Math.abs(lon - before[0])).toBeLessThan(1);
      }
    }
    const [west, , east] = zoneBounds({ lon: 179.9, lat: 10, radiusNm: 30 });
    expect(west).toBeLessThan(180);
    expect(east).toBeGreaterThan(180);
  });

  it('clamps a circle over the pole to the map latitude limit', () => {
    const lats = zoneRing(0, 89, 200).map(([, lat]) => lat);
    expect(Math.max(...lats)).toBeLessThanOrEqual(85.0511);
  });
});

describe('zoneGeoJson and bounds', () => {
  it('is empty with no zone, and a polygon plus the centre with one', () => {
    expect(zoneGeoJson(null, 5).features).toEqual([]);
    const shown = zoneGeoJson({ lon: 20, lat: 10 }, 5);
    expect(shown.features.map((feature) => feature.geometry.type)).toEqual([
      'Polygon',
      'Point',
    ]);
    const pointOnly = zoneGeoJson({ lon: 20, lat: 10 }, null);
    expect(pointOnly.features.map((feature) => feature.geometry.type)).toEqual([
      'Point',
    ]);
  });

  it('boundsInside tells a contained box from a spilling one', () => {
    expect(boundsInside([1, 1, 2, 2], [0, 0, 3, 3])).toBe(true);
    expect(boundsInside([-1, 1, 2, 2], [0, 0, 3, 3])).toBe(false);
  });
});
