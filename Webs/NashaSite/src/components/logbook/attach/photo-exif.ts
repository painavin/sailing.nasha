/*
 * Module Name
 *
 *      photo-exif.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 5
 *
 * Abstract
 *
 *      Copies the camera's EXIF (GPS included) into the re-encoded JPEG of a
 *      logbook note photo.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Rebuilds the TIFF block from the original so every offset is right, sets
// Orientation to 1 and the pixel sizes to the new ones, and drops the thumbnail
// and MakerNote. It only copies bytes; nothing is sent anywhere by this file.

export class ExifError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'ExifError';
  }
}

// What an APP1 segment can hold after its two length bytes.
const SEGMENT_MAX = 65_533;
const HEADER = [0x45, 0x78, 0x69, 0x66, 0, 0]; // "Exif\0\0"
const TYPE_BYTES = [0, 1, 1, 2, 4, 8, 1, 1, 2, 4, 8, 4, 8];
const SHORT = 3;
const LONG = 4;

const TAG = {
  imageWidth: 0x0100,
  imageLength: 0x0101,
  orientation: 0x0112,
  subIfds: 0x014a,
  exifIfd: 0x8769,
  gpsIfd: 0x8825,
  makerNote: 0x927c,
  pixelX: 0xa002,
  pixelY: 0xa003,
  interopIfd: 0xa005,
} as const;

interface Entry {
  tag: number;
  type: number;
  count: number;
  data: Uint8Array;
}

interface Tiff {
  little: boolean;
  ifd0: Entry[];
  exif: Entry[];
  gps: Entry[];
  interop: Entry[];
}

export interface ExifSize {
  width: number;
  height: number;
}

interface Segment {
  marker: number;
  start: number;
  end: number;
}

function segmentsOf(jpeg: Uint8Array): Segment[] {
  if (jpeg[0] !== 0xff || jpeg[1] !== 0xd8) {
    throw new ExifError('Not a JPEG.');
  }
  const found: Segment[] = [];
  let at = 2;
  while (at + 4 <= jpeg.length && jpeg[at] === 0xff) {
    const marker = jpeg[at + 1] ?? 0;
    if (marker === 0xda || marker === 0xd9) {
      break;
    }
    const length = ((jpeg[at + 2] ?? 0) << 8) | (jpeg[at + 3] ?? 0);
    if (length < 2 || at + 2 + length > jpeg.length) {
      throw new ExifError('A JPEG segment is cut short.');
    }
    found.push({ marker, start: at, end: at + 2 + length });
    at += 2 + length;
  }
  return found;
}

const isExifSegment = (jpeg: Uint8Array, segment: Segment): boolean =>
  segment.marker === 0xe1 &&
  HEADER.every((byte, byteIdx) => jpeg[segment.start + 4 + byteIdx] === byte);

function readIfd(
  view: DataView,
  bytes: Uint8Array,
  little: boolean,
  offset: number,
): Entry[] {
  if (offset < 8 || offset + 2 > bytes.length) {
    throw new ExifError('An EXIF directory is out of range.');
  }
  const count = view.getUint16(offset, little);
  if (offset + 2 + count * 12 > bytes.length) {
    throw new ExifError('An EXIF directory is cut short.');
  }
  const entries: Entry[] = [];
  for (let entryIdx = 0; entryIdx < count; entryIdx += 1) {
    const at = offset + 2 + entryIdx * 12;
    const type = view.getUint16(at + 2, little);
    const valueCount = view.getUint32(at + 4, little);
    const unit = TYPE_BYTES[type] ?? 0;
    if (unit === 0) {
      continue;
    }
    const size = unit * valueCount;
    const valueAt = size <= 4 ? at + 8 : view.getUint32(at + 8, little);
    if (size > 0xffff || valueAt + size > bytes.length) {
      throw new ExifError('An EXIF value is out of range.');
    }
    entries.push({
      tag: view.getUint16(at, little),
      type,
      count: valueCount,
      data: bytes.slice(valueAt, valueAt + size),
    });
  }
  return entries;
}

function takePointer(
  entries: Entry[],
  tag: number,
  little: boolean,
): number | null {
  const idx = entries.findIndex((entry) => entry.tag === tag);
  if (idx < 0) {
    return null;
  }
  const [entry] = entries.splice(idx, 1);
  if (entry?.type !== LONG || entry.count !== 1) {
    return null;
  }
  return new DataView(entry.data.buffer, entry.data.byteOffset, 4).getUint32(
    0,
    little,
  );
}

function parseTiff(bytes: Uint8Array): Tiff {
  if (bytes.length < 8) {
    throw new ExifError('The EXIF block is too short.');
  }
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.length);
  const order = String.fromCharCode(bytes[0] ?? 0, bytes[1] ?? 0);
  if (order !== 'II' && order !== 'MM') {
    throw new ExifError('The EXIF byte order is unknown.');
  }
  const little = order === 'II';
  if (view.getUint16(2, little) !== 42) {
    throw new ExifError('The EXIF block has no TIFF mark.');
  }
  // IFD1 (the thumbnail) is never read; the pointers are removed here and
  // rebuilt on write.
  const ifd0 = readIfd(view, bytes, little, view.getUint32(4, little));
  const exifAt = takePointer(ifd0, TAG.exifIfd, little);
  const gpsAt = takePointer(ifd0, TAG.gpsIfd, little);
  const exif = exifAt === null ? [] : readIfd(view, bytes, little, exifAt);
  const interopAt = takePointer(exif, TAG.interopIfd, little);
  return {
    little,
    // Other sub-directories would point at offsets that no longer exist.
    ifd0: ifd0.filter((entry) => entry.tag !== TAG.subIfds),
    exif,
    gps: gpsAt === null ? [] : readIfd(view, bytes, little, gpsAt),
    interop: interopAt === null ? [] : readIfd(view, bytes, little, interopAt),
  };
}

function numberBytes(value: number, type: number, little: boolean): Uint8Array {
  const out = new Uint8Array(type === SHORT ? 2 : 4);
  const view = new DataView(out.buffer);
  if (type === SHORT) {
    view.setUint16(0, value, little);
  } else {
    view.setUint32(0, value, little);
  }
  return out;
}

function setNumber(
  entries: Entry[],
  tag: number,
  value: number,
  little: boolean,
): void {
  const entry = entries.find((candidate) => candidate.tag === tag);
  if (
    entry !== undefined &&
    (entry.type === SHORT || entry.type === LONG) &&
    entry.count === 1
  ) {
    entry.data = numberBytes(value, entry.type, little);
  }
}

// One IFD with its out-of-line values after it; `at` is where it will sit in
// the TIFF block.
function writeIfd(entries: Entry[], at: number, little: boolean): Uint8Array {
  const sorted = [...entries].sort((first, second) => first.tag - second.tag);
  const tableSize = 2 + sorted.length * 12 + 4;
  const padded = (entry: Entry) => entry.data.length + (entry.data.length % 2);
  const dataSize = sorted.reduce(
    (sum, entry) => sum + (entry.data.length > 4 ? padded(entry) : 0),
    0,
  );
  const out = new Uint8Array(tableSize + dataSize);
  const view = new DataView(out.buffer);
  view.setUint16(0, sorted.length, little);
  let dataAt = tableSize;
  sorted.forEach((entry, entryIdx) => {
    const slot = 2 + entryIdx * 12;
    view.setUint16(slot, entry.tag, little);
    view.setUint16(slot + 2, entry.type, little);
    view.setUint32(slot + 4, entry.count, little);
    if (entry.data.length <= 4) {
      out.set(entry.data, slot + 8);
    } else {
      view.setUint32(slot + 8, at + dataAt, little);
      out.set(entry.data, dataAt);
      dataAt += padded(entry);
    }
  });
  return out;
}

const pointerEntry = (tag: number, little: boolean): Entry => ({
  tag,
  type: LONG,
  count: 1,
  data: numberBytes(0, LONG, little),
});

function writeTiff(tiff: Tiff): Uint8Array {
  const { little } = tiff;
  const hasInterop = tiff.interop.length > 0;
  const hasExif = tiff.exif.length > 0 || hasInterop;
  const hasGps = tiff.gps.length > 0;
  // Directory sizes don't depend on the pointer values, only on the pointer
  // entries being there.
  const ifd0 = [...tiff.ifd0];
  const exif = [...tiff.exif];
  if (hasExif) {
    ifd0.push(pointerEntry(TAG.exifIfd, little));
  }
  if (hasGps) {
    ifd0.push(pointerEntry(TAG.gpsIfd, little));
  }
  if (hasInterop) {
    exif.push(pointerEntry(TAG.interopIfd, little));
  }
  const exifAt = 8 + writeIfd(ifd0, 0, little).length;
  const interopAt = exifAt + (hasExif ? writeIfd(exif, 0, little).length : 0);
  const gpsAt =
    interopAt + (hasInterop ? writeIfd(tiff.interop, 0, little).length : 0);
  setNumber(ifd0, TAG.exifIfd, exifAt, little);
  setNumber(ifd0, TAG.gpsIfd, gpsAt, little);
  setNumber(exif, TAG.interopIfd, interopAt, little);

  const parts = [writeIfd(ifd0, 8, little)];
  if (hasExif) {
    parts.push(writeIfd(exif, exifAt, little));
  }
  if (hasInterop) {
    parts.push(writeIfd(tiff.interop, interopAt, little));
  }
  if (hasGps) {
    parts.push(writeIfd(tiff.gps, gpsAt, little));
  }
  const out = new Uint8Array(parts.reduce((sum, part) => sum + part.length, 8));
  out.set(little ? [0x49, 0x49, 0x2a, 0] : [0x4d, 0x4d, 0, 0x2a]);
  new DataView(out.buffer).setUint32(4, 8, little);
  let at = 8;
  for (const part of parts) {
    out.set(part, at);
    at += part.length;
  }
  return out;
}

// The APP1 segment to splice in (marker, length, "Exif", TIFF), or null when
// the original has no EXIF. Throws ExifError when the block is malformed or
// can't be made to fit; the caller then uploads without it.
export function buildExifSegment(
  original: Uint8Array,
  size: ExifSize,
): Uint8Array | null {
  const source = segmentsOf(original).find((segment) =>
    isExifSegment(original, segment),
  );
  if (source === undefined) {
    return null;
  }
  const tiff = parseTiff(
    original.subarray(source.start + 4 + HEADER.length, source.end),
  );
  const { little } = tiff;
  // The pixels are already upright and resized.
  setNumber(tiff.ifd0, TAG.orientation, 1, little);
  setNumber(tiff.ifd0, TAG.imageWidth, size.width, little);
  setNumber(tiff.ifd0, TAG.imageLength, size.height, little);
  setNumber(tiff.exif, TAG.pixelX, size.width, little);
  setNumber(tiff.exif, TAG.pixelY, size.height, little);
  // MakerNote holds absolute offsets that break when it moves, and nothing here
  // needs it.
  tiff.exif = tiff.exif.filter((entry) => entry.tag !== TAG.makerNote);

  // A camera's APP1 is already under the limit and only shrinks here; GPS is
  // never what gets dropped to make it fit.
  const block = writeTiff(tiff);
  if (block.length > SEGMENT_MAX - HEADER.length) {
    throw new ExifError('The EXIF block is too large to keep.');
  }
  const length = 2 + HEADER.length + block.length;
  const segment = new Uint8Array(2 + length);
  segment.set([0xff, 0xe1, length >> 8, length & 0xff, ...HEADER]);
  segment.set(block, 4 + HEADER.length);
  return segment;
}

// Puts the segment after SOI and any JFIF APP0, and removes an EXIF segment the
// encoder may have written.
export function spliceExif(jpeg: Uint8Array, segment: Uint8Array): Blob {
  const segments = segmentsOf(jpeg);
  const jfif = segments[0]?.marker === 0xe0 ? segments[0] : undefined;
  const insertAt = jfif?.end ?? 2;
  const pieces: Uint8Array[] = [jpeg.subarray(0, insertAt), segment];
  let at = insertAt;
  for (const existing of segments.filter((candidate) =>
    isExifSegment(jpeg, candidate),
  )) {
    if (existing.start >= insertAt) {
      pieces.push(jpeg.subarray(at, existing.start));
      at = existing.end;
    }
  }
  pieces.push(jpeg.subarray(at));
  return new Blob(pieces as BlobPart[], { type: 'image/jpeg' });
}
