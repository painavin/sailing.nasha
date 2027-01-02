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
  parsePaid,
  shortBy,
  sortSpares,
  spareFormFrom,
  updateBodyFrom,
  validateSpare,
  wholeCount,
  KIND_LABELS,
  isOwned,
} from '@site/components/inventory/inventory-rules';
import { DRILL, FILTER, FLAGGED, IMPELLER, spare } from './inventory-fixtures';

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

describe('parsePaid', () => {
  it('takes 0 to the limit with at most two decimals', () => {
    expect(parsePaid('0')).toBe(0);
    expect(parsePaid('1,000,000')).toBe(1_000_000);
    expect(parsePaid(' 12.5 ')).toBe(12.5);
    expect(parsePaid('1000000.01')).toBeNull();
    expect(parsePaid('1.234')).toBeNull();
    expect(parsePaid('-1')).toBeNull();
    expect(parsePaid('abc')).toBeNull();
  });
});

describe('a Tool', () => {
  const money = { timeZone: 'UTC', canSeeMoney: true };
  const toolForm = (over = {}) => ({
    ...emptySpareForm('Engines'),
    kind: 'Tool' as const,
    name: 'Saw',
    ...over,
  });

  it('needs no minimum, and a price only when one is typed', () => {
    const form = toolForm({ minimum: 'many' });
    expect(validateSpare(form, true, true)).toEqual({});
    expect(
      validateSpare({ ...form, paid: '' }, true, true).paid,
    ).toBeUndefined();
    expect(
      validateSpare({ ...form, paid: '1.234' }, true, true).paid,
    ).toBeDefined();
    expect(
      validateSpare({ ...form, paid: '1000001' }, true, true).paid,
    ).toBeDefined();
  });

  it('does not check the price of someone who cannot see it', () => {
    expect(validateSpare(toolForm({ paid: 'x' }), true, false)).toEqual({});
  });

  it('sends Minimum 0 and Critical false, and the price and date', () => {
    const body = updateBodyFrom(
      toolForm({
        minimum: '5',
        critical: true,
        paid: '129.99',
        purchasedAt: '2026-11-03',
      }),
      money,
    );
    expect(body).toMatchObject({
      kind: 'Tool',
      minimum: 0,
      critical: false,
      paid: 129.99,
    });
    expect(body.purchasedAt).toMatch(/^2026-11-03T/);
  });

  it('sends a cleared price as null, and nothing for a non-Money reader', () => {
    expect(updateBodyFrom(toolForm(), money)).toMatchObject({
      paid: null,
      purchasedAt: null,
    });
    const crewLike = updateBodyFrom(toolForm({ paid: '5' }), {
      timeZone: 'UTC',
      canSeeMoney: false,
    });
    expect(crewLike).not.toHaveProperty('paid');
    expect(crewLike).not.toHaveProperty('purchasedAt');
  });

  it('sends no price for a Spare even if one was typed', () => {
    const body = updateBodyFrom(
      { ...emptySpareForm('Engines'), name: 'Rope', paid: '9' },
      money,
    );
    expect(body.kind).toBe('Spare');
    expect(body).not.toHaveProperty('paid');
  });

  it('fills the form from the item, the date in boat time', () => {
    const form = spareFormFrom(DRILL, 'America/New_York');
    expect(form).toMatchObject({
      kind: 'Tool',
      paid: '129.99',
      purchasedAt: '2026-11-03',
    });
  });
});

describe('Equipment', () => {
  const money = { timeZone: 'UTC', canSeeMoney: true };
  const form = {
    ...emptySpareForm('Engines'),
    kind: 'Equipment' as const,
    name: 'Binoculars',
  };

  it('is owned like a Tool: no minimum, a price only when typed', () => {
    expect(validateSpare({ ...form, minimum: 'many' }, true, true)).toEqual({});
    expect(
      validateSpare({ ...form, paid: '1.234' }, true, true).paid,
    ).toBeDefined();
  });

  it('sends Minimum 0, Critical false and the price', () => {
    expect(
      updateBodyFrom(
        { ...form, minimum: '4', critical: true, paid: '90' },
        money,
      ),
    ).toMatchObject({
      kind: 'Equipment',
      minimum: 0,
      critical: false,
      paid: 90,
    });
  });

  it('is labelled Equipment on the kind switch', () => {
    expect(KIND_LABELS.Equipment).toBe('Equipment');
    expect(isOwned({ kind: 'Equipment' })).toBe(true);
    expect(isOwned({ kind: 'Spare' })).toBe(false);
  });
});

describe('request bodies', () => {
  const plain = { timeZone: 'UTC', canSeeMoney: false };

  it('leaves out empty optional fields and never sends On hand on edit', () => {
    const form = spareFormFrom(IMPELLER, 'UTC');
    const edit = updateBodyFrom({ ...form, notes: ' ' }, plain);
    expect(edit).not.toHaveProperty('onHand');
    expect(edit).not.toHaveProperty('notes');
    expect(edit).toMatchObject({ name: 'Impeller', critical: true });
  });

  it('sets toBuy only for Add by hand', () => {
    const form = { ...emptySpareForm('Engines'), name: 'Rope', onHand: '3' };
    expect(createBodyFrom(form, false, plain)).toEqual({
      name: 'Rope',
      category: 'Engines',
      kind: 'Spare',
      minimum: 0,
      critical: false,
      onHand: 3,
    });
    expect(createBodyFrom(form, true, plain).toBuy).toBe(true);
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
