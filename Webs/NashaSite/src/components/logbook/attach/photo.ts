/*
 * Module Name
 *
 *      photo.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/logbook/photos-and-attachments.md section 5
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      The photo pipeline: read where and when it was taken, then decode,
 *      shrink and re-encode it. The file is stripped of EXIF and GPS unless the
 *      caller asks to keep it (note photos only).
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Pure apart from the codec it is given (photo-codec.ts is the browser's).
import { gps, parse } from 'exifr';
import { errorNameOf, reportClientEvent } from '../../../lib/client-log';
import { buildExifSegment, spliceExif } from './photo-exif';
import { DEFAULT_MEDIA_LIMITS, type MediaLimits } from './limits';
import {
  EXIF_KEPT_FAILED,
  TOO_LARGE_PHOTO,
  UNREADABLE_PHOTO,
} from './photo-messages';

// Which step lost the photo and how large it was; never its name, pixels or
// metadata.
function reportPhoto(
  step: 'exif' | 'decode' | 'encode' | 'too-large',
  error: unknown,
  bytes?: number,
): void {
  reportClientEvent({
    event: 'photo.failed',
    step,
    errorName: errorNameOf(error),
    ...(bytes === undefined ? {} : { bytes }),
  });
}

// The rungs the shrink ladder steps down through and the JPEG qualities. The
// byte ceiling and the top rung are the settings Nasha:Media:MaxPhotoBytes and
// PhotoLongEdgePx (attach/limits.ts).
export const PHOTO = {
  lowerEdges: [2048, 1792, 1536, 1280, 1024],
  qualities: [0.85, 0.75, 0.65, 0.55, 0.5],
} as const;

// The served long edge first, then every lower rung: strictly descending, never
// a rung at or above the top.
export function photoLadder(topEdge: number): number[] {
  return [topEdge, ...PHOTO.lowerEdges.filter((edge) => edge < topEdge)];
}

export type PhotoMetadata = 'strip' | 'keep';

// photos-and-attachments section 5, the one switch: what a photo attached to a
// logbook note keeps of its EXIF. Navin chose 'keep' (2026-12-10) for now; set
// 'strip' to go back. Named for note photos on purpose: any other photo path
// must leave `metadata` unset, which strips, so a Public or Crew photo can't
// pick this up by accident.
export const NOTE_PHOTO_METADATA: PhotoMetadata = 'keep';

export interface PreparePhotoOptions {
  // Default 'strip': the uploaded JPEG carries no EXIF or GPS.
  metadata?: PhotoMetadata;
  // Default: the settings' committed defaults.
  limits?: Pick<MediaLimits, 'maxPhotoBytes' | 'photoLongEdgePx'>;
}

export interface PhotoCapture {
  // UTC.
  capturedAt: string | null;
  latitude: number | null;
  longitude: number | null;
}

export interface DecodedPhoto {
  // After the rotation the photo asks for.
  width: number;
  height: number;
}

export interface PhotoCodec {
  // Throws when the browser can't decode the file (for example HEIC in Chrome).
  decode: (file: Blob) => Promise<DecodedPhoto>;
  encode: (
    photo: DecodedPhoto,
    width: number,
    height: number,
    quality: number,
  ) => Promise<Blob>;
  release?: (photo: DecodedPhoto) => void;
}

export interface PreparedPhoto {
  blob: Blob;
  fileName: string;
  width: number;
  height: number;
  capture: PhotoCapture | null;
  // Whether the original EXIF was written into the blob.
  metadataKept: boolean;
  // A calm line for the row when the EXIF was wanted but couldn't be kept; the
  // photo is still sent.
  note: string | null;
}

export class PhotoError extends Error {
  readonly reason: 'unreadable' | 'tooLarge';
  constructor(reason: 'unreadable' | 'tooLarge') {
    super(reason === 'unreadable' ? UNREADABLE_PHOTO : TOO_LARGE_PHOTO);
    this.name = 'PhotoError';
    this.reason = reason;
  }
}

const EXIF_STAMP = /^(\d{4}):(\d{2}):(\d{2})[ T](\d{2}):(\d{2}):(\d{2})/;
const EXIF_OFFSET = /^([+-])(\d{2}):(\d{2})$/;

// EXIF times have no zone. With OffsetTimeOriginal the instant is exact;
// without it the stamp is read as the browser's local time (the offset is
// unknown, and the API takes a UTC instant either way).
export function captureTime(stamp: unknown, offset: unknown): string | null {
  if (typeof stamp !== 'string') {
    return null;
  }
  const match = EXIF_STAMP.exec(stamp.trim());
  if (match === null) {
    return null;
  }
  const [year, month, day, hour, minute, second] = match
    .slice(1)
    .map(Number) as [number, number, number, number, number, number];
  const zone =
    typeof offset === 'string' ? EXIF_OFFSET.exec(offset.trim()) : null;
  let instant: Date;
  if (zone === null) {
    instant = new Date(year, month - 1, day, hour, minute, second);
  } else {
    const minutes =
      (Number(zone[2]) * 60 + Number(zone[3])) * (zone[1] === '-' ? -1 : 1);
    instant = new Date(
      Date.UTC(year, month - 1, day, hour, minute, second) - minutes * 60_000,
    );
  }
  // new Date rolls 45 December over into January; a stamp that isn't a real
  // date is no date.
  const real = new Date(Date.UTC(year, month - 1, day, hour, minute, second));
  const valid =
    real.getUTCMonth() === month - 1 &&
    real.getUTCDate() === day &&
    hour < 24 &&
    minute < 60;
  return valid && !Number.isNaN(instant.getTime())
    ? instant.toISOString()
    : null;
}

// Read before the photo is re-encoded; null when the file carries nothing.
// Reading never blocks the upload.
export async function readCapture(
  bytes: ArrayBuffer,
): Promise<PhotoCapture | null> {
  // exifr answers undefined for a file with no such block; its types don't say
  // so.
  let position: Partial<{ latitude: number; longitude: number }>;
  let times: Record<string, unknown> | undefined;
  try {
    const where: unknown = await gps(bytes);
    position = typeof where === 'object' && where !== null ? where : {};
    const found: unknown = await parse(bytes, {
      pick: ['DateTimeOriginal', 'OffsetTimeOriginal'],
      reviveValues: false,
    });
    times =
      typeof found === 'object' && found !== null
        ? (found as Record<string, unknown>)
        : undefined;
  } catch (error) {
    reportPhoto('exif', error, bytes.byteLength);
    return null;
  }
  const latitude = position.latitude;
  const longitude = position.longitude;
  const hasPosition =
    typeof latitude === 'number' &&
    typeof longitude === 'number' &&
    Number.isFinite(latitude) &&
    Number.isFinite(longitude);
  const capturedAt = captureTime(
    times?.DateTimeOriginal,
    times?.OffsetTimeOriginal,
  );
  if (!hasPosition && capturedAt === null) {
    return null;
  }
  return {
    capturedAt,
    latitude: hasPosition ? latitude : null,
    longitude: hasPosition ? longitude : null,
  };
}

// The file name with a .jpg ending: what is uploaded is always a fresh JPEG.
export function jpegName(fileName: string): string {
  const stem = fileName.replace(/\.[^./\\]+$/, '').trim();
  return `${stem === '' ? 'photo' : stem}.jpg`;
}

// Always re-encodes, never falls back to the original bytes: a photo that can't
// be decoded is refused.
export async function preparePhoto(
  file: File,
  codec: PhotoCodec,
  options: PreparePhotoOptions = {},
): Promise<PreparedPhoto> {
  const original = await file.arrayBuffer();
  const capture = await readCapture(original);
  let photo: DecodedPhoto;
  try {
    photo = await codec.decode(file);
  } catch (error) {
    reportPhoto('decode', error, file.size);
    throw new PhotoError('unreadable');
  }
  const keep = options.metadata === 'keep';
  let keepFailed = false;
  try {
    const longest = Math.max(photo.width, photo.height);
    if (!(longest > 0)) {
      throw new PhotoError('unreadable');
    }
    let lastSize = '';
    const limits = options.limits ?? DEFAULT_MEDIA_LIMITS;
    for (const edge of photoLadder(limits.photoLongEdgePx)) {
      const scale = Math.min(1, edge / longest);
      const width = Math.max(1, Math.round(photo.width * scale));
      const height = Math.max(1, Math.round(photo.height * scale));
      // A small photo is the same size at every edge, so don't try it again.
      if (`${String(width)}x${String(height)}` === lastSize) {
        continue;
      }
      lastSize = `${String(width)}x${String(height)}`;
      // Only a JPEG original has an EXIF block to copy; anything else uploads
      // stripped, as before.
      let exif: Uint8Array | null = null;
      if (keep && !keepFailed) {
        try {
          exif = buildExifSegment(new Uint8Array(original), { width, height });
        } catch (error) {
          keepFailed = true;
          reportPhoto('exif', error, original.byteLength);
        }
      }
      for (const quality of PHOTO.qualities) {
        const encoded = await encodeOrRefuse(
          codec,
          photo,
          width,
          height,
          quality,
        );
        if (encoded.size + (exif?.length ?? 0) >= limits.maxPhotoBytes) {
          continue;
        }
        let blob = encoded;
        if (exif !== null) {
          try {
            blob = spliceExif(
              new Uint8Array(await encoded.arrayBuffer()),
              exif,
            );
          } catch (error) {
            keepFailed = true;
            reportPhoto('exif', error, encoded.size);
          }
        }
        return {
          blob,
          fileName: jpegName(file.name),
          width,
          height,
          capture,
          metadataKept: blob !== encoded,
          note: keepFailed ? EXIF_KEPT_FAILED : null,
        };
      }
    }
    reportPhoto('too-large', new PhotoError('tooLarge'), file.size);
    throw new PhotoError('tooLarge');
  } finally {
    codec.release?.(photo);
  }
}

async function encodeOrRefuse(
  codec: PhotoCodec,
  photo: DecodedPhoto,
  width: number,
  height: number,
  quality: number,
): Promise<Blob> {
  try {
    return await codec.encode(photo, width, height, quality);
  } catch (error) {
    reportPhoto('encode', error);
    throw new PhotoError('unreadable');
  }
}
