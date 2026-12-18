/*
 * Module Name
 *
 *      stay-kind.ts
 *
 * Abstract
 *
 *      The kinds of Stay in words, and the one place a kind is read from the
 *      server's text.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { StayKind, ValueSource, StayPoint } from './types';

export const STAY_KINDS: readonly StayKind[] = [
  'Anchor',
  'Mooring',
  'Marina',
  'LaidUp',
];

// How each kind reads in a list, a radio group and a sentence ("Stay at
// anchor").
export const STAY_KIND_LABEL: Record<StayKind, string> = {
  Anchor: 'At anchor',
  Mooring: 'On a mooring',
  Marina: 'In a marina',
  LaidUp: 'Laid up',
};

export const DEFAULT_STAY_KIND: StayKind = 'Marina';

export const APPROXIMATE_NOTE = 'tracker off, position approximate';

// An answer with no kind, or one this page does not know, is the default and
// never a guess.
export function stayKindOf(value: string | null | undefined): StayKind {
  return STAY_KINDS.find((kind) => kind === value) ?? DEFAULT_STAY_KIND;
}

export function stayKindSourceOf(
  value: string | null | undefined,
): ValueSource | undefined {
  return (['Default', 'Detected', 'Owner'] as const).find(
    (source) => source === value,
  );
}

// The place name as a plain line: trimmed, at most 120 characters, empty or not
// text is none.
export function placeOf(value: unknown): string | undefined {
  const text =
    typeof value === 'string' ? value.trim().slice(0, 120).trim() : '';
  return text === '' ? undefined : text;
}

// What a Stay is called wherever it has a title: its place name, else the plain
// word "Stay". Always plain text.
export function stayTitle(stay: { place?: string | undefined }): string {
  return placeOf(stay.place) ?? 'Stay';
}

// "Stay at anchor", or "Made-up Cove, at anchor" with a name; "... · tracker
// off, position approximate" is added for an approximate one.
export function stayLabel(
  kind: StayKind,
  approximate: boolean,
  place?: string,
): string {
  const named = placeOf(place);
  const base = `${named === undefined ? 'Stay' : `${named},`} ${STAY_KIND_LABEL[kind].toLowerCase()}`;
  return approximate ? `${base} · ${APPROXIMATE_NOTE}` : base;
}

// The Stay as it reads once the server has confirmed a new kind.
export function withKind(
  stay: StayPoint,
  kind: StayKind,
  kindSource: ValueSource,
): StayPoint {
  return {
    ...stay,
    kind,
    kindSource,
    label: stayLabel(kind, stay.approximate === true, stay.place),
  };
}
