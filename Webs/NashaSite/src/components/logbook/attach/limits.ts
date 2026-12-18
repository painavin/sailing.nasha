/*
 * Module Name
 *
 *      limits.ts
 *
 * Abstract
 *
 *      The upload limits the form shrinks and checks against: the Owner's
 *      Nasha:Media settings, served on the logbook settings response (`media`).
 *      Until it arrives the form uses the settings' committed defaults, never
 *      another number.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Settings } from '../data/logbook-api';

export interface MediaLimits {
  readonly maxPhotoBytes: number;
  readonly maxPdfBytes: number;
  readonly photoLongEdgePx: number;
}

// The catalog defaults of Nasha:Media:MaxPhotoBytes, MaxPdfMiB and
// PhotoLongEdgePx (docs/guides/settings-reference.md).
export const DEFAULT_MEDIA_LIMITS: MediaLimits = {
  maxPhotoBytes: 1_000_000,
  maxPdfBytes: 50 * 1024 * 1024,
  photoLongEdgePx: 2048,
};

function positive(value: unknown, fallback: number): number {
  return typeof value === 'number' && Number.isFinite(value) && value > 0
    ? value
    : fallback;
}

export function mediaLimitsOf(
  settings: Pick<Settings, 'media'> | null,
): MediaLimits {
  const sent = settings?.media;
  return {
    maxPhotoBytes: positive(
      sent?.maxPhotoBytes,
      DEFAULT_MEDIA_LIMITS.maxPhotoBytes,
    ),
    maxPdfBytes: positive(sent?.maxPdfBytes, DEFAULT_MEDIA_LIMITS.maxPdfBytes),
    photoLongEdgePx: positive(
      sent?.photoLongEdgePx,
      DEFAULT_MEDIA_LIMITS.photoLongEdgePx,
    ),
  };
}

// "1 MB" or "1.5 MB", for the menu hints.
export function megabytesText(bytes: number, unit: number): string {
  const value = Math.round((bytes / unit) * 10) / 10;
  return `${String(value)} MB`;
}
