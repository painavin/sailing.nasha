/*
 * Module Name
 *
 *      photo.test.ts
 *
 * Abstract
 *
 *      Tests: captureTime; preparePhoto.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import sharp from 'sharp';
import { describe, expect, it } from 'vitest';
import {
  PHOTO,
  PhotoError,
  captureTime,
  jpegName,
  preparePhoto,
  readCapture,
  type DecodedPhoto,
  type PhotoCodec,
} from '@site/components/logbook/attach/photo';
import { DEFAULT_MEDIA_LIMITS } from '@site/components/logbook/attach/limits';
import { UNREADABLE_PHOTO } from '@site/components/logbook/attach/photo-messages';

interface SharpPhoto extends DecodedPhoto {
  pixels: Buffer;
}

// A stand-in for the browser's decode and canvas, built on sharp: rotation
// applied on decode, no metadata written on encode.
const sharpCodec: PhotoCodec & {
  encodes: { width: number; height: number; quality: number }[];
} = {
  encodes: [],
  decode: async (file) => {
    const { data, info } = await sharp(Buffer.from(await file.arrayBuffer()))
      .rotate()
      .raw()
      .toBuffer({ resolveWithObject: true });
    const photo: SharpPhoto = {
      width: info.width,
      height: info.height,
      pixels: await sharp(data, {
        raw: {
          width: info.width,
          height: info.height,
          channels: info.channels,
        },
      })
        .png()
        .toBuffer(),
    };
    return photo;
  },
  encode: async (photo, width, height, quality) => {
    sharpCodec.encodes.push({ width, height, quality });
    const out = await sharp((photo as SharpPhoto).pixels)
      .resize(width, height)
      .jpeg({ quality: Math.round(quality * 100) })
      .toBuffer();
    return new Blob([new Uint8Array(out)], { type: 'image/jpeg' });
  },
};

const EXIF = {
  IFD2: {
    DateTimeOriginal: '2026:12:03 18:02:11',
    OffsetTimeOriginal: '-05:00',
  },
  IFD3: {
    GPSLatitudeRef: 'N',
    GPSLatitude: '24/1 33/1 0/1',
    GPSLongitudeRef: 'W',
    GPSLongitude: '81/1 48/1 0/1',
  },
};

async function jpegWithExif(
  width: number,
  height: number,
  noise = false,
): Promise<File> {
  const raw = Buffer.alloc(width * height * 3);
  if (noise) {
    for (let byteIdx = 0; byteIdx < raw.length; byteIdx += 1) {
      raw[byteIdx] = Math.floor(Math.random() * 256);
    }
  } else {
    raw.fill(120);
  }
  const bytes = await sharp(raw, { raw: { width, height, channels: 3 } })
    .jpeg({ quality: 92 })
    .withMetadata({ orientation: 6 })
    .withExif(EXIF)
    .toBuffer();
  return new File([new Uint8Array(bytes)], 'IMG_0001.HEIC.jpeg', {
    type: 'image/jpeg',
  });
}

// Walks the JPEG's segments for an APP1 "Exif" block (what a camera writes its
// GPS into).
function hasExifSegment(bytes: Uint8Array): boolean {
  let at = 2;
  while (at + 4 < bytes.length && bytes[at] === 0xff) {
    const marker = bytes[at + 1] ?? 0;
    if (marker === 0xda) {
      return false;
    }
    const length = ((bytes[at + 2] ?? 0) << 8) | (bytes[at + 3] ?? 0);
    if (
      marker === 0xe1 &&
      String.fromCharCode(...bytes.slice(at + 4, at + 8)) === 'Exif'
    ) {
      return true;
    }
    at += 2 + length;
  }
  return false;
}

describe('captureTime', () => {
  it('uses the offset when the photo has one', () => {
    expect(captureTime('2026:12:03 18:02:11', '-05:00')).toBe(
      '2026-12-03T23:02:11.000Z',
    );
    expect(captureTime('2026:12:03 18:02:11', '+02:30')).toBe(
      '2026-12-03T15:32:11.000Z',
    );
  });

  it('reads a stamp with no offset as the browser’s local time', () => {
    expect(captureTime('2026:12:03 18:02:11', undefined)).toBe(
      new Date(2026, 11, 3, 18, 2, 11).toISOString(),
    );
  });

  it('gives nothing for a stamp it can’t read', () => {
    expect(captureTime(undefined, '-05:00')).toBeNull();
    expect(captureTime('yesterday', null)).toBeNull();
    expect(captureTime('2026:13:45 99:00:00', null)).toBeNull();
  });
});

describe('preparePhoto', () => {
  it('reads the position and time first, then (by default) hands back a JPEG with none of it', async () => {
    const file = await jpegWithExif(300, 200);
    const original = new Uint8Array(await file.arrayBuffer());
    expect(hasExifSegment(original)).toBe(true);

    const prepared = await preparePhoto(file, sharpCodec);
    expect(prepared.capture).toMatchObject({
      capturedAt: '2026-12-03T23:02:11.000Z',
    });
    expect(prepared.capture?.latitude).toBeCloseTo(24.55, 3);
    expect(prepared.capture?.longitude).toBeCloseTo(-81.8, 3);

    const bytes = new Uint8Array(await prepared.blob.arrayBuffer());
    expect(bytes[0]).toBe(0xff);
    expect(bytes[1]).toBe(0xd8);
    expect(hasExifSegment(bytes)).toBe(false);
    expect(await readCapture(bytes.buffer)).toBeNull();
    expect(prepared.blob).not.toBe(file);
    expect(prepared.fileName).toBe('IMG_0001.HEIC.jpg');
  });

  it('applies the rotation the camera recorded', async () => {
    const prepared = await preparePhoto(
      await jpegWithExif(300, 200),
      sharpCodec,
    );
    // Orientation 6 turns a landscape file upright.
    expect([prepared.width, prepared.height]).toEqual([200, 300]);
    const meta = await sharp(
      Buffer.from(await prepared.blob.arrayBuffer()),
    ).metadata();
    expect([meta.width, meta.height]).toEqual([200, 300]);
  });

  it('shrinks a large photo under the size limit, never past the long-edge steps', async () => {
    sharpCodec.encodes.length = 0;
    const prepared = await preparePhoto(
      await jpegWithExif(3000, 2000, true),
      sharpCodec,
    );
    expect(prepared.blob.size).toBeLessThan(DEFAULT_MEDIA_LIMITS.maxPhotoBytes);
    expect(Math.max(prepared.width, prepared.height)).toBeLessThanOrEqual(
      PHOTO.lowerEdges[0],
    );
    expect(Math.max(prepared.width, prepared.height)).toBeGreaterThanOrEqual(
      PHOTO.lowerEdges[PHOTO.lowerEdges.length - 1] ?? 0,
    );
    const first = sharpCodec.encodes[0];
    expect(first?.quality).toBe(PHOTO.qualities[0]);
    expect(Math.max(first?.width ?? 0, first?.height ?? 0)).toBe(
      PHOTO.lowerEdges[0],
    );
  }, 60_000);

  it('lowers the quality before it reduces the size', async () => {
    const calls: { width: number; quality: number }[] = [];
    let sizes = [1_200_000, 1_100_000, 900_000];
    const codec: PhotoCodec = {
      decode: () => Promise.resolve({ width: 4000, height: 3000 }),
      encode: (_photo, width, _height, quality) => {
        calls.push({ width, quality });
        return Promise.resolve(new Blob([new Uint8Array(sizes.shift() ?? 1)]));
      },
    };
    const prepared = await preparePhoto(
      new File([new Uint8Array([1])], 'a.jpg'),
      codec,
    );
    expect(prepared.blob.size).toBe(900_000);
    expect(calls).toEqual([
      { width: 2048, quality: 0.85 },
      { width: 2048, quality: 0.75 },
      { width: 2048, quality: 0.65 },
    ]);
    // Past the quality floor, the next long edge is tried.
    sizes = [
      ...Array.from({ length: PHOTO.qualities.length }, () => 2_000_000),
      500_000,
    ];
    calls.length = 0;
    await preparePhoto(new File([new Uint8Array([1])], 'a.jpg'), codec);
    expect(calls.at(-1)).toEqual({ width: 1792, quality: 0.85 });
  });

  it('starts at the served long edge and steps down only through lower rungs', async () => {
    const calls: number[] = [];
    const codec: PhotoCodec = {
      decode: () => Promise.resolve({ width: 6000, height: 4000 }),
      encode: (_photo, width) => {
        calls.push(width);
        return Promise.resolve(new Blob([new Uint8Array(2_000_000)]));
      },
    };
    await expect(
      preparePhoto(new File([new Uint8Array([1])], 'a.jpg'), codec, {
        limits: { maxPhotoBytes: 1_000_000, photoLongEdgePx: 3000 },
      }),
    ).rejects.toMatchObject({ reason: 'tooLarge' });
    const rungs = [...new Set(calls)];
    expect(rungs).toEqual([3000, 2048, 1792, 1536, 1280, 1024]);
  });

  it('keeps a photo under the served byte limit instead of the default', async () => {
    const codec: PhotoCodec = {
      decode: () => Promise.resolve({ width: 4000, height: 3000 }),
      encode: () => Promise.resolve(new Blob([new Uint8Array(1_200_000)])),
    };
    const prepared = await preparePhoto(
      new File([new Uint8Array([1])], 'a.jpg'),
      codec,
      {
        limits: { maxPhotoBytes: 1_500_000, photoLongEdgePx: 2048 },
      },
    );
    expect(prepared.blob.size).toBe(1_200_000);
  });

  it('refuses a photo that stays too large at the smallest size', async () => {
    const codec: PhotoCodec = {
      decode: () => Promise.resolve({ width: 4000, height: 3000 }),
      encode: () =>
        Promise.resolve(
          new Blob([new Uint8Array(DEFAULT_MEDIA_LIMITS.maxPhotoBytes)]),
        ),
    };
    await expect(
      preparePhoto(new File([new Uint8Array([1])], 'a.jpg'), codec),
    ).rejects.toMatchObject({
      reason: 'tooLarge',
    });
  });

  it('says so, and uploads nothing, when the browser can’t decode the file', async () => {
    let encoded = false;
    const codec: PhotoCodec = {
      decode: () =>
        Promise.reject(new Error('The source image cannot be decoded.')),
      encode: () => {
        encoded = true;
        return Promise.resolve(new Blob());
      },
    };
    const result = preparePhoto(
      new File([new Uint8Array([1, 2, 3])], 'IMG_2231.heic'),
      codec,
    );
    await expect(result).rejects.toBeInstanceOf(PhotoError);
    await expect(result).rejects.toThrow(UNREADABLE_PHOTO);
    expect(encoded).toBe(false);
  });

  it('reads nothing from a photo with no metadata', async () => {
    const bytes = await sharp({
      create: { width: 8, height: 8, channels: 3, background: '#fff' },
    })
      .jpeg()
      .toBuffer();
    expect(await readCapture(new Uint8Array(bytes).buffer)).toBeNull();
  });
});

describe('jpegName', () => {
  it('ends in .jpg whatever the file was called', () => {
    expect(jpegName('IMG_2231.HEIC')).toBe('IMG_2231.jpg');
    expect(jpegName('no-extension')).toBe('no-extension.jpg');
    expect(jpegName('.png')).toBe('photo.jpg');
  });
});
