/*
 * Module Name
 *
 *      accordion-picker-nav.ts
 *
 * Abstract
 *
 *      The keyboard moves inside an accordion picker's list; pure so they can
 *      be tested without a browser.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export type ListKey = 'ArrowDown' | 'ArrowUp' | 'Home' | 'End';

export const LIST_KEYS: readonly string[] = [
  'ArrowDown',
  'ArrowUp',
  'Home',
  'End',
];

// The index to focus next; the ends stop (no wrap), as in a plain list.
export function nextIndex(
  current: number,
  count: number,
  key: ListKey,
): number {
  if (count <= 0) {
    return -1;
  }
  switch (key) {
    case 'Home':
      return 0;
    case 'End':
      return count - 1;
    case 'ArrowDown':
      return Math.min(count - 1, current + 1);
    case 'ArrowUp':
      return Math.max(0, current - 1);
  }
}

// What a screen reader hears around the closed row's title: "Passage, Leg, X to
// Y, 3 of 28".
export function rowSpeech(
  label: string,
  kind: string | undefined,
  position: number,
  count: number,
): { before: string; after: string } {
  const kindPart = kind === undefined || kind === '' ? '' : `${kind}, `;
  return {
    before: `${label}, ${kindPart}`,
    after: `, ${position.toString()} of ${count.toString()}`,
  };
}

// What choosing an item hands to onSelect: its id; null for the chosen item
// again when it may be put away; nothing otherwise.
export function chosenValue(
  itemId: string,
  selectedId: string | null,
  allowDeselect: boolean,
): { call: false } | { call: true; value: string | null } {
  if (itemId !== selectedId) {
    return { call: true, value: itemId };
  }
  return allowDeselect ? { call: true, value: null } : { call: false };
}
