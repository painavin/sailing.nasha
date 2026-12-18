/*
 * Module Name
 *
 *      leg-title.ts
 *
 * Abstract
 *
 *      A Leg's title from the places of the Stays around it (open item #122),
 *      derived when read and never stored. The same rules as the server's
 *      LegTitles; the public title is built there from public Stays only and
 *      arrives ready.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { placeOf } from './stay-kind';

const MAX_TITLE = 260;

// "X to Y", "From X" (an open Leg too), "To Y", "Round trip from X"; undefined
// when neither end has a name (the caller says "Leg N").
export function composeLegTitle(
  origin?: string,
  destination?: string,
): string | undefined {
  const from = placeOf(origin);
  const to = placeOf(destination);
  if (from === undefined) {
    return to === undefined ? undefined : `To ${to}`;
  }
  if (to === undefined) {
    return `From ${from}`;
  }
  return from.toLowerCase() === to.toLowerCase()
    ? `Round trip from ${from}`
    : `${from} to ${to}`;
}

// A title the server sent: plain trimmed text, or none.
export function titleOf(value: unknown): string | undefined {
  const text =
    typeof value === 'string' ? value.trim().slice(0, MAX_TITLE).trim() : '';
  return text === '' ? undefined : text;
}
