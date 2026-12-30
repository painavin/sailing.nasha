/*
 * Module Name
 *
 *      inventory-rules.test.ts
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 7
 *      docs/architecture/inventory/inventory.md section 9
 *
 * Abstract
 *
 *      Tests: sorting, what is short, the form's checks and request bodies.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  changeText,
  createBodyFrom,
  emptySpareForm,
  shortBy,
  sortSpares,
  spareFormFrom,
  updateBodyFrom,
  validateSpare,
  wholeCount,
} from '@site/components/inventory/inventory-rules';
import { FILTER, FLAGGED, IMPELLER, spare } from './inventory-fixtures';

describe('sortSpares', () => {
  const by = { key: 'name' as const, descending: false };

  it('sorts by the column, and reverses it', () => {
    const rows = [FILTER, IMPELLER];
    expect(sortSpares(rows, by, 'All').map((row) => row.name)).toEqual([
      'Fuel filter',
      'Impeller',
    ]);
    expect(
      sortSpares(rows, { ...by, descending: true }, 'All').map((r) => r.name),
    ).toEqual(['Impeller', 'Fuel filter']);
  });

  it('sorts numbers as numbers', () => {
    const rows = [spare('a', { onHand: 10 }), spare('b', { onHand: 9 })];
    const sorted = sortSpares(
      rows,
      { key: 'onHand', descending: false },
      'All',
    );
    expect(sorted.map((row) => row.id)).toEqual(['b', 'a']);
  });

  it('puts critical spares first in Low stock only', () => {
    const plain = spare('a', { name: 'Anode', low: true });
    const rows = [plain, IMPELLER];
    expect(sortSpares(rows, by, 'LowStock')[0]).toBe(IMPELLER);
    expect(sortSpares(rows, by, 'All')[0]).toBe(plain);
  });
});

describe('shortBy', () => {
  it('is the gap to the minimum, and 1 for an item flagged by hand', () => {
    expect(shortBy(IMPELLER)).toBe(1);
    expect(shortBy(spare('x', { onHand: 0, minimum: 5 }))).toBe(5);
    expect(shortBy(FLAGGED)).toBe(1);
  });
});

describe('wholeCount', () => {
  it('accepts 0 and the limit, and refuses the rest', () => {
    expect(wholeCount('0')).toBe(0);
    expect(wholeCount(' 100000 ')).toBe(100000);
    expect(wholeCount('100001')).toBeNull();
    expect(wholeCount('-1')).toBeNull();
    expect(wholeCount('1.5')).toBeNull();
    expect(wholeCount('')).toBeNull();
  });
});

describe('validateSpare', () => {
  it('asks for a name and a category', () => {
    const errors = validateSpare(emptySpareForm(''), true);
    expect(Object.keys(errors).sort()).toEqual(['category', 'name']);
  });

  it('checks the lengths exactly at the limit', () => {
    const form = { ...emptySpareForm('Engines'), name: 'a'.repeat(100) };
    expect(validateSpare(form, true)).toEqual({});
    const long = { ...form, name: 'a'.repeat(101) };
    expect(validateSpare(long, true).name).toBeDefined();
  });

  it('checks On hand only when adding', () => {
    const form = {
      ...emptySpareForm('Engines'),
      name: 'x',
      onHand: 'many',
    };
    expect(validateSpare(form, true).onHand).toBeDefined();
    expect(validateSpare(form, false).onHand).toBeUndefined();
  });
});

describe('request bodies', () => {
  it('leaves out empty optional fields and never sends On hand on edit', () => {
    const form = spareFormFrom(IMPELLER);
    const edit = updateBodyFrom({ ...form, notes: ' ' });
    expect(edit).not.toHaveProperty('onHand');
    expect(edit).not.toHaveProperty('notes');
    expect(edit).toMatchObject({ name: 'Impeller', critical: true });
  });

  it('sets toBuy only for Add by hand', () => {
    const form = { ...emptySpareForm('Engines'), name: 'Rope', onHand: '3' };
    expect(createBodyFrom(form, false)).toEqual({
      name: 'Rope',
      category: 'Engines',
      minimum: 0,
      critical: false,
      onHand: 3,
    });
    expect(createBodyFrom(form, true).toBuy).toBe(true);
  });
});

describe('changeText', () => {
  it('shows the sign and who, with a former person named plainly', () => {
    expect(changeText({ at: 'x', by: 'Navin', delta: -1 })).toBe('-1 by Navin');
    expect(changeText({ at: 'x', by: null, delta: 2 })).toBe(
      '+2 by someone who has left',
    );
  });
});
