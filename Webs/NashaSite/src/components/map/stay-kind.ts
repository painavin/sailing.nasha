// The three kinds of Stay in words, and the one place a kind is read from the server's text.
import type { StayKind, StayKindSource, StayPoint } from './types';

export const STAY_KINDS: readonly StayKind[] = ['Anchor', 'Mooring', 'Marina'];

// How each kind reads in a list, a radio group and a sentence ("Stay at anchor").
export const STAY_KIND_LABEL: Record<StayKind, string> = {
  Anchor: 'At anchor',
  Mooring: 'On a mooring',
  Marina: 'In a marina',
};

export const DEFAULT_STAY_KIND: StayKind = 'Marina';

export const APPROXIMATE_NOTE = 'tracker off, position approximate';

// An answer with no kind, or one this page does not know, is the default and never a guess.
export function stayKindOf(value: string | null | undefined): StayKind {
  return STAY_KINDS.find((kind) => kind === value) ?? DEFAULT_STAY_KIND;
}

export function stayKindSourceOf(value: string | null | undefined): StayKindSource | undefined {
  return (['Default', 'Detected', 'Owner'] as const).find((source) => source === value);
}

// "Stay at anchor", or "Stay in a marina · tracker off, position approximate".
export function stayLabel(kind: StayKind, approximate: boolean): string {
  const base = `Stay ${STAY_KIND_LABEL[kind].toLowerCase()}`;
  return approximate ? `${base} · ${APPROXIMATE_NOTE}` : base;
}

// The Stay as it reads once the server has confirmed a new kind.
export function withKind(stay: StayPoint, kind: StayKind, kindSource: StayKindSource): StayPoint {
  return { ...stay, kind, kindSource, label: stayLabel(kind, stay.approximate === true) };
}
