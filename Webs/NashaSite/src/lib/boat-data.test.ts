import { describe, expect, it } from 'vitest';
import {
  PlaceholderBoatData,
  SAMPLE_DATA_LABEL,
  boatData,
  sampleDataLabel,
  type GeoPoint,
} from './boat-data';
import { boundsOf, haversineKm } from './geo';

// The boat is in Florida and hails from Seattle (CLAUDE.md); the sample must be nowhere near either.
const SEATTLE: GeoPoint = { lat: 47.61, lon: -122.33 };
const MIAMI: GeoPoint = { lat: 25.76, lon: -80.19 };
const REAL_PLACES: Record<string, GeoPoint> = {
  Seattle: SEATTLE,
  'Key West': { lat: 24.56, lon: -81.78 },
  Miami: MIAMI,
  Jacksonville: { lat: 30.33, lon: -81.66 },
  Pensacola: { lat: 30.42, lon: -87.22 },
};
const MIN_DISTANCE_KM = 1000;

describe('boatData', () => {
  it('is the placeholder source until Phase 4a, flagged as sample per feature', () => {
    expect(boatData).toBeInstanceOf(PlaceholderBoatData);
    expect(boatData.sample).toEqual({ seasonTrack: true, powerToday: true, regionMap: true });
  });

  it('has no lifetime stats: those are real and come from the API', () => {
    expect('getLifetimeStats' in boatData).toBe(false);
  });
});

describe('sampleDataLabel', () => {
  it('labels sample sources "Sample data"', () => {
    expect(SAMPLE_DATA_LABEL).toBe('Sample data');
    expect(sampleDataLabel(boatData, 'seasonTrack')).toBe('Sample data');
  });

  it('labels each feature on its own, so a real one carries no label', () => {
    const source = { sample: { seasonTrack: true, powerToday: false, regionMap: true } };

    expect(sampleDataLabel(source, 'seasonTrack')).toBe('Sample data');
    expect(sampleDataLabel(source, 'powerToday')).toBeUndefined();
  });
});

describe('PlaceholderBoatData power today', () => {
  it('gives plausible, fixed figures', async () => {
    const power = await new PlaceholderBoatData().getPowerToday();

    expect(power).toEqual(await new PlaceholderBoatData().getPowerToday());
    expect(power.solarKwh).toBeGreaterThanOrEqual(0);
    expect(power.usedKwh).toBeGreaterThanOrEqual(0);
    expect(power.batteryPercent).toBeGreaterThanOrEqual(0);
    expect(power.batteryPercent).toBeLessThanOrEqual(100);
  });
});

describe('PlaceholderBoatData', () => {
  it('returns a closed loop with valid coordinates', async () => {
    const { points } = await new PlaceholderBoatData().getSeasonTrack();

    expect(points.length).toBeGreaterThan(3);
    expect(points.at(-1)).toEqual(points[0]);
    for (const point of points) {
      expect(Math.abs(point.lat)).toBeLessThanOrEqual(90);
      expect(Math.abs(point.lon)).toBeLessThanOrEqual(180);
    }
  });

  it('is the same on every call, never randomised', async () => {
    const source = new PlaceholderBoatData();

    expect(await source.getSeasonTrack()).toEqual(await source.getSeasonTrack());
  });

  it.each(Object.entries(REAL_PLACES))(
    `keeps every track point and bounding-box corner over ${String(MIN_DISTANCE_KM)} km from %s`,
    async (_name, place) => {
      const { points } = await new PlaceholderBoatData().getSeasonTrack();
      const box = boundsOf(points);
      const corners: GeoPoint[] = [
        { lat: box.south, lon: box.west },
        { lat: box.south, lon: box.east },
        { lat: box.north, lon: box.west },
        { lat: box.north, lon: box.east },
      ];

      for (const point of [...points, ...corners]) {
        expect(haversineKm(point, place)).toBeGreaterThan(MIN_DISTANCE_KM);
      }
    },
  );
});

describe('haversineKm', () => {
  it('is zero for the same point', () => {
    expect(haversineKm(MIAMI, MIAMI)).toBe(0);
  });

  it('matches a known distance: Miami to Seattle is about 4,400 km', () => {
    const distance = haversineKm(MIAMI, SEATTLE);

    expect(distance).toBeGreaterThan(4350);
    expect(distance).toBeLessThan(4450);
  });

  it('measures one degree of latitude as about 111 km', () => {
    expect(haversineKm({ lat: 0, lon: 0 }, { lat: 1, lon: 0 })).toBeCloseTo(111.2, 0);
  });
});

describe('boundsOf', () => {
  it('rejects an empty track', () => {
    expect(() => boundsOf([])).toThrow(RangeError);
  });
});
