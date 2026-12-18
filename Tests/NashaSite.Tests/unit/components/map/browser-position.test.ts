/*
 * Module Name
 *
 *      browser-position.test.ts
 *
 * Abstract
 *
 *      Tests: browserPosition.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it, vi } from 'vitest';
import {
  BROWSER_START_ZOOM,
  browserPosition,
  POSITION_OPTIONS,
  type GeolocationLike,
} from '@site/components/map/browser-position';

// Made-up position in open ocean.
const SAMPLE = { latitude: 10, longitude: 20 };

function fake(behaviour: 'ok' | 'denied' | 'throws' | 'never' | 'bad') {
  const getCurrentPosition = vi.fn<GeolocationLike['getCurrentPosition']>(
    (onSuccess, onError) => {
      if (behaviour === 'ok') {
        onSuccess({ coords: SAMPLE });
      } else if (behaviour === 'bad') {
        onSuccess({ coords: { latitude: Number.NaN, longitude: 20 } });
      } else if (behaviour === 'denied') {
        onError({ code: 1 });
      } else if (behaviour === 'throws') {
        throw new Error('blocked');
      }
    },
  );
  return { getCurrentPosition } satisfies GeolocationLike;
}

describe('browserPosition', () => {
  it('gives the position, asking once, with low accuracy, a short timeout and a cached position', async () => {
    const geo = fake('ok');
    expect(await browserPosition(geo)).toEqual({ lon: 20, lat: 10 });
    expect(geo.getCurrentPosition).toHaveBeenCalledTimes(1);
    expect(geo.getCurrentPosition.mock.calls[0]?.[2]).toEqual(POSITION_OPTIONS);
    expect(POSITION_OPTIONS.enableHighAccuracy).toBe(false);
    expect(POSITION_OPTIONS.timeout).toBeLessThanOrEqual(10_000);
    expect(POSITION_OPTIONS.maximumAge).toBeGreaterThan(0);
  });

  it('gives null when the person says no, and does not ask again', async () => {
    const geo = fake('denied');
    expect(await browserPosition(geo)).toBeNull();
    expect(geo.getCurrentPosition).toHaveBeenCalledTimes(1);
  });

  it('gives null on a timeout or unavailable position (the error callback)', async () => {
    const geo = {
      getCurrentPosition: vi.fn<GeolocationLike['getCurrentPosition']>(
        (_ok, onError) => {
          onError({ code: 3 });
        },
      ),
    };
    expect(await browserPosition(geo)).toBeNull();
  });

  it('gives null with no geolocation API, and when the call throws', async () => {
    expect(await browserPosition(undefined)).toBeNull();
    expect(await browserPosition(fake('throws'))).toBeNull();
  });

  it('gives null for a reading that is not a position', async () => {
    expect(await browserPosition(fake('bad'))).toBeNull();
  });

  it('starts at a regional zoom', () => {
    expect(BROWSER_START_ZOOM).toBe(8);
  });
});
