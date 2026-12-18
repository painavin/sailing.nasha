/*
 * Module Name
 *
 *      place-kinds.test.ts
 *
 * Abstract
 *
 *      Tests: place kinds; kind filter.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import {
  KIND_BY_CODE,
  KIND_CHOICES,
  NOT_TOWNS,
  kindColourExpression,
  kindFilterExpression,
  placeKindOf,
  type PlaceKindWord,
} from '@site/components/map/place-kinds';

const csharp = readFileSync(
  new URL(
    '../../../../../Libs/NashaLib/Mapping/GeoNames/Domain/PlaceKind.cs',
    import.meta.url,
  ),
  'utf8',
);

describe('place kinds', () => {
  it('has the same keys and kinds as the C# table', () => {
    const fromCsharp: Record<string, string> = {};
    for (const match of csharp.matchAll(
      /\["([A-Z]\.[A-Z0-9]+)"\]\s*=\s*PlaceKind\.(\w+)/g,
    )) {
      fromCsharp[match[1] ?? ''] = (match[2] ?? '').toLowerCase();
    }
    expect(Object.keys(fromCsharp).length).toBeGreaterThan(20);
    expect(KIND_BY_CODE).toEqual(fromCsharp);
  });

  it('has the same non-town codes as the C# table', () => {
    const line = /_notTowns = new\[\]\s*\{([^}]*)\}/.exec(csharp)?.[1] ?? '';
    const codes = [...line.matchAll(/"(\w+)"/g)].map((match) => match[1]);
    expect(NOT_TOWNS).toEqual(codes);
  });

  it('gives marinas, towns and other places their kinds', () => {
    expect(placeKindOf('S', 'MAR')).toBe('marina');
    expect(placeKindOf('P', 'PPL')).toBe('town');
    expect(placeKindOf('T', 'PT')).toBe('point');
    expect(placeKindOf('T', 'PTS')).toBe('point');
    expect(placeKindOf('T', 'CAPE')).toBe('point');
    expect(placeKindOf('H', 'PT')).toBe('other');
    expect(placeKindOf('P', 'PPLH')).toBe('other');
    expect(placeKindOf('S', 'HTL')).toBe('other');
  });

  it('colours with a match on class and code that ends in the town and other fallback', () => {
    const expression = kindColourExpression();
    expect(expression[0]).toBe('match');
    const fallback = expression.at(-1) as unknown[];
    expect(fallback[0]).toBe('case');
  });
});

describe('kind filter', () => {
  it('lists the table codes of the shown kinds only (regions stay on)', () => {
    const filter = kindFilterExpression(
      new Set<PlaceKindWord>(['marina', 'bay']),
    );
    expect(filter[0]).toBe('any');
    const listed = ((filter[1] as unknown[])[2] as unknown[])[1];
    expect(listed).toEqual([
      'S.MAR',
      'H.BAY',
      'H.BAYS',
      'H.BGHT',
      'H.COVE',
      'H.GULF',
      'H.INLT',
      'A.ADM1',
    ]);
    expect(filter).toHaveLength(2);
  });

  it('lists the point codes when points are shown', () => {
    const filter = kindFilterExpression(new Set<PlaceKindWord>(['point']));
    expect(JSON.stringify(filter)).toContain('T.CAPE');
  });

  it('adds the town and other tests only when those kinds are shown', () => {
    expect(
      JSON.stringify(kindFilterExpression(new Set<PlaceKindWord>(['town']))),
    ).toContain('"P"');
    expect(
      JSON.stringify(kindFilterExpression(new Set<PlaceKindWord>(['marina']))),
    ).not.toContain('"P"');
    expect(
      kindFilterExpression(new Set<PlaceKindWord>(['other'])),
    ).toHaveLength(3);
    expect(kindFilterExpression(new Set(KIND_CHOICES))).toHaveLength(4);
  });

  it('keeps only regions when no kind is shown', () => {
    const filter = kindFilterExpression(new Set());
    expect(filter).toHaveLength(2);
    expect(JSON.stringify(filter)).toContain('A.ADM1');
  });
});
