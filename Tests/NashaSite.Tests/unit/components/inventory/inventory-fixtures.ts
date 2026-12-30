/*
 * Module Name
 *
 *      inventory-fixtures.ts
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      Sample spares and answers shared by the inventory unit and e2e tests.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type {
  InventoryAnswer,
  Spare,
} from '@site/components/inventory/inventory-types';

export function spare(id: string, over: Partial<Spare> = {}): Spare {
  return {
    id,
    name: id,
    category: 'Engines',
    onHand: 4,
    minimum: 2,
    critical: false,
    toBuy: false,
    low: false,
    updatedAt: '2026-12-20T12:00:00Z',
    changes: [],
    ...over,
  };
}

export const IMPELLER = spare('s-imp', {
  name: 'Impeller',
  onHand: 1,
  minimum: 2,
  critical: true,
  low: true,
  location: 'Port engine bay',
  partNumber: 'PN-0000',
  fits: 'Engines',
  lastUsedAt: '2026-12-28T15:10:00Z',
  changes: [{ at: '2026-12-28T15:10:00Z', by: 'Navin', delta: -1 }],
});
export const FILTER = spare('s-fil', {
  name: 'Fuel filter',
  onHand: 4,
  minimum: 2,
  location: 'Lazarette',
});
export const FLAGGED = spare('s-flag', {
  name: 'Flare',
  onHand: 3,
  minimum: 0,
  toBuy: true,
});

export function answer(items: Spare[]): InventoryAnswer {
  const toBuy = items.filter((item) => item.low || item.toBuy);
  return {
    counts: {
      all: items.length,
      lowStock: items.filter((item) => item.low).length,
      toBuy: toBuy.length,
      recentlyUsed: items.filter((item) => item.lastUsedAt).length,
    },
    items,
    toBuy,
    locations: ['Lazarette', 'Port engine bay'],
  };
}
