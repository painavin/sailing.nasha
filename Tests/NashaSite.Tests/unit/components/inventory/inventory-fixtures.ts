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

export const DRILL = spare('s-drill', {
  name: 'Cordless drill',
  kind: 'Tool',
  onHand: 1,
  minimum: 0,
  location: 'Lazarette',
  paid: 129.99,
  purchasedAt: '2026-11-03T17:00:00Z',
  attachments: [
    {
      id: 'a-manual',
      kind: 'Document',
      fileName: 'drill-manual.pdf',
      contentType: 'application/pdf',
      sizeBytes: 120000,
      isMoney: false,
      status: 'Ready',
    },
    {
      id: 'a-receipt',
      kind: 'Document',
      fileName: 'drill-receipt.pdf',
      contentType: 'application/pdf',
      sizeBytes: 40000,
      isMoney: true,
      status: 'Ready',
    },
    {
      id: 'a-link',
      kind: 'Link',
      fileName: '',
      contentType: '',
      sizeBytes: 0,
      isMoney: false,
      status: 'Ready',
      url: 'https://example.com/drill',
      title: 'Drill support page',
    },
  ],
});

export const VHF = spare('s-vhf', {
  name: 'Handheld VHF',
  kind: 'Equipment',
  onHand: 1,
  minimum: 0,
  location: 'Nav station',
  paid: 150,
  purchasedAt: '2026-10-03T17:00:00Z',
  notes: 'Serial 1234',
});

export function answer(items: Spare[], toolsSpent?: number): InventoryAnswer {
  const toBuy = items.filter((item) => item.low || item.toBuy);
  return {
    counts: {
      all: items.length,
      lowStock: items.filter((item) => item.low).length,
      toBuy: toBuy.length,
      recentlyUsed: items.filter((item) => item.lastUsedAt).length,
    },
    items,
    total: items.length,
    nextCursor: null,
    toBuy,
    locations: ['Lazarette', 'Port engine bay'],
    ...(toolsSpent === undefined ? {} : { toolsSpent }),
  };
}
