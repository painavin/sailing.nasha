/*
 * Module Name
 *
 *      meanings.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 7.4
 *      docs/architecture/site/site-design.md section 3
 *
 * Abstract
 *
 *      What "Nasha" means, in the order and scripts set by site-design section
 *      7.4. Order: Slavic, Hindi and Sanskrit, Persian, Arabic.
 *
 * Author
 *
 *      Navin Pai
 *
 */

/**
 * Unicode script of a word, which picks its self-hosted font
 * (src/styles/fonts.css).
 */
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
  /**
   * Put on the word's element only, so screen readers switch voice for the word
   * and not the English.
   */
  lang: string;
  dir: 'ltr' | 'rtl';
  script: Script;
  transliteration: string;
}

export interface Meaning {
  id: string;
  words: readonly Word[];
  /**
   * A full English sentence; it may contain its own quotes and is shown without
   * added quotes.
   */
  meaning: string;
  /**
   * Never shown publicly. True until a native speaker has confirmed the word
   * and gloss.
   */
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
    meaning:
      'In Slavic, Nasha is the feminine possessive pronoun meaning “our” or “ours”. It is often used affectionately as a diminutive for Natasha, linking it to the name’s Christian and historical roots.',
    needsNativeCheck: false,
  },
  {
    id: 'hindi-sanskrit',
    words: [
      {
        languages: [
          { name: 'Hindi', lang: 'hi' },
          { name: 'Sanskrit', lang: 'sa' },
        ],
        // नशा, never नाश ("destruction").
        text: 'नशा',
        lang: 'hi',
        dir: 'ltr',
        script: 'devanagari',
        transliteration: 'nashā',
      },
    ],
    meaning:
      'A deep, intoxicating passion that captivates the heart and mind, carrying the allure of an addiction and drawing one toward love, purpose, creativity, success, or even vice.',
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
    meaning:
      'In Persian, Nasha can mean “judge” or, in some poetic/spiritual contexts, “intoxication” or “ecstasy”.',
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
    meaning:
      'In Arabic, Nasha can mean “alive” or “full of life”, and in some contexts it is associated with “elevated status” or “highness”. It is also linked to the root n‑sh‑ʼ, meaning “arising” or “growing,” giving a sense of vitality and emergence.',
    // Confirm with a native speaker before launch.
    needsNativeCheck: true,
  },
];

/**
 * Language names for a word's label: "A and B" for two, otherwise a comma list.
 */
export function languageLabel(word: Word): string {
  return word.languages
    .map((language) => language.name)
    .join(word.languages.length === 2 ? ' and ' : ', ');
}

/** Items still waiting on a native speaker. */
export function uncheckedMeanings(
  items: readonly Meaning[] = meanings,
): readonly Meaning[] {
  return items.filter((item) => item.needsNativeCheck);
}
