/*
 * Module Name
 *
 *      inventory-rules.ts
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 7
 *      docs/architecture/inventory/inventory.md section 9
 *
 * Abstract
 *
 *      Pure helpers of the Inventory page: sorting, what is short, the form
 *      and its checks, and the words of a change.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type {
  CreateSpareBody,
  InventoryView,
  Spare,
  SpareChange,
  UpdateSpareBody,
} from './inventory-types';

export const INVENTORY_LIMITS = {
  name: 100,
  location: 80,
  partNumber: 60,
  fits: 100,
  notes: 2000,
  count: 100000,
};

export type SortKey =
  'name' | 'location' | 'onHand' | 'minimum' | 'fits' | 'updatedAt';
export interface Sort {
  key: SortKey;
  descending: boolean;
}

export const VIEW_LABELS: Record<InventoryView, string> = {
  All: 'All items',
  LowStock: 'Low stock',
  ToBuy: 'To buy',
  RecentlyUsed: 'Recently used',
};

function compare(left: Spare, right: Spare, key: SortKey): number {
  if (key === 'onHand' || key === 'minimum') {
    return left[key] - right[key];
  }
  if (key === 'updatedAt') {
    return Date.parse(left.updatedAt) - Date.parse(right.updatedAt);
  }
  return (left[key] ?? '').localeCompare(right[key] ?? '', undefined, {
    sensitivity: 'base',
  });
}

// Critical spares lead the Low stock view, whatever the column order.
export function sortSpares(
  items: readonly Spare[],
  sort: Sort,
  view: InventoryView,
): Spare[] {
  const direction = sort.descending ? -1 : 1;
  return [...items].sort((left, right) => {
    if (view === 'LowStock' && left.critical !== right.critical) {
      return left.critical ? -1 : 1;
    }
    return (
      direction * compare(left, right, sort.key) ||
      left.name.localeCompare(right.name)
    );
  });
}

// How many to buy to reach the minimum; 1 for an item flagged by hand.
export function shortBy(spare: Spare): number {
  return Math.max(spare.minimum - spare.onHand, 1);
}

export function replaceSpare(list: readonly Spare[], next: Spare): Spare[] {
  return list.map((spare) => (spare.id === next.id ? next : spare));
}

export function changeText(change: SpareChange): string {
  const amount =
    change.delta > 0 ? `+${String(change.delta)}` : String(change.delta);
  return `${amount} by ${change.by ?? 'someone who has left'}`;
}

export interface SpareForm {
  name: string;
  category: string;
  location: string;
  onHand: string;
  minimum: string;
  partNumber: string;
  fits: string;
  notes: string;
  critical: boolean;
}

export function emptySpareForm(category: string): SpareForm {
  return {
    name: '',
    category,
    location: '',
    onHand: '0',
    minimum: '0',
    partNumber: '',
    fits: '',
    notes: '',
    critical: false,
  };
}

export function spareFormFrom(spare: Spare): SpareForm {
  return {
    name: spare.name,
    category: spare.category,
    location: spare.location ?? '',
    onHand: String(spare.onHand),
    minimum: String(spare.minimum),
    partNumber: spare.partNumber ?? '',
    fits: spare.fits ?? '',
    notes: spare.notes ?? '',
    critical: spare.critical,
  };
}

export type SpareErrors = Partial<Record<keyof SpareForm, string>>;

export function wholeCount(text: string): number | null {
  const trimmed = text.trim();
  if (!/^\d+$/.test(trimmed)) {
    return null;
  }
  const value = Number(trimmed);
  return value <= INVENTORY_LIMITS.count ? value : null;
}

export function validateSpare(form: SpareForm, adding: boolean): SpareErrors {
  const errors: SpareErrors = {};
  const limits = INVENTORY_LIMITS;
  const check = (key: keyof SpareForm, message: string | null) => {
    if (message !== null && errors[key] === undefined) {
      errors[key] = message;
    }
  };
  const tooLong = (value: string, max: number) =>
    value.trim().length > max ? `Use at most ${String(max)} characters.` : null;
  check('name', form.name.trim() === '' ? 'Enter a name.' : null);
  check('name', tooLong(form.name, limits.name));
  check('category', form.category.trim() === '' ? 'Choose a category.' : null);
  check('location', tooLong(form.location, limits.location));
  check('partNumber', tooLong(form.partNumber, limits.partNumber));
  check('fits', tooLong(form.fits, limits.fits));
  check('notes', tooLong(form.notes, limits.notes));
  const range = `Enter a whole number from 0 to ${String(limits.count)}.`;
  check('onHand', adding && wholeCount(form.onHand) === null ? range : null);
  check('minimum', wholeCount(form.minimum) === null ? range : null);
  return errors;
}

function optional(value: string): string | undefined {
  const trimmed = value.trim();
  return trimmed === '' ? undefined : trimmed;
}

export function updateBodyFrom(form: SpareForm): UpdateSpareBody {
  const location = optional(form.location);
  const partNumber = optional(form.partNumber);
  const fits = optional(form.fits);
  const notes = optional(form.notes);
  return {
    name: form.name.trim(),
    category: form.category,
    minimum: wholeCount(form.minimum) ?? 0,
    critical: form.critical,
    ...(location === undefined ? {} : { location }),
    ...(partNumber === undefined ? {} : { partNumber }),
    ...(fits === undefined ? {} : { fits }),
    ...(notes === undefined ? {} : { notes }),
  };
}

export function createBodyFrom(
  form: SpareForm,
  toBuy: boolean,
): CreateSpareBody {
  return {
    ...updateBodyFrom(form),
    onHand: wholeCount(form.onHand) ?? 0,
    ...(toBuy ? { toBuy } : {}),
  };
}

// The request properties a 400's field errors may name.
export const SPARE_FIELDS: readonly {
  name: keyof SpareForm;
  pattern: RegExp;
}[] = [
  { name: 'name', pattern: /\bname\b/i },
  { name: 'category', pattern: /\bcategory\b/i },
  { name: 'location', pattern: /\blocation\b/i },
  { name: 'onHand', pattern: /\bon ?hand\b/i },
  { name: 'minimum', pattern: /\bminimum\b/i },
  { name: 'partNumber', pattern: /\bpart ?number\b/i },
  { name: 'fits', pattern: /\bfits\b/i },
  { name: 'notes', pattern: /\bnotes\b/i },
];
