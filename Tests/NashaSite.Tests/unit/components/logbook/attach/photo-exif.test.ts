/*
 * Module Name
 *
 *      photo-exif.test.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 5
 *
 * Abstract
 *
 *      Tests: buildExifSegment; spliceExif.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { gps, parse } from 'exifr';
import sharp from 'sharp';
import { describe, expect, it } from 'vitest';
import {
  ExifError,
  buildExifSegment,
  spliceExif,
} from '@site/components/logbook/attach/photo-exif';
import {
  NOTE_PHOTO_METADATA,
  preparePhoto,
  type DecodedPhoto,
  type PhotoCodec,
} from '@site/components/logbook/attach/photo';
import { DEFAULT_MEDIA_LIMITS } from '@site/components/logbook/attach/limits';
import { EXIF_KEPT_FAILED } from '@site/components/logbook/attach/photo-messages';

const MAKER_NOTE = [0xde, 0xad, 0xbe, 0xef, 0xca, 0xfe, 0xba, 0xbe];
const THUMBNAIL = [0xff, 0xd8, 0x54, 0x48, 0x55, 0x4d, 0x42, 0xff, 0xd9];

// A camera-style TIFF block built by hand: IFD0 (Make, Orientation 6), Exif
// (date, size, MakerNote), GPS, and IFD1 with a thumbnail. Fixed layout, so the
// offsets in the comments below are literal.
function cameraTiff(little: boolean, makerNoteBytes = 40): Uint8Array {
  const out: number[] = [];
  const u16 = (value: number) =>
    little ? [value & 255, value >> 8] : [value >> 8, value & 255];
  const u32 = (value: number) =>
    little
      ? [value & 255, (value >> 8) & 255, (value >> 16) & 255, value >>> 24]
      : [value >>> 24, (value >> 16) & 255, (value >> 8) & 255, value & 255];
  const entry = (tag: number, type: number, count: number, value: number[]) => [
    ...u16(tag),
    ...u16(type),
    ...u32(count),
    ...[...value, 0, 0, 0, 0].slice(0, 4),
  ];
  const ascii = (text: string) => [
    ...Array.from({ length: text.length }, (_, at) => text.charCodeAt(at)),
    0,
  ];
  const rational = (parts: number[]) =>
    parts.flatMap((part) => [...u32(part), ...u32(1)]);
  const maker = [
    ...MAKER_NOTE,
    ...new Array<number>(makerNoteBytes - MAKER_NOTE.length).fill(7),
  ];

  // Data starts at 212: Make, date, latitude, longitude, MakerNote, thumbnail.
  const make = ascii('Apple');
  const date = ascii('2026:12:03 18:02:11');
  const lat = rational([24, 33, 0]);
  const lon = rational([81, 48, 0]);
  const dataAt = 212;
  const dateAt = dataAt + make.length;
  const latAt = dateAt + date.length;
  const lonAt = latAt + lat.length;
  const makerAt = lonAt + lon.length;
  const thumbAt = makerAt + maker.length;

  out.push(...(little ? [0x49, 0x49] : [0x4d, 0x4d]), ...u16(42), ...u32(8));
  // IFD0 at 8: 4 entries.
  out.push(...u16(4));
  out.push(...entry(0x010f, 2, make.length, u32(dataAt)));
  out.push(...entry(0x0112, 3, 1, u16(6)));
  out.push(...entry(0x8769, 4, 1, u32(62)));
  out.push(...entry(0x8825, 4, 1, u32(116)));
  out.push(...u32(170));
  // Exif at 62.
  out.push(...u16(4));
  out.push(...entry(0x9003, 2, date.length, u32(dateAt)));
  out.push(...entry(0x927c, 7, maker.length, u32(makerAt)));
  out.push(...entry(0xa002, 4, 1, u32(4032)));
  out.push(...entry(0xa003, 4, 1, u32(3024)));
  out.push(...u32(0));
  // GPS at 116.
  out.push(...u16(4));
  out.push(...entry(1, 2, 2, ascii('N')));
  out.push(...entry(2, 5, 3, u32(latAt)));
  out.push(...entry(3, 2, 2, ascii('W')));
  out.push(...entry(4, 5, 3, u32(lonAt)));
  out.push(...u32(0));
  // IFD1 at 170: the thumbnail.
  out.push(...u16(3));
  out.push(...entry(0x0103, 3, 1, u16(6)));
  out.push(...entry(0x0201, 4, 1, u32(thumbAt)));
  out.push(...entry(0x0202, 4, 1, u32(THUMBNAIL.length)));
  out.push(...u32(0));
  if (out.length !== dataAt) {
    throw new Error(`fixture layout is off: ${String(out.length)}`);
  }
  out.push(...make, ...date, ...lat, ...lon, ...maker, ...THUMBNAIL);
  return new Uint8Array(out);
}

function app1(tiff: Uint8Array): Uint8Array {
  const length = 2 + 6 + tiff.length;
  return new Uint8Array([
    0xff,
    0xe1,
    length >> 8,
    length & 255,
    0x45,
    0x78,
    0x69,
    0x66,
    0,
    0,
    ...tiff,
  ]);
}

async function plainJpeg(width: number, height: number): Promise<Uint8Array> {
  return new Uint8Array(
    await sharp({ create: { width, height, channels: 3, background: '#468' } })
      .jpeg()
      .toBuffer(),
  );
}

async function jpegWithTiff(
  tiff: Uint8Array,
  width = 64,
  height = 48,
): Promise<Uint8Array> {
  const base = await plainJpeg(width, height);
  return new Uint8Array(await spliceExif(base, app1(tiff)).arrayBuffer());
}

const contains = (haystack: Uint8Array, needle: number[]): boolean =>
  Buffer.from(haystack).includes(Buffer.from(needle));

async function readBack(bytes: Uint8Array) {
  return (await parse(bytes, {
    tiff: true,
    exif: true,
    gps: true,
    ifd1: true,
    translateValues: false,
    reviveValues: false,
    mergeOutput: false,
  })) as Record<string, Record<string, unknown> | undefined>;
}

describe('buildExifSegment', () => {
  it.each([true, false])(
    'keeps GPS, date and camera, resets orientation and size, drops thumbnail and MakerNote (little endian: %s)',
    async (little) => {
      const original = await jpegWithTiff(cameraTiff(little));
      const segment = buildExifSegment(original, { width: 400, height: 300 });
      expect(segment).not.toBeNull();
      const output = new Uint8Array(
        await spliceExif(
          await plainJpeg(400, 300),
          segment ?? new Uint8Array(),
        ).arrayBuffer(),
      );

      const found = await readBack(output);
      expect(found.ifd0?.Make).toBe('Apple');
      expect(found.ifd0?.Orientation).toBe(1);
      expect(found.exif?.DateTimeOriginal).toBe('2026:12:03 18:02:11');
      expect(found.exif?.ExifImageWidth).toBe(400);
      expect(found.exif?.ExifImageHeight).toBe(300);
      expect(found.ifd1).toBeUndefined();
      const where = await gps(output);
      expect(where.latitude).toBeCloseTo(24.55, 3);
      expect(where.longitude).toBeCloseTo(-81.8, 3);
      expect(contains(output, THUMBNAIL.slice(2, 7))).toBe(false);
      expect(contains(output, MAKER_NOTE)).toBe(false);
      // Still a picture the decoder takes.
      expect((await sharp(Buffer.from(output)).metadata()).width).toBe(400);
    },
  );

  it('keeps a 60 KB MakerNote out of the segment, which stays within an APP1', async () => {
    const original = await jpegWithTiff(cameraTiff(true, 60_000));
    const segment = buildExifSegment(original, { width: 400, height: 300 });
    expect(segment?.length ?? 0).toBeLessThan(2_000);
    expect(segment?.length ?? 0).toBeLessThanOrEqual(65_535 + 2);
  });

  it('gives null for a JPEG with no EXIF', async () => {
    expect(
      buildExifSegment(await plainJpeg(32, 32), { width: 32, height: 32 }),
    ).toBeNull();
  });

  it('refuses a block it can’t read rather than guessing', async () => {
    const broken = cameraTiff(true);
    broken[0] = 0x58;
    const original = await jpegWithTiff(broken);
    expect(() => buildExifSegment(original, { width: 1, height: 1 })).toThrow(
      ExifError,
    );
  });
});

describe('spliceExif', () => {
  it('goes after the JFIF header and replaces an EXIF the encoder already wrote', async () => {
    const segment = app1(cameraTiff(true));
    const once = new Uint8Array(
      await spliceExif(await plainJpeg(16, 16), segment).arrayBuffer(),
    );
    const twice = new Uint8Array(await spliceExif(once, segment).arrayBuffer());
    expect(twice.length).toBe(once.length);
    expect(Array.from(twice.slice(0, 2))).toEqual([0xff, 0xd8]);
  });
});

// A stand-in for the browser's canvas: decode and encode with sharp, writing no
// metadata.
const codecFor = (
  width: number,
  height: number,
  noise = false,
): PhotoCodec => ({
  decode: () => Promise.resolve<DecodedPhoto>({ width, height }),
  encode: async (_photo, outWidth, outHeight, quality) => {
    const raw = Buffer.alloc(outWidth * outHeight * 3, 120);
    if (noise) {
      for (let byteIdx = 0; byteIdx < raw.length; byteIdx += 1) {
        raw[byteIdx] = Math.floor(Math.random() * 256);
      }
    }
    const jpeg = await sharp(raw, {
      raw: { width: outWidth, height: outHeight, channels: 3 },
    })
      .jpeg({ quality: Math.round(quality * 100) })
      .toBuffer();
    return new Blob([new Uint8Array(jpeg)], { type: 'image/jpeg' });
  },
});

async function fileWithExif(little = true): Promise<File> {
  const bytes = await jpegWithTiff(cameraTiff(little), 80, 60);
  return new File([new Uint8Array(bytes)], 'IMG_9.jpg', { type: 'image/jpeg' });
}

describe('preparePhoto metadata', () => {
  it('keeps the EXIF, GPS included, when asked to, and stays under the size limit', async () => {
    const prepared = await preparePhoto(
      await fileWithExif(),
      codecFor(4032, 3024, true),
      {
        metadata: 'keep',
      },
    );
    const bytes = new Uint8Array(await prepared.blob.arrayBuffer());
    expect(prepared.metadataKept).toBe(true);
    expect(prepared.note).toBeNull();
    expect(prepared.blob.size).toBeLessThan(DEFAULT_MEDIA_LIMITS.maxPhotoBytes);
    expect((await gps(bytes)).latitude).toBeCloseTo(24.55, 3);
    const found = await readBack(bytes);
    expect(found.ifd0?.Orientation).toBe(1);
    expect(found.exif?.ExifImageWidth).toBe(prepared.width);
    expect(found.exif?.DateTimeOriginal).toBe('2026:12:03 18:02:11');
    // The separate capture data is read the same as before.
    expect(prepared.capture?.latitude).toBeCloseTo(24.55, 3);
  }, 60_000);

  it('strips everything by default, whatever the original carried', async () => {
    const prepared = await preparePhoto(
      await fileWithExif(),
      codecFor(400, 300),
    );
    const bytes = new Uint8Array(await prepared.blob.arrayBuffer());
    expect(prepared.metadataKept).toBe(false);
    expect(prepared.note).toBeNull();
    expect(contains(bytes, [0x45, 0x78, 0x69, 0x66, 0, 0])).toBe(false);
    expect(await gps(bytes)).toBeUndefined();
  });

  it('strips when told to, even if the switch is set to keep', async () => {
    const prepared = await preparePhoto(
      await fileWithExif(),
      codecFor(400, 300),
      {
        metadata: 'strip',
      },
    );
    expect(prepared.metadataKept).toBe(false);
    expect(
      await gps(new Uint8Array(await prepared.blob.arrayBuffer())),
    ).toBeUndefined();
  });

  it('uploads a photo with no EXIF as it did before, with no note', async () => {
    const file = new File([new Uint8Array(await plainJpeg(40, 30))], 'a.jpg');
    const prepared = await preparePhoto(file, codecFor(400, 300), {
      metadata: 'keep',
    });
    expect(prepared.metadataKept).toBe(false);
    expect(prepared.note).toBeNull();
  });

  it('falls back to the stripped photo with a calm note when the EXIF can’t be written', async () => {
    const broken = cameraTiff(true);
    broken[0] = 0x58;
    const file = new File(
      [new Uint8Array(await jpegWithTiff(broken))],
      'a.jpg',
    );
    const prepared = await preparePhoto(file, codecFor(400, 300), {
      metadata: 'keep',
    });
    const bytes = new Uint8Array(await prepared.blob.arrayBuffer());
    expect(prepared.metadataKept).toBe(false);
    expect(prepared.note).toBe(EXIF_KEPT_FAILED);
    expect(contains(bytes, [0x45, 0x78, 0x69, 0x66, 0, 0])).toBe(false);
    expect(prepared.blob.size).toBeGreaterThan(0);
  });
});

// photos-and-attachments section 5 guard: photos-and-attachments section 5
// still strips every Public or Crew photo, so only the logbook note path may
// ask to keep.
describe('the keep-EXIF switch is for note photos only', () => {
  const root = join(
    __dirname,
    '..',
    '..',
    '..',
    '..',
    '..',
    '..',
    'Webs',
    'NashaSite',
    'src',
  );
  const sources = (dir: string): string[] =>
    readdirSync(dir).flatMap((name) => {
      const path = join(dir, name);
      return statSync(path).isDirectory()
        ? sources(path)
        : /\.(tsx?|astro)$/.test(name)
          ? [path]
          : [];
    });

  it('is named for notes and set to keep', () => {
    expect(NOTE_PHOTO_METADATA).toBe('keep');
  });

  it('is used by the note attach panel and nothing else', () => {
    const users = sources(root)
      .filter((path) => !/\.test\.tsx?$/.test(path))
      .filter((path) =>
        /NOTE_PHOTO_METADATA|metadata:\s*'keep'/.test(
          readFileSync(path, 'utf8'),
        ),
      )
      .map((path) => path.slice(root.length + 1))
      .sort();
    expect(users).toEqual([
      'components/logbook/attach/AttachPanel.tsx',
      'components/logbook/attach/photo.ts',
    ]);
  });
});
