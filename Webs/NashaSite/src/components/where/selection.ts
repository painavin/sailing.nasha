/*
 * Module Name
 *
 *      selection.ts
 *
 * Abstract
 *
 *      Which passage is picked: a Leg or a Stay. undefined: nothing chosen yet,
 *      so the newest Leg opens; null: the visitor put it away, so none is open.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { StayPoint, TrackFeature } from '../map/types';

export type Pick = string | null | undefined;

export const PICK_A_PASSAGE = 'Pick a passage to play it.';
export const STAY_HAS_NOTHING_TO_PLAY =
  'A stay has no track to play. Pick a leg to play it.';

export function resolveSelectedId(
  legs: readonly TrackFeature[],
  stays: readonly StayPoint[],
  pick: Pick,
): string | null {
  if (pick === null) {
    return null;
  }
  const known =
    legs.some((leg) => leg.id === pick) ||
    stays.some((stay) => stay.id === pick);
  if (pick !== undefined && known) {
    return pick;
  }
  return legs[legs.length - 1]?.id ?? null;
}

// A second click on the open passage puts it away; any other passage opens.
export function pickFromRow(openId: string | null, clickedId: string): Pick {
  return clickedId === openId ? null : clickedId;
}

// The map: a click on a passage opens it, a click on empty map goes back to the
// newest as before.
export function pickFromMap(id: string | null): Pick {
  return id ?? undefined;
}
