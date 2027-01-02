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
import { fromDateInput, toDateInput } from '../logbook/data/time';
import type {
  CreateSpareBody,
  InventoryView,
  KindFilter,
  LinkBody,
  Spare,
  SpareChange,
  SpareKind,
  UpdateSpareBody,
} from './inventory-types';

export const INVENTORY_LIMITS = {
  name: 100,
  location: 80,
  partNumber: 60,
  fits: 100,
  notes: 2000,
  count: 100000,
  maxPaid: 1_000_000,
};

export const KIND_LABELS: Record<KindFilter, string> = {
  All: 'All',
  Spare: 'Spares',
  Tool: 'Tools',
  Equipment: 'Equipment',
};

// A Tool or Equipment is owned, not consumed: no minimum, may have a price.
export const isOwned = (spare: Pick<Spare, 'kind'>): boolean =>
  spare.kind === 'Tool' || spare.kind === 'Equipment';

// "12.5" or "1,200" as dollars, two decimals at most; null when it is not.
export function parsePaid(text: string): number | null {
  const trimmed = text.trim().replace(/,/g, '');
  if (!/^\d+(\.\d{1,2})?$/.test(trimmed)) {
    return null;
  }
  const value = Number(trimmed);
  return value <= INVENTORY_LIMITS.maxPaid ? value : null;
}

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

// The server's order is name, ascending; any other order or the critical-first
// Low stock view needs every row loaded to be true.
export function needsEveryRow(sort: Sort, view: InventoryView): boolean {
  return view === 'LowStock' || sort.key !== 'name' || sort.descending;
}

// Rows loaded later join the end; one already loaded is not drawn twice.
export function mergeSpares(
  current: readonly Spare[],
  more: readonly Spare[],
): Spare[] {
  const known = new Set(current.map((spare) => spare.id));
  return [...current, ...more.filter((spare) => !known.has(spare.id))];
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
  kind: SpareKind;
  paid: string;
  purchasedAt: string;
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
    kind: 'Spare',
    paid: '',
    purchasedAt: '',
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

export function spareFormFrom(spare: Spare, timeZone: string): SpareForm {
  return {
    kind: spare.kind ?? 'Spare',
    paid:
      spare.paid === undefined || spare.paid === null ? '' : String(spare.paid),
    purchasedAt: toDateInput(spare.purchasedAt ?? null, timeZone),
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

export function validateSpare(
  form: SpareForm,
  adding: boolean,
  canSeeMoney = false,
): SpareErrors {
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
  const owned = form.kind !== 'Spare';
  check('minimum', !owned && wholeCount(form.minimum) === null ? range : null);
  if (owned && canSeeMoney) {
    check(
      'paid',
      form.paid.trim() !== '' && parsePaid(form.paid) === null
        ? `Enter an amount from 0 to ${String(limits.maxPaid)}, with at most two decimals.`
        : null,
    );
    check(
      'purchasedAt',
      form.purchasedAt.trim() !== '' &&
        fromDateInput(form.purchasedAt, 'UTC') === null
        ? 'Choose a date.'
        : null,
    );
  }
  return errors;
}

function optional(value: string): string | undefined {
  const trimmed = value.trim();
  return trimmed === '' ? undefined : trimmed;
}

export interface BodyOptions {
  timeZone: string;
  // Only Money readers send a price; everyone else leaves it as stored.
  canSeeMoney: boolean;
  // The item's links, the whole list (see attach.ts linksBody).
  links?: LinkBody[];
}

export function updateBodyFrom(
  form: SpareForm,
  options: BodyOptions,
): UpdateSpareBody {
  const owned = form.kind !== 'Spare';
  // A blank price or date on a Tool or Equipment goes as null, so an edit can clear it.
  const money = owned && options.canSeeMoney;
  const paid = parsePaid(form.paid);
  const purchasedAt = fromDateInput(form.purchasedAt, options.timeZone);
  const location = optional(form.location);
  const partNumber = optional(form.partNumber);
  const fits = optional(form.fits);
  const notes = optional(form.notes);
  return {
    name: form.name.trim(),
    category: form.category,
    kind: form.kind,
    minimum: owned ? 0 : (wholeCount(form.minimum) ?? 0),
    critical: owned ? false : form.critical,
    ...(money ? { paid, purchasedAt } : {}),
    ...(options.links === undefined ? {} : { links: options.links }),
    ...(location === undefined ? {} : { location }),
    ...(partNumber === undefined ? {} : { partNumber }),
    ...(fits === undefined ? {} : { fits }),
    ...(notes === undefined ? {} : { notes }),
  };
}

export function createBodyFrom(
  form: SpareForm,
  toBuy: boolean,
  options: BodyOptions,
): CreateSpareBody {
  return {
    ...updateBodyFrom(form, options),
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
  { name: 'paid', pattern: /\bpaid\b/i },
  { name: 'purchasedAt', pattern: /\bpurchased ?at\b|\bpurchase date\b/i },
];
