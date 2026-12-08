// What "Nasha" means, in the order and scripts set by L4. Hindi/Urdu stays last (decision #8).

/** Unicode script of a word, which picks its self-hosted font (L12, src/styles/fonts.css). */
export type Script = 'cyrillic' | 'latin' | 'arabic' | 'devanagari';

export interface Language {
  /** English name, shown to every visitor. */
  name: string;
  /** BCP 47 code. */
  lang: string;
}

export interface Word {
  /** Languages that write the word this way, in display order. */
  languages: readonly Language[];
  /** The word in its native script, NFC-normalised. */
  text: string;
  /** Put on the word's element only, so screen readers switch voice for the word and not the English. */
  lang: string;
  dir: 'ltr' | 'rtl';
  script: Script;
  transliteration: string;
}

export interface Meaning {
  id: string;
  words: readonly Word[];
  /** English gloss, without quotation marks. */
  meaning: string;
  /** Never shown publicly. True until a native speaker has confirmed the word and gloss. */
  needsNativeCheck: boolean;
}

export const meanings: readonly Meaning[] = [
  {
    id: 'slavic',
    words: [
      {
        languages: [
          { name: 'Russian', lang: 'ru' },
          { name: 'Ukrainian', lang: 'uk' },
          { name: 'Bulgarian', lang: 'bg' },
        ],
        text: 'наша',
        // An element takes one lang; the word is the same in uk and bg.
        lang: 'ru',
        dir: 'ltr',
        script: 'cyrillic',
        transliteration: 'nasha',
      },
      {
        languages: [
          { name: 'Serbian', lang: 'sr' },
          { name: 'Croatian', lang: 'hr' },
          { name: 'Slovak', lang: 'sk' },
        ],
        text: 'naša',
        // Serbian is also written in Cyrillic, so name the Latin script.
        lang: 'sr-Latn',
        dir: 'ltr',
        script: 'latin',
        transliteration: 'nasha',
      },
    ],
    meaning: 'ours',
    needsNativeCheck: false,
  },
  {
    id: 'persian',
    words: [
      {
        languages: [{ name: 'Persian', lang: 'fa' }],
        text: 'نشئه',
        lang: 'fa',
        dir: 'rtl',
        script: 'arabic',
        transliteration: 'nash’e',
      },
    ],
    meaning: 'euphoria, elation',
    needsNativeCheck: false,
  },
  {
    id: 'arabic',
    words: [
      {
        languages: [{ name: 'Arabic', lang: 'ar' }],
        text: 'نشأ',
        lang: 'ar',
        dir: 'rtl',
        script: 'arabic',
        transliteration: 'nasha’a',
      },
    ],
    meaning: 'to arise, to come into being',
    // L4: confirm with a native speaker before launch.
    needsNativeCheck: true,
  },
  {
    id: 'hindi-urdu',
    words: [
      {
        languages: [{ name: 'Hindi', lang: 'hi' }],
        // L4: नशा, never नाश ("destruction").
        text: 'नशा',
        lang: 'hi',
        dir: 'ltr',
        script: 'devanagari',
        transliteration: 'nashā',
      },
      {
        languages: [{ name: 'Urdu', lang: 'ur' }],
        text: 'نشہ',
        lang: 'ur',
        dir: 'rtl',
        script: 'arabic',
        transliteration: 'nashā',
      },
    ],
    meaning: 'rapture',
    needsNativeCheck: false,
  },
];

/** Items still waiting on a native speaker. */
export function uncheckedMeanings(items: readonly Meaning[] = meanings): readonly Meaning[] {
  return items.filter((item) => item.needsNativeCheck);
}
