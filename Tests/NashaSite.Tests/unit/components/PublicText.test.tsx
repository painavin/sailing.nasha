/*
 * Module Name
 *
 *      PublicText.test.tsx
 *
 * Reference
 *
 *      docs/architecture/site/public-site-values.md section 1
 *
 * Abstract
 *
 *      Tests: PublicText.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { FALLBACK } from '@site/lib/public-site/store';
import type { PublicSiteSnapshot } from '@site/lib/public-site/store';

const current: { snapshot: PublicSiteSnapshot } = {
  snapshot: { known: false, values: FALLBACK },
};
vi.mock('@site/lib/public-site/use-public-site', () => ({
  usePublicSite: () => current.snapshot,
}));

const { default: PublicText } = await import('@site/components/PublicText');

function answered(over: Partial<typeof FALLBACK>): PublicSiteSnapshot {
  return { known: true, values: { ...FALLBACK, ...over } };
}

// The six uses on the pages, row numbers of the cruising region change.
const HERO = {
  field: 'cruisingRegion',
  prefix: '; this season she’s cruising ',
  suffix: '.',
  empty: '.',
} as const;
const CARD = { field: 'cruisingRegion', empty: 'Being planned.' } as const;
const HEADING = {
  field: 'region',
  prefix: 'Somewhere in ',
  empty: 'Where we are',
} as const;
const BOAT_LEAD = {
  field: 'cruisingRegion',
  prefix: ', and she’s spending this season in ',
  suffix: '.',
  empty: '.',
} as const;
const EXPLORE = { field: 'cruisingRegion', empty: 'Where we are' } as const;

describe('PublicText', () => {
  beforeEach(() => {
    current.snapshot = { known: false, values: FALLBACK };
  });

  it('shows the empty form until an answer is known, never a value', () => {
    expect(renderToStaticMarkup(<PublicText {...HERO} />)).toBe('.');
    expect(renderToStaticMarkup(<PublicText {...CARD} />)).toBe(
      'Being planned.',
    );
    expect(renderToStaticMarkup(<PublicText {...HEADING} />)).toBe(
      'Where we are',
    );
    expect(renderToStaticMarkup(<PublicText {...BOAT_LEAD} />)).toBe('.');
    expect(renderToStaticMarkup(<PublicText {...EXPLORE} />)).toBe(
      'Where we are',
    );
  });

  it('shows the Owner text verbatim once known', () => {
    current.snapshot = answered({
      cruisingRegion: 'Florida and Bahamas',
      region: 'Region A',
    });
    expect(renderToStaticMarkup(<PublicText {...HERO} />)).toBe(
      '; this season she’s cruising Florida and Bahamas.',
    );
    expect(renderToStaticMarkup(<PublicText {...CARD} />)).toBe(
      'Florida and Bahamas',
    );
    expect(renderToStaticMarkup(<PublicText {...BOAT_LEAD} />)).toBe(
      ', and she’s spending this season in Florida and Bahamas.',
    );
    expect(renderToStaticMarkup(<PublicText {...EXPLORE} />)).toBe(
      'Florida and Bahamas',
    );
  });

  it('uses the computed region for the heading, never the setting', () => {
    current.snapshot = answered({
      cruisingRegion: 'Florida and Bahamas',
      region: 'Region A',
    });
    expect(renderToStaticMarkup(<PublicText {...HEADING} />)).toBe(
      'Somewhere in Region A',
    );
  });

  it('drops the clause, or shows the empty form, when the text is empty', () => {
    current.snapshot = answered({ cruisingRegion: '', region: '' });
    expect(renderToStaticMarkup(<PublicText {...HERO} />)).toBe('.');
    expect(renderToStaticMarkup(<PublicText {...CARD} />)).toBe(
      'Being planned.',
    );
    expect(renderToStaticMarkup(<PublicText {...HEADING} />)).toBe(
      'Where we are',
    );
    expect(renderToStaticMarkup(<PublicText {...BOAT_LEAD} />)).toBe('.');
    expect(renderToStaticMarkup(<PublicText {...EXPLORE} />)).toBe(
      'Where we are',
    );
  });
});
