/*
 * Module Name
 *
 *      browser-position.ts
 *
 * Abstract
 *
 *      The browser's position, used once to choose where a new zone's map
 *      starts.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// It is the owner's own location: it is kept in memory only, never logged,
// stored, put in a URL or sent anywhere, and any failure just means the world
// view stays.
export interface GeolocationLike {
  getCurrentPosition(
    onSuccess: (position: {
      coords: { latitude: number; longitude: number };
    }) => void,
    onError: (error: unknown) => void,
    options: {
      enableHighAccuracy: boolean;
      timeout: number;
      maximumAge: number;
    },
  ): void;
}

// Low accuracy is plenty for a regional view; a cached position a few minutes
// old is fine.
export const POSITION_OPTIONS = {
  enableHighAccuracy: false,
  timeout: 8000,
  maximumAge: 300_000,
};
// A regional view, not a street.
export const BROWSER_START_ZOOM = 8;

export interface StartView {
  lon: number;
  lat: number;
}

// Resolves to null on denial, timeout, no API or a bad reading; it never
// rejects and never retries.
export function browserPosition(
  geo: GeolocationLike | undefined,
): Promise<StartView | null> {
  if (geo === undefined) {
    return Promise.resolve(null);
  }
  return new Promise((resolve) => {
    try {
      geo.getCurrentPosition(
        ({ coords }) => {
          const { latitude: lat, longitude: lon } = coords;
          resolve(
            Number.isFinite(lat) &&
              Number.isFinite(lon) &&
              Math.abs(lat) <= 90 &&
              Math.abs(lon) <= 180
              ? { lon, lat }
              : null,
          );
        },
        () => {
          resolve(null);
        },
        POSITION_OPTIONS,
      );
    } catch {
      // An insecure context or a blocked policy can throw; the world view is
      // the answer.
      resolve(null);
    }
  });
}

export function pageGeolocation(): GeolocationLike | undefined {
  return typeof navigator !== 'undefined' && 'geolocation' in navigator
    ? navigator.geolocation
    : undefined;
}
