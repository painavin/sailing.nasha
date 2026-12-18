/*
 * Module Name
 *
 *      meanings.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 7.4
 *      docs/architecture/site/site-design.md section 3
 *      docs/architecture/site/accessibility-and-performance.md section 3
 *
 * Abstract
 *
 *      Tests: meanings; subset fonts.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { readFileSync } from 'node:fs';
import { brotliDecompressSync } from 'node:zlib';
import { describe, expect, it } from 'vitest';
import {
  languageLabel,
  meanings,
  uncheckedMeanings,
  type Word,
} from '@site/content/meanings';

const siteRoot = new URL('../../../../Webs/NashaSite/', import.meta.url);
const allWords = meanings.flatMap((item) => item.words);

// Mirrors the font-family choice in src/components/Meanings.astro.
function faceFor(word: Word): string {
  if (word.script === 'arabic') return 'Nasha Noto Naskh Arabic';
  return word.script === 'devanagari'
    ? 'Nasha Noto Sans Devanagari'
    : 'Nasha Noto Sans';
}

const byNumber = (left: number, right: number): number => left - right;

function codepoints(text: string): number[] {
  // Code points, not graphemes: unicode-range and cmap work per code point.
  return Array.from(text, (char) => char.codePointAt(0) ?? 0);
}

describe('meanings', () => {
  it('keeps the agreed order, with Hindi and Sanskrit second', () => {
    expect(meanings.map((item) => item.id)).toEqual([
      'slavic',
      'hindi-sanskrit',
      'persian',
      'arabic',
    ]);
  });

  it('has the agreed words and glosses', () => {
    expect(
      meanings.map((item) => [
        item.words.map((word) => word.text),
        item.meaning,
      ]),
    ).toEqual([
      [
        ['наша', 'naša'],
        'In Slavic, Nasha is the feminine possessive pronoun meaning “our” or “ours”. It is often used affectionately as a diminutive for Natasha, linking it to the name’s Christian and historical roots.',
      ],
      [
        ['नशा'],
        'A deep, intoxicating passion that captivates the heart and mind, carrying the allure of an addiction and drawing one toward love, purpose, creativity, success, or even vice.',
      ],
      [
        ['نشئه'],
        'In Persian, Nasha can mean “judge” or, in some poetic/spiritual contexts, “intoxication” or “ecstasy”.',
      ],
      [
        ['نشأ'],
        'In Arabic, Nasha can mean “alive” or “full of life”, and in some contexts it is associated with “elevated status” or “highness”. It is also linked to the root n‑sh‑ʼ, meaning “arising” or “growing,” giving a sense of vitality and emergence.',
      ],
    ]);
  });

  it('never contains नाश ("destruction") anywhere in the data', () => {
    expect(JSON.stringify(meanings)).not.toContain('नाश');
    expect(JSON.stringify(meanings).normalize('NFD')).not.toContain(
      'नाश'.normalize('NFD'),
    );
  });

  it('labels two languages with "and" and keeps commas for one or three', () => {
    expect(allWords.map(languageLabel)).toEqual([
      'Russian, Ukrainian, Bulgarian',
      'Serbian, Croatian, Slovak',
      'Hindi and Sanskrit',
      'Persian',
      'Arabic',
    ]);
  });

  it('names each language with its code, in order', () => {
    expect(
      allWords.flatMap((word) =>
        word.languages.map((language) => language.lang),
      ),
    ).toEqual(['ru', 'uk', 'bg', 'sr', 'hr', 'sk', 'hi', 'sa', 'fa', 'ar']);
  });

  it('marks Persian and Arabic right-to-left and the rest left-to-right', () => {
    const rtl = allWords
      .filter((word) => word.dir === 'rtl')
      .map((word) => word.lang);
    expect(rtl).toEqual(['fa', 'ar']);
    for (const word of allWords) {
      expect(word.script === 'arabic').toBe(word.dir === 'rtl');
      expect(word.languages.map((language) => language.lang)).toContain(
        word.lang.split('-')[0],
      );
    }
  });

  it('stores words NFC-normalised, without Arabic presentation forms', () => {
    for (const word of allWords) {
      expect(word.text).toBe(word.text.normalize('NFC'));
      expect(word.text).not.toMatch(/[\uFB50-\uFDFF\uFE70-\uFEFF]/u);
      expect(word.transliteration).toMatch(/^[\p{Script=Latin}’]+$/u);
    }
  });

  it('lists the items still waiting on a native speaker before launch', () => {
    // Update when a native speaker confirms an item; site-design section 7.4
    // requires the Arabic one is checked.
    expect(uncheckedMeanings().map((item) => item.id)).toEqual(['arabic']);
  });
});

// The subset fonts must cover exactly the characters the words use.
const fontFiles: Record<string, string> = {
  'Nasha Noto Sans': 'nasha-noto-sans-cyrillic-latin.woff2',
  'Nasha Noto Sans Devanagari': 'nasha-noto-sans-devanagari.woff2',
  'Nasha Noto Naskh Arabic': 'nasha-noto-naskh-arabic.woff2',
};

function neededByFace(): Map<string, Set<number>> {
  const needed = new Map<string, Set<number>>();
  for (const word of allWords) {
    const set = needed.get(faceFor(word)) ?? new Set<number>();
    codepoints(word.text).forEach((cp) => set.add(cp));
    needed.set(faceFor(word), set);
  }
  return needed;
}

function unicodeRanges(): Map<string, number[]> {
  const css = readFileSync(new URL('src/styles/fonts.css', siteRoot), 'utf8');
  const ranges = new Map<string, number[]>();
  for (const block of css.matchAll(/@font-face\s*\{([^}]*)\}/gu)) {
    const body = block[1] ?? '';
    const family = /font-family:\s*'([^']+)'/u.exec(body)?.[1] ?? '';
    const range = /unicode-range:\s*([^;]+);/u.exec(body)?.[1] ?? '';
    expect(body).toContain('font-display: swap');
    expect(body).toContain(
      `url('/fonts/${fontFiles[family] ?? '?'}') format('woff2')`,
    );
    ranges.set(
      family,
      range
        .split(',')
        .map((part) => Number.parseInt(part.trim().replace(/^U\+/u, ''), 16)),
    );
  }
  return ranges;
}

// Reads the characters a WOFF2 file maps to glyphs (its cmap table), using
// Node's own Brotli.
function woff2Codepoints(file: string): Set<number> {
  const data = readFileSync(new URL(`public/fonts/${file}`, siteRoot));
  expect(data.toString('latin1', 0, 4)).toBe('wOF2');
  const numTables = data.readUInt16BE(12);
  const compressedSize = data.readUInt32BE(20);
  let pos = 48;
  const readBase128 = (): number => {
    let value = 0;
    for (let byteIdx = 0; byteIdx < 5; byteIdx++) {
      const byte = data.readUInt8(pos++);
      value = value * 128 + (byte & 0x7f);
      if ((byte & 0x80) === 0) return value;
    }
    throw new Error('bad UIntBase128');
  };
  let cmapOffset = -1;
  let streamOffset = 0;
  for (let tableIdx = 0; tableIdx < numTables; tableIdx++) {
    const flags = data.readUInt8(pos++);
    const tagIndex = flags & 0x3f;
    const version = flags >> 6;
    if (tagIndex === 63) pos += 4;
    const origLength = readBase128();
    // Known tags 10 and 11 are glyf and loca, whose "transformed" version is 0.
    const transformed =
      tagIndex === 10 || tagIndex === 11 ? version === 0 : version !== 0;
    const length = transformed ? readBase128() : origLength;
    if (tagIndex === 0) cmapOffset = streamOffset;
    streamOffset += length;
  }
  expect(cmapOffset).toBeGreaterThanOrEqual(0);
  const tables = brotliDecompressSync(data.subarray(pos, pos + compressedSize));
  const cmap = tables.subarray(cmapOffset);
  const found = new Set<number>();
  for (let recordIdx = 0; recordIdx < cmap.readUInt16BE(2); recordIdx++) {
    const sub = cmap.subarray(cmap.readUInt32BE(4 + recordIdx * 8 + 4));
    const format = sub.readUInt16BE(0);
    if (format === 4) {
      const segCount = sub.readUInt16BE(6) / 2;
      for (let segIdx = 0; segIdx < segCount; segIdx++) {
        const end = sub.readUInt16BE(14 + segIdx * 2);
        const start = sub.readUInt16BE(16 + segCount * 2 + segIdx * 2);
        const delta = sub.readInt16BE(16 + segCount * 4 + segIdx * 2);
        const rangeAt = 16 + segCount * 6 + segIdx * 2;
        const rangeOffset = sub.readUInt16BE(rangeAt);
        for (let cp = start; cp <= end && cp !== 0xffff; cp++) {
          const glyph =
            rangeOffset === 0
              ? (cp + delta) & 0xffff
              : sub.readUInt16BE(rangeAt + rangeOffset + (cp - start) * 2);
          if (glyph !== 0) found.add(cp);
        }
      }
    } else if (format === 12) {
      for (let groupIdx = 0; groupIdx < sub.readUInt32BE(12); groupIdx++) {
        const group = 16 + groupIdx * 12;
        for (
          let cp = sub.readUInt32BE(group);
          cp <= sub.readUInt32BE(group + 4);
          cp++
        ) {
          found.add(cp);
        }
      }
    }
  }
  return found;
}

describe('subset fonts', () => {
  it('declares a unicode-range of exactly the characters each face renders', () => {
    const ranges = unicodeRanges();
    const needed = neededByFace();
    expect([...ranges.keys()].sort()).toEqual([...needed.keys()].sort());
    for (const [family, cps] of needed) {
      expect(ranges.get(family)?.slice().sort(byNumber), family).toEqual(
        [...cps].sort(byNumber),
      );
    }
  });

  it('ships font files that contain every character their face renders', () => {
    for (const [family, cps] of neededByFace()) {
      const file = fontFiles[family] ?? '';
      const mapped = woff2Codepoints(file);
      for (const cp of cps) {
        expect(
          mapped.has(cp),
          `${file} lacks U+${cp.toString(16).toUpperCase()}`,
        ).toBe(true);
      }
    }
  });
});
